using System.Windows.Automation;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.StartMenu;

namespace T9Boost.App.StartMenu;

/// <summary>
/// A previsão que está na barra de tarefas, pela acessibilidade do Windows, como um leitor de tela faria. Só leitura, sem internet e sem
/// nada dentro do Explorador. Use fora da linha da interface.
/// </summary>
internal static class WindowsWeather
{
    // O botão alterna a previsão com avisos e notícias. Enquanto eles aparecem, vale a última leitura.
    private static readonly TimeSpan Validity = TimeSpan.FromHours(1);
    private static (TaskbarWeather Weather, DateTime At)? _last;
    private static (string Text, DateTime At)? _alert;
    private static bool _noted;

    /// <summary>A previsão e, quando o Windows avisa de um, o alerta com as palavras dele.</summary>
    public static (TaskbarWeather? Weather, string? Alert) Read()
    {
        var texts = Texts();
        if (TaskbarWeather.AlertIn(texts) is { } alert) _alert = (alert, DateTime.UtcNow);
        else if (texts.Count == 0) _alert = null;
        if (TaskbarWeather.Parse(texts) is { } now) _last = (now, DateTime.UtcNow);
        else if (texts.Count == 0) _last = null; // O botão saiu da barra.
        else if (!Interlocked.Exchange(ref _noted, true)) LocalLog.Info($"A barra não mostra a previsão agora: {string.Join(" | ", texts.Take(6))}");
        return (_last is { } last && DateTime.UtcNow - last.At < Validity ? last.Weather : null, _alert is { } seen && DateTime.UtcNow - seen.At < Validity ? seen.Text : null);
    }

    /// <summary>Aperta o botão da barra, que abre os widgets do Windows.</summary>
    public static bool Open()
    {
        try
        {
            if (Button()?.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern) != true) return false;
            ((InvokePattern)pattern).Invoke();
            return true;
        }
        catch (Exception e) when (IsExpected(e))
        {
            LocalLog.Warn($"Widgets do Windows: {e.Message}");
            return false;
        }
    }

    internal static IReadOnlyList<string> Texts()
    {
        try
        {
            if (Button() is not { } button) return [];
            // Todos os elementos, e não só os que o Explorador destaca aos leitores de tela: conforme a versão, a temperatura fica só neles.
            var everything = new CacheRequest { TreeFilter = Automation.RawViewCondition };
            using var scope = everything.Activate();
            var inside = button.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>().Select(e => e.Current.Name);
            return [.. inside.Prepend(button.Current.HelpText).Prepend(button.Current.Name).Where(t => !string.IsNullOrWhiteSpace(t)).Distinct()];
        }
        catch (Exception e) when (IsExpected(e))
        {
            return []; // A barra está sendo refeita.
        }
    }

    private static AutomationElement? Button() => new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" }.SelectMany(WindowInterop.WindowsOf)
        .Select(bar => AutomationElement.FromHandle(bar).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "WidgetsButton"))).FirstOrDefault(b => b is not null);

    private static bool IsExpected(Exception e) => e is ElementNotAvailableException or ElementNotEnabledException or System.Runtime.InteropServices.COMException or InvalidOperationException or TimeoutException;
}
