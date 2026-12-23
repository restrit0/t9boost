using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Files;
using T9Boost.Windows;

namespace T9Boost.App.ViewModels;

public sealed record AppRow(AppUsage App, double Percent, bool CanClose)
{
    public string Memory => Format.Bytes(App.PrivateBytes);
    public string Cpu => Format.Percent(App.CpuPercent);
    public string Processes => Format.Plural(App.Processes, "processo", "processos");
}

public sealed partial class MemoryViewModel(AppServices services, IUserInterface ui) : PageViewModel(services, ui)
{
    private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _reading;

    [ObservableProperty] private double _percent;
    [ObservableProperty] private string _percentText = "—";
    [ObservableProperty] private string _pressure = "Aguardando leitura";
    [ObservableProperty] private string _pressureStatus = "Accent";
    [ObservableProperty] private string _pressureDetail = "";
    [ObservableProperty] private IReadOnlyList<DialogLine> _figures = [];
    [ObservableProperty] private IReadOnlyList<double> _history = [];
    [ObservableProperty] private IReadOnlyList<AppRow> _applications = [];

    public override void OnShown()
    {
        Services.Feed.Subscribe(OnSample);
        _timer.Tick += OnTick;
        _timer.Start();
        OnTick(null, EventArgs.Empty);
    }

    public override void OnHidden()
    {
        Services.Feed.Unsubscribe(OnSample);
        _timer.Tick -= OnTick;
        _timer.Stop();
    }

    [RelayCommand]
    private async Task CloseApp(AppRow row)
    {
        if (row.App.Path is not { } path) return;
        if (!await Ui.ConfirmAsync(new($"Fechar {row.App.Name}?", "O T9Boost pedirá ao aplicativo que feche as janelas, como se você clicasse no X.",
                [new("Memória em uso", row.Memory), new("Processos", Format.Count(row.App.Processes))], "Pedir para fechar",
                Footnote: "Se houver trabalho não salvo, o próprio aplicativo perguntará o que fazer. O encerramento nunca é forçado."))) return;
        var requested = Shell.RequestClose(path);
        Ui.Notify(requested > 0 ? $"Pedido enviado a {row.App.Name}." : $"{row.App.Name} não tem janela aberta e não foi alterado.", requested > 0 ? NoticeKind.Success : NoticeKind.Warning);
    }

    [RelayCommand] private void OpenStartup() => _ = Shell.OpenTool("ms-settings:startupapps");

    private void OnSample(LiveSample s)
    {
        if (s.Memory is not { } m) return;
        Percent = m.UsedPercent;
        PercentText = Format.Percent(m.UsedPercent);
        History = [.. Services.Feed.History.Select(h => h.Memory?.UsedPercent).OfType<double>()];
        // Uso alto não é problema por si só. Pressão é pouca memória disponível junto com compromisso alto.
        var available = 100.0 * m.Available / m.Total;
        (Pressure, PressureStatus, PressureDetail) = available < 8 || m.CommitPercent > 92
            ? ("Pressão alta", "Bad", "Há pouca memória disponível. Aplicativos podem ser enviados para o arquivo de paginação, o que causa travamentos em jogos.")
            : available < 18 || m.CommitPercent > 82
                ? ("Pressão moderada", "Warn", "Ainda há margem, mas um jogo pesado pode precisar de mais memória. Feche o que não estiver usando.")
                : ("Sem pressão", "Good", "O Windows tem memória disponível. Uso alto por cache é normal e melhora o desempenho.");
        Figures =
        [
            new("Instalada e utilizável", Format.Bytes(m.Total)), new("Em uso", Format.Bytes(m.Used)), new("Disponível", Format.Bytes(m.Available)),
            new("Em cache", Format.Bytes(m.Cached)), new("Comprometida", $"{Format.Bytes(m.Committed)} de {Format.Bytes(m.CommitLimit)}"),
            new("Leituras de paginação", s.PagesInputPerSecond is { } p ? $"{p:0} páginas/s" : "Não disponível"),
        ];
    }

    private async void OnTick(object? sender, EventArgs e)
    {
        if (_reading || !Services.Feed.Visible) return;
        _reading = true;
        try
        {
            var usage = await Task.Run(Services.Processes.Read);
            var top = usage.OrderByDescending(a => a.PrivateBytes).Take(25).ToList();
            var maximum = Math.Max(1, top.FirstOrDefault()?.PrivateBytes ?? 1);
            Applications = [.. top.Select(a => new AppRow(a, 100.0 * a.PrivateBytes / maximum, a.HasWindow && a.Path is { } p && !PathGuard.IsInside(p, Services.Locations.WindowsDirectory) && !PathGuard.Comparer.Equals(p, Environment.ProcessPath)))];
        }
        catch (Exception error)
        {
            LocalLog.Error("Leitura de processos.", error);
        }
        finally
        {
            _reading = false;
        }
    }
}
