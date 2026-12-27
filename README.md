# Holster

An open source mod manager for H3VR2 on PC, played through Venture. MIT licence. Not affiliated with the game's developers or Venture.

**It can't put the mod loader into the game yet.** A copy of the game that already has one is needed.

## What it does

- Finds every copy of the game and keeps them apart: each version, whether it has the mod loader, and its own mods.
- Installs and updates `.qmod` files, and switches mods on and off or removes them. Settings files stay.
- Undoes any of the last 20 changes, one after the other. A change that a power cut or a file in use interrupts is taken back whole.
- Refuses mods for other games, mods that overwrite another mod's files, and files that aren't arm64 libraries. Warns about another
  game version and missing dependencies.
- Changes nothing while the game runs. Sends nothing anywhere.

## Use

Start `Holster.exe`. Pick a copy of the game on the left. Add mods with the button or drop `.qmod` files into the window; Ctrl+Z undoes.

To build it (needs the .NET 10 SDK and Visual Studio's C++ build tools), into the folder `out`:

```powershell
dotnet publish src/Holster.App -c Release -r win-x64 -o out
```

`Holster.exe --venture <folder>` works on a copy of Venture's data folder. There is a command line too:

```powershell
dotnet run --project src/Holster.Cli -- list
dotnet run --project src/Holster.Cli -- install mymod.qmod --data com.rustltd.h3vr2@200596-29264862279860745
dotnet run --project src/Holster.Cli -- undo --data com.rustltd.h3vr2@200596-29264862279860745
```

`--data` is needed only if there is more than one data folder. The tests run with `dotnet test`, on made-up game folders. They also
click through the real window without a screen; with `HOLSTER_SHOTS` set to a folder, they put pictures of it there.

## Where things are

| Path | What |
|---|---|
| `src/Holster.Core/Venture.cs` | finds the game's copies and their data; only reads |
| `src/Holster.Core/ModPackage.cs`, `Manifest.cs` | read and check a `.qmod` |
| `src/Holster.Core/ModStore.cs` | the mods in one data folder: list, check, install, switch, remove |
| `src/Holster.Core/History.cs` | changes files all or nothing, and undoes it |
| `src/Holster.App/MainModel.cs` | what the window shows and does |
| `src/Holster.App/MainWindow.axaml`, `Style.axaml` | how it looks (Avalonia) |
| `src/Holster.Cli` | the command line |

What is known about the folders, seen with Venture 0.2.5 and the H3MP2 loader 0.3.0:

- `<library>\com.rustltd.h3vr2\<version code>-<build id>` is a copy of the game; `plan.json` has its version. The loader is
  `lib/arm64-v8a/libh3mp2loader.so` in the `.apk`.
- `<Venture>\data\users\<account>\com.rustltd.h3vr2@<the copy's folder name>` is its data. One without `@` belongs to no copy we can name.
- In its `external\ModData\com.rustltd.h3vr2`, `Mods\<id>` has the installed files and `Modloader\early_mods`, `mods` and `libs` what the
  loader reads. A mod is on if its files are there. Files of a mod that is off are in `Modloader\off`, as the MODR vendo app does it.
