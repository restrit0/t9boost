using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using T9Boost.Core.Updates;

namespace T9Boost.App.Controls;

/// <summary>Notas de versão formatadas com as cores do tema: títulos, marcadores e destaques no azul do T9Boost.</summary>
public sealed class NotesView : StackPanel
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(NotesView), new PropertyMetadata(null, (o, _) => ((NotesView)o).Build()));

    public string? Text { get => (string?)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    private void Build()
    {
        Children.Clear();
        foreach (var block in ReleaseNotes.Parse(Text))
        {
            var line = new TextBlock();
            line.SetResourceReference(StyleProperty, block.Kind == NoteKind.Heading ? "CardTitle" : "Body");
            foreach (var span in block.Spans) line.Inlines.Add(Inline(span, block.Kind));
            var first = Children.Count == 0;
            if (block.Kind != NoteKind.Item)
            {
                line.TextWrapping = TextWrapping.Wrap;
                line.Margin = new Thickness(0, first ? 0 : 12, 0, 0);
                Children.Add(line);
                continue;
            }

            // O marcador fica em coluna própria: as linhas seguintes alinham com o texto.
            var bullet = new TextBlock { Text = "•", FontWeight = FontWeights.Bold, Width = 16 };
            bullet.SetResourceReference(StyleProperty, "Body");
            bullet.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            DockPanel.SetDock(bullet, Dock.Left);
            Children.Add(new DockPanel { Margin = new Thickness(0, first ? 0 : 7, 0, 0), Children = { bullet, line } });
        }
    }

    private static Run Inline(NoteSpan span, NoteKind kind)
    {
        var run = new Run(span.Text);
        if (span.Style == NoteStyle.Normal || kind == NoteKind.Heading) return run;
        if (span.Style == NoteStyle.Strong) run.FontWeight = FontWeights.SemiBold;
        else run.FontFamily = new FontFamily("Consolas");
        run.SetResourceReference(TextElement.ForegroundProperty, "Accent");
        return run;
    }
}
