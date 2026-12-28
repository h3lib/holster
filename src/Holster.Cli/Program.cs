using Holster;

// The core without a window: for trying it out and for scripts.
const string usage = """
    holster list                      every copy of the game and its mods
    holster install <file>            install or update a mod
    holster on|off|remove <mod id>
    holster loader add|remove <copy>  put the mod loader into a copy of the game, or take it out
    holster undo                      take back the last change
    holster history

    --data <name>   which data folder, as "holster list" shows it; needed if there is more than one
    --venture <folder>   Venture's data, if it isn't in the usual place
    --retubed <folder>   where RETUBED is; one that is open is found without it
    """;

var words = new List<string>();
string? dataName = null;
var root = Venture.DefaultRoot;
var retubed = Retubed.Open().ToList();
for (var i = 0; i < args.Length; i++)
{
    if (args[i] is "--data" or "--venture" or "--retubed")
    {
        if (i + 1 == args.Length) return Fail($"{args[i]} needs a value.");
        if (args[i] == "--data") dataName = args[++i];
        else if (args[i] == "--venture") root = args[++i];
        else if (Retubed.FolderOf(args[++i]) is { } folder) retubed.Add(folder);
        else return Fail($"RETUBED isn't in {args[i]}.");
    }
    else words.Add(args[i]);
}

try
{
    var found = Retubed.AddTo(Venture.Find(root), retubed);
    switch (words)
    {
        case ["list"]:
            List(found);
            return 0;
        case ["install", var file]:
            var package = ModPackage.Read(file);
            var (store, game) = Open(found);
            var findings = store.Check(package, game is { Platform: Platform.Venture } ? game.Version : null);
            foreach (var f in findings) Console.WriteLine((f.Blocks ? "Can't install: " : "Note: ") + f.Text);
            return findings.Any(f => f.Blocks) ? 1 : Done(store.Install(package));
        case ["on" or "off", var id]:
            return Done(Open(found).Store.SetOn(id, words[0] == "on"));
        case ["remove", var id]:
            var from = Open(found).Store;
            foreach (var m in from.NeededBy(id)) Console.WriteLine($"Note: {m.Manifest!.Title} needs this mod.");
            return Done(from.Remove(id));
        case ["loader", "add" or "remove", var copy]:
            var place = found.Games.FirstOrDefault(g => g.Platform == Platform.Venture && (g.Name == copy || g.Version == copy))
                ?? throw new ModException($"There is no copy {copy}. There are: {string.Join(", ", found.Games.Where(g => g.Platform == Platform.Venture).Select(g => g.Name))}");
            if (words[1] == "add") GameFile.AddLoader(place.Folder); else GameFile.RemoveLoader(place.Folder);
            Console.WriteLine(words[1] == "add" ? "The mod loader is in." : "The game's file is the original again.");
            return 0;
        case ["undo"]:
            Console.WriteLine($"Undone: {Open(found).Store.Undo().What}");
            return 0;
        case ["history"]:
            foreach (var c in Open(found).Store.Changes())
                Console.WriteLine($"{c.Time:yyyy-MM-dd HH:mm}  {c.What}{(c.State == ChangeState.Done ? "" : $" ({c.State.ToString().ToLowerInvariant()})")}");
            return 0;
        default:
            Console.WriteLine(usage);
            return words.Count == 0 ? 0 : 2;
    }
}
catch (ModException e) { return Fail(e.Message); }

(ModStore Store, GameCopy? Game) Open(Found found)
{
    var all = found.Games.SelectMany(g => g.Data).Concat(found.OtherData).ToList();
    var fits = dataName == null ? all : all.Where(d => d.Name == dataName || $"{d.Account}/{d.Name}" == dataName).ToList();
    if (fits.Count == 0) throw new ModException(dataName == null ? "No data of H3VR2 was found. Start the game once." : $"There is no data folder {dataName}.");
    if (fits.Count > 1) throw new ModException("Which one? Add --data with one of: " + string.Join(", ", fits.Select(d => $"{d.Account}/{d.Name}")));
    var store = ModStore.Of(fits[0], ModStore.DefaultHistory(fits[0]));
    if (store.Recover() is { } cutOff) Console.WriteLine($"\"{cutOff}\" was cut off last time and has been taken back.");
    return (store, found.Games.FirstOrDefault(g => g.Data.Contains(fits[0])));
}

static void List(Found found)
{
    foreach (var p in found.Problems) Console.WriteLine("Note: " + p);
    if (found.Games.Count == 0) Console.WriteLine("H3VR2 wasn't found.");
    foreach (var g in found.Games)
    {
        Console.WriteLine($"{g.Title}   {g.Folder}");
        Console.WriteLine(g.Loader switch
        {
            LoaderState.Installed => "  mod loader: installed",
            LoaderState.Outdated => "  mod loader: installed, but Holster has a newer one",
            LoaderState.Other when g.Platform == Platform.Retubed => "  mods are on",
            LoaderState.Off => "  mods are off; turn them on on RETUBED's Mods page",
            LoaderState.Other => "  mod loader: that of H3VR2 Mod Manager",
            LoaderState.Missing => "  mod loader: not installed, so no mods load",
            _ => "  mod loader: can't tell, the game's file can't be read",
        });
        if (g.Data.Count == 0) Console.WriteLine("  no data folder yet");
        foreach (var d in g.Data) Mods(d);
        Console.WriteLine();
    }
    if (found.OtherData.Count == 0) return;
    Console.WriteLine("Data that belongs to none of these copies");
    foreach (var d in found.OtherData) Mods(d);
}

static void Mods(DataFolder d)
{
    Console.WriteLine($"  {(d.Account.Length > 0 ? d.Account + "/" : "")}{d.Name}");
    var list = ModStore.Of(d, ModStore.DefaultHistory(d)).List();
    if (list.Mods.Count == 0) Console.WriteLine("    no mods");
    foreach (var m in list.Mods)
        Console.WriteLine($"    {m.State.ToString().ToLowerInvariant(),-7}{m.Manifest?.Title ?? m.Id} {m.Manifest?.Version}{(m.Problem == null ? "" : $"\n           {m.Problem}{(m.Manifest == null ? "" : $" \"holster on {m.Id}\" repairs it.")}")}");
    foreach (var f in list.LooseFiles) Console.WriteLine($"    loaded, but belongs to no mod: {f}");
}

static int Done(Change? change)
{
    Console.WriteLine(change == null ? "Nothing to change." : $"Done: {change.What}");
    return 0;
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}
