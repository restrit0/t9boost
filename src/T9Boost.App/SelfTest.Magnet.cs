using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using T9Boost.App.Services;
using T9Boost.Core.Performance;
using T9Boost.Core.Widgets;
using static T9Boost.App.Services.WindowInterop;

namespace T9Boost.App;

/// <summary>Posicionamento magnético com o mouse de verdade, no painel e em um widget.</summary>
internal sealed partial class SelfTest
{
    private async Task PanelMagnetAsync()
    {
        Configure(o => o with { Corner = ScreenCorner.TopRight });
        await Task.Delay(300);
        (int, int, int, int) Area() => (Panel.Bounds.Left, Panel.Bounds.Top, Panel.Bounds.Right - Panel.Bounds.Left, Panel.Bounds.Bottom - Panel.Bounds.Top);
        await MagnetAsync("painel", Panel.Drag, Area, (90, Panel.Bounds.Bottom - Panel.Bounds.Top - 20), Magnet.PanelMargin, () => services.Settings.Current.Overlay.Corner);

        // Escolher na página também desliza até o lugar.
        services.Overlay.MoveTo(ScreenCorner.BottomLeft);
        await RestAsync(Panel.Drag);
        Expect(services.Settings.Current.Overlay.Corner == ScreenCorner.BottomLeft && Panel.Bounds.Left == Work.Left + Magnet.PanelMargin, "Escolher a posição do painel não o levou até lá.");

        // Com a tela toda, a barra de tarefas também vale.
        var whole = Whole;
        Placement.SetWholeScreen(services, true);
        await Task.Delay(400);
        services.Overlay.MoveTo(ScreenCorner.Bottom);
        await RestAsync(Panel.Drag);
        Expect(Panel.Bounds.Bottom == whole.Bottom - Magnet.PanelMargin, $"Com a tela toda, o painel parou em {Panel.Bounds.Bottom} de {whole.Bottom}.");
        CaptureScreen("ima-painel-tela-toda");
        Placement.SetWholeScreen(services, false);
        await Task.Delay(400);
        Expect(Panel.Bounds.Bottom == Work.Bottom - Magnet.PanelMargin, "Sem a tela toda, o painel ficou sobre a barra de tarefas.");
        Configure(o => o with { Corner = ScreenCorner.TopRight });
        await Task.Delay(300);
    }

    private async Task WidgetMagnetAsync()
    {
        CloseMachineNotice();
        var clock = Widget(WidgetKind.Clock);
        Desk.Save(WidgetKind.Clock, w => w with { Scale = 100 });
        await Task.Delay(500);
        (int, int, int, int) Area() => (clock.Bounds.Left, clock.Bounds.Top, clock.Bounds.Width, clock.Bounds.Height);
        await MagnetAsync("widget", clock.Drag, Area, (clock.Bounds.Width / 2, clock.Bounds.Height / 2), Magnet.WidgetMargin, () => clock.Corner);
        clock.GoTo(ScreenCorner.Right);
        await RestAsync(clock.Drag);
        Expect(clock.Corner == ScreenCorner.Right, $"O widget não foi para a posição escolhida: {clock.Corner}.");

        // A posição livre não muda de lugar quando a área em uso muda.
        var before = Desk.Windows.Values.ToDictionary(w => w.Kind, w => w.Bounds);
        Placement.SetWholeScreen(services, true);
        await Task.Delay(500);
        foreach (var window in Desk.Windows.Values)
            Expect(Math.Abs(window.Bounds.Left - before[window.Kind].Left) <= 1 && Math.Abs(window.Bounds.Top - before[window.Kind].Top) <= 1, $"Usar a tela toda tirou {window.Kind} do lugar.");
        Placement.SetWholeScreen(services, false);
        Desk.Arrange();
        await Task.Delay(800);
    }

