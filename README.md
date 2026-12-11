# M's terminal screensaver

This is a Windows screensaver that simulates a terminal writing out its own source code, then displays a configurable message. The text scrolls up as it fills the screen, and the typing speed is randomized for a natural effect.

## Features
- Displays its own source code in a terminal-like window
- Scrolls text so the last line is always visible
- Typing speed is randomized for realism
- Configurable end message and font size via the settings dialog
- Supports multi-monitor setups

## How to Compile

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

## License
MIT License
