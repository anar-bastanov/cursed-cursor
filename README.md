<p align="center">
  <img src="src/CursedCursor/Assets/Icons/Violet/Logo.png" width="128" alt="Cursed Cursor logo" />
</p>

<h1 align="center">Cursed Cursor</h1>

<p align="center"><b>Screens without edges. Move the cursor past one side and it comes back on the other.</b></p>

<!-- <p align="center">
  <a href="https://github.com/anar-bastanov/cursed-cursor/releases/latest"><img src="https://img.shields.io/github/v/release/anar-bastanov/cursed-cursor" alt="Latest release" /></a>
  <a href="https://github.com/anar-bastanov/cursed-cursor/releases"><img src="https://img.shields.io/github/downloads/anar-bastanov/cursed-cursor/total" alt="Downloads" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/anar-bastanov/cursed-cursor" alt="License" /></a>
</p> -->

## Features

- **Wrap-around** on every screen edge, without slowing the cursor down. Left/right and top/bottom can be turned on and off separately.
- **Any display setup**: side by side, stacked, offset, different sizes and scaling.
- **Axis lock** keeps the cursor on a perfectly straight line (or a 45° diagonal, if you like), all the time or only while you hold a key.
- **Stays out of the way** in fullscreen games, when an app hides the cursor, in apps you choose, and optionally while you drag.
- **Keyboard shortcuts** for everything, with a small popup that shows what changed.
- **Lightweight**: a small native app that uses no CPU while the mouse isn't moving.

## How it works

Cursed Cursor watches the mouse at a low level, so it sees where Windows is *about* to move the cursor, before the cursor is stopped at the edge of the screen. When that spot is past every display, it works out where the movement would continue on the other side and puts the cursor there. The distance you moved past the edge carries over exactly, so the cursor doesn't stick or jitter at the edge.

## Requirements

- Windows 10 version 1809 or later, or Windows 11
- 64-bit Windows: x64, or ARM64 (Windows on Arm)

## Installation

Download one of the archives below, extract it, and run `CursedCursor.exe`. There's no installer.

