using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using T9Boost.App.Services;
using T9Boost.App.StartMenu;
using T9Boost.App.ViewModels;
using T9Boost.Core.StartMenu;

namespace T9Boost.App;

/// <summary>
/// Os cinco menus com a tecla Windows, o mouse e o teclado de verdade: cada um abre no lugar do original, pesquisa, fecha e troca, e o
/// original volta a responder quando deve. As opções de energia nunca são acionadas aqui. É a parte "menu" do pipeline.
/// </summary>
internal sealed partial class SelfTest
{
    private const byte WinKey = 0x5B, EscapeKey = 0x1B, EnterKey = 0x0D;
    private StartMenuController Menu => services.StartMenu;

    private async Task StartMenuAsync()
    {
        app.Window!.WindowState = WindowState.Minimized;
        var console = FindWindow("ConsoleWindowClass", null); // A janela da própria execução cobriria as fotos.
        if (console != 0) _ = ShowWindow(console, 6);
        SetCursorPos(300, 200);
        // As máquinas de teste vêm com as animações do Windows desligadas; aqui o movimento é o que se quer conferir.
        _measures["menu_animacoes_do_windows"] = SystemParameters.ClientAreaAnimation;
        services.Settings.Update(s => s with { StartMenu = s.StartMenu with { AlwaysAnimated = true } });
        await OriginalAsync("antes de escolher um menu");
        Menu.Start();
        var opening = new List<double>();
        foreach (var style in new[] { StartStyle.Glass, StartStyle.Columns, StartStyle.Panel, StartStyle.FullScreen, StartStyle.Games })
        {
            Menu.Choose(style);
            await UntilAsync(() => Menu is { IsListening: true, Window: not null } && Menu.Window.View.DataContext is StartMenuModel m && m.Style == style, style == StartStyle.Glass ? 90 : 30); // A primeira leitura dos programas é demorada em uma máquina recém-criada.
            if (style == StartStyle.Glass) await UntilAsync(() => services.Settings.Current.StartMenu.Pins is not null, 60);
            Expect(Menu.IsListening && Menu.Window is not null, $"{style}: o menu não ficou pronto.");
            if (Menu.Window is null) continue;
            var model = (StartMenuModel)Menu.Window.View.DataContext;
            for (var i = 0; i < 3; i++)
            {
                await Task.Delay(500);
                var clock = Stopwatch.StartNew();
                var poses = Follow();
                var frames = i == 2 ? Watch(style) : null;
                Tap(WinKey);
                while (Menu.Window is not { IsOpen: true } && clock.ElapsedMilliseconds < 3000) await Task.Delay(1);
                opening.Add(clock.Elapsed.TotalMilliseconds);
                Expect(Menu.Window.IsOpen, $"{style}: a tecla Windows não abriu o menu.");
                if (i == 1)
                {
                    await UntilAsync(() => Menu.Window.Pose.Opacity > 0.35, 2);
                    CaptureScreen($"{(int)style}-{style}-abrindo");
                }
                await Task.Delay(900);
                CheckMotion($"{style}: a abertura", poses(), 1);
                if (frames is not null) CheckFrames(style, await frames);
                Expect(Menu.Window.IsOpen && GetForegroundWindow() == Menu.Window.Handle, $"{style}: o menu não ficou na frente ({Front()}).");
                if (i == 2) break;
                poses = Follow();
                var closing = Beat();
                Tap(WinKey);
                // O primeiro fechamento encontra a máquina ainda ocupada: a espera vai até ele terminar, e o atraso é medido e tem limite.
                clock.Restart();
                while ((Menu.Window.IsOpen || Menu.Window.IsVisible) && clock.ElapsedMilliseconds < 3000) await Task.Delay(5);
                var (closed, stall) = (clock.ElapsedMilliseconds, closing());
                _measures[$"menu_{style}_fechar_{i + 1}_ms"] = $"{closed}, interface parada por até {stall} ms";
                await Task.Delay(Math.Max(0, 400 - (int)closed));
                Expect(closed < (i == 0 ? 1000 : 400), $"{style}: o menu levou {closed} ms para fechar, com a interface parada por até {stall} ms.");
                CheckMotion($"{style}: o fechamento", poses(), 0);
                Expect(!Menu.Window.IsVisible, $"{style}: a janela não foi escondida depois de fechar.");
                Expect(!Menu.Window.IsOpen && !IsOriginalInFront(), $"{style}: a tecla Windows não fechou o menu ({Front()}).");
            }

            await Task.Delay(1500);
            CaptureScreen($"{(int)style}-{style}");
            Expect(!StartMenuView.All<System.Windows.Controls.Button>(Menu.Window.View).Any(b => b.ToolTip is System.Windows.Controls.ToolTip { IsOpen: true }), $"{style}: o nome de um programa apareceu com o mouse parado.");
            Expect(style == StartStyle.Games ? model.Games.Count >= 4 : model.Pins.Count >= 6, $"{style}: {model.Pins.Count} fixados e {model.Games.Count} jogos.");
            Expect(model.Pins.Take(6).All(p => p.Icon is not null), $"{style}: há fixados sem imagem.");
            if (style is StartStyle.Glass or StartStyle.Columns or StartStyle.Panel) Expect(Menu.Window.HasBlur, $"{style}: sem o desfoque do Windows.");
            CheckPlace(style);
            if (style == StartStyle.Panel) await PanelAsync(model);

            for (var turn = 0; ; turn++)
            {
                foreach (var key in "NOTEP"u8) Tap(key);
                await Task.Delay(700);
                var (found, query, first) = (model.Selected is StartItem { Name: "Notepad" }, model.Query, model.Selected?.Name);
                if (found) CaptureScreen($"{(int)style}-{style}-pesquisa");
                Tap(EscapeKey);
                await Task.Delay(300);
                // Um programa da própria máquina pode abrir por cima, e o menu fecha, como deve. Só nesse caso o passo é refeito.
                _ = GetWindowThreadProcessId(GetForegroundWindow(), out var front);
                if (turn < 3 && !Menu.Window.IsOpen && front != Environment.ProcessId && !IsOriginalInFront())
                {
                    _measures[$"menu_{style}_interrompido_{turn + 1}"] = Front();
                    await Task.Delay(1500);
                    Tap(WinKey);
                    await Task.Delay(900);
                    continue;
                }

                Expect(found && query.Equals("notep", StringComparison.OrdinalIgnoreCase), $"{style}: digitei \"notep\", a pesquisa ficou \"{query}\" e o primeiro é {first}.");
                Expect(Menu.Window.IsOpen && model.IsHome, $"{style}: Esc não limpou a pesquisa ({Front()}).");
                break;
            }

            if (style is StartStyle.Glass)
            {
                model.ToggleAllCommand.Execute(null);
                await Task.Delay(900);
                CaptureScreen($"{(int)style}-{style}-todos");
                Tap(EscapeKey);
                await Task.Delay(300);
                // A máquina de testes nunca abriu um programa pelo Windows. Os quatro abaixo servem só para conferir o desenho.
                model.Suggestions = [.. Menu.Library.All.Where(a => !model.IsPinned(a)).Take(4)];
                await Task.Delay(700);
                CaptureScreen($"{(int)style}-{style}-sugestoes");
            }

            Tap(EscapeKey);
            await Task.Delay(400);
            Expect(!Menu.Window.IsOpen, $"{style}: Esc não fechou o menu.");
            await ClickStartAsync(style);
        }

        _measures["menu_abertura_ms"] = opening.Select(o => Math.Round(o)).ToArray();
        if (opening.Count == 0) return;
        opening.Sort();
        // Folga para a máquina de testes, sem placa de vídeo. O valor medido vai para o relatório.
        Expect(opening[opening.Count / 2] < 600, $"O menu demorou {opening[opening.Count / 2]:0} ms para abrir.");

        Step("menu Iniciar: abrir um programa");
        await LaunchAsync();
        Step("menu Iniciar: atalhos com a tecla Windows");
        await ShortcutsAsync();
        Step("menu Iniciar: jogo e falhas");
        await FallbacksAsync();
        Step("menu Iniciar: consumo");
        SetCursorPos(300, 200);
        await Task.Delay(3000);
        _measures["menu_cpu_escondido_percentual"] = await CpuAsync(TimeSpan.FromSeconds(10));
        _measures["menu_memoria_mb"] = PrivateMegabytes();
        Expect((double)_measures["menu_cpu_escondido_percentual"] < 1, $"Escondido, o menu usa {_measures["menu_cpu_escondido_percentual"]}% do processador.");

        Step("menu Iniciar: página");
        await PageAsync();
        Menu.Choose(StartStyle.Original);
        await UntilAsync(() => !Menu.IsListening, 10);
        Expect(!Menu.IsListening && Menu.Window is null, "Com o original escolhido, o T9Boost continuou observando a tecla.");
        await OriginalAsync("depois de restaurar");
    }

