# M's terminal screensaver

This screensaver for Windows and macOS simulates a terminal writing out its own source code, then displays a configurable message. The text scrolls up as it fills the screen, and the typing speed is randomized for a natural effect.

## Features
- Displays its own source code in a terminal-like window
- Scrolls text so the last line is always visible
- Typing speed is randomized for realism
- Configurable end message, font size, typing duration, and message duration
- Supports multi-monitor setups

## Code layout

| Area | Files |
| --- | --- |
| Native C entry point, preview, animation, and logo shuffle | [`native/terminal.c`](native/terminal.c) |
| Native C text layout, painting, and PNG decoding | [`native/render.c`](native/render.c) |
| Native C settings dialog and persistence | [`native/settings.c`](native/settings.c) and [`native/terminal.rc`](native/terminal.rc) |
| Native C build and Windows manifest | [`native/CMakeLists.txt`](native/CMakeLists.txt) and [`native/app.manifest`](native/app.manifest) |
| C# WinForms implementation and build | [`Program.cs`](Program.cs) and [`terminal.csproj`](terminal.csproj) |
| macOS screen saver bundle | [`macos/`](macos/README.md) |
| Embedded logos | [`assets/`](assets/) |

Both Windows versions use `%LOCALAPPDATA%\TerminalSelfWriter\settings.json` for per-user settings.

## Build the macOS version

Run `sh macos/build.sh` to produce the universal `bin/macos/M's terminal.saver` bundle. See the [macOS guide](macos/README.md) for installation and configuration.

## Build the C# version

1. **Requirements:**
   - .NET 9.0 SDK or newer
   - Windows OS

2. **Build:**
   - Open a terminal in the project directory
   - Run:
     ```powershell
     dotnet publish terminal.csproj -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true /p:PublishTrimmed=false
     ```
   - The compiled screensaver will be in:
     `bin/Release/net9.0-windows/win-x64/publish/M's terminal.exe`

3. **Install as Screensaver:**
   - Rename the published executable to `M's terminal.scr`
   - Move it to `C:\Windows\System32` or any folder
   - Right-click and choose "Install" or select it in Windows screensaver settings

## Configuration
- Run with `/c` to open the configuration dialog:
  - Set the end message
  - Set the font size
- Run with `/s` to start the screensaver

## Usage
- `/s` or `-s`: Start screensaver
- `/c` or `-c`: Open configuration dialog
- `/p:<HWND>`: Preview mode (used by Windows)

## Build the native C version

Build the native screensaver on Windows with CMake, Ninja, Visual Studio 2022, and the Windows SDK. Run these commands from the **x64 Native Tools Command Prompt for VS 2022**.

```powershell
cmake -S native -B bin/native-ninja -G "Ninja Multi-Config"
cmake --build bin/native-ninja --config Release
```

The installable executable is `bin/native-ninja/Release/M's terminal.scr`. It displays its embedded C source. The four logos appear once per shuffled round, with a different logo on each consecutive end message. Right-click the file in Explorer and choose **Install**, or run it with `/c` to configure it and `/s` to test it.

## WinGet packaging

The [packaging guide](packaging/README.md) covers the x64 MSI and the WinGet manifests for `MiroslawStaron.MsTerminal`.

## License
MIT License
