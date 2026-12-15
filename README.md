# Atmos Temps

[**Download Atmos Temps Setup for Windows x64**](https://github.com/AfterAll14/Atmos-Temps/releases/latest/download/AtmosTemps-Setup-x64.exe) · [Portable ZIP](https://github.com/AfterAll14/Atmos-Temps/releases/latest/download/AtmosTemps-Windows-x64.zip) · [Release notes and SHA-256 checksums](https://github.com/AfterAll14/Atmos-Temps/releases/latest)

Atmos Temps is an [MIT-licensed](LICENSE.txt) Windows tray app for the **Cooler Master MasterLiquid Atmos II LCD**. It reads CPU and GPU temperatures directly. You can use it without MasterCTRL, HWiNFO, FanControl or RTSS.

On the **Lakeside** face, the hotter chip sets the weather. When the lake thaws, the skaters head home and swimmers take their place. At 75°C the fire crew rolls in. For a quieter display, choose **Classic** for just the two temperatures.

| Below 45°C · Snow | 45–74°C · Beach | 75°C and above · Fire |
| :---: | :---: | :---: |
| ![Ice skating in the snow at 37°C CPU and 25°C GPU](assets/Lakeside.jpg) | ![Swimmers at 59°C CPU and 48°C GPU](assets/Beach.jpg) | ![Fire crew at 82°C CPU and 77°C GPU](assets/Fire.jpg) |

The numbers refresh once a second. A new temperature range has to hold for **six seconds** before the village starts to change. A brief CPU spike leaves the skaters on the ice. The simulation keeps running through the transition.

## CPU usage

Compared with MasterCTRL's temperature screen on our test PC, Atmos Temps 0.2.3 used **88.8% less CPU time with Lakeside** and **99.5% less with Classic**. Classic shows just the two temperatures and stops the village renderer.

| App and display | Average CPU | 95th percentile | Peak over one second | CPU reduction vs. MasterCTRL |
| --- | ---: | ---: | ---: | ---: |
| MasterCTRL 1.5.2.244 · temperature screen | 1.711% | 2.536% | 4.533% | — |
| Atmos Temps · Lakeside at 15 fps | **0.192%** | 0.331% | 0.594% | **88.8%** |
| Atmos Temps · Classic | **0.009%** | 0.065% | 0.131% | **99.5%** |

Each two-minute run used live readings with Process Lasso and its governor stopped. We counted all app processes as a share of the whole CPU and calculated reductions from unrounded averages. Lakeside sent **1,800 frames with zero missed slots** during the measurement, including the change from snow to beach.

The test PC had a Core Ultra 7 270K Plus and an RTX 5080. Intel integrated graphics drew the village. **Prefer performance cores** was enabled for both Atmos Temps runs and is off by default. The apps do different amounts of background work, so expect results to vary. [See the test method, process breakdown, raw samples and development benchmarks](docs/benchmarks.md).

## Disclaimer

Atmos Temps is an independent, non-commercial community project. It is not affiliated with or endorsed by Cooler Master.

Atmos Temps monitors temperatures and updates the LCD. It does not control cooling or provide thermal protection. Before closing MasterCTRL, make sure your pump and fans operate independently.

Use this software at your own risk. It is provided as is, without warranties or guarantees. To the fullest extent permitted by law, the authors and contributors disclaim liability for hardware damage, data loss, system instability, overheating or any other loss arising from installation or use.

Both downloads include the [disclaimer](DISCLAIMER.txt) and the [MIT license](LICENSE.txt). Third-party components keep their own licenses.

## Before you install

- **Check the display.** This release targets Windows x64 and the Atmos II LCD with USB ID `2516:0222`, interface `MI_00`. Other panels are untested.
- **Free the LCD.** Only one program can use it at a time. Exit MasterCTRL and stop its service if it still holds the panel. The tray app checks for conflicts.
- **Check the prerequisites.** The app requires the x64 .NET 10 Desktop Runtime and requests administrator access for sensors. CPU monitoring may also need the PawnIO driver. Hardware and driver support vary.

## Installation

1. Run **AtmosTemps-Setup-x64.exe**. This release is unsigned. You can compare the output of `Get-FileHash .\AtmosTemps-Setup-x64.exe -Algorithm SHA256` with `SHA256SUMS.txt` on the [release page](https://github.com/AfterAll14/Atmos-Temps/releases/latest).
2. Read the disclaimer, tick **I have read and understand the disclaimer** and choose **Continue**. Setup then checks for .NET and PawnIO and offers to download and verify missing prerequisites.
3. Choose the install folder and the name shown on the LCD. The suggested name comes from Windows. Editing it changes only the display.
4. Choose whether to create a desktop shortcut, start at sign-in and open the app when setup finishes. All three are selected by default.
5. Right-click the green tray icon and choose **Show status** to check the sensor sources, rendering device and LCD connection. The panel waits for both temperatures before it starts.

**Portable version.** Extract the entire ZIP into a trusted folder and run `AtmosTemps.exe`. The ZIP includes the renderer and sensor library. Install missing prerequisites separately.

On first launch, the portable app asks you to acknowledge the disclaimer before requesting administrator access. Cancel closes the app without saving an acknowledgement. Windows remembers your choice locally for that user and disclaimer version. Installed and portable copies keep separate records. Successful setup covers the installed app for the same account.

## Tray controls

| Menu item | What it does |
| --- | --- |
| LCD face | Switch between the animated village and Classic. |
| PC name | Preview and save a title of up to 32 characters. Long names wrap to fit the round panel. |
| Lakeside controls | Simulate each reading from 10°C to 130°C or play a full weather cycle. Choose **Return to live** or close the controls to restore real readings. |
| Lakeside frame rate | Choose 15 fps (default) or 24 fps. Sensor polling stays at 1 Hz. |
| Lakeside acceleration | Choose a detected compatible GPU or CPU rendering. The GPU that draws the scene can differ from the GPU whose temperature you see. |
| Prefer performance cores | Ask Windows 11 to favour performance for both processes. Off by default. Windows keeps control of core assignment. |
| Screen rotation | Align the picture with the orientation of the pump block. |
| Start at sign-in | Toggle the `Atmos Temps startup` task. Some custom folders require an administrator prompt at sign-in. |

**Removal.** Uninstall through Windows Settings to stop the app and remove its files, shortcuts, sign-in task and empty installation folders. Unrelated files, per-user preferences and shared prerequisites remain. For a portable copy, turn off **Start at sign-in**, exit the app and delete its folder.

## How the readings reach the LCD

The [sensor reader](src/Sensors/TemperatureSource.cs) uses LibreHardwareMonitor to discover the CPU and GPUs at startup. The app prefers the GPU with the most reported dedicated video memory. It then tries to read just the temperatures it needs.

- On supported Intel processors, the app reads the package temperature directly. AMD processors and other CPU configurations use a compatible temperature sensor from LibreHardwareMonitor.
- On NVIDIA cards, it tries NVML first. The next choices are the Windows display driver (WDDM) and the GPU core sensor from LibreHardwareMonitor.
- A separate renderer advances the village and draws frames using Direct3D or the CPU. The tray process sends the finished frames over USB. The simulation can keep moving between sensor updates.

If either temperature is missing, open PowerShell as administrator in the app folder and run `dotnet .\AtmosTemps.dll --check-sensors`. It prints three pairs of readings and the selected sources without opening the LCD. To list rendering options, run `dotnet .\AtmosTemps.dll --check-accelerators`. See [Quick Start](QuickStart.txt) for more diagnostics.

## Build from source

Use **Windows x64**, Git, **x64 PowerShell 7.4 or later**, the **x64 .NET 10 Desktop Runtime** and **.NET Framework 4.8**. Open a regular, non-elevated PowerShell session. The build rejects elevated sessions.

```powershell
git clone https://github.com/AfterAll14/Atmos-Temps.git
Set-Location .\Atmos-Temps
pwsh -NoProfile -File .\Build.ps1
pwsh -NoProfile -File .\tests\Run.ps1
```

To build this specific release, run `git switch --detach v0.2.4` in the checkout before running the build. The first build downloads pinned tools and dependencies. It uses PowerShell's C# compiler and bundles its own Node.js runtime. You can build and run the off-screen tests without a separate .NET SDK, system Node.js installation, live sensors or an attached cooler.

| Output | Purpose |
| --- | --- |
| `out/AtmosTemps-Setup-x64.exe` | Windows installer with the embedded MSI |
| `out/AtmosTemps-Windows-x64.zip` | Portable distribution |
| `out/portable/` | Unpacked build |
| `out/test-results/` | Off-screen controls and LCD previews |

Use `-PortableOnly` to skip installer creation. Use `-VerifyDownloads` to verify the prerequisite downloads and signatures without installing them. Local builds are unsigned.

The build checks the renderer, embedded package, installer choices and uninstall folder handling. The [test suite](tests/Run.ps1) covers sensor selection, GPU discovery, title changes, simulated temperatures and switching back to live data. It exercises each compatible GPU available on the test machine. For a separate live sensor check, see [Quick Start](QuickStart.txt).

## Source layout

| Directory | Contents |
| --- | --- |
| [src/App](src/App) | Tray, settings, sign-in task and name editor |
| [src/Sensors](src/Sensors) | Hardware discovery and sensor readers |
| [src/Display](src/Display) | LCD transport, scheduling and Classic face |
| [src/Lakeside](src/Lakeside) | Village simulation, artwork generator, native renderer and shaders |
| [src/Controls](src/Controls) | WPF simulation controls and communication with the tray |
| [setup](setup) | Installer, prerequisite checks and uninstall logic |
| [build](build) | Dependency pins, compilation and packaging helpers |
| [tests](tests) | Hardware-independent fixtures and local rendering checks |
| [assets](assets) | App icon artwork and Lakeside previews |

## License

Copyright © 2026 AfterAll14. The original Atmos Temps project is available under the [MIT License](LICENSE.txt). Keep the copyright and license notice with copies or substantial portions of the software.

The distribution includes third-party license notices and source links in `Licenses/` and `Lakeside/Licenses/`. The [dependency list](build/packages.txt) and [renderer downloads](build/Fetch-RendererTools.ps1) identify the pinned inputs.
