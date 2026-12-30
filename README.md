> [!WARNING]
> This is in early stages of development. You can and will run into problems.

<center><img width="1277" height="1393" alt="image" src="https://github.com/user-attachments/assets/ea9351ca-a9c4-4649-92e8-30a800b09907" />
</center>


# Aemulus Cross-Platform Mod Manager (Pending namechange to Banana-Peel)
Tekka's [Aemulus Mod Manager](https://github.com/TekkaGB/AemulusModManager) ported to Avalonia and Dotnet 8. For the bulk of the documentation, I recommend you take a peek there, as I will only cover the important bits (for now until the next major refactor).

# Dependencies
## Build
Clone with the submodules, because the bundled tools are built from them:

`git clone --recursive https://github.com/alexankitty/AemulusCPMM`

| Needed for | Packages |
|---|---|
| Aemulus, AtlusScriptCompiler, PAKPack, PM1MessageScriptEditor, preappfile, AcbEditor, SPDPatcher | `dotnet-sdk-10.0` |
| rdb_tool (Persona 5 Strikers) | `rust` |
| AWB tools (sound mods), deceboot (Persona 1) | `gcc g++ make` |
| Windows release from Linux | `mingw-w64-gcc zip` and the Rust target `x86_64-pc-windows-gnu` |
| AppImage | `imagemagick wget` |

These are the Arch package names. A newer .NET SDK builds it too, but running your own build still needs `dotnet-runtime-10.0`. Releases bring their own runtime.

`dotnet build src/AemulusModManager.Avalonia` builds everything. Add `-p:SkipDependencies=true` to skip the bundled tools when they are already built.

`src/AemulusModManager.Avalonia/publish.sh` makes the release files. Pushing a tag like `v0.5.0` builds them on GitHub with that version, and puts them in a draft release.

## Runtime
Linux: `xdg-utils` for 1-Click Install links, which most desktops already have. `wine` for packages that only have a `prebuild.bat`, because the build stops without it. A package that also has a `prebuild.sh` uses that instead. `mono` and `7z` are no longer needed.

On Hyprland, Aemulus runs in a native Wayland window, because Hyprland gives other windows what you last copied in place of what you drop. Start it with `AEMULUS_WAYLAND=0` to turn that off, or with `AEMULUS_WAYLAND=1` to use one on any other desktop.

Windows: A not broken OS, idk.


# Bug Testing
Welcome partner, you're in for a wild ride of testing this software. I don't have the time and energy to test every single use-case so I am counting on you to report issues to me along with the steps to reproduce them so I can take a look and get it fixed. 

# Updating mods
The refresh button checks the mods that link to GameBanana or GitHub. To check one, or to get an update you skipped, right-click it and pick `Check For Updates`. Aemulus shows the notes of every version since yours before it asks.

* The new version takes the place of the old one in the list and keeps its tick. The old one stays as a copy that's turned off, unless `Delete Old Versions` is ticked in config.
* Adding a mod with the same `<id>` as an installed one asks to replace it.
* Your version stays as it is when a download breaks off, is damaged or has no package for Aemulus.

# Updating from before 0.5.0 on Linux
Older versions could replace a package's own `.bf` scripts with the game's. That no longer happens, and most of those packages work again after a build. If the console warns that a script is the same as the game's or another package's, reinstall that package.

# IRX Plugins
Persona 3 FES can load plugins made for PS2-IRX-ME. In a package, put them where they go beside the game:

```
MyPackage/
    irxme/
        p3fes/
            myplugin.irx
            myplugin.toml
            plugins.txt
```

* `plugins.txt` is only needed to set the order or give a plugin arguments. Without it, every `.irx` and `.ram` is loaded.
* Libraries another plugin needs are loaded first. When two packages bring the same library, the newer one is used.
* Loose files in the package's top folder, like a readme, aren't copied to the game.
* Changes you make to `.toml` files and to `plugins.txt` beside the game are kept as your settings, also when the mod is updated. Other files you change are left alone.

The `Type` column shows what a package holds:

| Type | Contents |
|---|---|
| Legacy | Only files and patches, which work without the loader |
| IRX | Plugins in `irxme/p3fes` |
| IRX + HostFS | Plugins, and other files that are built like any other package's |

Plugins need the IRX patch from PS2-IRX-ME. Aemulus offers to install it as soon as you have an IRX package. Until it's there, those packages are gray, say "No IRX Patch Present" and aren't built. They keep their tick, and the button in their description installs the patch. Aemulus downloads the newest [PS2-IRX-ME](https://github.com/Primogenitor33/ps2-irx-me/releases) for it, asks when there is a newer one, and also takes its zips when you drop them in. It adds the patch to PCSX2 and turns on Host Filesystem, both for this game only. Patches that write something else to the same memory, like the old HostFS patch, are turned off. Both buttons for it are in the Persona 3 FES config, and removing the loader puts everything back.

A plugin that does the same as an older package can name it in its `Package.xml`, by id or link and separated by commas: `<replaces>author.oldpackage, https://gamebanana.com/mods/1</replaces>`. The list and the build then warn if both are on.

PCSX2 has to be started once before, so its settings exist.

A package can also bring a Vulkan layer that shows movies over the game, in `irxme/p3fes/movies` with a `movie_layer.json`. The build adds it to PCSX2, so it's there however you start PCSX2, and a build without the package takes it out again. It needs the Vulkan renderer and doesn't work in a Flatpak. A layer that other programs refuse by themselves has an `implementation_version` of 2 or higher. With a lower one it's only added to the AppImage set as `PCSX2 Path` in config.

## Settings of IRX mods
Right-click a package and pick `Configure` to change its settings. It shows every setting in the `.toml` files in `irxme/p3fes`, with the comment above it as the explanation. What you change is saved apart from the package and used from the next build on. Two packages with the same settings file share their settings.

A package can add a `Settings.xml` beside its `Package.xml` for better names, lists of choices, and the options of a plugin in `plugins.txt`:

```xml
<Settings>
  <File path="mymod.toml">
    <Setting key="sound.language" name="Language">
      <Choice value="english" name="English" />
      <Choice value="japanese" name="Japanese" />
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

* `path` is the file's place in `irxme/p3fes`, and `key` is the table and the name of a setting. Only `path`, and `key` or `option`, are needed.
* Settings you don't list are still there, under `Other settings`.
* A `Setting` without `option` can pick between options of a plugin: give each `Choice` the options as its `value`, or an empty one for none.

## Where P3 FES mods are built
With the loader installed, mods are built in the folder that holds the ISO, and the game starts from the ISO. The loader reads `irxme`, `DATA`, `BTL` and `BGM` from there, so Output Folder and ELF Path aren't needed and are hidden in config.

* Aemulus only removes files that it put there and that haven't changed since. The ISO, other games and your own files stay.
* If a mod needs a file that you already have there, yours is kept in `aemulus/backup` and comes back when the mod is off.
* An older build in a separate output folder stays where it is, but the game doesn't use it anymore.
* Without the loader, Output Folder and ELF Path come back with the values they had.

## Building for a PS2
This is experimental, and parts of it are still being developed. Tick `Console Build` in the Persona 3 FES config and pick a `PS2 Folder`: an empty folder, or the drive itself. PCSX2, its settings and your last build for it stay as they are, and unticking it brings them back.

The game is started by [Neutrino](https://github.com/ps2max32/neutrino). Each build looks for its newest version, betas included, and downloads it when you don't have it yet. Without internet it uses the last one it downloaded. The loader comes from the same PS2-IRX-ME release as for PCSX2. When you add its zips yourself, add both, `pcsx2` and `console`. This is what you get:

```
PS2 Folder/
    irxme.elf       start this one, for example in wLaunchELF
    mods/p3fes/     your mods
    neutrino/       all of Neutrino with the loader's files in it
```

Copy all of it to the top of the drive or into one folder. On the PS2's own hard disk that's a normal partition like `+OPL`.

The first time, press Square in the launcher's menu and pick what drive the game is on. It saves your settings in `irxme.cfg`, and also has settings for where the mods are and if their log shows before the game starts.

| Game | Where it goes |
|---|---|
| Disc | Into the PS2 |
| USB | Next to `irxme.elf` as `p3fes.iso`, or to the top of the USB drive if `irxme.elf` is on another one |
| Hard disk, installed | Installed as for OPL. It's found by itself, whatever its title is |
| Hard disk, ISO on exFAT, MX4SIO or iLink | To the top of that drive as `p3fes.iso` |

* `irxme.elf` makes `mods/p3fes/overlay.vfs` on the PS2, where mods save something. Builds never touch that file or `irxme.cfg`.
* `irxme.elf` and `neutrino` are replaced by every build. Files in `neutrino/config` that you changed or added are kept, and the build says which ones.
* A release without the launcher, like 0.10.0, still works, but the game has to be started with Neutrino's own options, like `-bsd=usb -dvd=mass:p3f.iso -cfg=irxme-p3fes`.
* PS2-IRX-ME has only been tried on a real PS2 with USB. The network and memory card adapters like the MemCard PRO aren't supported.
* Drives need an MBR, not GPT, and an ISO over 4 GB needs exFAT.
* Textures and the movie overlay only work in PCSX2. They're left out, and the build says which mods that affects.
* A mod that only works in one of the two says so in its `Package.xml`, with `<platform>pcsx2</platform>` or `<platform>ps2</platform>`. It's gray and left out of builds for the other, and keeps its tick.
* Mods with a pnach need the package `Pnach Mods on PS2 IRX`, which comes with Aemulus. The build asks to install it or turn it on. After a no, it builds without those files, says which mods that affects and doesn't ask again until you untick `Console Build` and tick it again. With the package, their files go to `mods/p3fes/irxme/p3fes/pnach`, and `pnach.txt` lists them. When two change the same thing, the mod with the higher priority wins. A pnach that comes with an IRX plugin is for PCSX2 only and stays out. A build for PCSX2 writes no `pnach.txt`, so nothing is applied twice.
* A PS2 finds at most 1024 files, 7 folders deep, with only plain letters in their names. The build warns if it goes over that.
* When you copy a new build over an older one, delete everything in `mods/p3fes` on the drive except `overlay.vfs` first, or files of mods you turned off stay there. With the drive itself as `PS2 Folder`, Aemulus does that.

## Rebuilding a mod's IRX
A package shows it in orange when its IRX or RAM file doesn't work with the installed loader: it was made for an older or newer one, or for another game. The button in its description fixes it. A mod that names its source can be rebuilt, also from its right-click menu with `Rebuild IRX`:

```xml
<irxSource>irxme/source</irxSource>
```

* It's a folder in the package, a GitHub repository like `https://github.com/author/mymod` or a folder in one, or a link to a `.zip`, `.7z` or `.rar`.
* For `mymod.irx`, the source is in a folder called `mymod`. A mod with one plugin can also have it right where the link points. It has to be C++ for PS2-IRX-ME 0.10.0 or later, because the build tool can't use older source in C.
* A package without its built file says `IRX Not Built` and has a `Build` button. A zip of a plugin's repository works as it is.
* It works on Linux for now. It asks before it downloads ps2dev's compiler (275 MB, once), and downloads PS2-IRX-ME's source for the loader you have. When `PS2DEV` is set, it uses that compiler. Making the build tool the first time also needs `g++` 13 or later.
* Only PS2-IRX-ME's own build tool runs, never a Makefile or script of the mod. A normal build never compiles anything.
* The package itself isn't changed. The rebuilt file is used until the mod is updated, or until you pick `Use Original IRX`.

# Mods that need other mods
A package for any game can name the mods it needs, and the ones it works better with, in its `Package.xml`:

```xml
<depends>
  <package id="author.moviepack" name="Movie Pack" link="https://gamebanana.com/mods/1" version="1.2" />
</depends>
<optdepends>
  <package id="author.biggerfont" name="Bigger Font">Letters that are easier to read</package>
</optdepends>
<conflicts>
  <package id="author.oldwidescreen" name="Old Widescreen Fix" link="https://gamebanana.com/mods/2">Both change the picture's width</package>
  <package id="author.songs" name="More Songs" file="cheats/94A82AAA_OldPatch.pnach">Its old patch stops this mod from starting. The songs still play without it</package>
  <package file="cheats/94A82AAA_OldMenu.pnach" fix="disable">The old menu patch</package>
</conflicts>
```

* `id` is the other package's `<id>`. With several, separated by commas, any one of them is enough. For a mod without a fixed id, leave `id` out and use its `link`.
* `name` and `link` tell people what to get when it's missing. `version` is the lowest one that works. The text says what an optional mod adds. All of these can be left out.
* A package that `<replaces>` the needed one counts as well.
* When a needed mod is missing, turned off, hidden or too old, the package says `Missing Dependencies` in orange under its name, and the build warns.
* Aemulus offers to install, update or turn on needed mods when a package is added or turned on, and before a build. What those mods need themselves is included. After a no it doesn't ask again, but the package's description keeps a button for each needed mod.
* Installing works with a GameBanana or GitHub `link`. For other links, or when there's no file for Aemulus, it offers to open the page. The download has to have the `id` you named.
* Optional mods show in the description only, each with a button to install it or turn it on.

## Mods that don't work together
`<conflicts>` names the mods this one can't be used with. Only one of the two has to name the other, so a new mod can name older ones that know nothing about it.

* A mod matches when its `<id>` or its link is the same, so give both when you know them. Several can be separated by commas. The text says why, and can be left out.
* When both are turned on, each says `Conflicts` in orange under its name, and the build warns. The description names the other mod, with a button to turn it off. The build still goes on.
* When only one file or folder of the other mod is the problem, name it in `file`, as its path inside that mod's package. The mods then only conflict while it's there, and Aemulus asks whether to leave it out of builds. Name several with one `<package>` line each. Only do this when the other mod still works without it, and say in the text what changes.
* To match every mod that has a file, give only `file`, without `id`, `name` and `link`. A newer version of a mod without the file stops matching by itself.
* `fix` says what Aemulus offers when the file is there: `remove` leaves it out of builds and is the default, `disable` turns the other mod off, and `none` ignores it. A line that names a mod goes before one that names only a file, so `<package id="author.goodmod" fix="none" />` makes an exception for that mod.
* A left out file isn't deleted. It's used again when one of the two mods is off, or after a right-click on its mod and `Use Left Out Files`. The answer stays the same when either mod is updated.
* A package that `<replaces>` another shows the same way when both are on. Use `<replaces>` when yours does the same job, because it then also counts for mods that need the other one. Use `<conflicts>` when they only get in each other's way.

# PCSX2 (Persona 3 FES)
Aemulus finds PCSX2's config folder by itself in the usual places, for a Flatpak and for a portable PCSX2. You can also pick it in config. Its cheats, patches and textures folders are used from there, also when you moved them in PCSX2. To use other folders, tick `Advanced` in config.

| Folder in a package | Goes to | What Aemulus turns on in PCSX2 |
|---|---|---|
| `cheats` | PCSX2's cheats folder | Enable Cheats, and every named cheat in the files |
| `patches` | PCSX2's patches folder | Every named patch in the files, and Aspect Ratio on Auto so 16:9 patches work |
| `cheats_ws` | PCSX2's patches folder | The same as `patches`. Old files get a name and 16:9, because PCSX2 no longer has a folder for them |
| `texture_override` | `textures/SLUS-21621/replacements` | Nothing. Turn on Load Textures in PCSX2 yourself |

* File names have to start with the game's CRC, such as `94A82AAA.MyPatch.pnach`.
* Everything is set for this game only. A build without the package puts it back, except for what you changed in PCSX2 yourself.
* On Windows, don't run PCSX2 as administrator if you use the movie overlay, because Windows then ignores it.

# Installation
I don't want to deal with packaging, so if you want to run an AUR package or something let me know.

You can download a windows or linux build from [Releases](https://github.com/alexankitty/AemulusCPMM/releases)

Linux builds are in both binary and appimage format

# Long Term
* Create a plugin system to support games arbitrarily???