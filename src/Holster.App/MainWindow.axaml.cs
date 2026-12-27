using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Holster.Ui;

sealed partial class MainWindow : Window
{
    readonly MainModel _model;
    readonly DispatcherTimer _gameCheck = new() { Interval = TimeSpan.FromSeconds(2) };
    bool _started;

    public MainWindow(MainModel model)
    {
        InitializeComponent();
        DarkTitleBar();
        DataContext = _model = model;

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
        };
        _gameCheck.Tick += (_, _) => _model.CheckGame();
        Opened += async (_, _) => { await _model.Start(); _started = true; _gameCheck.Start(); };
        // Something else may have changed the mods while the user was away.
        Activated += (_, _) => { if (_started) _ = _model.Reload(); };
        Closed += (_, _) => _gameCheck.Stop();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _model.Question != null) _model.Question.Cancel.Execute(null);
        else if (e is { Key: Key.Z, KeyModifiers: KeyModifiers.Control } && _model.Question == null) _model.UndoLast.Execute(null);
        else { base.OnKeyDown(e); return; }
        e.Handled = true;
    }

    /// <summary>Windows 10 leaves the title bar of a dark window white.</summary>
    void DarkTitleBar()
    {
        if (!OperatingSystem.IsWindows() || TryGetPlatformHandle() is not { HandleDescriptor: "HWND" } window) return;
        var on = 1;
        _ = DwmSetWindowAttribute(window.Handle, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref on, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    static List<string> Dropped(DragEventArgs e) =>
        (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>()
            .Where(f => f.EndsWith(".qmod", StringComparison.OrdinalIgnoreCase)).ToList();

    void ShowDropHint(bool on) => DropHint.IsVisible = on;

    async void OnAdd(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add mods",
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Mods (.qmod)") { Patterns = ["*.qmod"] }],
        });
        await _model.Add(files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList());
    }

    async void OnPickFolder(object? sender, RoutedEventArgs e)
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "The folder Venture installs games in" });
        if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } folder) await _model.PickLibrary(folder);
    }
}
