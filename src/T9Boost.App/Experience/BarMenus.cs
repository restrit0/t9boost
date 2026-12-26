using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Experience;
using T9Boost.Windows;
using T9Boost.Windows.Desktop;
using T9Boost.Windows.Glass;

namespace T9Boost.App.Experience;

/// <summary>Menus da barra superior: o do T9Boost, o da janela em uso e os do próprio programa, quando ele usa o menu clássico do Windows.</summary>
internal sealed class BarMenus(ExperienceController controller)
{
    private ContextMenu? _open;

    public bool IsOpen => _open is not null;
    internal ContextMenu? Current => _open;

    public void Close()
    {
        if (_open is { } menu) menu.IsOpen = false;
    }

    public void OpenSystem(FrameworkElement from) => Show(from,
    [
        Item("Abrir o T9Boost", () => controller.OpenPage("Home")), Item("Sobre este computador", () => controller.OpenPage("Hardware")), Item("Aparência...", () => controller.OpenPage("Glass")), new Separator(),
        Item("Configurações do Windows...", () => Shell.OpenTool("ms-settings:")), Item("Gerenciador de Tarefas", () => Shell.OpenTool("taskmgr.exe")), new Separator(),
        Item("Suspender", () => End(SessionEnd.Sleep)), Sub("Reiniciar", Item("Reiniciar agora", () => End(SessionEnd.Restart))), Sub("Desligar", Item("Desligar agora", () => End(SessionEnd.ShutDown))), new Separator(),
        Item("Bloquear a tela", () => SystemActions.Lock()), Sub("Sair da conta", Item("Sair agora", () => End(SessionEnd.SignOut))),
    ]);

    public void OpenWindow(FrameworkElement from)
    {
        if (controller.Current is not { IsDesktop: false } last || !ActiveWindow.Exists(last.Handle))
        {
            Show(from, [Item("Mostrar todas as janelas", () => SystemActions.ShowTaskView()), Item("Mostrar a área de trabalho", () => SystemActions.ToggleDesktop())]);
            return;
        }

        var window = last.Handle;
        Show(from,
        [
            Item("Minimizar", () => Do(WindowCommand.Minimize), last.CanMinimize), last.IsMaximized ? Item("Restaurar", () => Do(WindowCommand.Restore)) : Item("Maximizar", () => Do(WindowCommand.Maximize), last.CanMaximize), new Separator(),
            Item("Metade esquerda", () => Do(WindowCommand.LeftHalf), last.CanMaximize), Item("Metade direita", () => Do(WindowCommand.RightHalf), last.CanMaximize), Item("Centralizar", () => Do(WindowCommand.Center)), new Separator(),
            Item("Mostrar todas as janelas", () => SystemActions.ShowTaskView()), Item("Mostrar a área de trabalho", () => SystemActions.ToggleDesktop()), new Separator(),
            Item($"Fechar {last.App}", () => Do(WindowCommand.Close)),
        ]);

        void Do(WindowCommand command)
        {
            ActiveWindow.Focus(window);
            if (!ActiveWindow.Do(window, command)) LocalLog.Info("O Windows recusou o comando de janela. O programa pode estar aberto como administrador.");
        }
    }

    public async Task OpenAppAsync(FrameworkElement from, MenuEntry entry)
    {
        if (controller.Current is not { } last) return;
        try
        {
            if (entry.Submenu == 0) await InvokeAsync(last.Handle, entry);
            else Show(from, await ReadAsync(last.Handle, entry));
        }
        catch (Exception e)
        {
            LocalLog.Error("Menu do programa.", e);
        }
    }

    private static async Task<IReadOnlyList<Control>> ReadAsync(nint window, MenuEntry entry)
    {
        // O programa responde na própria linha de execução; um travado não pode segurar a barra.
        var entries = await Task.Run(() => ClassicMenu.Open(window, entry));
        return entries.Count == 0 ? [new MenuItem { Header = "Este programa não informa os itens", IsEnabled = false }] : [.. entries.Select(e => Build(window, e))];
    }

