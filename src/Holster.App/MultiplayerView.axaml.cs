using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace Holster.Ui;

sealed partial class MultiplayerView : UserControl
{
    public MultiplayerView()
    {
        InitializeComponent();
        AddressBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || DataContext is not Multiplayer m) return;
            m.Join.Execute(null);
            e.Handled = true;
        };
    }

    async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: AddressModel a } button || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        await clipboard.SetTextAsync(a.Text);
        button.Content = "Copied";
        await Task.Delay(1500);
        button.Content = "Copy";
    }
}
