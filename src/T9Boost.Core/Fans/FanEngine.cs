namespace T9Boost.Core.Fans;

/// <summary>
/// Decide e confere a velocidade de cada ventoinha, uma vez por segundo. Roda no processo administrativo, sem depender da janela.
/// Regras: nada é dado como aplicado sem releitura, perto do limite térmico tudo vai a 100% e qualquer dúvida devolve o controle à BIOS.
/// </summary>
public sealed class FanEngine(IFanHardware hardware)
{
    /// <summary>A esta distância do limite, 100% sem esperar a curva.</summary>
    public const double FullSpeedMargin = 5;
    public const double MinimumTest = 50;

    private const double WarmMargin = 15, WarmPercent = 60, Tolerance = 3, Hysteresis = 3, SlowDownStep = 3, CautiousLimit = 85;
    private const int MissingBeforeFull = 3, MissingBeforeRelease = 15, RefusalsBeforeGivingUp = 6, StoppedReadings = 4, RestoreAttempts = 5;
    private static readonly TimeSpan ResponseTime = TimeSpan.FromSeconds(8), Overwhelmed = TimeSpan.FromSeconds(60), Gap = TimeSpan.FromSeconds(10);

    private sealed class Channel
    {
        public required FanChannel Reading;
        public bool Owned, HasSpun, Confirmed, GaveUp, Unrestored, Stopped, IsSlow;
        public double? Original, Written, Current;
        public DateTime HoldUntil;
        public int Refusals, Zeros, Restores, Steady, SlowReadings;
        public double Floor, UsualRpm;
        public (double? Rpm, double? Percent, DateTime Since)? Before;
        public FanResponse Response;
    }

    private readonly Dictionary<string, Channel> _channels = [];
    private readonly Queue<(DateTime At, double Celsius, double Load, double Watts)> _recent = new();
    private FanPlan? _plan;
    private (HashSet<string> Fans, DateTime? Until)? _turbo;
    private (HashSet<string> Fans, double Percent)? _test;
    private DateTime _last, _fullSince;
    private double _peakWatts;
    private int _missing;
    private string? _stopped;
    private bool _suspended;

    /// <summary>Conectores que hoje dependem deste processo. É o que o vigia precisa saber.</summary>
    public IReadOnlyList<string> Owned => [.. _channels.Where(c => c.Value.Owned).Select(c => c.Key)];

    /// <summary>Tudo o que está ou pode passar a estar nas mãos deste processo com os pedidos atuais.</summary>
    public IReadOnlyList<string> Targets => [.. Owned.Concat(_plan?.Fans.Select(f => f.Id) ?? []).Concat(_turbo?.Fans ?? []).Concat(_test?.Fans ?? []).Distinct().Where(_channels.ContainsKey)];

    public void Apply(FanPlan? plan)
    {
        (_plan, _stopped) = (plan, null);
        _missing = Math.Min(_missing, MissingBeforeFull);
        foreach (var channel in _channels.Values) (channel.GaveUp, channel.Refusals, channel.Current) = (false, 0, null);
    }

    /// <param name="until">Nulo mantém até <see cref="EndTurbo"/>.</param>
    public void Turbo(IEnumerable<string> fans, DateTime? until, DateTime now)
    {
        (_turbo, _stopped) = (([.. fans], until), null);
        foreach (var (id, channel) in _channels)
            if (_turbo.Value.Fans.Contains(id)) (channel.GaveUp, channel.Refusals, channel.Before, channel.Response) = (false, 0, (channel.Reading.Rpm, channel.Written ?? channel.Reading.Percent, now), FanResponse.Waiting);
    }

    public void EndTurbo()
    {
        _turbo = null;
        foreach (var channel in _channels.Values) (channel.Response, channel.Before) = (FanResponse.None, null);
    }

    public void Test(IEnumerable<string> fans, double percent) => _test = ([.. fans], Math.Clamp(percent, MinimumTest, 100));
    public void EndTest() => _test = null;

