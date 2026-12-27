# Holster

An open source mod manager for H3VR2 on PC, played through Venture. MIT licence. Not affiliated with the game's developers or Venture.

**So far there is only the core and a command line.** It doesn't have a window yet, and it can't put the mod loader into the game.

## What it does

- Finds every copy of the game and keeps them apart: each version, whether it has the mod loader, and its own mods.
- Installs and updates `.qmod` files, and switches mods on and off or removes them. Settings files stay.
- Undoes any of the last 20 changes, one after the other. A change that a power cut or a file in use interrupts is taken back whole.
- Refuses mods for other games, mods that overwrite another mod's files, and files that aren't arm64 libraries. Warns about another
  game version and missing dependencies.
- Changes nothing while the game runs. Sends nothing anywhere.

## Use

```powershell
dotnet run --project src/Holster.Cli -- list
dotnet run --project src/Holster.Cli -- install mymod.qmod --data com.rustltd.h3vr2@200596-29264862279860745
dotnet run --project src/Holster.Cli -- undo --data com.rustltd.h3vr2@200596-29264862279860745
```

`--data` is needed only if there is more than one data folder. The tests run with `dotnet test`, on made-up game folders.

## Where things are

| Path | What |
|---|---|
| `src/Holster.Core/Venture.cs` | finds the game's copies and their data; only reads |
| `src/Holster.Core/ModPackage.cs`, `Manifest.cs` | read and check a `.qmod` |
| `src/Holster.Core/ModStore.cs` | the mods in one data folder: list, check, install, switch, remove |
| `src/Holster.Core/History.cs` | changes files all or nothing, and undoes it |
| `src/Holster.Cli` | the command line |

What is known about the folders, seen with Venture 0.2.5 and the H3MP2 loader 0.3.0:

- `<library>\com.rustltd.h3vr2\<version code>-<build id>` is a copy of the game; `plan.json` has its version. The loader is
  `lib/arm64-v8a/libh3mp2loader.so` in the `.apk`.
- `<Venture>\data\users\<account>\com.rustltd.h3vr2@<the copy's folder name>` is its data. One without `@` belongs to no copy we can name.
- In its `external\ModData\com.rustltd.h3vr2`, `Mods\<id>` has the installed files and `Modloader\early_mods`, `mods` and `libs` what the
  loader reads. A mod is on if its files are there. Files of a mod that is off are in `Modloader\off`, as the MODR vendo app does it.
