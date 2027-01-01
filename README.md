# DLSSFG for RTX 30 / 20 Series

Get **DLSS Frame Generation** working on your **RTX 30 or 20 series GPU** in one simple setup — made for gacha games (like *Silver Palace*, *NTE*, *Wuthering Waves*, etc.) that normally reject standard DLL injectors, and works on regular single-player PC games too.

No manual file hunting, no 7-Zip needed, no OptiScaler startup splash screen.

### Tested on my system
Running **Silver Palace** at **165 FPS** (DLSS Quality + 2x Frame Generation) on:
- **GPU:** NVIDIA GeForce RTX 3070
- **CPU:** AMD Ryzen 5 5600X3D
- **RAM:** 16 GB
- **OS:** Windows 11 Pro

| In-game (165 FPS · 2x DLSS FG on RTX 3070) | In-game Settings |
| :---: | :---: |
| ![Silver Palace 165 FPS on RTX 3070](docs/silver-palace-fps.jpg) | ![Silver Palace DLSS 2x Frame Gen Settings](docs/silver-palace-settings.jpg) |

---

### The App

![App Screenshot](docs/screenshot.png)

### What it does
1. **Auto-updates tools on launch** — downloads the latest `OptiScaler` and `dlssg_for_sm86` straight from GitHub and extracts `.zip` / `.7z` natively.
2. **Finds the real game `.exe` automatically** — drop a launcher folder, game folder, or `.exe`; skips launchers/helpers and finds Unreal (`*-Win64-Shipping.exe`), Unity (`UnityPlayer.dll`), or native binaries.
3. **Checks if the game supports DLSS-G** — scans for DLSS / Streamline / FSR / XeSS DLLs and warns you if DLSS-G isn't detected (common for pre-installed live-service games).
4. **Picks the right setup automatically:**
   - **Anti-cheat / gacha games:** installs **OptiScaler (`winmm.dll`) + `dlssg_for_sm86.asi`** with `DisableSplash=true`.
   - **Regular games (no anti-cheat):** installs lightweight **Standalone `dlssg_for_sm86`** (no OptiScaler needed).
5. **Clean updates & uninstall** — keeps your custom `OptiScaler.ini` tweaks on update, skips running games, and cleanly removes all mod files on uninstall.

### Build from source
Requires Windows 10/11 and the .NET 6+ SDK:
```powershell
dotnet build -c Release
```

### Credits
This app is only an installer/updater wrapper. All actual frame-generation and upscaler work belongs to:
- [sdli1995/dlssg_for_sm86](https://github.com/sdli1995/dlssg_for_sm86)
- [optiscaler/OptiScaler](https://github.com/optiscaler/OptiScaler)

### Disclaimer
- **Use at your own risk.** Injecting proxy DLLs into online or anti-cheat protected games can break after game patches or carry account risk depending on the game's anti-cheat policy.
- Not affiliated with NVIDIA, OptiScaler, `dlssg_for_sm86`, or any game developer.
