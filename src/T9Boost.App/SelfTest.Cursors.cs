using System.IO;
using System.Windows.Input;
using T9Boost.App.Services;
using T9Boost.App.ViewModels;
using T9Boost.Core.Cursors;
using T9Boost.Core.Recovery;
using T9Boost.Windows.Cursors;

namespace T9Boost.App;

/// <summary>Cursores pelos mesmos comandos dos botões, com o ponteiro de verdade do Windows da máquina de teste.</summary>
internal sealed partial class SelfTest
{
    private async Task CursorsAsync()
    {
        var system = new WindowsCursorSystem();
        var original = system.Read();
        var pixels = WindowsCursorSystem.CurrentPixels();
        app.Model.Navigate("Glass");
        var page = (PersonalizationViewModel)app.Model.Page;
        await IdleAsync(page);
        page.SetTabCommand.Execute("Cursor");
        var cursor = page.Cursor;
        await ShownAsync(CursorStyle.Windows);
        Expect(cursor.Styles.All(s => s.Samples.Count >= (s.Style == CursorStyle.Windows ? 3 : 4)), "Faltam amostras na biblioteca de cursores.");
        Expect(!cursor.IsOn && !cursor.HasChanges, "A página de cursores não começou no original.");
        Capture("cursor-1-biblioteca");

        await cursor.SelectCommand.ExecuteAsync(Card(CursorStyle.T9));
        await ShownAsync(CursorStyle.T9);
        Expect(original.Matches(system.Read()), "Só ver um estilo mudou o ponteiro do Windows.");
        Expect(cursor.Rows.All(r => r.Image is not null && r.Pointer is not null), "Um estado ficou sem prévia: " + string.Join(", ", cursor.Rows.Where(r => r.Image is null || r.Pointer is null).Select(r => r.Role)));
        Scroll(app.Window!, 620);
        await Task.Delay(300);
        Capture("cursor-2-estados");

        foreach (var style in Enum.GetValues<CursorStyle>())
        {
            await cursor.ApplyStyleCommand.ExecuteAsync(Card(style));
            Expect(cursor.Condition == CursorCondition.Applied && system.Read().Files.All(f => f.Value == services.Cursors.FileFor(new() { Style = style }, f.Key)), $"O estilo {style} não foi aplicado no Windows.");
        }

        await cursor.ApplyStyleCommand.ExecuteAsync(Card(CursorStyle.T9));
        await PointerAsync("cursor-3-ponteiro-t9");

        // Um .cur e um .ani importados, só em dois estados, e o tamanho.
        var folder = Directory.CreateDirectory(Path.Combine(output, "cursores")).FullName;
        string still = Path.Combine(folder, "Link Select.cur"), moving = Path.Combine(folder, "Busy.ani"), wrong = Path.Combine(folder, "ruim.cur");
        await File.WriteAllBytesAsync(still, CursorArt.Create(CursorStyle.MacOS, CursorRole.Hand));
        await File.WriteAllBytesAsync(moving, CursorArt.Create(CursorStyle.Dark, CursorRole.Wait));
        await File.WriteAllTextAsync(wrong, "isto não é um cursor");
        await cursor.ImportAsync([(CursorRole.Hand, still), (CursorRole.Wait, moving)]);
        Expect(cursor.Rows.Single(r => r.Role == CursorRole.Hand).Source == "Link Select.cur" && cursor.HasChanges, "O cursor importado não apareceu no estado.");
        await cursor.ImportAsync([(CursorRole.Arrow, wrong)]);
        Expect(cursor.Rows.Single(r => r.Role == CursorRole.Arrow).Source == CursorRow.FromStyle, "Um arquivo que não é cursor foi aceito.");
        cursor.Rows.Single(r => r.Role == CursorRole.IBeam).Source = CursorManager.NameOf(CursorStyle.Light);
        cursor.Size = 4;
        await Task.Delay(1500);
        await cursor.ApplyCommand.ExecuteAsync(null);
        var applied = system.Read();
        Expect(applied.Files[CursorRole.Hand].Text.Contains("Importados", StringComparison.Ordinal) && applied.Files[CursorRole.Wait].Text.EndsWith(".ani", StringComparison.Ordinal) && applied.Files[CursorRole.IBeam].Text.Contains("Light", StringComparison.Ordinal), "A personalização por estado não chegou ao Windows.");
        Expect((applied.Pixels, applied.Size) == (80, 4), $"O tamanho não foi gravado: {applied.Pixels}, {applied.Size}.");
        _measures["cursor_logo_apos_aplicar"] = WindowsCursorSystem.Describe();
        _measures["cursor_pedido_aceito"] = WindowsCursorSystem.Resize(80);
        mouse_event(0x0001, 3, 3, 0, 0);
        await Task.Delay(1000);
        // A máquina de testes deixa o ponteiro suprimido (estado 2) e continua informando 32 pixels depois de aceitar o pedido. O tamanho visto
        // na tela não é verificado aqui: fica na lista do computador do usuário, em TESTING.md.
        _measures["cursor_tamanho_na_tela"] = "não verificado: " + WindowsCursorSystem.Describe();
        Expect(_measures["cursor_pedido_aceito"] is true, "O Windows recusou o tamanho do ponteiro.");
        Capture("cursor-4-personalizado");
        await PointerAsync("cursor-5-ponteiro-grande");

        // Um usuário trocando o ponteiro pelas Configurações do Windows.
        system.Write(applied with { Files = original.Files, Scheme = original.Scheme });
        cursor.RefreshCondition();
        Expect(cursor.Condition == CursorCondition.ChangedOutside, "Uma troca feita fora do T9Boost passou despercebida.");
        system.Write(applied);

        // Pelo T9Recovery.
        app.Model.Navigate("Recovery");
        var recovery = (RecoveryViewModel)app.Model.Page;
        var row = recovery.Changes.SingleOrDefault(c => c.Change.Kind == ChangeKind.Cursor);
        Expect(row is not null, "O cursor não aparece no T9Recovery, ou aparece mais de uma vez.");
        if (row is not null) await recovery.RevertCommand.ExecuteAsync(row);
        var back = system.Read();
        Expect(original.Matches(back), "O ponteiro original não voltou exatamente como era.");
        Expect(WindowsCursorSystem.CurrentPixels() == pixels, $"O tamanho original não voltou: {WindowsCursorSystem.CurrentPixels()} de {pixels}.");
        Expect(services.Settings.Current.Cursor.Style == CursorStyle.Windows, "A preferência do cursor não voltou ao padrão.");
        app.Model.Navigate("Glass");
        page.SetTabCommand.Execute("Glass");

        CursorStyleCard Card(CursorStyle style) => cursor.Styles.Single(s => s.Style == style);

        async Task ShownAsync(CursorStyle style)
        {
            for (var i = 0; i < 150 && !(Card(style) is { IsSelected: true, Samples.Count: > 0 } && cursor.Rows[0].Image is not null); i++) await Task.Delay(100);
            await Task.Delay(300);
        }
    }

    /// <summary>A tela com o ponteiro que o Windows está mostrando, desenhado onde ele está.</summary>
    private async Task PointerAsync(string name)
    {
        Mouse.OverrideCursor = Cursors.Arrow;
        SetCursorPos(900, 500);
        await Task.Delay(400);
        CaptureScreen(name, pointer: true);
        Mouse.OverrideCursor = null;
        SetCursorPos(5, 5);
    }
}
