# MatePower Community

[Download the Windows x64 trial](https://github.com/suyuyao2005-create/MatePower/releases/download/v0.5.0/MatePower-Community-0.5.0-Trial-x64.zip) · [All files and SHA-256 checksums](https://github.com/suyuyao2005-create/MatePower/releases/tag/v0.5.0)

A local Windows x64 power advisor with optional per-device calibration. The current interface is Chinese. [中文说明](README.md)

**0.5.0 preview.** Unsigned. No open-source license has been granted. The installer and recovery workflow still need live validation on additional systems.

![Simulated power comparison](assets/screens/demo-2.png)

## Try it

- Use a supported Windows 10 or 11 x64 PC with .NET Framework 4.8. For a synthetic walkthrough, close any existing Community instance and run the portable executable with `--demo`.
- Setup also serves as the recovery utility. Choose the first button to install for the current user. Installation reads available power settings to establish an initial snapshot. It does not apply a strategy.
- The first five tabs show hardware, policy previews, calibration, recovery, and battery estimates with a shareable compatibility preview. All power writes require confirmation. The JSON report omits exact model, account, paths and setting values. Review before sharing.
- The policy preview includes editable, named local profiles. The display page can opt into event-based switching for an installed build on Windows 11. DRR detection uses the active Windows path, virtual modes and validation, independent of any panel model. An unconfirmed candidate requires manual activation and readback. For fewer blank screens, keep DRR on both sides or choose a fixed AC rate matching the DRR signal. The latter skips automatic physical mode changes. Drivers can still blank the screen.
- The activity page offers a one-shot CPU and GPU usage sample for the current session. It does not estimate per-process watts, retain results on disk or alter other applications.
- Calibration is optional. Quick screening takes 140 to 280 seconds of sampling plus hardware checks and restoration. An optional separate AC comparison takes about two minutes. Tests temporarily change supported CPU preferences, frequency and state limits, and boost while running an intermittent single-thread task. Avoid concurrent tuning tools.
- To recover, exit Community and reopen Setup or run `MatePower.Recovery.exe` in `%LOCALAPPDATA%\MatePowerCommunity`. Resolve interrupted work first. The app keeps up to ten undo entries per plan and side, plus initial values for settings it manages. Unknown or externally changed settings can block recovery.
- Uninstall from Windows Installed Apps. Recovery and local data are retained by design. Do not delete those files until you have recovered any settings you need.

Build with `./build.ps1 -Test` on Windows x64. Package with `./release.ps1` in PowerShell 7.4 or newer. Builds have no external NuGet dependencies. No telemetry, active service or automatic uploads.
