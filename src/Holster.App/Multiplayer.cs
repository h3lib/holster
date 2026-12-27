using System.Collections.ObjectModel;

namespace Holster.Ui;

/// <summary>What multiplayer needs from this PC. Tests put something else here.</summary>
sealed record Machine(Func<IReadOnlyList<OwnAddress>> Addresses, Func<int, bool> PortIsOpen, Func<int, bool?> FirewallAllows,
    Func<int, Task<bool>> OpenFirewall, Action<GameCopy> Start)
{
    public static Machine Real { get; } = new(Hosting.Addresses, Hosting.PortIsOpen, p => Hosting.FirewallAllows(Venture.Runtime, p),
        p => Hosting.OpenFirewall(Venture.Runtime, p), Venture.Start);
}

sealed record AddressModel(string Text, string Reach)
{
    public string CopyName => $"Copy {Text}";
}

/// <summary>The top of H3MP2's page: host a game, join one or play alone, and how that is going.</summary>
sealed class Multiplayer : Observable
{
    readonly Machine _machine;
    readonly string _ventureRoot;
    readonly Action<string?> _notice;
    readonly Func<bool> _gameRuns;
    readonly Action _changed;
    SettingModel? _mode, _address, _port;
    SessionStatus? _session;
    bool _portIsOpen, _opening;
    bool? _firewall;
    string? _entry;

    public Multiplayer(Machine machine, string ventureRoot, Func<bool> gameRuns, GameCopy? game, Action<string?> notice, Action changed)
    {
        (_machine, _ventureRoot, _gameRuns, _notice, _changed) = (machine, ventureRoot, gameRuns, notice, changed);
        CanStart = game != null;
        StartGame = new Command(async () =>
        {
            _notice(null);
            try { await Task.Run(() => _machine.Start(game!)); }
            catch (Exception e) when (e is ModException or System.ComponentModel.Win32Exception) { _notice(e.Message); }
        });
        LetIn = new Command(async () =>
        {
            if (_opening) return;
            _opening = true;
            try { if (!await _machine.OpenFirewall(PortNumber)) _notice("Windows Firewall wasn’t changed."); }
            finally { _opening = false; }
            await Poll();
        });
        Join = new Command(TakeAddress);
    }

    public Command StartGame { get; }
    public Command LetIn { get; }
    public Command Join { get; }
    public bool CanStart { get; }
    public ObservableCollection<AddressModel> Addresses { get; } = [];
    public SettingModel? Port { get => _port; private set => Set(ref _port, value); }

    int PortNumber => int.TryParse(_port?.Setting.Value, out var p) ? p : 7777;

    static readonly string[] Modes = ["host", "join", "off"];
    public int Mode
    {
        get => Math.Max(0, Array.IndexOf(Modes, _mode?.Setting.Value ?? "join"));
        set { if (value >= 0 && value != Mode && _mode != null) _mode.Choice = _mode.Options.First(o => o.Value == Modes[value]); }
    }
    public bool Hosts => Mode == 0;
    public bool Joins => Mode == 1;
    public bool ShowsStart => CanStart && !_gameRuns();
    public bool AsksFirewall => Hosts && _firewall == false;
    public bool NoAddress => Hosts && Addresses.Count == 0;

    /// <summary>The address to join. A port may be behind it.</summary>
    public string Entry
    {
        get => _entry ?? (_address?.Setting.Value + (PortNumber == 7777 ? "" : $":{PortNumber}"));
        set => Set(ref _entry, value);
    }

    public (string Title, string Subtitle) Headline()
    {
        if (Mode == 2) return ("Playing alone", "H3MP2 stays quiet until you host or join.");
        var running = _gameRuns();
        var others = _session is { Connected: true, Others.Count: > 0 } s ? string.Join(", ", s.Others) : null;
        if (Hosts)
            return !running ? ("Your game will be the server", "It starts with the game and stops when you close it.")
                : !_portIsOpen ? ("The server isn’t up yet", "It starts when you are in the game. If the game is loading, give it a moment.")
                : (others != null ? $"Playing with {others}" : _session is { Connected: true, Players: 1 } ? "Your server is up, nobody joined yet" : "Your server is up", "It stops when you close the game.");
        return !running ? ("Your game will join a server", "It connects by itself when you are in the game, and again if the connection drops.")
            : _session == null ? ("Joining a server", "Your game shows whether it is connected.")
            : _session.Connected ? (others != null ? $"Playing with {others}" : "Connected, nobody else is there", "The host’s rules count while you are there.")
            : ("Not connected", "The game keeps trying. Is the other server up, and the address right?");
    }

    /// <summary>The settings this card shows instead of the list below it.</summary>
    public void Take(IReadOnlyList<SettingModel> connection)
    {
        SettingModel? Of(string key) => connection.FirstOrDefault(s => s.Setting.Key == key);
        foreach (var old in new[] { _mode, _address, _port }.OfType<SettingModel>()) old.PropertyChanged -= OnSetting;
        (_mode, _address) = (Of("mode"), Of("ip"));
        Port = Of("port");
        foreach (var s in new[] { _mode, _address, _port }.OfType<SettingModel>()) s.PropertyChanged += OnSetting;
        OnSetting(null, null!);
    }

    async void OnSetting(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        _entry = null;
        Raise("");
        ShowAddresses(Addresses.Select(a => new OwnAddress(a.Text.Split(':')[0], a.Reach)).ToList());
        _changed();
        await Poll();
    }

    void TakeAddress()
    {
        if (_address == null || _port == null || _entry == null) return;
        if (Hosting.Parse(_entry) is not { } to)
        {
            _notice(_entry.Trim().StartsWith("H3-", StringComparison.OrdinalIgnoreCase)
                ? "That is a code of H3VR2 Mod Manager, which only it can read. Ask your friend for the address instead."
                : $"“{_entry}” isn’t an address. It looks like 100.64.0.1, or 100.64.0.1:7777 with a port.");
            return;
        }
        _notice(null);
        var (address, port) = (_address, _port);
        // A friend who names no port means the usual one.
        address.Entry = to.Address;
        port.Entry = $"{to.Port ?? 7777}";
        _entry = null;
        Raise(nameof(Entry));
    }

    /// <summary>Looks how it is going. The window asks every two seconds while the page is open.</summary>
    public async Task Poll()
    {
        var (port, hosts, runs) = (PortNumber, Hosts, _gameRuns());
        var (addresses, open, firewall, session) = await Task.Run(() =>
            (hosts ? _machine.Addresses() : [], runs && hosts && _machine.PortIsOpen(port), hosts ? _machine.FirewallAllows(port) : null, runs ? H3mp2Log.Read(_ventureRoot) : null));
        if (port != PortNumber || hosts != Hosts) return;   // changed meanwhile, so another look is on its way
        (_portIsOpen, _firewall, _session) = (open, firewall, session);
        ShowAddresses(addresses);
        foreach (var name in new[] { nameof(ShowsStart), nameof(AsksFirewall), nameof(NoAddress) }) Raise(name);
        _changed();
    }

    void ShowAddresses(IReadOnlyList<OwnAddress> now)
    {
        var shown = now.Select(a => new AddressModel(PortNumber == 7777 ? a.Address : $"{a.Address}:{PortNumber}", a.Reach)).ToList();
        if (shown.SequenceEqual(Addresses)) return;   // so that a button keeps the keyboard
        Addresses.Clear();
        foreach (var a in shown) Addresses.Add(a);
    }
}