| | Portable build | Framework-dependent build |
| :-- | :-- | :-- |
| **x64** | [CursedCursor-portable-win-x64.zip](https://github.com/anar-bastanov/cursed-cursor/releases/latest/download/CursedCursor-portable-win-x64.zip) | [CursedCursor-framework-win-x64.zip](https://github.com/anar-bastanov/cursed-cursor/releases/latest/download/CursedCursor-framework-win-x64.zip) |
| **ARM64** | [CursedCursor-portable-win-arm64.zip](https://github.com/anar-bastanov/cursed-cursor/releases/latest/download/CursedCursor-portable-win-arm64.zip) | [CursedCursor-framework-win-arm64.zip](https://github.com/anar-bastanov/cursed-cursor/releases/latest/download/CursedCursor-framework-win-arm64.zip) |
| **Download** | Larger: includes everything it needs | Small: uses a component Windows may already have |
| **Needs** | Nothing | [Windows App Runtime](https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads) 2.7 or later |

Both builds are the same app and work equally well; they only differ in what's in the download. Neither needs .NET. Keep the extracted files together in one folder: Cursed Cursor needs all of them.

> [!TIP]
> Not sure which one to choose? Get the **portable build**: it works right away. Not sure about x64 or ARM64? It's x64 unless your PC has a Snapdragon (or other Arm) processor. You can check in **Settings > System > About > System type**.

> [!NOTE]
> If the Windows App Runtime is missing, the framework-dependent build offers to install it when you start it. To check whether you already have it, run this in PowerShell and look for a version of 2.7 or later:
> ```powershell
> Get-AppxPackage Microsoft.WindowsAppRuntime.2*
> ```

> [!TIP]
> For a tidy setup, put the extracted folder in `%LOCALAPPDATA%\Programs` (just for you, no administrator rights needed) or `%ProgramFiles%` (for everyone on the PC, needs administrator rights), then turn on **Start with Windows** in the settings. If you move the folder later, start Cursed Cursor once from its new place and Start with Windows follows it, or the settings tell you what to do.

## Usage

The first time you start Cursed Cursor, its settings open. After that it runs in the background, with its icon in the system tray at the right end of the taskbar (you may need to click **^** to see it).

- **Click** the icon to turn Cursed Cursor on or off (or to open the settings, if you prefer).
- **Right-click** it for quick toggles and the settings.

| Default shortcut | Action |
| :-- | :-- |
| `Ctrl` `Alt` `Shift` `C` | Turn Cursed Cursor on or off |
| `Ctrl` `Alt` `Shift` `H` | Turn left/right wrap on or off |
| `Ctrl` `Alt` `Shift` `V` | Turn top/bottom wrap on or off |
| `Ctrl` `Alt` `Shift` `L` | Turn axis lock on or off |

You can change any shortcut in the settings, add one that opens the settings, and set **hold keys**: keys that turn wrapping or axis lock on or off only while you hold them.

> [!NOTE]
> Wrapping can't work in a few places:
> - **Pens, touchscreens and drawing tablets** put the cursor exactly where they point, so the next movement undoes the wrap.
> - **Virtual machines and Remote Desktop** often do the same when they share the mouse with your PC. Run Cursed Cursor on your own PC instead of inside them.
> - **Apps running as administrator**, such as Task Manager, unless Cursed Cursor runs as administrator too. The settings have an option for that.
> - **The sign-in and lock screens, Ctrl+Alt+Del, and Windows' "Do you want to allow this app…" prompts.**

> [!TIP]
> Your settings are saved in `%APPDATA%\CursedCursor\settings.json`. You can edit the file by hand while Cursed Cursor isn't running. Anything it doesn't understand is reported and reset to its default when it starts, and your original file is kept as `settings.json.bak`.

<details>
<summary><b>Command line</b></summary>

| Option | Effect |
| :-- | :-- |
| `--background` | Start quietly in the tray, without the "Cursed Cursor is running" popup (used by Start with Windows) |
| `--settings` | Open the settings |
| `--trace` | Write a detailed log of every edge crossing to `trace.log` in the settings folder, to help report a problem |

Starting Cursed Cursor while it's already running opens the settings of the copy that's running.

</details>

<details>
<summary><b>Updating</b></summary>

Cursed Cursor checks GitHub once a day for a newer version, and lets you know once when one with new features is out. You can also check yourself, or turn the daily check off, in the settings under **About > Updates**.

To update:

1. Download the same build you have from the latest release (the links above always point to it).
2. Right-click the tray icon and choose **Exit**.
3. Replace the files in Cursed Cursor's folder with the new ones.
4. Start it again. Your settings stay as they are.

The check is a single request to GitHub's public API, which sees your IP address and the app's version, as with any website visit. Nothing else is sent, and nothing is downloaded or installed by itself.

</details>

<details>
<summary><b>Uninstalling</b></summary>

1. In the settings, set **Start with Windows** to **Off**.
2. Right-click the tray icon and choose **Exit**.
3. Delete the folder.

To also remove your settings, delete `%APPDATA%\CursedCursor`.

</details>

## Feedback

Found a bug or have an idea? [Open an issue](https://github.com/anar-bastanov/cursed-cursor/issues). For problems with wrapping, a log made with `--trace` might help a lot.

## Building

You need Visual Studio 2026 with the **.NET desktop development** and **Desktop development with C++** workloads (Native AOT links with the C++ tools), plus the **MSVC ARM64 build tools** component for ARM64 builds.

- **Run:** open `CursedCursor.slnx`, pick `x64` (or `ARM64`), and press F5.
- **Publish:** right-click the project > **Publish**, and pick a profile: `portable-win-x64`, `framework-win-x64`, or their `arm64` versions. The output goes to `src/CursedCursor/bin/publish/<profile>/`.
- **Command line** (Developer PowerShell for VS): `dotnet publish src/CursedCursor -c Release -p:Platform=x64 -p:PublishProfile=portable-win-x64`

**Releases** are built by GitHub Actions. Set `<Version>` in `src/CursedCursor/CursedCursor.csproj` and the version in `src/CursedCursor/app.manifest`, then push a matching tag (like `v1.2.0`). The workflow checks that they match, builds all four zips, and publishes the release.

## License

Copyright &copy; 2026 Anar Bastanov <br>
Licensed under the [MIT License](LICENSE).
