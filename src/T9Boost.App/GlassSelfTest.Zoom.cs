using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using T9Boost.Core.Glass;
using T9Boost.App.Services;

namespace T9Boost.App;

/// <summary>
/// O zoom da barra com o ponteiro de verdade, medido na tela: o ícone salta por cima de uma janela maximizada, os botões não saem do lugar, a
/// imagem fica parada com o ponteiro parado, volta ao sair e não gasta nada depois.
/// </summary>
internal sealed partial class GlassSelfTest
{
    /// <summary>Uma parte da tela, em 0xRRGGBB.</summary>
    internal sealed record Picture(int Left, int Top, int Width, int Height, uint[] Pixels)
    {
        public int Changed(Picture other, Int32Rect area)
        {
            var count = 0;
            for (var y = area.Y; y < area.Y + area.Height; y++)
                for (var x = area.X; x < area.X + area.Width; x++)
                    if (Differs(Pixels[(y * Width) + x], other.Pixels[(y * Width) + x])) count++;
            return count;
        }

        /// <summary>Diferença média de cor, para o que é sutil demais para <see cref="Changed"/>.</summary>
        public double Drift(Picture other, Int32Rect area)
        {
            long sum = 0;
            for (var y = area.Y; y < area.Y + area.Height; y++)
                for (var x = area.X; x < area.X + area.Width; x++)
                    for (var c = 0; c < 24; c += 8) sum += Math.Abs((int)((Pixels[(y * Width) + x] >> c) & 255) - (int)((other.Pixels[(y * Width) + x] >> c) & 255));
            return Math.Round(sum / (3.0 * area.Width * area.Height), 1);
        }
    }