    public CoolingStatus Tick(in CoolingInput input, DateTime now)
    {
        // Um intervalo longo é o computador voltando da suspensão: o controlador pode ter perdido o que foi escrito.
        if (_last != default && now - _last > Gap)
        {
            _recent.Clear();
            foreach (var channel in _channels.Values) channel.Written = null;
        }

        _last = now;
        foreach (var reading in hardware.Read())
        {
            if (!_channels.TryGetValue(reading.Id, out var channel)) _channels[reading.Id] = channel = new() { Reading = reading };
            channel.Reading = reading;
            channel.HasSpun |= reading.Rpm > 0;
        }

        if (_turbo?.Until <= now) EndTurbo();
        var limit = input.Limit ?? CautiousLimit;
        Watch(input, now);
        if (!_suspended)
            foreach (var (id, channel) in _channels) Drive(id, channel, input, limit, now);

        return Describe(input, limit, now);
    }

    /// <summary>Antes de suspender: a placa-mãe cuida das ventoinhas enquanto o T9Boost não pode.</summary>
    public bool Suspend(Action pause)
    {
        _suspended = true;
        return ReleaseAll(pause);
    }

    public void Resume()
    {
        _suspended = false;
        foreach (var channel in _channels.Values) (channel.Written, channel.Current) = (null, null);
    }

    /// <summary>Devolve tudo e confere. O que não puder ser confirmado fica em 100%, nunca em uma velocidade baixa.</summary>
    /// <returns>Falso se alguma ventoinha não voltou.</returns>
    public bool ReleaseAll(Action pause)
    {
        for (var attempt = 0; attempt < RestoreAttempts && _channels.Any(c => c.Value.Owned); attempt++)
        {
            foreach (var (id, channel) in _channels)
                if (channel.Owned)
                {
                    if (attempt > 0) hardware.Write(id, 100); // Sai do estado "já devolvido", para o próximo pedido chegar ao controlador.
                    hardware.Restore(id);
                }

            pause();
            foreach (var reading in hardware.Read())
                if (_channels.TryGetValue(reading.Id, out var channel) && channel.Owned && IsRestored(channel, reading)) Forget(channel);
        }

        foreach (var (id, channel) in _channels)
            if (channel.Owned)
            {
                channel.Unrestored = true;
                hardware.Write(id, 100);
            }

        return !_channels.Any(c => c.Value.Owned);
    }

    private bool IsRestored(Channel channel, FanChannel reading) =>
        !hardware.ReportsMode || (channel.Original, reading.Percent) switch { (null, null) => true, ({ } a, { } b) => Math.Abs(a - b) <= Tolerance, _ => false };

    private static void Forget(Channel channel) =>
        (channel.Owned, channel.Confirmed, channel.Unrestored, channel.Stopped, channel.Written, channel.Current, channel.Restores, channel.Zeros, channel.IsSlow, channel.Steady) = (false, false, false, false, null, null, 0, 0, false, 0);

    /// <summary>Sem a temperatura não há como decidir: primeiro 100%, depois a BIOS.</summary>
    private void Watch(in CoolingInput input, DateTime now)
    {
        if (input.Processor is { } celsius)
        {
            _missing = 0;
            _recent.Enqueue((now, celsius, input.Load ?? 0, input.Watts ?? 0));
            while (_recent.Count > 60) _recent.Dequeue();
            _peakWatts = Math.Max(_peakWatts, input.Watts ?? 0);
            return;
        }

        if (++_missing < MissingBeforeRelease || _plan is null && _turbo is null) return;
        Stop("A temperatura do processador deixou de ser lida. As ventoinhas voltaram ao controle da placa-mãe.");
    }

    /// <summary>Deixa de controlar e devolve tudo nos próximos ciclos, com o motivo para o usuário.</summary>
    public void Stop(string? reason)
    {
        (_plan, _test) = (null, null);
        EndTurbo();
        _stopped = reason;
    }

    private void Drive(string id, Channel channel, in CoolingInput input, double limit, DateTime now)
    {
        var assignment = _plan?.Fans.FirstOrDefault(f => f.Id == id && f.Role != FanRole.Pump);
        var turbo = _turbo?.Fans.Contains(id) == true;
        var test = _test is { } t && t.Fans.Contains(id) ? t.Percent : (double?)null;
        // O Turbo e o teste também tentam um conector parado; uma curva, só o que já girou.
        var wanted = channel.Reading.CanControl && !channel.GaveUp && FanNames.RoleOf(channel.Reading.Name) != FanRole.Pump && (turbo || test is not null || assignment is not null && channel.HasSpun);
        if (!wanted)
        {
            if (channel.Owned) Restore(id, channel);
            return;
        }

        if (!channel.Owned) (channel.Owned, channel.Original, channel.Written, channel.Restores) = (true, channel.Reading.Percent, null, 0);
        else if (channel.Restores > 0 || channel.Unrestored) (channel.Restores, channel.Unrestored, channel.Written) = (0, false, null); // Pedido novo no meio da devolução.
        else if (channel.Written is { } written && !Confirm(channel, written)) channel.Written = null;
        if (channel.GaveUp) return;

        var target = turbo ? 100 : test ?? Target(channel, assignment!, input, limit, now);
        target = Math.Clamp(Math.Max(target, Math.Max(channel.Floor, Protection(input, limit))), 0, 100);
        CheckRotation(channel, target, turbo, now);
        target = Math.Round(Math.Max(target, channel.Floor));
        if (channel.GaveUp || channel.Written == target) return;
        if (channel.Written != target) (channel.Steady, channel.SlowReadings, channel.IsSlow) = (0, 0, false);
        (channel.Written, channel.Unrestored) = (target, false);
        hardware.Write(id, target);
    }