    private static Control Build(nint window, MenuEntry entry)
    {
        if (entry.IsSeparator) return new Separator();
        var item = new MenuItem { Header = new AccessText { Text = entry.Text.Replace("_", "__", StringComparison.Ordinal) }, InputGestureText = entry.Shortcut, IsEnabled = entry.Enabled, IsChecked = entry.Checked };
        if (entry.Submenu == 0)
        {
            item.Click += (_, _) => _ = InvokeAsync(window, entry);
            return item;
        }

        item.Items.Add(new MenuItem { Header = "Lendo...", IsEnabled = false });
        var loaded = false;
        item.SubmenuOpened += async (_, e) =>
        {
            if (loaded || e.OriginalSource != item) return;
            loaded = true;
            var children = await ReadAsync(window, entry);
            item.Items.Clear();
            foreach (var child in children) item.Items.Add(child);
        };
        return item;
    }

    private static async Task InvokeAsync(nint window, MenuEntry entry)
    {
        ActiveWindow.Focus(window);
        await Task.Delay(80); // Copiar e colar dependem de o programa já estar na frente.
        if (!ClassicMenu.Invoke(window, entry)) LocalLog.Info("O programa não aceitou o comando do menu.");
    }

    private static void End(SessionEnd kind)
    {
        if (!SystemActions.End(kind)) LocalLog.Info($"O Windows não aceitou: {kind}.");
    }

    private static MenuItem Item(string text, Action run, bool enabled = true)
    {
        var item = new MenuItem { Header = text, IsEnabled = enabled };
        item.Click += (_, _) => item.Dispatcher.BeginInvoke(run); // Depois de o menu fechar e a janela anterior voltar à frente.
        return item;
    }

    private static MenuItem Sub(string text, MenuItem only)
    {
        var item = new MenuItem { Header = text };
        item.Items.Add(only);
        return item;
    }

    private void Show(FrameworkElement from, IReadOnlyList<Control> items)
    {
        Close();
        if (Window.GetWindow(from) is not MenuBarWindow bar) return;
        var scale = System.Windows.Media.VisualTreeHelper.GetDpi(from).DpiScaleX;
        var corner = from.PointToScreen(new(0, from.ActualHeight));
        const int edge = GlassSurface.Edge * GlassSurface.Reduction, widest = 520, tallest = 900;
        int left = (int)corner.X, top = (int)corner.Y + (int)(4 * scale);
        var behind = ScreenCapture.Take(new(left - edge, top - edge, left + (int)(widest * scale) + edge, top + (int)(tallest * scale) + edge), GlassSurface.Reduction);
        var look = controller.Options.Surface;
        look = look with { Radius = Math.Min(look.Radius, 14), Opacity = Math.Max(look.Opacity, 55) };
        var menu = new ContextMenu { Style = (Style)Application.Current.FindResource("BarMenu"), PlacementTarget = from, Placement = PlacementMode.Bottom, HorizontalOffset = -8, VerticalOffset = 4 };
        foreach (var item in items) menu.Items.Add(item);
        menu.Opened += (_, _) =>
        {
            if (menu.Template.FindName("PART_Glass", menu) is not GlassSurface surface) return;
            var at = surface.PointToScreen(new(0, 0));
            // Perto da borda, o Windows desloca o menu; o vidro acompanha.
            var piece = behind?.Crop((int)(at.X - left) / GlassSurface.Reduction, (int)(at.Y - top) / GlassSurface.Reduction, (int)(surface.ActualWidth * scale / GlassSurface.Reduction) + (2 * GlassSurface.Edge), (int)(surface.ActualHeight * scale / GlassSurface.Reduction) + (2 * GlassSurface.Edge));
            surface.Paint(piece, look, WindowsInterface.IsDark, scale);
            // As cores do vidro valem também para os submenus, que abrem em outra janela.
            menu.Resources.MergedDictionaries.Clear();
            menu.Resources.MergedDictionaries.Add(GlassSurface.Ink(surface.IsInkLight));
        };
        menu.Closed += (_, _) =>
        {
            if (_open == menu) _open = null;
            // Devolve o teclado ao programa, a menos que o item escolhido já tenha aberto outra janela.
            if (WindowInterop.GetForegroundWindow() == bar.Handle && controller.Current is { } last) ActiveWindow.Focus(last.Handle);
        };
        _open = menu;
        // O menu só fecha ao clicar fora se o T9Boost estiver na frente.
        WindowInterop.TakeFocus(bar.Handle);
        menu.IsOpen = true;
    }
}
