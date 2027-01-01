> [!WARNING]
> This is in early stages of development. You can and will run into problems.

<center><img width="1277" height="1393" alt="image" src="https://github.com/user-attachments/assets/ea9351ca-a9c4-4649-92e8-30a800b09907" />
</center>


# Aemulus Cross-Platform Mod Manager (Pending namechange to Banana-Peel)
Tekka's [Aemulus Mod Manager](https://github.com/TekkaGB/AemulusModManager) ported to Avalonia and Dotnet 8. For the bulk of the documentation, I recommend you take a peek there, as I will only cover the important bits (for now until the next major refactor).

# Dependencies
## Build
`git clone --recursive https://github.com/alexankitty/AemulusCPMM`

| Needed for | Arch packages |
|---|---|
| Aemulus and most tools | `dotnet-sdk-10.0` |
| rdb_tool (Persona 5 Strikers) | `rust` |
| AWB tools, deceboot (Persona 1) | `gcc g++ make` |
| Windows release from Linux | `mingw-w64-gcc zip`, Rust target `x86_64-pc-windows-gnu` |
| AppImage | `imagemagick wget` |

* `dotnet build src/AemulusModManager.Avalonia` builds everything. `-p:SkipDependencies=true` skips the bundled tools.
* `src/AemulusModManager.Avalonia/publish.sh` makes the release files. Pushing a tag like `v0.5.0` makes a draft release.

## Runtime
Linux: `xdg-utils` for 1-Click Install links, `wine` for packages that only have a `prebuild.bat`.

`AEMULUS_WAYLAND=1` or `0` turns the native Wayland window on or off. It's on for Hyprland.

Windows: A not broken OS, idk.

Game discs can be `.iso` or `.chd` files.


# Bug Testing
Welcome partner, you're in for a wild ride of testing this software. I don't have the time and energy to test every single use-case so I am counting on you to report issues to me along with the steps to reproduce them so I can take a look and get it fixed. 

# Updating mods
Refresh checks every mod with a GameBanana or GitHub link. Right-click and `Check For Updates` checks one, skipped updates included.

* The old version stays as a turned off copy, unless `Delete Old Versions` is ticked.
* Adding a mod with the same `<id>` as an installed one asks to replace it.

# Moving from Tekka's Aemulus
`Import Tekka's Aemulus` in the config window copies the packages, loadouts, settings and base files of all games. Pick the folder with its `AemulusPackageManager.exe`.

* The old folder isn't changed.
* Installed packages are skipped. A loadout with a used name gets a number.
* A game you've already set up keeps its settings.
* On Linux, game and output folders are found in Wine prefixes and on mounted Windows drives. Set the launchers, cheats and textures again.
* Hidden packages stay hidden, and aren't built.

# Updating from before 0.5.0 on Linux
Reinstall a package when the console says its script is the same as the game's or another package's.