    /// <summary>Respeita quem desligou as animações do Windows, e o botão da página liga o movimento só nos menus.</summary>
    private async Task StillAsync(StartMenuViewModel page)
    {
        if (SystemParameters.ClientAreaAnimation) return;
        Expect(page is { IsStill: true, MotionAction: "Abrir direto" }, "A página não avisou que as animações do Windows estão desligadas.");
        page.ToggleMotionCommand.Execute(null);
        await UntilAsync(() => Menu.Window is { IsOpen: false } window && !((StartMenuModel)window.View.DataContext).IsAnimated, 10);
        await Task.Delay(1000);
        var poses = Follow();
        Tap(WinKey);
        await Task.Delay(700);
        Expect(Menu.Window is { IsOpen: true, Pose: (1, 1, 0) } && !poses().Any(p => p.Opacity is > 0 and < 1), "Com as animações do Windows desligadas, o menu ainda se move.");
        Tap(EscapeKey);
        await Task.Delay(400);
        Expect(Menu.Window is { IsOpen: false, IsVisible: false }, "Sem animação, o menu não fechou.");
        page.ToggleMotionCommand.Execute(null);
        Expect(services.Settings.Current.StartMenu.AlwaysAnimated && page.MotionAction == "Abrir direto", "O botão da página não religou o movimento.");
    }

    /// <summary>Um pedaço do meio do menu, fotografado durante a abertura e a troca da imagem pela janela de verdade.</summary>
    private static Task<(List<(double At, double Light)> Frames, string Text)> Watch(StartStyle style)
    {
        var screen = Screens.All().First(s => s.IsPrimary);
        var middle = (screen.Left + screen.Right) / 2;
        return GlassSelfTest.Watch(() => GlassSelfTest.Capture(middle - 150, screen.Bottom - 420, 300, 200), TimeSpan.FromMilliseconds(850));
    }

    private void CheckFrames(StartStyle style, (List<(double At, double Light)> Frames, string Text) seen)
    {
        _measures[$"menu_{style}_na_tela"] = seen.Text;
        _measures[$"menu_{style}_imagem_ms"] = Math.Round(Menu.Window!.LastFilm.TotalMilliseconds, 1);
        Expect(Menu.Window.HasFilm, $"{style}: o movimento não ficou com o compositor do Windows.");
        Expect(seen.Frames.Count >= 4, $"{style}: a abertura mostrou só {seen.Frames.Count} imagens.");
        // Do que estava na tela ao menu pronto, a cor só se aproxima do fim. Afastar-se muito, ou um pouco por mais de um décimo de segundo, é uma
        // piscada, também na troca da imagem pela janela. Um quadro só com as duas na tela não se percebe.
        var last = seen.Frames.Count == 0 ? 0 : seen.Frames[^1].Light;
        var (nearest, since) = (double.MaxValue, double.NaN);
        for (var i = 1; i < seen.Frames.Count; i++)
        {
            var (at, light) = seen.Frames[i];
            var away = Math.Abs(light - last);
            var lasted = double.IsNaN(since) ? 0 : at - since;
            Expect(away < nearest + 16 && lasted <= 100, $"{style}: o menu piscou ao abrir, em {at:0} ms ({seen.Text}).");
            if (away < nearest + 6) since = double.NaN;
            else if (double.IsNaN(since)) since = at;
            nearest = Math.Min(nearest, away);
        }
    }

    /// <summary>Acompanha o tamanho e a opacidade do menu, quadro a quadro, até ser chamado de volta.</summary>
    private Func<List<(double Scale, double Opacity, double Drop)>> Follow()
    {
        var poses = new List<(double Scale, double Opacity, double Drop)>();
        void OnFrame(object? sender, EventArgs e)
        {
            if (Menu.Window is { IsVisible: true } window && (poses.Count == 0 || poses[^1] != window.Pose)) poses.Add(window.Pose);
        }

        System.Windows.Media.CompositionTarget.Rendering += OnFrame;
        return () =>
        {
            System.Windows.Media.CompositionTarget.Rendering -= OnFrame;
            return poses;
        };
    }

