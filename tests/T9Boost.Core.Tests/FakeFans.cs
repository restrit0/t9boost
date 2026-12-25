using T9Boost.Core.Fans;

namespace T9Boost.Core.Tests;

/// <summary>Controlador simulado, só para os testes: guarda o que foi escrito e reage como uma ventoinha real, com as falhas que se quiser.</summary>
internal sealed class FakeFans : IFanHardware
{
    public sealed class Fan(string name, bool canControl = true)
    {
        public string Name { get; } = name;
        public bool CanControl { get; set; } = canControl;
        public bool Present { get; set; } = true;
        public bool IgnoresWrites { get; set; }
        public bool IgnoresRestore { get; set; }
        public bool Jammed { get; set; }
        public double? Written { get; set; }
        public double Rpm { get; set; } = 700;
        public double Bios { get; } = 700;
        public double StallsBelow { get; set; }
        public int LostWrites { get; set; }
        public int LostRestores { get; set; }
        public List<double> Writes { get; } = [];
    }

    public Dictionary<string, Fan> Fans { get; } = [];
    public string Chip => "Simulado";
    public bool ReportsMode { get; set; } = true;

    public FakeFans Add(string id, string name, Action<Fan>? change = null)
    {
        var fan = new Fan(name);
        change?.Invoke(fan);
        Fans[id] = fan;
        return this;
    }

    public IReadOnlyList<FanChannel> Read()
    {
        foreach (var f in Fans.Values)
        {
            var wanted = !f.Present || f.Jammed ? 0 : f.Written is { } p ? p < f.StallsBelow ? 0 : 300 + p * 12 : f.Bios;
            f.Rpm = wanted == 0 ? 0 : f.Rpm + (wanted - f.Rpm) * 0.5;
        }

        return [.. Fans.Select(f => new FanChannel(f.Key, f.Value.Name, Math.Round(f.Value.Rpm), f.Value.Written, f.Value.CanControl))];
    }

    public void Write(string id, double percent)
    {
        var f = Fans[id];
        f.Writes.Add(percent);
        if (f.IgnoresWrites || f.LostWrites-- > 0) return;
        f.Written = percent;
    }

    public void Restore(string id)
    {
        var f = Fans[id];
        if (f.IgnoresRestore || f.LostRestores-- > 0) return;
        f.Written = null;
    }
}