# IRX Plugins
Persona 3 FES can load plugins made for [PS2-IRX-ME](https://github.com/Primogenitor33/ps2-irx-me):

```
MyPackage/
    irxme/
        p3fes/
            myplugin.irx
            myplugin.toml
            plugins.txt     optional: order and arguments
```

| Type | Contents |
|---|---|
| Legacy | No plugins |
| IRX | Plugins |
| IRX + HostFS | Plugins and game files |

* Aemulus downloads the loader and sets it up in PCSX2. Start PCSX2 once before. To install it by hand, drop its zips in.
* `No IRX Patch Present`: the loader is missing, and the package isn't built.
* Mods are built next to the ISO. Your own files there are kept, or backed up in `aemulus/backup`.
* `<replaces>author.oldpackage, https://gamebanana.com/mods/1</replaces>` in `Package.xml` names older mods that do the same.
* `irxme/p3fes/movies` with a `movie_layer.json` adds a Vulkan layer to PCSX2. It needs the Vulkan renderer and doesn't work in a Flatpak.

## Settings of IRX mods
Right-click and `Configure` changes the `.toml` files in `irxme/p3fes`. Updates keep your settings, and so do edits next to the ISO.

A `Settings.xml` beside `Package.xml` gives them better names:

```xml
<Settings>
  <File path="mymod.toml">
    <Setting key="sound.language" name="Language">
      <Choice value="english" name="English" />
      <Choice value="japanese" name="Japanese" />
      <When package="author.undub, https://gamebanana.com/mods/1" value="japanese" />
    </Setting>
    <Group name="Advanced">
      <Setting key="sound.volume" name="Volume" help="In percent" min="0" max="100" step="5" />
    </Group>
  </File>
  <Plugin path="myplugin.irx">
    <Setting option="-border" name="Black border" />
  </Plugin>
</Settings>
```

* `key` is the table and name in the `.toml`, `option` an argument in `plugins.txt`.
* A `Setting` in a `Plugin` without `option` uses its choices' values as arguments.
* `When` sets another default while one of its packages is on. The first match counts, and the player's own choice wins.
* Outside a `Setting`, `When` needs a `key` or `option` itself and adds nothing to `Configure`. An `option` is set to `on` or `off`.

## Building for a PS2
Experimental. Tick `Console Build` in config and pick an empty `PS2 Folder` or the drive itself. Every build has the newest [Neutrino](https://github.com/ps2max32/neutrino).

```
PS2 Folder/
    irxme.elf       start this one, for example in wLaunchELF
    mods/p3fes/     your mods
    neutrino/
```

1. Copy it to the top of the drive or into one folder. On the PS2's own hard disk, use a partition like `+OPL`.
2. Add the game, unless it's a disc or installed on the hard disk. `p3fes.iso` goes next to `irxme.elf`, or to the top of another drive.
3. Start `irxme.elf`, press Square and pick the game's drive.

* Before you copy a newer build, delete everything in `mods/p3fes` except `overlay.vfs`. It holds what mods saved.
* Drives need an MBR. An ISO over 4 GB needs exFAT.
* Textures and the movie overlay only work in PCSX2.
* Mods with a pnach need `Pnach Mods on PS2 IRX`, which comes with Aemulus.
* A PS2 finds up to 1024 files, 7 folders deep, with plain letters only.
* `<platform>pcsx2</platform>` or `<platform>ps2</platform>` in `Package.xml` limits a mod to one of them.

## Building a mod's IRX
Aemulus can build a mod's plugin from source, with the compiler of [PS2-IRX-ME](https://github.com/Primogenitor33/ps2-irx-me):

```xml
<irxSource>source/mymod</irxSource>
```

* It's a folder in the package, a GitHub repository or a folder in one, or a link to a `.zip`, `.7z` or `.rar`.
* `mymod.irx` is built from the folder `mymod`. It has to be C++ for PS2-IRX-ME 0.10.0 or newer.
* `IRX Not Built` and `Incompatible IRX` have a button for it. So does the right-click menu, and `Use Original IRX` undoes it.
* A zip of a plugin's repository works without a `Package.xml`.
* Headers from outside that folder have to be in the package or repository too.
* The licences of its compiler are in `Dependencies/ps2-irx-me/compiler`.

# Mods that need other mods
In `Package.xml`, for any game:

```xml
<depends>
  <package id="author.moviepack" name="Movie Pack" link="https://gamebanana.com/mods/1" version="1.2" />
</depends>
<optdepends>
  <package id="author.biggerfont" name="Bigger Font">Letters that are easier to read</package>
</optdepends>
<conflicts>
  <package id="author.oldwidescreen" name="Old Widescreen Fix" link="https://gamebanana.com/mods/2">Both change the picture's width</package>
  <package id="author.songs" name="More Songs" file="cheats/94A82AAA_OldPatch.pnach">Its old patch</package>
  <package file="cheats/94A82AAA_OldMenu.pnach" fix="disable">The old menu patch</package>
</conflicts>
```

* `id` or `link` finds the mod. Separate several with commas.
* `version` is the lowest one that works.
* Aemulus offers to install or turn on needed mods from GameBanana or GitHub.
* `file` limits a conflict to one file or folder of the other mod. Without `id` and `link`, it counts for every mod that has it.
* `fix` is what Aemulus offers for that file: `remove` leaves it out of builds (default), `disable` turns the mod off, `none` ignores it.
* `Use Left Out Files` in the right-click menu brings a left out file back.

Cheats and patches in PCSX2 that the mod is incompatible with (Persona 3 FES):

```xml
<incompatibleCheats>
  <cheat>94A82AAA_OldWidescreen.pnach</cheat>
  <cheat>Widescreen 16:9</cheat>
</incompatibleCheats>
```

* It's the name of a pnach file, or the name of a cheat or patch in PCSX2.
* Aemulus offers to remove the file or turn the cheat off. Removed files go to a backup folder, shown in the log.

# PCSX2 (Persona 3 FES)
| Folder in a package | Goes to | Turned on in PCSX2 |
|---|---|---|
| `cheats` | Cheats | Enable Cheats and the file's cheats |
| `patches`, `cheats_ws` | Patches | The file's patches, Aspect Ratio on Auto |
| `texture_override` | `textures/SLUS-21621/replacements` | Nothing. Turn on Load Textures yourself |

* File names start with the game's CRC, like `94A82AAA.MyPatch.pnach`.
* It's set for this game only, and undone by a build without the package.
* On Windows, the movie overlay doesn't work when PCSX2 runs as administrator.

# Installation
I don't want to deal with packaging, so if you want to run an AUR package or something let me know.

You can download a windows or linux build from [Releases](https://github.com/alexankitty/AemulusCPMM/releases)

Linux builds are in both binary and appimage format

# Long Term
* Create a plugin system to support games arbitrarily???