    private static bool Confirm(Channel channel, double written)
    {
        channel.Confirmed = channel.Reading.Percent is { } read && Math.Abs(read - written) <= Tolerance;
        if (channel.Confirmed)
        {
            channel.Refusals = 0;
            return true;
        }

        channel.GaveUp = ++channel.Refusals >= RefusalsBeforeGivingUp; // No próximo ciclo ele é devolvido à BIOS.
        return false;
    }

    private void Restore(string id, Channel channel)
    {
        if (channel.Restores > 0 && IsRestored(channel, channel.Reading))
        {
            Forget(channel);
            return;
        }

        if (channel.Unrestored) return;
        if (channel.Restores++ == RestoreAttempts)
        {
            channel.Unrestored = true;
            hardware.Write(id, 100);
            return;
        }

        if (channel.Restores > 1) hardware.Write(id, 100);
        hardware.Restore(id);
    }

    private double Protection(in CoolingInput input, double limit) => input.Processor switch
    {
        null => _missing >= MissingBeforeFull ? 100 : 0,
        var c when c >= limit - FullSpeedMargin => 100,
        var c when c >= limit - WarmMargin => WarmPercent,
        _ => 0,
    };

    private double Target(Channel channel, FanAssignment fan, in CoolingInput input, double limit, DateTime now)
    {
        var celsius = Source(fan.Source, input, limit);
        if (celsius is not { } value) return channel.Current ?? 100;
        var boost = _plan!.Smart ? Smart(fan.Role, input, limit) : 0;
        var wanted = Math.Clamp(fan.Curve.At(value) + boost, FanCurve.Floor(fan.Role), 100);
        if (channel.Current is not { } current || wanted >= current)
        {
            channel.HoldUntil = now + TimeSpan.FromSeconds(_plan.SlowDownSeconds);
            return (channel.Current = wanted).Value;
        }

        // Só desacelera depois da espera, com folga de temperatura e aos poucos: é o que evita o sobe e desce.
        var lower = Math.Clamp(fan.Curve.At(value + Hysteresis) + boost, FanCurve.Floor(fan.Role), 100);
        if (now >= channel.HoldUntil && lower < current) channel.Current = Math.Max(lower, current - SlowDownStep);
        return channel.Current.Value;
    }

    private double? Source(FanSource source, in CoolingInput input, double limit)
    {
        // A média de três leituras ignora picos de um segundo; perto do limite, vale a leitura do momento.
        double? processor = input.Processor is { } raw ? raw >= limit - 10 ? raw : Math.Min(raw + 5, _recent.TakeLast(3).Average(r => r.Celsius)) : null;
        return source switch
        {
            FanSource.Graphics => input.Graphics ?? processor,
            FanSource.Board => input.Board ?? processor,
            FanSource.Hottest => input.Graphics is { } graphics && processor is { } p ? Math.Max(p, graphics) : processor,
            _ => processor,
        };
    }

    /// <summary>
    /// Regras do Smart Cooling, somadas à curva: antecipa quando a temperatura sobe rápido ou o uso é pesado e alivia em uso leve, longe
    /// do limite. Nunca passa por cima da proteção.
    /// </summary>
    private double Smart(FanRole role, in CoolingInput input, double limit)
    {
        var recent = _recent.TakeLast(10).ToList();
        if (recent.Count < 10 || input.Processor is not { } now) return 0;
        var load = recent.Average(r => r.Load);
        var seconds = (recent[^1].At - recent[0].At).TotalSeconds;
        var rise = seconds > 0 ? (recent.TakeLast(3).Average(r => r.Celsius) - recent.Take(3).Average(r => r.Celsius)) / seconds : 0;
        double boost = 0;
        if (rise > 0.4 && now > limit - 35) boost += 10;
        if (load >= 70 || _peakWatts >= 60 && recent.Average(r => r.Watts) >= _peakWatts * 0.8) boost += 8;
        if (role == FanRole.Case && input.Graphics >= 75) boost += 10;
        return boost > 0 ? boost : load < 15 && now < limit - 30 ? -5 : 0;
    }

