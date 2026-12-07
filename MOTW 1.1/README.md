# MOTW – Mark-of-the-Web viewer

Shows the Mark-of-the-Web (the NTFS `Zone.Identifier` alternate data stream) on files and folders.

## Install
1. Unzip anywhere.
2. Double-click **install.cmd**. It compiles `MOTW.exe` using the C# compiler that ships with Windows (no Visual Studio/SDK needed), copies it to `%LOCALAPPDATA%\Programs\MOTW`, adds the right-click entry and a Start menu shortcut. No admin rights needed.

To just build: `build.cmd`. To remove everything: `uninstall.cmd`.

## Build a Setup.exe installer
1. Install Inno Setup 6 (free): `winget install JRSoftware.InnoSetup`
2. Double-click **make-installer.cmd**.
3. Your installer is `Output\MOTW-Setup-1.0.0.exe`. It installs MOTW, adds the right-click entry (optional), Start menu/desktop shortcuts, and an uninstaller under *Settings → Apps*.

## Use
- **Right-click a file → Display MOTW Info** (Windows 11: under *Show more options* / Shift+F10). MOTW opens on that file's folder with the file selected.
- Or launch MOTW, then **Browse…** / type a path / double-click folders (`..` or Backspace goes up).
- Left: files in the folder. Items with MOTW are shown in orange with their zone.
- Right: MOTW details for the clicked file(s) – ZoneId and zone name, ReferrerUrl, HostUrl, other fields, the raw stream and all NTFS data streams. Hovering over a file previews it (turn off with *Show info on hover*). Ctrl/Shift-click to inspect several files at once.
- Tools menu: add/remove the right-click entry, copy the details text.

## Command line
```
MOTW.exe [file-or-folder]
MOTW.exe --register   [--quiet]
MOTW.exe --unregister [--quiet]
```

## Zones
0 Local Machine · 1 Local Intranet · 2 Trusted Sites · 3 Internet · 4 Restricted Sites