    private async Task ZoomAsync()
    {
        var full = new DockSettings().Preset(TaskbarMode.Glass, GlassLevel.Light);
        var maximum = DockSettings.ZoomRange.Maximum;
        var window = await OpenMaximizedAsync().ConfigureAwait(false);
        foreach (var (name, dock) in new[]
        {
            ("barra-zoom-inteira", full), ("barra-zoom-inteira-maximo", full with { Zoom = maximum }), ("barra-zoom", new DockSettings()),
            ("barra-zoom-maximo", new DockSettings { Zoom = maximum }), ("barra-sem-zoom", full with { Zoom = 0 }),
        })
        {
            var reading = await _manager.ApplyAsync(_settings with { Dock = dock }, null, default).ConfigureAwait(false);
            ExpectActive(reading, name);
            Check(reading.Zoom == (dock.Zoom > 0 ? GlassPartStatus.Applied : GlassPartStatus.Off), $"{name}: situação real do zoom ({reading.Zoom})");
            await LeaveAsync().ConfigureAwait(false);
            await SettledAsync().ConfigureAwait(false);
            WindowInterop.GetWindowRect(FindWindow("Shell_TrayWnd", null), out var bar);
            var targets = Elements().Select(e => e.Current.AutomationId).Where(id => id is "StartButton" or "WidgetsButton").Distinct().ToList();
            var height = bar.Bottom - bar.Top;
            Rect rest, held;
            string scene, shown;
            Picture before, after;
            var measured = 0;
            await SharpAsync(name, dock.Zoom > 0).ConfigureAwait(false);
            if (name == "barra-zoom") await LateAsync().ConfigureAwait(false);
            do
            {
                // Um programa da máquina que abre ou fecha no meio da medida empurra os botões. Só então ela é refeita; com os mesmos botões, vale a primeira.
                if (measured > 0)
                {
                    await LeaveAsync().ConfigureAwait(false);
                    await SettledAsync().ConfigureAwait(false);
                }

                rest = Button();
                scene = Scene(rest, bar.Top);
                shown = Shown();
                before = Around(rest, bar.Top, bar.Bottom);
                var frames = Watch(() => Around(rest, bar.Top, bar.Bottom), TimeSpan.FromMilliseconds(700));
                await HoverAsync(rest).ConfigureAwait(false);
                (_, _measures[name + "_quadros_na_tela"]) = await frames.ConfigureAwait(false);
                after = Around(rest, bar.Top, bar.Bottom);
                held = Button();
            }
            while (Shown() != shown && ++measured < 5);
            Save(after, name, 3);
            Save(before, name + "-repouso", 4);
            // Logo acima da barra, na largura do ícone: é onde ele era cortado.
            const int strip = 10;
            var over = new Int32Rect((before.Width / 2) - 14, before.Height - height - strip, 28, strip);
            var risen = Math.Round(100.0 * before.Changed(after, over) / (over.Width * over.Height));
            var moved = before.Changed(after, new(0, 0, before.Width, before.Height));
            _measures[name + "_zoom"] = $"barra {bar.Top}-{bar.Bottom}, botão {rest}, mudaram {moved} pontos, {risen}% da faixa logo acima da barra, {measured + 1} medida(s)";
            Check(Math.Abs(held.Width - rest.Width) < 1 && Math.Abs(held.Left - rest.Left) < 1, $"{name}: o botão de verdade não sai do lugar ({rest.Left:0} e {held.Left:0})");
            if (dock.Zoom == 0)
            {
                Check(risen < 10, $"{name}: desligado, nada salta da barra ({risen}%)");
                await LeaveAsync().ConfigureAwait(false);
                continue;
            }

            // Logo abaixo do ícone, que cresce para cima, só haveria o quadro cinza do botão.
            var frame = before.Drift(after, new((before.Width / 2) - 16, before.Height - (int)(bar.Bottom - rest.Bottom) - 10, 32, 4));
            _measures[name + "_quadro"] = $"diferença média de {frame} em 255 logo abaixo do ícone";
            Check(frame < 2, $"{name}: nenhum quadro aparece atrás do ícone ({frame})");
            if (dock.Zoom == maximum) Check(risen > 60, $"{name}: o ícone passa por cima da janela maximizada ({risen}% da faixa)");
            await StillAsync($"{name}: programa", Button, bar.Top, bar.Bottom).ConfigureAwait(false);
            foreach (var id in targets)
            {
                Rect area;
                string behind;
                int risenHere;
                var tries = 0;
                do
                {
                    // Um programa da máquina que abre ou fecha recentraliza a barra ou cobre a janela de trás: a medida só vale com os dois iguais do começo ao fim.
                    await LeaveAsync().ConfigureAwait(false);
                    await Task.Delay(1200).ConfigureAwait(false);
                    (area, behind) = (Place(id), Behind(Place(id), bar.Top));
                    var calm = Around(area, bar.Top, bar.Bottom);
                    await HoverAsync(area).ConfigureAwait(false);
                    Save(Around(area, bar.Top, bar.Bottom), $"{name}-{id}", 3);
                    // O nome do botão, que o Windows mostra, fica mais acima: nesta faixa só o zoom apareceria.
                    var hovered = Around(area, bar.Top, bar.Bottom);
                    risenHere = calm.Changed(hovered, new((int)(area.Left + (area.Width / 2)) - hovered.Left - 10, hovered.Height - height - 5, 20, 5));
                }
                while ((Place(id) != area || Behind(area, bar.Top) != behind) && ++tries < 5);
                _measures[$"{name}_{id}"] = $"{risenHere} de 100 pontos logo acima da barra, botão {area}, {tries + 1} medida(s)";
                if (id == "WidgetsButton") Check(risenHere == 0, $"{name}: a previsão do tempo não salta da barra ({risenHere} pontos)");
                else if (dock.Zoom == maximum) Check(risenHere > 60, $"{name}: o Iniciar continua com o zoom ({risenHere} pontos)");
                await StillAsync($"{name}: {id}", () => Place(id), bar.Top, bar.Bottom).ConfigureAwait(false);
            }

            await ConsumptionAsync(name, rest).ConfigureAwait(false);
            var back = before.Changed(Around(rest, bar.Top, bar.Bottom), new(0, 0, before.Width, before.Height));
            // Outro programa da máquina pode abrir uma janela atrás da barra no meio da medida. Só então ela é refeita; com a mesma cena, vale a primeira.
            for (var i = 2; i <= 5 && Scene(rest, bar.Top) is var now && now != scene; i++)
            {
                await SettledAsync().ConfigureAwait(false);
                rest = Button();
                scene = Scene(rest, bar.Top);
                before = Around(rest, bar.Top, bar.Bottom);
                await HoverAsync(rest).ConfigureAwait(false);
                await LeaveAsync().ConfigureAwait(false);
                await Task.Delay(2000).ConfigureAwait(false);
                back = before.Changed(Around(rest, bar.Top, bar.Bottom), new(0, 0, before.Width, before.Height));
                _measures[$"{name}_volta_tentativa_{i}"] = $"{back} pontos; a cena era {now}";
            }

            Check(back < moved / 10, $"{name}: ao sair, a barra volta a ser a de antes ({back} de {moved} pontos)");
        }

        await _interface!.InvokeAsync(window.Close);
    }

