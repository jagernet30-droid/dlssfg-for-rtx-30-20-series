# DLSSFG for 30/20 Series

A small Windows tool to set up and update **DLSS Frame Generation** on RTX 30/20-series GPUs in one place — especially for gacha / anti-cheat games that need the OptiScaler (`winmm.dll`) + `dlssg_for_sm86` ASI bridge, while keeping normal games lightweight with standalone `dlssg_for_sm86`.

![App Screenshot](docs/screenshot.png)

## What it does
- **Auto-updates tools on launch** — pulls the latest `OptiScaler` and `dlssg_for_sm86` from GitHub and extracts `.zip` / `.7z` natively (no 7-Zip needed).
- **Auto-finds the real game `.exe`** — drop a launcher folder, game folder, or `.exe`; drills past launchers/helpers into Unreal (`*-Win64-Shipping.exe`), Unity (`UnityPlayer.dll`), or native binaries.
- **Checks upscaler / FG support** — scans for DLSS-G / Streamline / DLSS / FSR / XeSS DLLs and warns if DLSS-G isn't detected.
- **Picks the right mode automatically** — uses **OptiScaler (`winmm.dll`) + SM86 ASI** when anti-cheat is detected (with `DisableSplash=true` by default), and lighter **Standalone SM86** when no anti-cheat is found.
- **Clean uninstall & updates** — tracks installed files per game, preserves custom `OptiScaler.ini` tweaks on update, and skips running games.

## Build from source
Requires Windows 10/11 and the .NET 6+ SDK:
```powershell
dotnet build -c Release
```

## Credits
This app is only an installer/updater wrapper. All actual frame-generation and upscaler work belongs to:
- [sdli1995/dlssg_for_sm86](https://github.com/sdli1995/dlssg_for_sm86)
- [optiscaler/OptiScaler](https://github.com/optiscaler/OptiScaler)

## Disclaimer
- **Use at your own risk.** Injecting proxy DLLs into online or anti-cheat protected games can break after game patches or carry account risk depending on the game's anti-cheat policy.
- Not affiliated with NVIDIA, OptiScaler, `dlssg_for_sm86`, or any game developer.
