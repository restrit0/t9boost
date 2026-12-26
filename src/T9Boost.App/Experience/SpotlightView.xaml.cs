using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace T9Boost.App.Experience;

internal sealed partial class SpotlightView : UserControl
{
    public SpotlightView()
    {
        InitializeComponent();
        Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Keyboard.Focus(Box));
        PreviewKeyDown += OnKey;
    }

    private SpotlightViewModel Model => (SpotlightViewModel)DataContext;

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is Button) return;
        switch (e.Key)
        {
            case Key.Down or Key.Up:
                Model.Move(e.Key == Key.Down ? 1 : -1);
                if (Model.Selected is { } selected) List.ScrollIntoView(selected);
                break;
            case Key.Return when Keyboard.Modifiers == ModifierKeys.Control:
                Model.ShowInFolderCommand.Execute(null);
                break;
            case Key.Return:
                Model.ChooseCommand.Execute(null);
                Box.CaretIndex = Box.Text.Length;
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void OnChoose(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SearchHit hit) Model.ChooseCommand.Execute(hit);
        e.Handled = true;
    }
}
