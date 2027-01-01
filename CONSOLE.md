# Console builds of Persona 3 FES
Experimental. `Console Build` in config builds for a real PS2. Every build has the newest [Neutrino](https://github.com/ps2max32/neutrino).

```
PS2 Folder/
    irxme.elf       starts the game on a PS2
    mods/p3fes/     your mods
    neutrino/
    PS2ISO/         only with PS3 ticked
```

# PS2
1. In config, tick `Console Build` and pick an empty `PS2 Folder`, or the drive itself.
2. Build.
3. Copy everything except `PS2ISO` to the top of the drive or into one folder. On the PS2's own hard disk, use a partition like `+OPL`.
4. Add the game, unless it's a disc or installed on the hard disk. `p3fes.iso` goes next to `irxme.elf`, or to the top of another drive.
5. Start `irxme.elf`, for example in wLaunchELF. Press Square and pick the game's drive.

To install a newer build, delete everything in `mods/p3fes` except `overlay.vfs` first. It holds what mods saved.

* Drives need an MBR. An ISO over 4 GB needs exFAT.
* A PS2 finds up to 1024 files, 7 folders deep, with plain letters only.

# PS3
> [!WARNING]
> Mods don't load on a PS3 yet. The ISO has them, but plays like the original game. It hasn't been tried on a real PS3.

Needs custom firmware and [webMAN MOD](https://github.com/aldostools/webMAN-MOD).

1. In config, tick `Console Build` and `PS3`. Set `PS2 Folder` and `P3F ISO Path`.
2. Build. The ISO is in `PS2ISO`.
3. Copy it to `/dev_hdd0/PS2ISO` on the PS3 over FTP.
4. Create a PS2 memory card in the PS3's `Memory Card Utility`.
5. Mount the ISO in webMAN MOD and start `PlayStation 2 Format Disc`.

* The ISO fits about 3.9 GB of mods.
* The original ISO isn't changed.

# Mods
* Textures and the movie overlay only work in PCSX2.
* Mods with a pnach need `Pnach Mods on PS2 IRX`, which comes with Aemulus.
* `<platform>pcsx2</platform>` or `<platform>ps2</platform>` in `Package.xml` limits a mod to one of them.