    /// <summary>
    /// Com o ponteiro longe, os ícones usam o desenho grande. O módulo informa quantos; desligado, ele não deixa nada para trás. A barra só avisa o
    /// módulo quando um botão muda: um programa abre e fecha antes da conferência, como em qualquer uso.
    /// </summary>
    private async Task SharpAsync(string name, bool isOn)
    {
        var program = await _interface!.InvokeAsync(() =>
        {
            var window = new Window { Title = "Programa que abre e fecha", Width = 200, Height = 120, ShowActivated = false };
            window.Show();
            return window;
        });
        await Task.Delay(1500).ConfigureAwait(false);
        await _interface!.InvokeAsync(program.Close);
        await SettledAsync().ConfigureAwait(false);
        var text = "";
        for (var i = 0; i < 20; i++)
        {
            (var window, text) = Sharpness();
            if (isOn ? text.Length > 0 && !text.StartsWith("0/", StringComparison.Ordinal) : window == 0) break;
            await Task.Delay(500).ConfigureAwait(false);
        }

        _measures[name + "_nitidos_em_repouso"] = isOn ? text : text.Length == 0 ? "módulo fora" : $"sobrou: {text}";
        Check(isOn ? text.Length > 0 && !text.StartsWith("0/", StringComparison.Ordinal) : text.Length == 0, $"{name}: ícones nítidos em repouso ({(text.Length == 0 ? "nenhum aviso do módulo" : text)})");
    }

    /// <summary>O que o módulo anota na janela dele: quantos ícones estão nítidos, de quantos, e o motivo de cada um que falta.</summary>
    private static (nint Window, string Text) Sharpness()
    {
        const nint messageOnly = -3;
        var window = FindWindowEx(messageOnly, 0, "Windhawk_T9Nitidez", null);
        var buffer = new char[500];
        return (window, window == 0 ? "" : new string(buffer, 0, InternalGetWindowText(window, buffer, buffer.Length)));
    }

