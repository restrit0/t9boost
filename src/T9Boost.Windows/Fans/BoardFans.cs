using LibreHardwareMonitor.Hardware;
using T9Boost.Core.Fans;

namespace T9Boost.Windows.Fans;

/// <summary>
/// Ventoinhas da placa-mãe pelo LibreHardwareMonitor, que conhece os controladores ITE, Nuvoton e outros e guarda o estado original de
/// cada conector antes da primeira escrita. O modo do conector, PWM ou tensão, é o da BIOS e não é alterado.
/// </summary>
internal sealed class BoardFans(IHardware board) : IFanHardware
{
    /// <summary>
    /// Ao assumir um conector, a biblioteca escreve primeiro o último valor guardado, que seria 0%. Aqui esse valor nasce em 100%, para a
    /// ventoinha nunca passar por uma parada. Nada é gravado em disco.
    /// </summary>
    internal sealed class SafeStart : ISettings
    {
        private readonly Dictionary<string, string> _values = [];
        public bool Contains(string name) => name.EndsWith("/control/value", StringComparison.Ordinal) || _values.ContainsKey(name);
        public void SetValue(string name, string value) => _values[name] = value;
        public string GetValue(string name, string value) => name.EndsWith("/control/value", StringComparison.Ordinal) ? "100" : _values.GetValueOrDefault(name, value);
        public void Remove(string name) => _values.Remove(name);
    }

    public string Chip => board.SubHardware.FirstOrDefault(h => h.Sensors.Any(s => s.SensorType == SensorType.Fan))?.Name ?? "";

    /// <summary>Nos controladores ITE, a leitura do controle fica vazia enquanto a BIOS está no comando.</summary>
    public bool ReportsMode => Chip.StartsWith("ITE ", StringComparison.Ordinal);

    public IReadOnlyList<ISensor> Sensors => [.. board.SubHardware.SelectMany(h => h.Sensors)];

    public IReadOnlyList<FanChannel> Read()
    {
        List<FanChannel> list = [];
        foreach (var part in board.SubHardware)
        {
            part.Update();
            var controls = part.Sensors.Where(s => s is { SensorType: SensorType.Control, Control: not null }).ToList();
            foreach (var fan in part.Sensors.Where(s => s.SensorType == SensorType.Fan))
            {
                // Só o mesmo nome prova que a leitura e o comando são do mesmo conector.
                var control = controls.FirstOrDefault(c => c.Name == fan.Name);
                list.Add(new((control ?? fan).Identifier.ToString(), fan.Name, Rotation(fan.Value), Percent(control?.Value), control is not null));
                if (control is not null) controls.Remove(control);
            }

            list.AddRange(controls.Select(c => new FanChannel(c.Identifier.ToString(), c.Name, null, Percent(c.Value), true)));
        }

        return list;
    }

    public void Write(string id, double percent)
    {
        if (Find(id) is not { } control) return;
        var value = (float)Math.Clamp(percent, 0, 100);
        // A biblioteca ignora um valor repetido, mesmo que o comando anterior tenha se perdido.
        if (control.ControlMode == ControlMode.Software && control.SoftwareValue == value) control.SetSoftware(value >= 99 ? value - 1 : value + 1);
        control.SetSoftware(value);
    }

    public void Restore(string id) => Find(id)?.SetDefault();

    private IControl? Find(string id) => board.SubHardware.SelectMany(h => h.Sensors).FirstOrDefault(s => s.Control is not null && s.Identifier.ToString() == id)?.Control;
    private static double? Rotation(float? value) => value is { } v && v is >= 0 and < 20000 ? Math.Round(v) : null;
    private static double? Percent(float? value) => value is { } v && v is >= 0 and <= 101 ? Math.Round(v) : null;
}
