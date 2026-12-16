# WinSweep

A native Windows 11 Minesweeper, built with WinUI 3 and C#. Fluent look, Mica backdrop, a floating HUD pill, smooth zoom and pan, and everything playable from either the mouse or the keyboard.

This is a learning project, and the code is written to be readable.

| Light | Dark |
| --- | --- |
| ![WinSweep in the Light theme](docs/screenshots/light.png) | ![WinSweep in the Dark theme](docs/screenshots/dark.png) |

## Download

Go to the **Releases** page of this repository, download the latest `WinSweep-win-x64.zip`, extract it anywhere, and run `WinSweep.exe`. There is no installer.

- Windows 11, 64-bit, is the intended target. Windows 10 (version 1809 or newer) should also run it but hasn't been tested there, and the Mica backdrop only appears on Windows 11.
- The app is not code-signed, so Windows SmartScreen may warn you the first time. Choose **More info**, then **Run anyway**.
- The extracted folder is large because it bundles the .NET runtime and the Windows App SDK, so nothing else needs to be installed.

## Game modes

| Mode | What it is |
| --- | --- |
| **Standard** | Classic rules. Hitting a mine ends the game. Times are saved to a top-15 scoreboard per difficulty. |
| **Casual** | Same boards, but you can undo a mistake with `Ctrl+Z`, even after hitting a mine. Also has **Endless**. |

Difficulties: **Beginner** (9×9, 10 mines), **Intermediate** (16×16, 40), **Expert** (30×16, 99) and **Extreme** (30×24, 160).

**Endless** (Casual only) is an infinite board that grows as you pan, with a fixed mine density. It has no score and is never saved.

The first click is always safe and opens a 3×3 empty area.

## Controls

### Mouse

| Action | Input |
| --- | --- |
| Dig | Left-click |
| Flag | Right-click |
| Chord (open around a satisfied number) | Left-click or middle-click a number |
| Zoom | Mouse wheel (zooms toward the cursor) |
| Pan | Right-drag, or hold `Space` and left-drag |

### Keyboard

| Key | Action |
| --- | --- |
| Arrow keys | Move the cursor |
| `Enter` | Dig |
| `Space` | Chord or flag at the cursor |
| `F` | Toggle flag mode |
| `+` / `-` | Zoom |
| `Home` | Re-fit the board |
| `Ctrl+N` | New game |
| `Ctrl+Z` | Undo (Casual only) |
| `F2` | Settings |
| `F3` | Scoreboard |

## Settings

- **Theme:** System, Light or Dark.
- **Look:** Windows 11, Windows 10 (classic bevelled tiles) or Flat.

Settings, the game in progress, best times and the scoreboard are stored in `%LocalAppData%\WinSweep\state.json`. Delete that file to reset everything.

## Building from source

You need:

- Windows 10 or 11
- The [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Visual Studio with the **WinUI application development** workload (for the app itself)

```powershell
git clone <this repository>
cd WinSweep

# Run the engine and view-model tests
dotnet test

# Build a self-contained release folder
dotnet publish src\WinSweep.App -c Release -p:Platform=x64
```

The output is in `src\WinSweep.App\bin\Release\net10.0-windows10.0.26100.0\win-x64\publish\`. Run `WinSweep.exe` from there. To work on it, open `WinSweep.slnx` in Visual Studio, choose **x64**, and press F5.

## Project layout

```
src/
  WinSweep.Core        Pure C# game engine (boards, rules, scoreboard). No UI.
  WinSweep.ViewModels  MVVM layer using CommunityToolkit.Mvvm, plus save/load.
  WinSweep.App         WinUI 3 app: Win2D board renderer, skins, animations, pages.
  WinSweep.Launcher    Tiny launcher that sits at the top of the release zip.
tests/
  WinSweep.Core.Tests  xUnit tests for the engine and scoreboard.
```

The engine knows nothing about the UI, and the view models know nothing about drawing, so the rules can be tested without launching a window.

## License

[MIT](LICENSE)