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
| Aemulus, AtlusScriptCompiler, PAKPack, PM1MessageScriptEditor, preappfile, AcbEditor, SPDPatcher | .NET SDK 9.0.300 or newer to build, .NET 8 runtime to run |
| rdb_tool (Persona 5 Strikers) | `rust` |
| AWB tools (sound mods), deceboot (Persona 1) | `gcc g++ make` |
| Windows release from Linux | `mingw-w64-gcc zip` and the Rust target `x86_64-pc-windows-gnu` |
| AppImage | `imagemagick wget` |

On Arch, install `dotnet-sdk dotnet-runtime dotnet-targeting-pack dotnet-runtime-8.0` and name all four. An installed `dotnet-runtime-8.0` already satisfies the SDK's dependency on `dotnet-runtime`, so pacman leaves the newer runtime out, and the SDK can't start without it. The .NET 8 SDK can't build Avalonia 12.

`dotnet build src/AemulusModManager.Avalonia` builds everything. Add `-p:SkipDependencies=true` to skip the bundled tools when they are already built.

`src/AemulusModManager.Avalonia/publish.sh` makes the release files.

## Runtime
Linux: `7z` (from `7zip` or `p7zip`), and `xdg-utils` for 1-Click Install links. `mono` is no longer needed.

Windows: A not broken OS, idk.


# Bug Testing
Welcome partner, you're in for a wild ride of testing this software. I don't have the time and energy to test every single use-case so I am counting on you to report issues to me along with the steps to reproduce them so I can take a look and get it fixed. 

# Known Issues
* Creating an ISO for Persona 1 (PSP) isn't supported yet.
* A `prebuild.bat` in a package only runs on Windows. Add a `prebuild.sh` for Linux.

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

* `plugins.txt` is only needed to set the order or give a plugin arguments. Without it, every `.irx` is loaded.
* Libraries another plugin needs are loaded first. When two packages bring the same library, the newer one is used.
* Changes you make to settings files and to `plugins.txt` beside the game are kept.

The first build with a plugin asks for the loader. Pick the PS2-IRX-ME release archive for the game, and Aemulus adds its patch to PCSX2 and turns on Host Filesystem, both for this game only. Patches that use the same memory, like the old HostFS patch, are turned off. Both buttons for it are in the Persona 3 FES config, and removing the loader puts everything back.

PCSX2 has to be started once before, so its settings exist. The loader also replaces files from `DATA`, `BTL` and `BGM`, like the HostFS patch did.

# Installation
I don't want to deal with packaging, so if you want to run an AUR package or something let me know.

You can download a windows or linux build from [Releases](https://github.com/alexankitty/AemulusCPMM/releases)

Linux builds are in both binary and appimage format

# Long Term
* Create a plugin system to support games arbitrarily???