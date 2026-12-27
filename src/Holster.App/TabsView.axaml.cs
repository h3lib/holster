using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace Holster.Ui;

sealed partial class TabsView : UserControl
{
    public TabsView()
    {
        InitializeComponent();
        NameBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            Model.SaveProfile.Execute(null);
            e.Handled = true;
        };
    }

    MainModel Model => (MainModel)DataContext!;

    async void OnLogs(object? sender, RoutedEventArgs e)
    {
        var file = await TopLevel.GetTopLevel(this)!.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save logs",
            SuggestedFileName = $"h3vr2-logs-{DateTime.Now:yyyy-MM-dd-HHmm}.zip",
            DefaultExtension = "zip",
        });
        if (file?.TryGetLocalPath() is { } path) await Model.CollectLogs(path);
    }

    void OnModFolder(object? sender, RoutedEventArgs e) => Show(Model.Selected?.Data?.ModData);
    void OnOwnFolder(object? sender, RoutedEventArgs e) => Show(Model.OwnFolder);

    void Show(string? folder)
    {
        if (Directory.Exists(folder)) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder } })?.Dispose();
        else Model.Notice = "That folder doesn’t exist yet.";
    }
}
