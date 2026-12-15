# LCD benchmark results

[Back to Atmos Temps](../README.md) · [MasterCTRL samples](masterctrl.csv) · [Lakeside samples](atmos-temps.csv) · [Classic samples](classic.csv) · [Development measurements](development.csv)

## Two minutes per display mode on one Atmos II LCD

On 15 December 2026, we tested MasterCTRL's temperature screen and both Atmos Temps 0.2.3 faces separately on the same PC and physical LCD. We confirmed on the panel that the live readings updated in all three runs. Version 0.2.4 uses the same sensor polling, rendering and LCD communication code as the tested build.

| Application | Mean CPU | Median | 95th percentile | Peak | CPU reduction vs. MasterCTRL |
| --- | ---: | ---: | ---: | ---: | ---: |
| Cooler Master MasterCTRL 1.5.2.244 | 1.711% | 1.628% | 2.536% | 4.533% | — |
| Atmos Temps 0.2.3 · Lakeside | 0.192% | 0.194% | 0.331% | 0.594% | **88.8%** |
| Atmos Temps 0.2.3 · Classic | 0.009% | 0.000% | 0.065% | 0.131% | **99.5%** |

CPU usage is a percentage of the machine's full capacity. The mean uses the entire run. The median, 95th percentile and peak summarize one-second intervals. The reductions compare each face's unrounded mean with MasterCTRL's. Classic used **95.5% less CPU time than Lakeside** on this PC.

| Application | Process | CPU time in the measured window | Share of total CPU |
| --- | --- | ---: | ---: |
| Lakeside | AtmosTemps.exe | 609.375 ms | 0.0212% |
| Lakeside | node.exe | 4,906.250 ms | 0.1704% |
| Classic | AtmosTemps.exe | 250.000 ms | 0.0087% |
| MasterCTRL | CMAgent | 48,859.375 ms | 1.6965% |
| MasterCTRL | MasterCTRLService | 156.250 ms | 0.0054% |
| MasterCTRL | influxd | 265.625 ms | 0.0092% |

Lakeside used **5.516 CPU seconds** over 119.999 seconds of wall time. Classic used **0.250 CPU seconds** over 120.012 seconds. MasterCTRL used **49.281 CPU seconds** over 120.001 seconds. Totals and percentages use unrounded counters.

Lakeside sent 1,800 frames (15.00 fps). Its weather changed from snow to beach about 52 seconds into the run. The missed-slot counter was 1 when sampling began and 1 when it ended. One slot was missed during startup and **none during the measured two minutes**.

### Test conditions

- **PC** — Windows 11 Home x64, build 26300, Intel Core Ultra 7 270K Plus (24 logical processors), Intel Graphics and NVIDIA GeForce RTX 5080.
- **MasterCTRL 1.5.2.244** — Started the Cooler Master service with the editor closed. After the agent appeared, we allowed 14 seconds for startup. We included every process running from the MasterCTRL installation folder. All three ran at normal priority with all 24 logical processors available. We checked the process list every ten seconds.
- **Lakeside** — We ran the portable build of Atmos Temps 0.2.3 without installation. We checked the CPU package and NVIDIA NVML readings, then let Lakeside send 93 frames before sampling. The Intel integrated GPU rendered at a target of 15 fps while the app monitored the RTX 5080. Temperature polling ran at 1 Hz. The controls stayed in live mode.
- **Classic** — Used the installed app, whose application DLL matched the 0.2.3 release. We selected Classic and confirmed that the renderer had exited. Only the tray process remained. It continued polling temperatures once per second and [redrew the display](../src/Display/FrameStream.cs) when the readings changed.
- **Scheduling** — Process Lasso and its governor were stopped for all three tests. We checked every ten seconds. Both Atmos Temps runs used the saved **Prefer performance cores** option. This is a Windows scheduling hint. It does not set affinity. A fresh installation defaults to Windows scheduling with the hint off.

The comparison covers three ways to show temperatures in the background. MasterCTRL serves other functions as well. The displays draw different content. We did not measure MasterCTRL's frame rate. The totals cover each app's processes, excluding the measurement script, other monitoring tools, unrelated processes and system-wide driver work. This is a single run per display mode. Other hardware, drivers, weather, background activity and scheduling choices can change the results. CPU time alone cannot tell us the GPU load or power consumption.

## Checking the numbers

Each of the three release CSVs contains 121 observations, forming 120 intervals of about one second each. `time` is seconds from a monotonic stopwatch started separately for each run. Process columns hold cumulative **milliseconds** from Windows `Process.TotalProcessorTime`. Subtract the initial counters before calculating the mean.

```text
CPU % = 100 × sum of process CPU time deltas in ms / (elapsed seconds × 1000 × 24)
```

For the mean we use the first and last samples. For the median, 95th percentile and peak, apply the same formula to each adjacent pair and sort the 120 results. The median averages positions 60 and 61. The 95th percentile uses position 114, counting from one. Windows CPU counters advance in discrete steps, so the two-minute average is more useful than a single interval.

- In [masterctrl.csv](masterctrl.csv), add the deltas of `CMAgent`, `MasterCTRLService` and `influxd`.
- In [classic.csv](classic.csv), use the `tray` delta alone. The `usb_sends` counter advanced by 91 and `scene` stayed at 2, the display mode code for Classic. The CPU counter did not advance in 109 of the 120 intervals, which explains the zero median. The two-minute total captured 250 ms of work.
- In [atmos-temps.csv](atmos-temps.csv), add `tray` (AtmosTemps.exe, including sensors and USB) and `node` (the bundled Lakeside renderer). Subtract the first `frames` and `missed` counters from the last to get completed USB sends and missed scheduling slots. These are [app counters](../src/Display/LakesideStatus.cs). They do not measure the panel's physical refresh rate. The `scene` codes are 0 for snow, 1 for beach and 2 for fire.

## Development test of sensor readers

An earlier development build let us compare three ways to collect the same two temperatures. This is a separate experiment from the release comparison above. We used the same PC, a live LCD, the Intel GPU at 15 fps, one sample per second, the performance preference enabled and no RTSS output. The village stayed in the snow scene.

| CPU and GPU sources | Tray CPU | Renderer CPU | Combined CPU | USB frames |
| --- | ---: | ---: | ---: | ---: |
| Full LibreHardwareMonitor refresh for both | 0.165% | 0.153% | 0.318% | 901 |
| Intel package and Windows WDDM | 0.084% | 0.154% | 0.238% | 901 |
| Intel package and NVIDIA NVML | 0.043% | 0.124% | 0.167% | 900 |

The sequence was full refresh → NVML → WDDM → WDDM → NVML → full refresh. Each 34-second block contributed its middle 30 seconds. We added both blocks' CPU times and divided by their combined elapsed time and the processor count. The renderer missed zero scheduled slots across the six windows.

The tray column is the most useful comparison for the sensor code. Its CPU use dropped when we avoided a full device refresh. Renderer time also varied between blocks, so the whole change in combined CPU cannot be attributed to the sensor APIs. [Download the six block totals](development.csv).
