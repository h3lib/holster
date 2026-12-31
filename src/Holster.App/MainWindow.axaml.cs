using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Holster.Ui;

sealed partial class MainWindow : Window
{
    readonly MainModel _model;
    readonly DispatcherTimer _gameCheck = new() { Interval = TimeSpan.FromSeconds(2) };
    bool _started;

    public MainWindow(MainModel model)
    {
        InitializeComponent();
        DataContext = _model = model;
        MinimizeButton.Click += (_, _) => WindowState = WindowState.Minimized;
        MaximizeButton.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        CloseButton.Click += (_, _) => Close();

        model.CloseWindow = Close;
        PlaceList.Tapped += (_, e) => { if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) != null) _model.OnSettings = false; };

        // The menu is about the selected copy, so a click beside them opens none.
        PlaceList.AddHandler(ContextRequestedEvent, (_, e) =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is PlaceModel place) _model.Selected = place;
            else e.Handled = true;
        }, RoutingStrategies.Tunnel);

        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = _model.CanChange && Dropped(e).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
            ShowDropHint(e.DragEffects == DragDropEffects.Copy);
        });
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => ShowDropHint(false));
        AddHandler(DragDrop.DropEvent, (_, e) => { ShowDropHint(false); _ = _model.Add(Dropped(e)); });

        ToastBox.PointerEntered += (_, _) => _model.HoldToast(true);
        ToastBox.PointerExited += (_, _) => _model.HoldToast(false);

        _model.PropertyChanged += (_, e) =>
        {
            // A question starts on the answer that changes nothing.
            if (e.PropertyName == nameof(MainModel.Question) && _model.Question != null)
                Dispatcher.UIThread.Post(() => CancelButton.Focus(NavigationMethod.Tab));
            if (e.PropertyName is nameof(MainModel.Page) or nameof(MainModel.Tab) or nameof(MainModel.Selected)) Scroller.Offset = default;
        };
        _model.Preferences.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SettingsPage.OnNews)) SettingsScroller.ScrollToHome(); };
        _gameCheck.Tick += (_, _) => _model.CheckGame();
        Opened += async (_, _) => { await _model.Start(); _started = true; _gameCheck.Start(); };
        // Something else may have changed the mods while the user was away.
        Activated += (_, _) => { if (_started) _ = _model.Reload(); };
        Closing += (_, _) => { FocusManager?.Focus(null); _model.Page?.Settle(); };
        Closed += (_, _) => _gameCheck.Stop();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _model.Question != null) _model.Question.Cancel.Execute(null);
        else if (e is { Key: Key.Z, KeyModifiers: KeyModifiers.Control } && _model.Question == null && !_model.OnSettings) _model.UndoLast.Execute(null);
        else if (e.Key == Key.Escape && _model.OnSettings) _model.CloseSettings.Execute(null);
        else if (e.Key == Key.Escape && _model.HasBack) _model.Back.Execute(null);
        else { base.OnKeyDown(e); return; }
        e.Handled = true;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != WindowStateProperty || MaximizeIcon == null) return;
        var full = WindowState == WindowState.Maximized;
        MaximizeIcon.Data = Geometry.Parse(full ? "M0.5,2.5 H7.5 V9.5 H0.5 Z M2.5,2.5 V0.5 H9.5 V7.5 H7.5" : "M0.5,0.5 H9.5 V9.5 H0.5 Z");
        AutomationProperties.SetName(MaximizeButton, full ? "Restore" : "Maximize");
    }

    static List<string> Dropped(DragEventArgs e) =>
        (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>()
            .Where(f => f.EndsWith(".qmod", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToList();

    void ShowDropHint(bool on) => DropHint.IsVisible = on;

    async void OnAdd(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add mods",
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Mods (.qmod) and H3Lib for RETUBED (.zip)") { Patterns = ["*.qmod", "*.zip"] }],
        });
        await _model.Add(files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList());
    }

    async void OnPickFolder(object? sender, RoutedEventArgs e)
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "The folder Venture installs games in, or the one of RETUBED" });
        if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } folder) await _model.PickLibrary(folder);
    }
}
