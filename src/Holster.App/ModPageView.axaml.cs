using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Holster.Ui;

sealed partial class ModPageView : UserControl
{
    public ModPageView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnBoxKey, RoutingStrategies.Tunnel);
        // After the binding has taken it. A refused text changes nothing there, so the binding leaves it in the box.
        AddHandler(LostFocusEvent, (_, e) => { if (e.Source is TextBox { DataContext: SettingModel } box) Dispatcher.UIThread.Post(() => Restore(box)); });
    }

    static void Restore(TextBox box)
    {
        if (box.DataContext is SettingModel s && box.Text != s.Entry) box.SetCurrentValue(TextBox.TextProperty, s.Entry);
    }

    /// <summary>Enter takes what was typed, Escape puts the old value back.</summary>
    static void OnBoxKey(object? sender, KeyEventArgs e)
    {
        if (e.Source is not TextBox { DataContext: SettingModel setting } box) return;
        if (e.Key == Key.Enter) setting.Entry = box.Text ?? "";
        else if (e.Key != Key.Escape || box.Text == setting.Entry) return;
        Restore(box);
        box.SelectAll();
        e.Handled = true;
    }

    void OnOpenFile(object? sender, RoutedEventArgs e)
    {
        // Notepad, since Windows has no program for .cfg files by itself.
        if (DataContext is ModPage { FilePath: { } file }) Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { file } })?.Dispose();
    }
}