    private static void CheckRotation(Channel channel, double target, bool turbo, DateTime now)
    {
        if (channel.Before is { } before && channel.Response == FanResponse.Waiting && now - before.Since >= ResponseTime)
            channel.Response = (channel.Reading.Rpm, before.Rpm) switch
            {
                (null, _) => FanResponse.Flat,
                ({ } rpm, var old) when rpm > 0 && rpm >= (old ?? 0) * 1.05 + 1 => FanResponse.Rose,
                ({ } rpm, _) when rpm > 0 && before.Percent >= 95 => FanResponse.AlreadyFast,
                _ => FanResponse.Flat,
            };

        if (channel.Reading.Rpm is not { } current) return;
        if (current > 0)
        {
            (channel.Zeros, channel.Stopped) = (0, false);
            WatchSlowdown(channel, current);
            return;
        }

        if (!channel.HasSpun)
        {
            // Nem 100% a fez girar: não há ventoinha confirmada aqui.
            channel.GaveUp = turbo && channel.Response == FanResponse.Flat;
            return;
        }

        if (channel.Written is null || ++channel.Zeros < StoppedReadings) return;
        channel.Zeros = 0;
        if (channel.Floor >= 100) channel.Stopped = true;
        else channel.Floor = target >= 80 ? 100 : Math.Min(100, target + 20); // Parou por falta de força: esta passa a ser a mínima dela.
    }

    /// <summary>Mesma velocidade pedida, rotação bem menor do que a de costume.</summary>
    private static void WatchSlowdown(Channel channel, double rpm)
    {
        if (++channel.Steady <= 10)
        {
            channel.UsualRpm = rpm;
            return;
        }

        channel.SlowReadings = rpm < channel.UsualRpm * 0.6 ? channel.SlowReadings + 1 : 0;
        channel.IsSlow = channel.SlowReadings >= 5;
        if (channel.SlowReadings == 0) channel.UsualRpm += (rpm - channel.UsualRpm) * 0.05;
    }

    private CoolingStatus Describe(in CoolingInput input, double limit, DateTime now)
    {
        var fans = _channels.Select(c => new FanStatus(c.Key, c.Value.Reading.Name, c.Value.Reading.Rpm, c.Value.Reading.Percent, c.Value.Owned && !c.Value.Unrestored && c.Value.Restores == 0 ? c.Value.Written : null, StateOf(c.Value),
            c.Value.Response, c.Value.Before?.Rpm, c.Value.IsSlow)).ToList();
        var full = fans.Exists(f => f.State == FanState.Controlled) && fans.Where(f => f.State == FanState.Controlled).All(f => f.Requested >= 99);
        if (!full) _fullSince = default;
        else if (_fullSince == default) _fullSince = now;
        var overwhelmed = _fullSince != default && now - _fullSince >= Overwhelmed && _recent.Count >= 30 && _recent.TakeLast(30).Average(r => r.Celsius) >= limit - FullSpeedMargin;
        return new(hardware.Chip, _plan?.Profile ?? FanProfile.Bios, _turbo is not null, _turbo?.Until, fans)
        {
            IsProtecting = Protection(input, limit) >= 100 && fans.Exists(f => f.Requested is not null), IsOverwhelmed = overwhelmed, Stopped = _stopped,
        };
    }

    private static FanState StateOf(Channel c) => c switch
    {
        { Unrestored: true } => FanState.Unrestored,
        { GaveUp: true, Refusals: >= RefusalsBeforeGivingUp } => FanState.Refused,
        { Stopped: true } => FanState.Stopped,
        { Owned: true, Confirmed: true, Restores: 0 } => FanState.Controlled,
        { Owned: true, Restores: 0 } => FanState.Applying,
        { Reading.CanControl: false } => FanState.ReadOnly,
        { Reading.Rpm: 0 } => FanState.NoRotation,
        _ => FanState.Automatic,
    };
}