    /// <summary>Maior tempo em que a interface deixou de responder, medido de fora dela.</summary>
    private Func<long> Beat()
    {
        var (worst, stop) = (0L, false);
        _ = Task.Run(() =>
        {
            while (!Volatile.Read(ref stop))
            {
                var clock = Stopwatch.StartNew();
                app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Send);
                Volatile.Write(ref worst, Math.Max(worst, clock.ElapsedMilliseconds));
                Thread.Sleep(5);
            }
        });
        return () =>
        {
            Volatile.Write(ref stop, true);
            return Volatile.Read(ref worst);
        };
    }

    /// <summary>Sai do botão aos poucos, sem voltar atrás nem pular do nada para o tamanho final.</summary>
    private void CheckMotion(string what, List<(double Scale, double Opacity, double Drop)> poses, int end)
    {
        var steps = poses.Count(p => p.Opacity is > 0 and < 1 || p.Scale is > 0 and < 1);
        _measures[$"menu_quadros_{what}"] = $"{steps}: {string.Join(" ", poses.Take(12).Select(p => $"{p.Scale:0.00}/{p.Opacity:0.00}/{p.Drop:0}"))}";
        Expect(steps >= 2, $"{what} do menu não foi gradual ({steps} quadros).");
        for (var i = 1; i < poses.Count; i++) Expect(end == 1 ? poses[i].Scale >= poses[i - 1].Scale - 0.001 && poses[i].Drop <= poses[i - 1].Drop + 0.01 : poses[i].Opacity <= poses[i - 1].Opacity + 0.001 && poses[i].Drop >= poses[i - 1].Drop - 0.01, $"{what} do menu voltou atrás ({poses[i - 1]} e {poses[i]}).");
        Expect(poses.Any(p => p.Drop > 20), $"{what} do menu não {(end == 1 ? "subiu da" : "desceu para a")} barra.");
        if (end == 1) Expect(Menu.Window!.Pose == (1, 1, 0), $"{what} do menu parou no meio ({Menu.Window.Pose}).");
    }

    /// <summary>O Painel: medidas, previsão, medidores e a organização dos fixados e dos jogos com o mouse.</summary>
    private async Task PanelAsync(StartMenuModel model)
    {
        var view = Menu.Window!.View;
        var texts = WindowsWeather.Texts();
        _measures["menu_previsao_do_windows"] = texts.Count == 0 ? "sem botão" : string.Join(" | ", texts);
        if (TaskbarWeather.Parse(texts) is { } shown) Expect(model.HasWeather && model.Weather == shown.Temperature, $"Painel: a barra mostra {shown.Temperature} e o menu, {model.Weather}.");
        Expect(model.NeedsCity && model.Hours.Count == 0, "Painel: sem cidade escolhida, apareceram horas de previsão.");
        Expect(model is { CpuText.Length: > 0, GpuText.Length: > 0, MemoryText.Length: > 0, CpuHeat.Length: > 0, GpuHeat.Length: > 0, MemoryUse.Length: > 0 }, "Painel: há medidores sem leitura e sem aviso.");
        var (clock, weather, calendar, gauges, user) = (Part("Clock"), Part("Forecast"), Part("Calendar"), Part("Gauges"), Part("User"));
        Expect(new[] { weather, calendar }.All(r => Math.Abs(r.Left - clock.Left) < 0.6 && Math.Abs(r.Right - clock.Right) < 0.6) && clock.Bottom < weather.Top + 0.6 && weather.Bottom < calendar.Top + 0.6, $"Painel: a coluna da esquerda está desalinhada ({clock}, {weather}, {calendar}).");
        Expect(Math.Abs(gauges.Left - user.Left) < 0.6 && Math.Abs(calendar.Bottom - user.Bottom) < 0.6, $"Painel: as colunas não terminam juntas ({calendar}, {user}).");
        Expect(calendar.Height < 214 && user.Height < 62, $"Painel: o calendário ({calendar.Height:0}) e o usuário ({user.Height:0}) continuam grandes.");
var lines = StartMenuView.All<System.Windows.Controls.Border>(view).Where(b => b.BorderThickness.Left + b.BorderThickness.Right > 0 && b.BorderBrush is System.Windows.Media.SolidColorBrush { Color.A: > 0 }).Select(b => $"{b.ActualWidth:0}x{b.ActualHeight:0}").ToList();
        Expect(lines.Count <= 2, $"Painel: além dos contornos do menu e da pesquisa, há outros ({string.Join(", ", lines)}).");

        // Sem quadro atrás dos programas, dos jogos e da previsão, e o texto dela na mesma linha do da hora.
        var framed = StartMenuView.All<System.Windows.Controls.Button>(view).Where(b => b.IsVisible && b.DataContext is StartItem or StartGameCard && b.Background is System.Windows.Media.SolidColorBrush { Color.A: > 0 }).Select(b => System.Windows.Automation.AutomationProperties.GetName(b)).ToList();
        Expect(framed.Count == 0, $"Painel: ainda há quadros atrás de {string.Join(", ", framed)}.");
        double TextLeft(string part, string text) => StartMenuView.All<System.Windows.Controls.TextBlock>(StartMenuView.All<FrameworkElement>(view).First(e => e.Name == part)).FirstOrDefault(t => t.Text == text) is { } found ? found.TransformToAncestor(view).Transform(default).X : -1;
        var (dateLeft, cityLeft) = (TextLeft("Clock", model.Date), TextLeft("Forecast", model.City));
        Expect(Math.Abs(dateLeft - cityLeft) < 1.1, $"Painel: o texto da previsão ({cityLeft:0.0}) não está alinhado com o da hora ({dateLeft:0.0}).");

        // Os jogos em uma linha embaixo dos fixados, e as colunas da imagem de referência.
        var (pinned, played, music, brand) = (Part("FixedArea"), Part("PlayedArea"), Part("Music"), Part("Brand"));
        Expect(played.Top >= pinned.Bottom - 0.6 && Math.Abs(played.Left - pinned.Left) < 0.6 && played.Bottom <= calendar.Bottom + 0.6, $"Painel: os jogos não estão embaixo dos fixados ({pinned}, {played}).");
        Expect(new[] { gauges, brand, user }.All(r => Math.Abs(r.Left - music.Left) < 0.6 && Math.Abs(r.Right - music.Right) < 0.6) && Math.Abs(brand.Height - 70) < 1.1, $"Painel: a coluna da direita está desalinhada ({music}, {gauges}, {brand}, {user}).");

        // Cinco fixados por linha, sem coluna vazia.
        var tiles = StartMenuView.All<System.Windows.Controls.Button>(view).Where(b => b.IsVisible && b.DataContext is StartItem).Select(b => b.TransformToAncestor(view).TransformBounds(new Rect(b.RenderSize))).ToList();
        Expect(tiles.Count < 5 || (tiles.Take(5).All(t => Math.Abs(t.Top - tiles[0].Top) < 0.6) && Math.Abs(tiles[4].Right - pinned.Right) < 6), $"Painel: a primeira linha dos fixados não vai até o fim ({string.Join(" ", tiles.Take(5))}).");

        // O calendário anda pelos meses e volta para hoje.
        var month = model.Month;
        await ClickAsync(CenterOfButton("Próximo mês"));
        Expect(model.Month != month && !model.Days.Any(d => d.IsToday), $"Painel: a seta não mudou o mês ({model.Month}).");
        await ClickAsync(CenterOfButton("Mês anterior"));
        Expect(model.Month == month && model.Days.Single(d => d.IsToday) is { Name.Length: 3 } now && now.Text == DateTime.Now.Day.ToString(System.Globalization.CultureInfo.InvariantCulture), $"Painel: o calendário não voltou para hoje ({model.Month}).");

        await SongAsync(model);
        await CityAsync(model);
        var row = await RowAsync(model);
        await SkiesAsync(model);
        foreach (var name in row) if (model.Games.FirstOrDefault(g => g.Name == name) is { } card) model.PinGame(card); // De volta aos fixados: remover também desafixaria.
        await UntilAsync(() => !model.Games.Any(g => row.Contains(g.Name)), 5);
        await ArrangeAsync(model);

        Point CenterOfButton(string name) => StartMenuView.All<System.Windows.Controls.Button>(view).FirstOrDefault(b => System.Windows.Automation.AutomationProperties.GetName(b) == name) is { } button ? button.PointToScreen(new(button.ActualWidth / 2, button.ActualHeight / 2)) : new(300, 200);
        Rect Part(string name) => StartMenuView.All<FrameworkElement>(view).FirstOrDefault(e => e.Name == name) is { } found ? found.TransformToAncestor(view).TransformBounds(new Rect(found.RenderSize)) : Rect.Empty;
    }

    /// <summary>A máquina de testes não tem jogos: programas do Windows ocupam a linha, para conferir a luz atrás dos ícones e a linha cheia.</summary>
    private async Task<IReadOnlyList<string>> RowAsync(StartMenuModel model)
    {
        var view = Menu.Window!.View;
        var before = model.Games.Count;
        var row = Menu.Library.All.Where(a => a.Name is "Microsoft Edge" or "Paint" or "Calculator" or "Notepad" or "Snipping Tool" or "Settings" or "Clock").Take(6).ToList();
        foreach (var item in row.Take(5 - before)) model.AddGame(item);
        await UntilAsync(() => model.Games.Count >= Math.Min(5, before + row.Count) && model.Games.All(g => g.Glow is not null), 15);
        await Task.Delay(400);
        var scroll = StartMenuView.All<System.Windows.Controls.ScrollViewer>(view).First(s => s.Name == "PlayedRow");
        Expect(model.Games.All(g => g.Glow is not null) && scroll.ScrollableWidth < 1, $"Painel: cinco jogos não cabem na linha ou estão sem luz (sobram {scroll.ScrollableWidth:0}).");
        CaptureScreen("3-Panel-jogos");
        await LightAsync(model);
        if (row.Count < 6 || before > 0) return [.. row.Select(r => r.Name)];

        // O sexto aparece em parte, e a roda do mouse anda até ele.
        model.AddGame(row[5]);
        await UntilAsync(() => model.Games.Count == 6 && scroll.ScrollableWidth > 1, 10);
        var area = StartMenuView.All<FrameworkElement>(view).First(e => e.Name == "Played");
        var at = area.PointToScreen(new(120, 50));
        SetCursorPos((int)at.X, (int)at.Y);
        await Task.Delay(300);
        mouse_event(0x0800, 0, 0, unchecked((uint)-120), 0);
        await UntilAsync(() => scroll.HorizontalOffset > 1, 5);
        Expect(scroll.HorizontalOffset > 1, "Painel: a roda do mouse não andou na linha de jogos.");
        model.PinGame(model.Games.First(g => g.Name == row[5].Name));
        SetCursorPos(300, 200);
        await Task.Delay(400);
        return [.. row.Select(r => r.Name)];
    }

    /// <summary>A máquina de testes não toca nada. A imagem abaixo, com as faixas pretas que o YouTube manda, serve só para conferir o formato.</summary>
    private async Task SongAsync(StartMenuModel model)
    {
        var drawing = new System.Windows.Media.DrawingVisual();
        using (var dc = drawing.RenderOpen())
        {
            dc.DrawRectangle(System.Windows.Media.Brushes.Black, null, new(0, 0, 480, 360));
            dc.DrawRectangle(new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Colors.OrangeRed, System.Windows.Media.Colors.SeaGreen, 0), null, new(0, 45, 480, 270));
        }

        var image = new System.Windows.Media.Imaging.RenderTargetBitmap(480, 360, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        image.Render(drawing);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        using var file = new System.IO.MemoryStream();
        encoder.Save(file);
        await model.ShowCoverAsync(file.ToArray());
        Menu.Window!.View.UpdateLayout();
        var shown = StartMenuView.All<FrameworkElement>(Menu.Window.View).First(e => e.Name == "SongPicture");
        Expect(Math.Abs(shown.ActualWidth - 198) < 1.1 && Math.Abs(shown.ActualHeight - 111) < 2.1, $"Painel: a imagem de um vídeo apareceu com {shown.ActualWidth:0} x {shown.ActualHeight:0}.");
        await Task.Delay(300);
        CaptureScreen("3-Panel-video");
        await model.ShowCoverAsync(null);
        Expect(model.SongCover is null && model.CoverSize.Width == model.CoverSize.Height, "Painel: a imagem do vídeo continuou depois de parar.");
    }

    /// <summary>Os avisos de quem ainda não tem cidade. Reconhecer de verdade depende da localização do Windows, que a máquina de testes não tem.</summary>
    private async Task CityAsync(StartMenuModel model)
    {
        foreach (var (state, action) in new[] { (CitySearch.Looking, ""), (CitySearch.Denied, "Ligar localização"), (CitySearch.Unavailable, "Escolher cidade") })
        {
            services.City.Show(state);
            await UntilAsync(() => model.CityAction == action, 5);
            Expect(model.NeedsCity && model.CityAction == action && model.CityHint.Length > 0, $"Painel: com a cidade em {state}, o aviso foi \"{model.CityHint}\" e o botão, \"{model.CityAction}\".");
            if (state == CitySearch.Denied)
            {
                await Task.Delay(300);
                CaptureScreen("3-Panel-localizacao-desligada");
            }
        }

        services.City.Show(CitySearch.Idle);
        await Task.Delay(500);
    }

    /// <summary>A máquina de testes não tem previsão. Os céus e as horas abaixo servem só para conferir o desenho, e são retirados em seguida.</summary>
    private async Task SkiesAsync(StartMenuModel model)
    {
        var sky = StartMenuView.All<SkyView>(Menu.Window!.View).Single();
        var utc = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(DateTime.Now);
        model.HoldsWeather = true;
        foreach (var (name, code, isDay, degrees, alert) in new[] { ("nuvens", 2, true, 26.0, "Alerta de calor extremo"), ("noite", 0, false, 21.0, null), ("nublado", 3, true, 22.0, null), ("chuva", 63, true, 19.0, null) })
        {
            var hours = Enumerable.Range(1, 6).Select(i => new Core.Widgets.WeatherHour(utc.AddHours(i), DateTime.Now.AddHours(i).Hour, i < 3 ? code : 2, degrees - (i / 2), 12 + i, isDay)).ToList();
            model.Show(null, new(utc, degrees, degrees, 60, 8, code, isDay, [new(today, code, 32, 23, 10)], hours), new("Autoteste", "", 0, 0), alert);
            await UntilAsync(() => sky.IsPainted, 10);
            await Task.Delay(700);
            Expect(sky.IsPainted && model.Hours.Count == 5 && model.IsAlert == (alert is not null), $"Painel: o céu \"{name}\" não foi desenhado.");
            CaptureScreen($"3-Panel-ceu-{name}");
        }

        _measures["menu_cpu_painel_com_chuva_percentual"] = await CpuAsync(TimeSpan.FromSeconds(5));
        model.HoldsWeather = false;
        model.Show(null, null, null, null);
        await Task.Delay(300);
        Expect(!model.HasSky && !sky.IsPainted && model.Hours.Count == 0, "Painel: o céu de exemplo continuou na tela.");
    }

    /// <summary>Adicionar pelo +, arrastar entre os dois lados, desistir e remover com o botão direito, com o mouse de verdade.</summary>
    private async Task ArrangeAsync(StartMenuModel model)
    {
        var view = Menu.Window!.View;
        const string game = "VALORANT";
        await ClickAsync(CenterOf("Adicionar jogo"));
        var menu = OpenMenu();
        CaptureScreen("3-Panel-adicionar-jogo");
        Expect(Pick(menu, $"Adicionar {game}"), $"Painel: o + não ofereceu o {game} ({Names(menu)}).");
        await UntilAsync(() => InGames(game), 5);
        Expect(InGames(game) && !InPins(game), "Painel: o jogo escolhido não entrou na coluna.");
        await UntilAsync(() => model.Games.All(g => g.Glow is not null), 10);
        Expect(model.Games.All(g => g.Icon is null || g.Glow is not null), "Painel: há jogo sem a luz atrás do ícone.");
        await Task.Delay(500);

        // Muda a ordem dos fixados.
        var order = model.PanelPins.Select(p => p.Name).ToList();
        await DragAsync(CenterOf(order[0]), RightOf(order[2]), "3-Panel-arrastando");
        Expect(model.PanelPins.Select(p => p.Name).Take(3).SequenceEqual([order[1], order[2], order[0]]), $"Painel: arrastar não mudou a ordem ({string.Join(", ", model.PanelPins.Take(3).Select(p => p.Name))}).");
        Expect(Menu.Window.IsOpen && !view.IsDragging, "Painel: soltar um item abriu o programa ou fechou o menu.");

        // De um lado para o outro, e de volta.
        await DragAsync(CenterOf(game), CenterOf(order[1]));
        await UntilAsync(() => InPins(game) && !InGames(game), 5);
        Expect(InPins(game) && !InGames(game), "Painel: o jogo não passou para os fixados.");
        await DragAsync(CenterOf(game), CenterOfPart("PlayedArea"));
        await UntilAsync(() => InGames(game) && !InPins(game), 5);
        Expect(InGames(game) && !InPins(game), "Painel: o jogo não voltou para a coluna.");

        // Desistir não muda nada nem fecha o menu.
        var (pins, games) = (services.Settings.Current.StartMenu.Pins, services.Settings.Current.StartMenu.Games);
        await DragAsync(CenterOf(order[1]), CenterOfPart("Calendar"));
        await DragAsync(CenterOf(order[1]), CenterOfPart("PlayedArea"), cancel: true);
        Expect(Menu.Window.IsOpen && pins!.SequenceEqual(services.Settings.Current.StartMenu.Pins!) && games!.SequenceEqual(services.Settings.Current.StartMenu.Games!), "Painel: um arraste desistido mudou as listas ou fechou o menu.");

        SetCursorPos((int)CenterOf(game).X, (int)CenterOf(game).Y);
        await Task.Delay(200);
        mouse_event(0x0008, 0, 0, 0, 0);
        mouse_event(0x0010, 0, 0, 0, 0);
        await Task.Delay(500);
        menu = OpenMenu();
        CaptureScreen("3-Panel-botao-direito");
        Expect(Names(menu).Contains("Alterar ícone", StringComparison.Ordinal), $"Painel: o botão direito não ofereceu alterar o ícone ({Names(menu)}).");
        Expect(menu?.Items.OfType<System.Windows.Controls.MenuItem>().Any(i => i.Header as string == "Restaurar ícone original" && !i.IsEnabled) == true, $"Painel: restaurar deveria aparecer apagado sem um ícone escolhido ({Names(menu)}).");
        Expect(Pick(menu, "Remover dos jogos"), $"Painel: o botão direito não ofereceu remover o jogo ({Names(menu)}).");
        await UntilAsync(() => !InGames(game), 5);
        Expect(!InGames(game) && !InPins(game), "Painel: o jogo removido continuou no menu.");

        await IconAsync(model);

        // Pela lista: um programa qualquer também pode ir para os jogos.
        model.PickGame();
        await Task.Delay(400);
        Expect(model.ListText == "Escolha o jogo", "Painel: a lista de escolha não abriu.");
        model.LaunchCommand.Execute(Menu.Library.All.First(a => a.Name == game));
        await UntilAsync(() => InGames(game), 5);
        Expect(InGames(game) && model.IsHome && Menu.Window.IsOpen, "Painel: escolher na lista não adicionou o jogo.");
        SetCursorPos(300, 200);
        await Task.Delay(400);

        bool InGames(string name) => model.Games.Any(g => g.Name == name);
        bool InPins(string name) => model.PanelPins.Any(p => p.Name == name);
        System.Windows.Controls.ContextMenu? OpenMenu() => view.OpenedMenu;
        static string Names(System.Windows.Controls.ContextMenu? m) => m is null ? "nenhum menu" : string.Join(", ", m.Items.OfType<System.Windows.Controls.MenuItem>().Select(i => i.Header));

        static bool Pick(System.Windows.Controls.ContextMenu? m, string text)
        {
            if (m?.Items.OfType<System.Windows.Controls.MenuItem>().FirstOrDefault(i => (string)i.Header == text) is not { } item) return false;
            item.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
            m.IsOpen = false;
            return true;
        }

        FrameworkElement? Named(string name)
        {
            view.UpdateLayout(); // As listas acabaram de mudar: sem isto, o quadro antigo ainda responderia pelo nome.
            return StartMenuView.All<System.Windows.Controls.Button>(view).FirstOrDefault(b => b.IsVisible && System.Windows.Automation.AutomationProperties.GetName(b) == name);
        }

        Point CenterOf(string name) => At(Named(name), 0.5);
        Point RightOf(string name) => At(Named(name), 0.9);
        Point CenterOfPart(string name) => At(StartMenuView.All<FrameworkElement>(view).FirstOrDefault(e => e.Name == name), 0.5);
        static Point At(FrameworkElement? e, double x) => e is null ? new(300, 200) : e.PointToScreen(new(e.ActualWidth * x, e.ActualHeight * 0.5));
    }

    private static async Task ClickAsync(Point at)
    {
        SetCursorPos((int)at.X, (int)at.Y);
        await Task.Delay(200);
        mouse_event(0x0002, 0, 0, 0, 0);
        mouse_event(0x0004, 0, 0, 0, 0);
        await Task.Delay(500);
    }

    private async Task DragAsync(Point from, Point to, string? photo = null, bool cancel = false)
    {
        SetCursorPos((int)from.X, (int)from.Y);
        await Task.Delay(200);
        var grabbed = (System.Windows.Input.Mouse.DirectlyOver as FrameworkElement)?.DataContext?.GetType().Name ?? "nada";
        mouse_event(0x0002, 0, 0, 0, 0);
        for (var i = 1; i <= 12; i++)
        {
            SetCursorPos((int)(from.X + ((to.X - from.X) * i / 12)), (int)(from.Y + ((to.Y - from.Y) * i / 12)));
            await Task.Delay(30);
        }

        await UntilAsync(() => Menu.Window!.View.IsDragging, 3); // Em uma máquina ocupada, o movimento chega à janela depois do teste.
        await Task.Delay(150);
        Expect(Menu.Window!.View is { IsDragging: true, Ghosts: 1 }, $"Painel: segurar e mover o mouse não começou a arrastar ({Menu.Window.View.Ghosts} imagens; saiu de {from.X:0},{from.Y:0}, sobre \"{grabbed}\").");
        if (photo is not null) CaptureScreen(photo);
        if (cancel) Tap(EscapeKey);
        await Task.Delay(100);
        mouse_event(0x0004, 0, 0, 0, 0);
        await Task.Delay(500);
        Expect(Menu.Window.View is { IsDragging: false, Ghosts: 0 }, $"Painel: depois de soltar, sobraram {Menu.Window.View.Ghosts} imagens do arraste.");
    }

    /// <summary>A luz fica no fundo do menu e muda com o ícone escolhido para o jogo, na hora.</summary>
    private async Task LightAsync(StartMenuModel model)
    {
        var window = Menu.Window!;
        if (window is { HasBlur: true, HasFilm: true }) Expect(window.LitGames == model.Games.Count, $"Painel: {window.LitGames} de {model.Games.Count} jogos têm a luz no fundo do menu.");
        var game = model.Games[0];
        var (light, icon) = (game.Glow, game.Icon);
        var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"t9boost-luz-{Guid.NewGuid():N}.svg");
        await System.IO.File.WriteAllTextAsync(file, GreenDrawing);
        try
        {
            Expect(await Menu.Library.SetIconAsync(model.KeysOf(game), file), "Painel: o SVG não foi aceito como ícone do jogo.");
            await UntilAsync(() => game.Glow is not null && !ReferenceEquals(game.Glow, light), 10);
            var (_, green, red) = Average(game.Glow);
            Expect(green > red * 2 && green > 1, $"Painel: a luz não acompanhou o ícone novo (verde {green:0.0}, vermelho {red:0.0}).");
            await Task.Delay(300);
            if (window is { HasBlur: true, HasFilm: true }) Expect(window.LitGames == model.Games.Count, "Painel: a luz saiu do fundo depois da troca do ícone.");
            CaptureScreen("3-Panel-luz-do-icone-novo");
            var lit = game.Glow;
            model.RestoreIcon(model.KeysOf(game));
            await UntilAsync(() => !ReferenceEquals(game.Glow, lit), 10);
            Expect(!model.HasIcon(model.KeysOf(game)) && Average(game.Glow) == Average(light) && (game.Icon is null) == (icon is null), "Painel: restaurar não devolveu o ícone e a luz do jogo.");
        }
        finally
        {
            System.IO.File.Delete(file);
        }
    }

    private const string GreenDrawing = """
        <?xml version="1.0"?><svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 48 48"><style>.a{fill:#14c83c}</style><script>while(true){}</script><rect class="a" x="4" y="12" width="40" height="24"/></svg>
        """;

    /// <summary>Média de azul, verde e vermelho de uma imagem.</summary>
    private static (double Blue, double Green, double Red) Average(System.Windows.Media.ImageSource? source)
    {
        var pixels = PixelsOf(source);
        double Of(int color) => pixels.Length == 0 ? 0 : pixels.Where((_, i) => i % 4 == color).Average(p => (double)p);
        return (Of(0), Of(1), Of(2));
    }

    private static byte[] PixelsOf(System.Windows.Media.ImageSource? source)
    {
        if (source is not System.Windows.Media.Imaging.BitmapSource image) return [];
        var plain = new System.Windows.Media.Imaging.FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        var pixels = new byte[plain.PixelWidth * plain.PixelHeight * 4];
        plain.CopyPixels(pixels, plain.PixelWidth * 4, 0);
        return pixels;
    }

    /// <summary>
    /// O mesmo desenho verde, de 40 por 24 com sobras transparentes, em cada formato: as sobras saem, a proporção fica e o fundo continua
    /// transparente. O JPG não tem transparência.
    /// </summary>
    private async Task FormatsAsync(StartMenuModel model, StartItem item)
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("t9boost-formatos-").FullName;
        try
        {
            var solid = new System.Windows.Media.DrawingVisual();
            using (var dc = solid.RenderOpen()) dc.DrawRectangle(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(20, 200, 60)), null, new(0, 0, 40, 24));
            var picture = new System.Windows.Media.Imaging.RenderTargetBitmap(40, 24, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            picture.Render(solid);
            var jpg = new System.Windows.Media.Imaging.JpegBitmapEncoder { QualityLevel = 95 };
            jpg.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(picture));
            using (var stream = System.IO.File.Create(System.IO.Path.Combine(folder, "a.jpg"))) jpg.Save(stream);
            await System.IO.File.WriteAllTextAsync(System.IO.Path.Combine(folder, "a.svg"), GreenDrawing);
            await System.IO.File.WriteAllBytesAsync(System.IO.Path.Combine(folder, "a.webp"), Convert.FromBase64String("UklGRjAAAABXRUJQVlA4TCQAAAAvL8ALEA8wyEMxPPMf8CCTtqmD+Xc5BzUwdkf0fwKYWdU8wUw="));
            await System.IO.File.WriteAllBytesAsync(System.IO.Path.Combine(folder, "a.ico"), Convert.FromBase64String("AAABAAIAEBAAAAAAIAAJAQAAJgAAADAwAAAAACAAiQAAAC8BAACJUE5HDQoaCgAAAA1JSERSAAAAEAAAABAIBgAAAB/z/2EAAADQSURBVHicxZMxbsJAFETfD7tGtohEyzngJFyBOlWOkntwEjhHWhDIFvZak2KxXX4jiswvtpmZP5qvhTdhAOj5vq7WuwHy5s1pW9WLVcFlpmoNVX9vf3fnOgC0XflTVLZX2SUgOPJkyxjaa3kEDgP5k2BrMFg4dfSCYFkzbVOikxCJJDcBnQIoTQY2jAzMiaCRDfDhbHORE2gYE3i3tZE9GWCBaIYRZ5QYiZY1kwE3ki6gRD+jxFz0bTQoYvNVP1bfNJ72iaWoYtPOIzv4/8/0B2g5Sw9JUCCcAAAAAElFTkSuQmCCiVBORw0KGgoAAAANSUhEUgAAADAAAAAwCAYAAABXAvmHAAAAUElEQVR4nO3PsRFAAAAEQdSgGIHyBYrRAzGRwMwFdsOP/oYBAOC/xucw7+tZHHnrWLbb56k68hUBNQE1ATUBNQE1ATUBNQE1ATUBNQEAAHQumnYEMD7KAwQAAAAASUVORK5CYII="));
            foreach (var kind in new[] { "jpg", "svg", "webp", "ico" })
            {
                var taken = await Menu.Library.SetIconAsync(model.KeysOf(item), System.IO.Path.Combine(folder, $"a.{kind}"));
                Expect(taken, $"Painel: o formato {kind} não foi aceito como ícone.");
                if (!taken) continue;
                var pixels = PixelsOf(item.Icon);
                var side = (int)Math.Sqrt(pixels.Length / 4);
                byte[] At(double x, double y) => side == 0 ? [0, 0, 0, 0] : pixels.AsSpan((((int)(y * side) * side) + (int)(x * side)) * 4, 4).ToArray();
                byte[] middle = At(0.5, 0.5), edge = At(0.03, 0.5), corner = At(0.5, 0.05);
                Expect(middle is [> 40 and < 80, > 180 and < 220, < 40, 255] && edge[3] > 200 && corner[3] == 0,
                    $"Painel: o ícone em {kind} saiu diferente (lado {side}; meio {string.Join(',', middle)}; borda {string.Join(',', edge)}; alto {string.Join(',', corner)}).");
            }
        }
        finally
        {
            System.IO.Directory.Delete(folder, true);
        }
    }

    /// <summary>Trocar o ícone de um fixado por uma imagem do computador e voltar ao original. Só a escolha do arquivo é do teste.</summary>
    private async Task IconAsync(StartMenuModel model)
    {
        var item = model.PanelPins[0];
        await item.LoadAsync();
        var original = item.Icon;
        var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"t9boost-icone-{Guid.NewGuid():N}.png");
        var drawing = new System.Windows.Media.DrawingVisual();
        using (var dc = drawing.RenderOpen()) dc.DrawEllipse(System.Windows.Media.Brushes.OrangeRed, null, new(300, 200), 300, 200);
        var image = new System.Windows.Media.Imaging.RenderTargetBitmap(600, 400, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        image.Render(drawing);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        using (var stream = System.IO.File.Create(file)) encoder.Save(stream);
        var pick = Menu.PickIcon;
        try
        {
            Menu.PickIcon = _ => file;
            model.ChangeIcon(model.KeysOf(item), item.Name);
            await UntilAsync(() => Menu.Window is { IsOpen: true } && item.Icon is System.Windows.Media.Imaging.BitmapSource { PixelWidth: 256, PixelHeight: 256 }, 15);
            System.IO.File.Delete(file); // A cópia do T9Boost não depende da imagem escolhida.
            await Task.Delay(900);
            CaptureScreen("3-Panel-icone-trocado");
            Expect(Menu.Window is { IsOpen: true } && item.Icon is System.Windows.Media.Imaging.BitmapSource { PixelWidth: 256 } && model.HasIcon(model.KeysOf(item)), "Painel: o ícone escolhido não apareceu ou o menu não voltou.");
            Expect(!await Menu.Library.SetIconAsync(model.KeysOf(item), System.IO.Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts")) && model.HasIcon(model.KeysOf(item)), "Painel: um arquivo que não é imagem mudou o ícone.");
            await FormatsAsync(model, item);
            model.RestoreIcon(model.KeysOf(item));
            await UntilAsync(() => item.Icon is System.Windows.Media.Imaging.BitmapSource s && original is System.Windows.Media.Imaging.BitmapSource o && s.PixelWidth == o.PixelWidth, 10);
            var folder = System.IO.Path.Combine(services.Paths.DataDirectory, "icones-do-menu");
            Expect(!model.HasIcon(model.KeysOf(item)) && System.IO.Directory.GetFiles(folder).Length == 0, "Painel: voltar ao ícone original deixou a cópia para trás.");
        }
        finally
        {
            Menu.PickIcon = pick;
            System.IO.File.Delete(file);
        }
    }

    /// <summary>Dentro da área visível, sem cobrir a barra de tarefas.</summary>
    private void CheckPlace(StartStyle style)
    {
        var screen = Screens.All().First(s => s.IsPrimary);
        WindowInterop.GetWindowRect(Menu.Window!.Handle, out var r);
        if (style != StartStyle.FullScreen)
        {
            Expect(r.Left >= screen.Left && r.Top >= screen.Top && r.Right <= screen.Right && r.Bottom <= screen.Bottom, $"{style}: fora da área visível ({r.Left},{r.Top},{r.Right},{r.Bottom}).");
            return;
        }

        var all = Screens.BoundsOf(screen.Id);
        Expect((r.Left, r.Top, r.Right, r.Bottom) == (all.Left, all.Top, all.Right, all.Bottom), $"Tela cheia não cobre o monitor ({r.Left},{r.Top},{r.Right},{r.Bottom}).");
        if (StartMenuController.Buttons() is [var button, ..]) Expect(WindowAt((button.Left + button.Right) / 2, (button.Top + button.Bottom) / 2) != Menu.Window.Handle, "Tela cheia escondeu a barra de tarefas.");
    }

    private async Task ClickStartAsync(StartStyle style)
    {
        var turns = 0;
        for (var open = true; ; open = false)
        {
            Expect(await HoverStartAsync(), "O botão Iniciar não foi encontrado parado na barra.");
            if (!open && Menu.Window is { IsOpen: false } && turns++ < 3)
            {
                // Um programa da própria máquina abriu por cima e o menu fechou, como deve: começa de novo pelo clique que abre.
                _measures[$"menu_{style}_clique_interrompido_{turns}"] = Front();
                open = true;
            }

            mouse_event(0x0002, 0, 0, 0, 0);
            mouse_event(0x0004, 0, 0, 0, 0);
            await Task.Delay(900);
            Expect(Menu.Window is { } window && window.IsOpen == open && !IsOriginalInFront(), $"{style}: o clique em Iniciar não {(open ? "abriu" : "fechou")} o menu ({Front()}).");
            if (!open) break;
        }

        SetCursorPos(300, 200);
        await Task.Delay(200);
    }

    /// <summary>Leva o mouse ao botão. Se um programa da máquina entrar na barra e empurrá-lo, vai de novo ao lugar certo.</summary>
    private static async Task<bool> HoverStartAsync()
    {
        for (var i = 0; i < 6; i++)
        {
            if (StartMenuController.Buttons() is not [var place, ..]) return false;
            SetCursorPos((place.Left + place.Right) / 2, (place.Top + place.Bottom) / 2);
            await Task.Delay(1500);
            if (StartMenuController.Buttons() is [var now, ..] && now == place) return true;
        }

        return false;
    }

    private async Task LaunchAsync()
    {
        var before = Process.GetProcessesByName("Notepad").Select(p => p.Id).ToHashSet();
        Tap(WinKey);
        await Task.Delay(900);
        foreach (var key in "NOTEPAD"u8) Tap(key);
        await Task.Delay(500);
        Tap(EnterKey);
        await UntilAsync(() => New().Any(p => p.MainWindowHandle != 0), 25);
        await Task.Delay(1500);
        var opened = New();
        Expect(opened.Count > 0, "Enter não abriu o Bloco de Notas.");
        Expect(Menu.Window is not { IsOpen: true }, "O menu continuou aberto depois de abrir um programa.");
        Expect(opened.Any(p => p.MainWindowHandle == GetForegroundWindow()), $"O programa aberto não ficou na frente ({Front()}).");
        foreach (var process in opened) process.Kill();
        await Task.Delay(800);

        List<Process> New() => [.. Process.GetProcessesByName("Notepad").Where(p => !before.Contains(p.Id))];
    }

    /// <summary>Win com outra tecla continua sendo do Windows, e a tecla nunca fica presa.</summary>
    private async Task ShortcutsAsync()
    {
        for (var i = 0; i < 2; i++) // Win+D mostra a área de trabalho e volta.
        {
            keybd_event(WinKey, 0, 0, 0);
            await Task.Delay(60);
            Tap(0x44);
            await Task.Delay(60);
            keybd_event(WinKey, 0, 2, 0);
            await Task.Delay(1500);
            Expect(Menu.Window is not { IsOpen: true } && !IsOriginalInFront(), $"Win+D abriu um menu ({Front()}).");
            if (i == 0) Expect(IsDesktopShown(), "Win+D não mostrou a área de trabalho.");
        }

        Tap(WinKey);
        await Task.Delay(700);
        Expect((GetAsyncKeyState(WinKey) & 0x8000) == 0 && (GetAsyncKeyState(0xA3) & 0x8000) == 0, "Uma tecla ficou presa depois de abrir o menu.");
        Tap(EscapeKey);
        await Task.Delay(400);

        static bool IsDesktopShown() => T9Boost.Windows.Desktop.DesktopProbe.IsDesktopShown([]);
    }

    private async Task FallbacksAsync()
    {
        var real = Menu.HasGame;
        Menu.HasGame = () => true;
        Menu.Follow();
        await UntilAsync(() => !Menu.IsListening, 5);
        Expect(Menu.IsHeldByGame && !Menu.IsListening, "Com um jogo aberto, o T9Boost continuou observando a tecla.");
        await OriginalAsync("durante um jogo");
        Menu.HasGame = real;
        Menu.Follow();
        await UntilAsync(() => Menu.IsListening, 5);
        Tap(WinKey);
        await Task.Delay(900);
        Expect(Menu.Window is { IsOpen: true }, "O menu não voltou depois do jogo.");
        Tap(WinKey);
        await Task.Delay(600);

        // Interface travada por 4 segundos, no meio do pedido.
        var opened = Task.Run(async () =>
        {
            await Task.Delay(300);
            Tap(WinKey);
            await Task.Delay(3000);
            return IsOriginalInFront();
        });
        await app.Dispatcher.InvokeAsync(() => Thread.Sleep(4000));
        Expect(await opened, "Com a interface travada, o menu original não abriu no lugar.");
        await Task.Delay(700);
        Expect(Menu.Window is not { IsOpen: true }, "O menu abriu atrasado por cima do original.");
        Tap(EscapeKey);
        await Task.Delay(800);
        Tap(WinKey);
        await Task.Delay(900);
        Expect(Menu.Window is { IsOpen: true }, "O menu não voltou a responder depois da falha.");
        Tap(EscapeKey);
        await Task.Delay(500);
    }

    private async Task PageAsync()
    {
        app.Window!.WindowState = WindowState.Normal;
        Resize(1360, 780);
        app.Model.Navigate("Glass");
        var page = (PersonalizationViewModel)app.Model.Page;
        page.Tab = "StartMenu";
        await UntilAsync(() => page.StartMenu.Cards.All(c => c.IsOriginal || c.Picture is not null), 60);
        Expect(page.StartMenu.Cards.All(c => c.IsOriginal || c.Picture is not null), "Há menus sem amostra na página.");
        await Task.Delay(500);
        Capture("pagina-menu");
        page.StartMenu.ChooseCommand.Execute(page.StartMenu.Cards[0]);
        await Task.Delay(500);
        Expect(services.Settings.Current.StartMenu.Style == StartStyle.Glass && page.StartMenu is { IsOn: true } && page.StartMenu.Cards[0].IsOn && page.IsAnyOn, "Um clique na página não trocou o menu.");
        await StillAsync(page.StartMenu);
        page.StartMenu.ChooseCommand.Execute(page.StartMenu.Cards[^1]);
        await Task.Delay(300);
        Expect(!page.StartMenu.IsOn && page.StartMenu.Cards[^1].IsOn, "Um clique na página não devolveu o menu original.");
        app.Model.Navigate("Home");
        app.Window.WindowState = WindowState.Minimized;
    }

    private async Task OriginalAsync(string when)
    {
        Tap(WinKey);
        await UntilAsync(IsOriginalInFront, 6);
        Expect(IsOriginalInFront(), $"O menu original não abriu {when} ({Front()}).");
        await Task.Delay(500);
        Tap(EscapeKey);
        await Task.Delay(900);
    }

    private static void Tap(byte key)
    {
        keybd_event(key, 0, 0, 0);
        keybd_event(key, 0, 2, 0);
    }

    private static string Front()
    {
        var window = GetForegroundWindow();
        _ = GetWindowThreadProcessId(window, out var id);
        try
        {
            using var process = Process.GetProcessById((int)id);
            return process.ProcessName;
        }
        catch (ArgumentException)
        {
            return "nenhum programa";
        }
    }

    private static bool IsOriginalInFront() => Front() is "StartMenuExperienceHost" or "SearchHost" or "SearchApp";

    private static nint WindowAt(int x, int y) => WindowFromPoint(new() { X = x, Y = y });

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint process);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);
}