    /// <summary>Atrai para o centro, segura só na borda, solta longe das linhas e respeita o Shift e o ajuste desligado.</summary>
    private async Task MagnetAsync(string name, MagneticDrag drag, Func<(int X, int Y, int Width, int Height)> area, (int X, int Y) hold, int margin, Func<ScreenCorner> corner)
    {
        MagneticDrag.AlwaysAnimated = true; // As máquinas de teste vêm com as animações do Windows desligadas.
        var work = Work;
        var start = area();
        var center = Magnet.At(work, MagnetLine.Middle, MagnetLine.Middle, start.Width, start.Height, margin);

        await HoldAsync(center.X + 25, center.Y - 20);
        Expect(drag.Marks is { IsVisible: true, Spot.Corner: ScreenCorner.Center }, $"As posições não apareceram ao arrastar o {name}.");
        CaptureScreen($"ima-{name}-centro");
        await ReleaseAsync();
        Expect((area().X, area().Y) == (center.X, center.Y) && corner() == ScreenCorner.Center, $"O {name} não encaixou no centro: {area()} em vez de {center}.");
        Expect(drag.Marks is null && !drag.IsAnimating, $"As marcas ou os quadros do {name} continuaram depois de soltar.");

        var side = Magnet.At(work, MagnetLine.End, MagnetLine.None, start.Width, start.Height, margin);
        var between = center.Y - 90;
        await HoldAsync(side.X + 20, between);
        Expect(drag.Marks is { Spot: { Column: MagnetLine.End, Row: MagnetLine.None } }, $"O {name} não mostrou a borda que o segura.");
        CaptureScreen($"ima-{name}-borda");
        await ReleaseAsync();
        Expect((area().X, area().Y) == (side.X, between), $"O {name} não ficou preso só na borda: {area()}.");

        int freeX = center.X - 90, freeY = center.Y - 80;
        await HoldAsync(freeX, freeY);
        await ReleaseAsync();
        Expect((area().X, area().Y) == (freeX, freeY) && corner() == ScreenCorner.Free, $"Longe das linhas, o {name} não ficou onde foi solto: {area()}.");

        keybd_event(0x10, 0, 0, 0);
        try
        {
            await HoldAsync(center.X + 25, center.Y - 20);
            Expect(drag.Marks is null, "Com Shift, as posições continuaram à vista.");
            await ReleaseAsync();
        }
        finally
        {
            keybd_event(0x10, 0, 2, 0);
        }

        Expect((area().X, area().Y) == (center.X + 25, center.Y - 20), $"Com Shift, o {name} não ficou onde foi solto: {area()}.");
        Placement.SetMagnetic(services, false);
        await HoldAsync(center.X - 20, center.Y + 15);
        await ReleaseAsync();
        Expect((area().X, area().Y) == (center.X - 20, center.Y + 15), $"Com o ímã desligado, o {name} foi atraído.");
        Placement.SetMagnetic(services, true);

        // Quantos quadros o encaixe teve, quanto durou e se balançou, medidos na janela.
        {
            var places = new List<int>();
            void Note(object? sender, EventArgs e) => places.Add(area().X);
            var clock = Stopwatch.StartNew();
            CompositionTarget.Rendering += Note;
            drag.Glide(center.X + 200, center.Y);
            while (drag.IsActive && clock.ElapsedMilliseconds < 3000) await Task.Delay(5);
            var took = clock.ElapsedMilliseconds;
            CompositionTarget.Rendering -= Note;
            var beyond = places.Max() - center.X - 200;
            _measures[$"ima_{name}"] = $"{places.Distinct().Count()} posições em {took} ms, até {beyond} px além";
            Expect(places.Distinct().Count() >= 6 && took is > 150 and < 1500, $"O encaixe do {name} não foi suave: {places.Distinct().Count()} posições em {took} ms.");
            Expect(beyond is > 2 and < 40 && area().X == center.X + 200, $"O encaixe do {name} não teve o balanço esperado: {beyond} px.");
            await Task.Delay(300);
            Expect(!drag.IsAnimating, $"O {name} parado continuou pedindo quadros.");
        }

        MagneticDrag.AlwaysAnimated = false; // Daqui em diante, o encaixe direto, de quem desligou as animações.
        SetCursorPos(5, 5);

        async Task HoldAsync(int x, int y)
        {
            var from = area();
            SetCursorPos(from.X + hold.X, from.Y + hold.Y);
            await Task.Delay(150);
            mouse_event(0x0002, 0, 0, 0, 0);
            await Task.Delay(100);
            Expect(drag.IsActive, $"O {name} não recebeu o clique: {UnderMouse()}, janela em {from}.");
            for (var i = 1; i <= 12; i++)
            {
                SetCursorPos(from.X + hold.X + ((x - from.X) * i / 12), from.Y + hold.Y + ((y - from.Y) * i / 12));
                await Task.Delay(20);
            }

            await Task.Delay(500);
        }

        async Task ReleaseAsync()
        {
            mouse_event(0x0004, 0, 0, 0, 0);
            await Task.Delay(100);
            await RestAsync(drag);
        }
    }

    /// <summary>O que está embaixo do mouse, para uma reprovação dizer quem recebeu o clique.</summary>
    private static unsafe string UnderMouse()
    {
        GetCursorPos(out NativePoint at);
        var window = WindowFromPoint(new() { X = at.X, Y = at.Y });
        var name = stackalloc char[128];
        return $"{new string(name, 0, GetClassName(window, name, 128))} em {at.X},{at.Y}";
    }

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static unsafe partial int GetClassName(nint window, char* name, int size);

    private static async Task RestAsync(MagneticDrag drag)
    {
        for (var i = 0; i < 100 && drag.IsActive; i++) await Task.Delay(30);
        await Task.Delay(250); // As marcas somem e a posição guardada é aplicada.
    }

    private static ScreenArea Work => Screens.All().First(s => s.IsPrimary);
    private static ScreenArea Whole => Screens.For(new() { WholeScreen = true }).First(s => s.IsPrimary);
}
