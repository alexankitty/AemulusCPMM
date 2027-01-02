# Console builds of Persona 3 FES
Experimental. `Console Build` in config builds for a real PS2, or with `PS3` ticked for a PS3.

# PS2
1. In config, tick `Console Build` and pick an empty `PS2 Folder`, or the drive itself.
2. Build.
3. Copy everything in it to the top of the drive or into one folder. On the PS2's own hard disk, use a partition like `+OPL`.
4. Add the game, unless it's a disc or installed on the hard disk. `p3fes.iso` goes next to `irxme.elf`, or to the top of another drive.
5. Start `irxme.elf`, for example in wLaunchELF. Press Square and pick the game's drive.

```
PS2 Folder/
    irxme.elf       starts the game
    mods/p3fes/     your mods
    neutrino/       the newest Neutrino
```

To install a newer build, delete everything in `mods/p3fes` except `overlay.vfs` first. It holds what mods saved.

* Drives need an MBR. An ISO over 4 GB needs exFAT.
* [Neutrino](https://github.com/ps2max32/neutrino) is downloaded for every build.
* A PS2 finds up to 1024 files, 7 folders deep, with plain letters only.

# PS3
> [!WARNING]
> Experimental. Tested on a PS3 Slim. PCSX2 can't load mods from this ISO.

Needs custom firmware and [webMAN MOD](https://github.com/aldostools/webMAN-MOD).

1. In config, tick `Console Build` and `PS3`. Set `Output ISO Path`, the new file, and `P3F ISO Path`, the original game.
2. Build.
3. Copy the new ISO and its `.CONFIG` to `/dev_hdd0/PS2ISO` on the PS3 over FTP. Without the `.CONFIG`, webMAN MOD adds its own.
4. Create a PS2 memory card in the PS3's `Memory Card Utility`.
5. Mount the ISO in webMAN MOD and start `PlayStation 2 Format Disc`.

* The ISO fits 2048 files and about 3.9 GB of mods. Mods can't save on it.
* Over 4.7 GB, the ISO is a DVD9 and the mods are on its second layer.
* The original ISO isn't changed.

## Hard disk
`PS3 Hard Disk` also builds `IMAGE.DAT` next to the ISO. It's a PS2 hard disk with your mods, where they can save.

* It does nothing on PS3s without PS2 hardware.
* The ISO uses the mods on the hard disk. Without one, it uses its own.
* For new mods, copy only `IMAGE.DAT` again.
* To keep what mods saved, copy `IMAGE.DAT` from the PS3 next to the ISO before you build.
* It fits 1024 files.
* How a PS3 attaches `IMAGE.DAT` to an ISO isn't known yet.

# Mods
* Textures and the movie overlay only work in PCSX2.
* Mods with a pnach need `Pnach Mods on PS2 IRX`, which comes with Aemulus.
* `<platform>pcsx2</platform>` or `<platform>ps2</platform>` in `Package.xml` limits a mod to one of them.
