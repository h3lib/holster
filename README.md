# Holster

An open source mod manager for H3VR2 on PC. MIT licence. Not affiliated with the game's developers, Venture or RETUBED.

| Game | Support |
|---|---|
| Venture | yes |
| [RETUBED](https://github.com/TimBuckrue/RETUBED) | new, see [below](#retubed) |
| The official PC version | planned, once it is out |

The mod loader is for Venture and is new. On Meta's simulator with Venture 0.2.5 it has run in H3VR2 20261221A with eight mods, alone and together, among them
H3MP2 1.0.1 and Cursed 1.5.0: all start and reach the hub. Hosting with H3MP2 1.0.1 was switched on, off and to another port in the
running game, and a player on another PC joined. Not tried yet: a real session, joining through Holster, H3MP2 1.2.0, mods in `libs` and `mods`,
and a real headset.

![The mods of one copy of the game, each with a switch](docs/mods.png)

## What it does

- Finds every copy of the game and keeps them apart: each version, whether it has the mod loader, and its own mods.
- Puts its own small mod loader into a copy of the game, and takes it out again: the file is then exactly the one Venture downloaded.
- Installs and updates `.qmod` files, and switches mods on and off or removes them. Settings files and what a mod saved itself stay.
- Undoes up to 20 changes, one after the other. A change that a power cut or a file in use interrupts is taken back whole.
- Refuses mods for other games, mods that overwrite another mod's files, and files that aren't arm64 libraries. Warns about another
  game version and missing dependencies.
- Changes the settings of every mod that has a `.cfg` file, also while the game runs. Only the value is replaced.
- Has a page for H3MP2: host in your own game, join a friend's address or play alone, also while the game runs. It shows your
  addresses, whether the server is up and who is there, and has all settings of the mod. Can add the Windows Firewall rule.
- Starts the game and quits it. For RETUBED it opens its window, where you press Play. The game stays open when you close Holster.
- Shows what it is doing and how far it is, such as when it copies a big mod.
- Updates itself, under Settings. "What's new" there shows what changed in each version.
- Goes back to earlier versions: up to 6 builds of each mod are kept.
- Keeps those old copies to about 2 GB for each copy of the game. The oldest go first, and the History tab can clear them.
- Profiles keep which mods are on and all their settings.
- Backs up your saves when it starts and after you play, if they changed, and restores them.
- Puts the logs into one zip for a mod's author, without the names, addresses and account numbers it can recognise.
- Changes no mods or saves while the game runs.
- Asks GitHub for a newer version when it starts. Sends nothing about you or your mods. Settings has a switch for it.

| Settings of a mod | Multiplayer with H3MP2 |
|---|---|
| ![The settings of Cursed, as switches](docs/settings.png) | ![Joining a server by its address](docs/multiplayer.png) |

## Install

Download `Holster-<version>-setup.exe` from the [releases](https://github.com/h3lib/holster/releases) and run it. It installs for you alone, so it
needs no administrator. It isn't signed, so Windows may warn about it: "More info", then "Run anyway". A newer one installs over the old one.
From 0.4.0 on, Holster can do that itself: Settings, then "Update now". It checks the download against the hash GitHub gives.
The `.zip` there is the same program without an installer. It only tells you about a newer version.

Uninstalling, in Windows' settings, leaves your mods, the mod loader in the game, and Holster's save backups and profiles in
`%LOCALAPPDATA%\Holster`. To take the loader out as well, do that first, under Help.

## Use

Pick a copy of the game on the left. Its icon says whether it is Venture’s or RETUBED. Right-click one to start it, open its folders, back up its saves, or add and
take out the mod loader. "Remove from Holster" there only takes it off the list: its files stay, and Settings can add it back.
If one is missing, use "Add a game folder". Add mods with the button or drop `.qmod` files into the window; Ctrl+Z undoes.

### RETUBED

Holster finds RETUBED when it is open. You can also pick its folder.

1. Turn mods on on RETUBED's Mods page.
2. Get `H3Lib-H3Lib-<version>.zip` from the [H3Lib releases](https://github.com/h3lib/h3lib/releases) and add it in Holster.
3. Add `.qmod` mods.

What works there:

- Mods that use the shared H3Lib. Holster says so if a mod only works in the Quest version.
- Switching, removing, undo, settings, profiles, save backups and logs.

What doesn't:

- The H3MP2 page.
- Other BepInEx mods. Use RETUBED's own Mods page for those. Holster doesn't touch them.

Tried with RETUBED 0.3.4 on Meta's simulator:

- Holster updated H3Lib to 0.16.0.
- The game started. H3Lib loaded, and so did TUNR, a mod for tuning guns.
- TUNR changed a gun and put it back to normal.

Not tried yet: a real headset.

### Building it

To build it (needs the .NET 10 SDK and Visual Studio's C++ build tools), into the folder `out`:

```powershell
dotnet publish src/Holster.App -c Release -r win-x64 -o out
```

`installer\build.ps1` builds the installer too, into `out\setup`. It fetches Inno Setup as a NuGet package.

`Holster.exe --venture <folder>` works on a copy of Venture's data folder. There is a command line too (`--retubed <folder>` for RETUBED):

```powershell
dotnet run --project src/Holster.Cli -- list
dotnet run --project src/Holster.Cli -- install mymod.qmod --data com.rustltd.h3vr2@200596-29264862279860745
dotnet run --project src/Holster.Cli -- undo --data com.rustltd.h3vr2@200596-29264862279860745
```

`--data` is needed only if there is more than one data folder. The tests run with `dotnet test`, on made-up game folders. They also
click through the real window without a screen; with `HOLSTER_SHOTS` set to a folder, they put pictures of it there.

## The mod loader

[`loader/loader.c`](loader/loader.c) is written for Holster and has the same licence. It loads mods made for Scotland2 that need nothing from
Scotland2 itself, as all the known ones for H3VR2 are: `setup()` before the game starts, `load()` and `late_load()` just before its first
script. What it did is in `external-data\files\holster\holster-loader.log` in the game's data; the last line names the mod if one crashes.

In the `.apk` it is `libmain.so`, and the game's own is beside it as `libmain_original.so`. The signature no longer fits the file, which Venture
0.2.5 accepts; a real headset wouldn't. A copy with the loader of H3VR2 Mod Manager is left as it is, as its mods load already.

`loader\build.ps1 -Ndk <folder>` builds it, needed only after changing it: the built file is in the repository.

## Settings for mod authors

Any `key=value` line in `<mod id>.cfg` gets a control, and a comment after it helps:

| Line | Control |
|---|---|
| `any_clip=1`, `on`, `true`, `yes` | a switch |
| `recoil=100   # percent (0-300)` | a slider |
| `rpm=0   # 0 = no limit, else (120-1200)` | a number, 0 or in the range |
| `snap=2   # 2 = all, 1 = some, 0 = none` | a choice |
| `name=Tom` | a text box |

## Where things are

| Path | What |
|---|---|
| `src/Holster.Core/Venture.cs` | finds the game's copies and their data; only reads |
| `src/Holster.Core/Retubed.cs`, `RetubedStore.cs` | the same for RETUBED, and the mods in it |
| `src/Holster.Core/GameFile.cs`, `loader/` | the mod loader, and how it gets into the game's file |
| `src/Holster.Core/ModPackage.cs`, `Manifest.cs` | read and check a `.qmod` |
| `src/Holster.Core/ModStore.cs` | the mods in one data folder: list, check, install, switch, remove |
| `src/Holster.Core/History.cs` | changes files all or nothing, and undoes it |
| `src/Holster.Core/SettingsFile.cs`, `Setting.cs` | read and write `.cfg` files, and work out what each line can be set to |
| `src/Holster.Core/Hosting.cs`, `H3mp2Log.cs` | addresses, port and firewall for hosting; who is in the session, from the game's log |
| `src/Holster.Core/KnownSettings.cs` | better words for the settings of H3MP2 and Cursed; the place to add another mod |
| `src/Holster.Core/Versions.cs`, `Profiles.cs`, `SaveBackups.cs`, `LogFile.cs` | what their names say |
| `src/Holster.App/MainModel.cs`, `ModPage.cs` | what the window shows and does |
| `src/Holster.App/ProgramIcon.cs` | reads the icons of Venture and RETUBED from their programs |
| `src/Holster.App/*.axaml` | how it looks (Avalonia); the controls are in `Style.axaml` |
| `src/Holster.Core/Programs.cs` | starts the game apart from Holster, and quits it |
| `src/Holster.Core/Updates.cs`, `src/Holster.App/SettingsPage.cs` | finds and gets a newer Holster; the settings page |
| `src/Holster.Core/Notes.cs` | reads the changelog from the release notes. It leaves out "Install", "Tested", "Not tried yet" and the hashes |
| `src/Holster.Core/Steps.cs` | how long work tells the window what it is doing |
| `src/Holster.Cli` | the command line |
| `installer/` | the installer, and the licences of the libraries in it |

The server is H3MP2's own (`mode=host` in `h3mp2.cfg`), so it runs as long as the game does. The one in H3VR2 Mod Manager, which runs without
the game, is part of that closed program, and so are its invite codes. A router's port isn't opened: use a virtual network or forward it.
The firewall rule is called "H3VR2 multiplayer (Holster)", should you want to remove it.

What is known about the folders, seen with Venture 0.2.5 and the H3MP2 loader 0.3.0:

- `<library>\com.rustltd.h3vr2\<version code>-<build id>` is a copy of the game; `plan.json` has its version, and the size of the
  `.apk`: with another size Venture takes it for a download that isn't finished. H3VR2 Mod Manager's loader is `lib/arm64-v8a/libh3mp2loader.so`.
- `<Venture>\data\users\<account>\com.rustltd.h3vr2@<the copy's folder name>` is its data. One without `@` belongs to no copy we can name.
- In its `external\ModData\com.rustltd.h3vr2`, `Mods\<id>` has the installed files and `Modloader\early_mods`, `mods` and `libs` what the
  loader reads. A mod is on if its files are there. Files of a mod that is off are in `Modloader\off`, as the MODR vendo app does it.

And with RETUBED 0.3.4, below its `recompdata\mods\BepInEx`:

- `plugins` has the mods that are on. A `.qmod` may be anywhere in it. H3Lib is the folder with `H3Lib.PC.dll`.
- `disabled\<name>\plugins` has plugins that are off. RETUBED's Mods page uses it, so Holster puts H3Lib there too.
- `holster\off` has the `.qmod` files that are off.
- `config\H3Lib` has the settings of H3Lib and its mods.
- The saves are in `%USERPROFILE%\AppData\LocalLow\RETUBED\RETUBED`, the same for every copy of RETUBED.
