# WinGet release

## Build the installer

Build the [native C screensaver](../README.md#build-the-native-c-version) first. From the repository root, use the WiX 5.0.2 CLI with the .NET 6 runtime to package the x64 build.

```powershell
dotnet tool install --tool-path bin/wix wix --version 5.0.2
$scr = (Resolve-Path "bin/native-ninja/Release/M's terminal.scr").Path
./bin/wix/wix.exe build -arch x64 -d "ScreenSaverPath=$scr" -o bin/winget/MsTerminal-Setup-x64.msi packaging/MsTerminal.wxs
Get-FileHash bin/winget/MsTerminal-Setup-x64.msi
```

The MSI installs the screensaver in the 64-bit Windows system directory and adds an **Installed apps** entry. Installation requires administrator approval. Users choose **M's terminal** in **Screen Saver Settings**.

## Submit version 1.0.0

1. Attach `bin/winget/MsTerminal-Setup-x64.msi` to GitHub release `v1.0.0` in `miroslawstaron/screenTerminal`. Keep the asset name and URL from the installer manifest. If you rebuild or sign the MSI before uploading, update `InstallerSha256` to match the final file.
2. Validate and test the [1.0.0 manifests](winget/manifests/m/MiroslawStaron/MsTerminal/1.0.0/) after the download URL is live. Test install and uninstall in Windows Sandbox or a clean VM.
3. Submit the three YAML files to [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs) under `manifests/m/MiroslawStaron/MsTerminal/1.0.0/`. After approval, install with `winget install --id MiroslawStaron.MsTerminal --exact --source winget`.

For the next release, update the version and product code in the WiX source and create a new set of manifests with the new installer URL and hash. Reuse the upgrade code and component GUID for the existing screensaver file.