    /// <summary>
    /// Um programa que o Windows ainda não conhece, como acontece logo ao ligar o PC: o ícone grande não existe na primeira leitura e aparece
    /// depois. Ele precisa ficar nítido sozinho, sem o mouse passar por cima.
    /// </summary>
    private async Task LateAsync()
    {
        var id = $"T9Boost.Teste.{Guid.NewGuid():N}";
        var link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), id + ".lnk");
        var program = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "regedit.exe"); // Só o ícone dele.
        using var apps = new Windows.StartMenu.StartApps();
        var icon = StartMenu.StartLibrary.ToImage(await apps.PictureAsync(program, 32).ConfigureAwait(false));
        var window = await _interface!.InvokeAsync(() =>
        {
            var late = new Window { Title = "Programa novo", Width = 200, Height = 120, ShowActivated = false, Icon = icon };
            Name(id, SHGetPropertyStoreForWindow(new System.Windows.Interop.WindowInteropHelper(late).EnsureHandle(), typeof(IPropertyStore).GUID, out var store), store);
            late.Show();
            return late;
        });
        try
        {
            var first = await WaitAsync(text => text.Contains($"M={id}", StringComparison.Ordinal), 20).ConfigureAwait(false);
            Check(first.Contains($"M={id}", StringComparison.Ordinal), $"nitidez: o programa novo começa sem ícone grande ({first})");
            var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            var shortcut = Call(shell, "CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, link)!;
            Call(shortcut, "TargetPath", System.Reflection.BindingFlags.SetProperty, program);
            Call(shortcut, "Save", System.Reflection.BindingFlags.InvokeMethod);
            const int readWrite = 2;
            Name(id, SHGetPropertyStoreFromParsingName(link, 0, readWrite, typeof(IPropertyStore).GUID, out var file), file);
            var clock = Stopwatch.StartNew();
            var last = await WaitAsync(text => text.Length > 0 && !text.Contains(id, StringComparison.Ordinal), 100).ConfigureAwait(false);
            _measures["barra-zoom_programa_novo_nitido"] = $"em {clock.Elapsed.TotalSeconds:0} s: {last}";
            Check(!last.Contains(id, StringComparison.Ordinal), $"nitidez: o ícone que faltava é buscado de novo, sem o mouse ({last})");
        }
        finally
        {
            await _interface!.InvokeAsync(window.Close);
            File.Delete(link);
            await SettledAsync().ConfigureAwait(false);
        }

        static object? Call(object target, string name, System.Reflection.BindingFlags how, params object[] values) => target.GetType().InvokeMember(name, how, null, target, values, System.Globalization.CultureInfo.InvariantCulture);

        static async Task<string> WaitAsync(Func<string, bool> until, int seconds)
        {
            var clock = Stopwatch.StartNew();
            var text = Sharpness().Text;
            while (!until(text) && clock.Elapsed < TimeSpan.FromSeconds(seconds))
            {
                await Task.Delay(500).ConfigureAwait(false);
                text = Sharpness().Text;
            }

            return text;
        }

        static void Name(string id, int result, IPropertyStore store)
        {
            Marshal.ThrowExceptionForHR(result);
            var key = new PropertyKey { Format = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
            var value = new PropertyText { Type = 31, Text = Marshal.StringToCoTaskMemUni(id) };
            try
            {
                Marshal.ThrowExceptionForHR(store.SetValue(in key, in value));
                Marshal.ThrowExceptionForHR(store.Commit());
            }
            finally
            {
                Marshal.FreeCoTaskMem(value.Text);
                Marshal.FinalReleaseComObject(store);
            }
        }
    }

    private struct PropertyKey
    {
        public Guid Format;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyText
    {
        public long Type;
        public nint Text, Rest;
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(in PropertyKey key, out PropertyText value);
        [PreserveSig] int SetValue(in PropertyKey key, in PropertyText value);
        [PreserveSig] int Commit();
    }

#pragma warning disable SYSLIB1054 // Devolvem um objeto COM, que o gerador de chamadas não atende.
    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(nint window, in Guid type, out IPropertyStore store);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetPropertyStoreFromParsingName(string path, nint context, int flags, in Guid type, out IPropertyStore store);
#pragma warning restore SYSLIB1054

    /// <summary>Fotografa um pedaço da tela sem parar e conta quantas imagens diferentes apareceram: é o que o usuário vê, e não o que o programa pediu.</summary>
    internal static Task<(List<(double At, double Light)> Frames, string Text)> Watch(Func<Picture> look, TimeSpan time) => Task.Factory.StartNew(() =>
    {
        var clock = Stopwatch.StartNew();
        var frames = new List<(double At, double Light)>();
        uint[]? last = null;
        var taken = 0;
        while (clock.Elapsed < time)
        {
            var pixels = look().Pixels;
            taken++;
            if (last is not null && last.AsSpan().SequenceEqual(pixels)) continue;
            last = pixels;
            frames.Add((clock.Elapsed.TotalMilliseconds, pixels.Average(p => ((p & 255) + ((p >> 8) & 255) + ((p >> 16) & 255)) / 3.0)));
        }

        return (frames, $"{frames.Count} imagens diferentes em {taken} fotos de {time.TotalMilliseconds:0} ms: {string.Join(" ", frames.Select(f => $"{f.At:0}/{f.Light:0}"))}");
    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>Um programa que abre ou fecha empurra os outros: a medida só começa com a barra quieta por 2 segundos.</summary>
    private static async Task SettledAsync()
    {
        await Task.Delay(1500).ConfigureAwait(false);
        var last = Button();
        for (var (i, quiet) = (0, 0); i < 40 && quiet < 4; i++)
        {
            await Task.Delay(500).ConfigureAwait(false);
            var now = Button();
            quiet = now == last ? quiet + 1 : 0;
            last = now;
        }
    }

    /// <summary>Com o ponteiro parado, a imagem também para: um tamanho que alimenta o outro faria o botão pulsar sem fim.</summary>
    private async Task StillAsync(string name, Func<Rect> find, int top, int bottom)
    {
        int worst;
        Rect button;
        string shown;
        var tries = 0;
        do
        {
            // Como nas outras medidas: se um programa da máquina entrou na barra e a empurrou, ela é refeita. Com os mesmos botões, vale a primeira.
            (button, shown) = (find(), Shown());
            if (tries > 0)
            {
                await LeaveAsync().ConfigureAwait(false);
                await SettledAsync().ConfigureAwait(false);
                (button, shown) = (find(), Shown());
                await HoverAsync(button).ConfigureAwait(false);
            }

            await Task.Delay(1200).ConfigureAwait(false); // O nome do programa aparece neste intervalo.
            worst = 0;
            var last = Around(button, top, bottom);
            for (var i = 0; i < 6; i++)
            {
                await Task.Delay(230).ConfigureAwait(false);
                var now = Around(button, top, bottom);
                // Só a faixa da barra: o nome do programa some sozinho acima dela.
                worst = Math.Max(worst, last.Changed(now, new(0, now.Height - (bottom - top), now.Width, bottom - top)));
                last = now;
            }
        }
        while (Shown() != shown && ++tries < 5);

        if (tries > 0) _measures[$"{name}_parado"] = $"{tries + 1} medidas: a barra mudou no meio";
        Check(worst < 40, $"{name} fica parado com o ponteiro parado ({worst} pontos mudaram)");
    }

    /// <summary>Uma janela comum, lisa e maximizada, como um navegador: é por cima dela que o ícone precisa aparecer.</summary>
    private async Task<Window> OpenMaximizedAsync() => await (await InterfaceAsync().ConfigureAwait(false)).InvokeAsync(() =>
    {
        var window = new Window { Title = "Janela maximizada", WindowState = WindowState.Maximized, Background = new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30)), ShowInTaskbar = false, Topmost = true };
        window.Show();
        window.Topmost = false;
        return window;
    });

    /// <summary>O que a barra mostra e as janelas logo acima dela. A janela do zoom não recebe cliques e por isso nunca aparece aqui: um resto dela não passa por mudança de cena.</summary>
    private static string Scene(Rect button, int top) => $"{Button()} {Shown()} "
        + string.Join(",", from x in Enumerable.Range(-4, 9) from y in new[] { 5, 30, 55 } select GetAncestor(WindowFromPoint(new() { X = Math.Max(0, (int)(button.Left + (button.Width / 2)) + (x * 30)), Y = top - y }), 2));

    /// <summary>As janelas encostadas na barra, em cima do botão. O nome que o Windows mostra fica acima delas, e a janela do zoom não recebe cliques.</summary>
    private static string Behind(Rect button, int top) => string.Join(",", Enumerable.Range(-1, 3).Select(x => GetAncestor(WindowFromPoint(new() { X = (int)(button.Left + (button.Width / 2)) + (x * 10), Y = top - 3 }), 2)));

    private static string Shown() => string.Join(",", Buttons().Order(StringComparer.Ordinal));

    /// <summary>O botão e os vizinhos, da base da barra até bem acima dela.</summary>
    private static Picture Around(Rect button, int top, int bottom) => Capture(Math.Max(0, (int)(button.Left + (button.Width / 2)) - 130), top - 60, 260, bottom - top + 60);

    /// <summary>O ponteiro percorre a barra como a mão faria, e depois fica fora dela.</summary>
    private async Task ConsumptionAsync(string name, Rect button)
    {
        var start = ExplorerTime();
        var clock = Stopwatch.StartNew();
        for (var i = 0; clock.Elapsed < TimeSpan.FromSeconds(4); i++)
        {
            Point((int)(button.Left + (i * 6 % 260)), (int)(button.Top + (button.Height / 2)));
            await Task.Delay(16).ConfigureAwait(false);
        }

        var moving = ExplorerTime();
        await LeaveAsync().ConfigureAwait(false);
        await Task.Delay(2000).ConfigureAwait(false);
        // Em uma máquina recém-ligada o Explorador ainda trabalha por conta própria. Um zoom que não parasse usaria o processador em todas as medidas.
        List<double> readings = [];
        while (readings.Count < 5 && (readings.Count == 0 || readings[^1] >= 1))
        {
            var left = ExplorerTime();
            await Task.Delay(5000).ConfigureAwait(false);
            readings.Add(Percent(ExplorerTime() - left, 5));
        }

        var idle = readings[^1];
        _measures[name + "_explorador_cpu"] = $"passando o mouse {Percent(moving - start, 4)}%, parado {string.Join("%, ", readings)}%";
        Check(idle < 1, $"{name}: parado, o zoom não usa o processador ({idle}%)");

        static TimeSpan ExplorerTime() => Process.GetProcessesByName("explorer").Aggregate(TimeSpan.Zero, (sum, p) => sum + p.TotalProcessorTime);
        static double Percent(TimeSpan used, double seconds) => Math.Round(100 * used.TotalSeconds / (seconds * Environment.ProcessorCount), 2);
    }

    private static async Task HoverAsync(Rect button)
    {
        for (var i = -4; i <= 0; i++)
        {
            Point((int)(button.Left + (button.Width / 2) + i), (int)(button.Top + (button.Height / 2)));
            await Task.Delay(60).ConfigureAwait(false);
        }

        await Task.Delay(900).ConfigureAwait(false);
    }

    /// <summary>Leva o ponteiro e o mexe como um mouse: a barra só reage a movimento de verdade, e não a uma mudança de posição.</summary>
    private static void Point(int x, int y)
    {
        SetCursorPos(x - 1, y);
        mouse_event(0x0001, 1, 0, 0, 0);
    }

    /// <summary>Sai da barra para cima, passo a passo, como a mão faria. Um salto de uma ponta à outra não existe em um mouse.</summary>
    private static Rect Place(string id) => Elements().First(e => e.Current.AutomationId == id).Current.BoundingRectangle;

    private static async Task LeaveAsync()
    {
        GetCursorPos(out var from);
        for (var i = 0; i < 25; i++)
        {
            mouse_event(0x0001, 0, -8, 0, 0);
            await Task.Delay(12).ConfigureAwait(false);
        }

        Point(Math.Max(5, from.X), 5);
        await Task.Delay(200).ConfigureAwait(false);
    }

    /// <summary>O primeiro programa da barra.</summary>
    private static Rect Button() => Elements().Where(e => e.Current.AutomationId.StartsWith("Appid:", StringComparison.OrdinalIgnoreCase)).Select(e => e.Current.BoundingRectangle).OrderBy(r => r.Left).FirstOrDefault();

    private static bool Differs(uint a, uint b) => Enumerable.Range(0, 3).Any(i => Math.Abs((int)((a >> (8 * i)) & 255) - (int)((b >> (8 * i)) & 255)) > 24);

    /// <summary>A tela como aparece para o usuário, com todas as janelas.</summary>
    internal static Picture Capture(int left, int top, int width, int height)
    {
        const uint copy = 0x00CC0020;
        var screen = GetDC(0);
        var memory = CreateCompatibleDC(screen);
        // Cabeçalho BITMAPINFOHEADER de 32 bits, de cima para baixo.
        var pixels = new uint[width * height];
        var bitmap = CreateDIBSection(screen, [40, width, -height, 1 | (32 << 16), 0, 0, 0, 0, 0, 0], 0, out var bits, 0, 0);
        try
        {
            var previous = SelectObject(memory, bitmap);
            _ = BitBlt(memory, 0, 0, width, height, screen, left, top, copy);
            _ = GdiFlush();
            var raw = new int[pixels.Length];
            Marshal.Copy(bits, raw, 0, raw.Length);
            for (var i = 0; i < raw.Length; i++) pixels[i] = (uint)raw[i] & 0xFFFFFF;
            _ = SelectObject(memory, previous);
        }
        finally
        {
            _ = DeleteObject(bitmap);
            _ = DeleteDC(memory);
            _ = ReleaseDC(0, screen);
        }

        return new(left, top, width, height, pixels);
    }

    /// <summary>Recorte ampliado sem suavizar, para conferir a nitidez.</summary>
    private void Save(Picture picture, string name, int zoom)
    {
        var (width, height) = (picture.Width * zoom, picture.Height * zoom);
        var pixels = new uint[width * height];
        for (var i = 0; i < pixels.Length; i++) pixels[i] = picture.Pixels[(i / width / zoom * picture.Width) + (i % width / zoom)];
        var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4)));
        using var file = File.Create(Path.Combine(output, $"recorte-{name}.jpg"));
        encoder.Save(file);
    }

    [LibraryImport("user32.dll")]
    private static partial int GetCursorPos(out ScreenPoint point);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int InternalGetWindowText(nint window, [Out] char[] text, int size);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint screen);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateDIBSection(nint screen, [In] int[] header, uint usage, out nint bits, nint section, uint offset);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint target, nint item);

    [LibraryImport("gdi32.dll")]
    private static partial int BitBlt(nint target, int x, int y, int width, int height, nint source, int left, int top, uint operation);

    [LibraryImport("gdi32.dll")]
    private static partial int GdiFlush();

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteObject(nint item);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteDC(nint target);
}
