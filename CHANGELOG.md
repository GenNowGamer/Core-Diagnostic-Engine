# CDE — Core Diagnostic Environment

**Version:** 1.0.0 (Beta)  
**Build Date:** 2026-05-22  
**Platform:** UEFI USB / WinPE (Windows 10 ADK)

---

## Overview

CDE is a bootable USB diagnostic suite built on Windows PE. It boots via UEFI from a FAT32 USB drive into a **rEFInd** graphical menu (see `EFI\boot\refind.conf` — currently **CDE WinPE** and **CHU**; Microsoft `memtest.efi` is a separate boot payload via `Ensure-BootArtifacts.ps1`, WinPE `Invoke-PreBootTool.ps1`, or `CDEBoot.efi`). Once WinPE loads, `startnet.cmd` auto-launches `ToolkitGUI.exe` (Windows portable entry: `CDE.exe`), which presents a full-screen branded WPF boot menu — replacing the legacy text-based CMD menu. After entering the toolkit, use sidebar **System Health Check** for catalog-driven vitals, deep system, system audit, and security audit checks (not hardware line tests, SMART analyzer, Defender, or CST — those live under **Diag & Repair** and **Malware Cleanup**), **Diag & Repair** for PC-Doctor-style CPU/Memory/Storage line tests plus CST security scan (Quick/Extended), and per-tool workflows from **Malware Cleanup**, **Post-Op Cleanup**, and other sidebar views. **CHU** pre-boot hardware runs via rEFInd → **`CHUPrep.efi`** → **`CoreDiag.efi`** (PC-Check text or GOP UI depending on firmware) — see `Core Hardware Utility\UEFI\DIAGNOSTICS_IMPROVEMENT_PLAN.md` and `session_handoff.md` (2026-07-22 FPU/stress; 2026-07-21 fault-detection; 2026-07-06 display/boot).

The project mirrors the architecture of the proven MRI diagnostic platform while integrating CDE-specific tooling including the Core Hardware Utility (CHU) UEFI application and the Core Security Tool (CST) PowerShell module.

**Source repository:** [GenNowGamer/Core-Diagnostic-Engine-Source](https://github.com/GenNowGamer/Core-Diagnostic-Engine-Source) (private) | **Public Releases:** [GenNowGamer/Core-Diagnostic-Engine](https://github.com/GenNowGamer/Core-Diagnostic-Engine). Clone is source-only; run `App/Publish-ToolkitGUI.ps1` after clone and acquire large binaries per `Tools/PLACEHOLDER_ACQUISITION.md`.

## Session Update (2026-12-19 — Dedicated Vulnerable Drivers Section in CstLiveScanView & CST Hardening)

- **Dedicated Vulnerable Drivers Section (`App\ToolkitGUI\Views\CstLiveScanView.xaml`, `App\ToolkitGUI\Views\CstLiveScanView.xaml.cs`, `App\ToolkitGUI\Services\ProcessAnalyzerCstResultService.cs`):**
  - Added a dedicated **VULNERABLE DRIVERS (GUARDED REMOVAL)** card between **FINDINGS** and **SUPPRESSED AUDIT FINDINGS** (hidden automatically when no driver findings exist), complete with its own **Select** checkbox column and **Review Driver Removal...** button wired to the guarded preflight & confirmation workflow—keeping driver package removal 100% separate from standard file Quarantine/Remove.
  - Fixed quoted-path `File.Exists` checks (e.g., `"C:\Program Files\TeamViewer\TeamViewer_Service.exe"`) and labeled non-file items cleanly as `Review only (Service)` instead of `File not found`.
- **CST Driver Remediation Hardening (`Security\CST\CoreSecurityTool.ps1`, `Security\CST\Cst.PersistenceExtended.ps1`, `App\ToolkitGUI\Services\CstRemediationService.cs`):**
  - Guarded `Read-Host` against redirected stdin and non-interactive hosts so background GUI calls never hang.
  - Fixed post-delete verification in `Invoke-CstRemoveLolDriverPackage` so removing a DriverStore package when the detected path is in `System32\drivers\` reports success with a clear note rather than throwing a false failure.
  - Added preflight JSON key scoring (`CanProceed`, `PublishedInf`, `Checks`) in `CstRemediationService.ScoreRemediationPayload`.
  - **Verified:** `dotnet build "App\ToolkitGUI\ToolkitGUI.csproj" -c Release` (`0 Error(s)`), `ToolkitGUI.Tests` (`167/167 PASS`), `Test-CstVulnerableDriverRemediation.ps1` (`PASS`), and SHA-256 parity between `Core Security Tool\CST\` and `Toolkit\Security\CST\`.

## Session Update (2026-12-18 — CST Vulnerable Driver Remediation)

- **CST Vulnerable Driver Remediation (`App\ToolkitGUI\Services\CstRemediationService.cs`, `App\ToolkitGUI\Views\CstFindingsOperatorDialog.xaml`, `Security\CST\CoreSecurityTool.psm1`):**
  - Added a separate, explicit-confirmation action for a single LOLDrivers finding. CDE now calls CST's read-only `Preflight` operation and presents the published INF, provider/class, driver path/hash, exact package command, verified-backup plan, and per-check `Verified`/`Blocked`/`Warning` results before a Yes/No dialog that defaults to No. After approval, it passes the distinct confirmation ID to CST, which repeats the safety checks, exports and hash-verifies the package, and removes only the Driver Store package with `pnputil /delete-driver` (without `/uninstall` or `/force`). The rollback manifest records the backup and supports re-adding the package. SetupAPI is historical context only, unknown application dependencies remain a risk, and no zero-impact guarantee is possible. It does not expose drivers to ordinary file Remove/Quarantine, supports live Windows only, and reports partial failures explicitly.

## Session Update (2026-12-17 — Diag & Repair UI Upgrades, Live Windows & WinPE Pitfall Audit, User Transparency Audit)

- **Diag & Repair UI & Remediation Upgrades (`App\ToolkitGUI\Views\DiagAndRepairView.xaml`, `App\ToolkitGUI\ViewModels\WorkflowViewModels.cs`):**
  - Added a dedicated **Graphics (GPU)** section and **GPU 3D / VRAM Stress Test** row in `TestTree` with live status, detail, and duration updates.
  - Updated `OpenStabilityCertificateAsync()` to launch the user's default web browser (`ResolveDefaultBrowserExe()`), pass real CPU/Memory/GPU/Overall results from `TestTree` (`BuildCertificateSummaries()`), and save certificates to the persistent `Logs\` folder (`ReportPathHelper.GetOperatorLogsRoot()`) with a read-only ISO fallback to `%TEMP%`.
  - Replaced the separate CST popup dialog in **Diag & Repair** with a live inline 3px CST progress bar and an expandable **Core Security Tool** findings panel featuring **Quarantine Selected**, **Remove Selected**, and **Ignore Selected** buttons.
- **Full Live Windows & WinPE Pitfall Audit (32 Fixes):**
  - **Deadlocks & Pipe/Encoding Safety:** Drained stdout/stderr concurrently in `RunGpuStressAsync()` and `OpenStabilityCertificateAsync()` to eliminate Extended GPU Stress 4 KB pipe deadlocks; set `WorkingDirectory` and UTF-8 redirected `[Console]::OutputEncoding` in `Toolkit.Core.psm1`; replaced non-ASCII `·` and `—` string literals in `Toolkit.Core.psm1` with ASCII/HTML entities; cleared `ps.Streams` after GPO-safe `Set-ExecutionPolicy -ErrorAction SilentlyContinue` in `PowerShellService.cs`; added a 450 ms propagation wait for `cancel.flag` on elevated workflow cancellation; forwarded `CDE_ACTIVE_CASE_ID` in `Toolkit.Elevation.psm1`.
  - **WinPE Safety & Guards:** Fixed `Get-EnvironmentMode` in `Toolkit.Core.psm1` to check `Test-Path 'HKLM:\SYSTEM\CurrentControlSet\Control\MiniNT'`; guarded `Get-NetAdapter` in WinPE; added WinPE `X:\` and offline edition-detection guards in `OSRepair.ps1` (`SFC`, `DISM`, `OfflineUpdateUninstall`, `Get-DismWimIndex`, `Invoke-ProfileBakRepair`) and `ResetWindowsHelloNgc.ps1`; guarded `ShellFileOpenHelper.cs` for `.pdf` files in WinPE; filtered live-Windows `shell` actions in `SystemHealthReviewHelper.cs`; removed `Verb = "runas"` and added `WinPESupport` warnings in `ToolsLibraryView.xaml.cs`; updated `startnet.cmd` `:TRY_DRVLOAD` to use delayed expansion (`!INF_PATH!`) for OEM driver paths with `()` or `&`; replaced `wmic` in `SyncUSB.bat` with `[IO.DriveInfo]::VolumeLabel` for Win11 24H2+.
  - **OS Repair, Process Explorer & View Polish:** Wrapped `winmgmt` Stop/Start in `OSRepair.ps1` `Invoke-WmiRepositoryRepair` with `try/catch`; added `SecurityPermissionsReset`, `WmiRepositoryRepair`, and `ProfileBakRepair` to `RequiresOsRepairConfirmation`; moved Process Explorer DLL signature checks off the UI thread and replaced `CreateFromSignedFile` with real `WinVerifyTrust` verification + self-termination guard in `KillAsync`; added `_isScanning` guard in `ChuResultsViewModel`, single auto-scan guard in `SmartAnalyzerView`, `ActiveWorkOrderChanged` unsubscribe in `DashboardView`, `-ToolName All` dispatch in `BackupAndImage.ps1`, and removed 4 dead `RunResetNgcAsync` copies.
- **Full User Transparency Audit (28 Improvements):**
  - **Pre-Execution Confirmations (`defaultNo: true`):** Added/upgraded plain-English confirmation dialogs across OS Repair (`ModernShellRepair`), S.M.A.R.T. Short/Extended DST, CST Live Scan (`Quarantine`, `Remove`, `Restore`), Diag & Repair Inline CST, Hijack & Scam Repair, Disk & Boot Repair (`RestoreDriver`, `DisableDriver`, `RestoreBcd`, `SuspendBitLocker`), Post-Op (`Restore Hosts File`), Startup Manager Services tab (`Stop`, `Restart`, `SetStartupType`), and Process Explorer (`Suspend`).
  - **Visual Progress & Cancellation:** Added `IsProgressIndeterminate` in `WorkflowViewModelBase.cs` to eliminate stuck-at-0% bars across `OSRepairView`, `BackupAndImagingView` (+ **Cancel** button), `PostOpView`, `MalwareCleanupView`, `DiagAndRepairView`, and `FastFixesView`; added progress bars/busy indicators across `BootloaderRepairView`, `StorageRecoveryView`, `SmartAnalyzerView` (+ **Cancel DST**), `CstLiveScanView` (Restore), `ProcessAnalyzerView` (module signature scan, CST scan, async SHA-256), `ToolsLibraryView` (chunked download `%`/MB, async zip extract, custom import), `DashboardView` (Work Order close/export), `ChuResultsView` (Refresh), `HijackRepairView` (dynamic `RunningOperationText`), and `SystemHealthViewModel` (0-selected prompt).
  - **Verified:** `dotnet build "App\ToolkitGUI\ToolkitGUI.csproj" -c Release` (`0 Error(s)`), `Test-PostMalwareOsResets.ps1` (`PASS`), `Test-DriverBackupAndCustomDrivers.ps1` (`PASS`), `Test-HardwareTelemetryAndStress.ps1` (`PASS`).

## Session Update (2026-12-17 — Post-Malware OS Resets, Driver Backup/CustomDrivers, Live Telemetry & GPU Stress, Root CA UX)

- **Deeper Post-Malware OS Resets (`Scripts\Workflows\OSRepair.ps1`, `App\ToolkitGUI\ViewModels\WorkflowViewModels.cs`, `Scripts\Tests\Test-PostMalwareOsResets.ps1`):**
  - Added `WmiRepositoryRepair` (`winmgmt /verifyrepository`, `/salvagerepository`, and guarded `/resetrepository`) and `SecurityPermissionsReset` (`secedit /export` backup, `secedit /configure` against `defltbase.inf` accepting exit codes `0` and `3`, `.sdb`/`.jfm` cleanup, domain-joined note, and non-destructive locale-independent SID `icacls /grant` on core folders) with WinPE `N/A` guards and GUI wiring (`Test-PostMalwareOsResets: PASS`, `Test-Win11ModernRepairs: PASS`).
- **Field-Friendly Backup Host Drivers & USB `CustomDrivers\` Drop-In (`Scripts\Workflows\BackupAndImage.ps1`, `Scripts\WinPE\startnet.cmd`, `CustomDrivers\README.txt`, `App\ToolkitGUI\ViewModels\WorkflowViewModels.cs`, `Scripts\Tests\Test-DriverBackupAndCustomDrivers.ps1`):**
  - Added `BackupHostDrivers` supporting both Live Windows (`dism /Online /Export-Driver`) and WinPE offline OS (`dism /Image:<root> /Export-Driver`) with `X:` rejection, free-space checks, and `driver_backup_manifest.json` verification.
  - Updated `Scripts\WinPE\startnet.cmd` to auto-load x64 `.inf` drivers from `%CDE_ROOT%\CustomDrivers` via `drvload.exe` before `ToolkitGUI.exe` launches, skipping `x86`/`arm64`/`ia64` folders and logging to `X:\Windows\Temp\cde_custom_drivers.log` (`Test-DriverBackupAndCustomDrivers: PASS`).
- **Live Hardware Sensor Telemetry & Real 3D/VRAM Stress Testing (`App\CdeGpuDiagCli\`, `Scripts\Workflows\HardwareCpuTests.ps1`, `Scripts\Core\New-HardwareStabilityCertificate.ps1`, `App\ToolkitGUI\Views\DiagAndRepairView.xaml`, `Scripts\Tests\Test-HardwareTelemetryAndStress.ps1`):**
  - Added 100% driverless, AV-clean 3-tier telemetry (`nvidia-smi`, AMD `atiadlxx.dll`, and Windows WMI/ACPI fallback — no `WinRing0` kernel driver) and `sensors` / `sensors --watch` commands to `CdeGpuDiagCli`.
  - Added `stress` command using `Vortice.Direct3D11` + `Vortice.D3DCompiler` for sustained TDR-safe D3D11 compute slices, scaled VRAM pattern readback verification, thermal safety cutoffs, and 1s live telemetry sampling.
  - Wired `sensors --watch --stop-file` as a sidecar during `RunCpuStressTest` in `HardwareCpuTests.ps1`, created the print-ready HTML/SVG `New-HardwareStabilityCertificate.ps1` generator, and added **GPU 3D/VRAM Stress** + **Stability Certificate** buttons in `DiagAndRepairView` (`Test-HardwareTelemetryAndStress: PASS`).
- **Publish Drift Check Fix (`App\Publish-ToolkitGUI.ps1`):**
  - Skipped runtime CST threat-feed files under `rules\*` in the CST drift check so auto-downloaded definitions no longer abort `Publish-ToolkitGUI.ps1` / `CDE-Dev-Advisor` while still protecting CST `.ps1`/`.psm1` source files.
- **Root CA Certificate Audit UX & Deduplication (`Scripts\Core\SecurityAuditChecks.ps1`, `App\ToolkitGUI\Services\SystemHealthReviewHelper.cs`):**
  - Deduplicated mirrored `LocalMachine\Root` / `CurrentUser\Root` certificates by thumbprint, added store paths, creation dates, and plain-English classifications, and added a direct **Inspect Certificate** button opening Windows' native certificate viewer on the flagged thumbprint.

## Session Update (2026-12-16 — Offline WinPE Parity & CST WinPE Findings Visibility)

- **CST WinPE Findings Visibility (`App\ToolkitGUI\Views\CstLiveScanView.xaml`):**
  - Fixed a layout squish bug on 768p/600p WinPE screens where the fixed `Height="200"` Suppressed Audit Findings card could collapse the main **FINDINGS** grid to zero pixels; gave **FINDINGS** `MinHeight="180"` and made **SUPPRESSED AUDIT FINDINGS** a collapsed-by-default `Expander` (`165/165` `ToolkitGUI.Tests` passed).
- **Shared Offline Hive Helpers (`Scripts\Core\OfflineRuntime.ps1`, `Scripts\Core\Toolkit.Core.psm1`, `Scripts\Tests\Test-OfflineRuntimeHelpers.ps1`):**
  - Added and exported `Get-OfflineActiveControlSetName`, `Get-OfflineUserProfiles`, and `Invoke-WithOfflineUserHive` (safe `reg load`/`reg unload` with GC + retry for `NTUSER.DAT`; `5/5` tests passed).
- **Offline `StartupApproved` & `Winlogon` Reset (`Scripts\Core\StartupApproved.ps1`, `Scripts\Core\HijackRepairHelpers.ps1`):**
  - Enabled offline `StartupApproved` updates (`OFFLINE_SOFTWARE` + per-user `NTUSER.DAT`) and offline `Winlogon` (`Userinit` / `Shell`) resets (`70/70` passed in `Test-StartupManagerCoverage.ps1`).
- **Offline `HijackRepair` Parity (`Scripts\Core\HijackRepairHelpers.ps1`):**
  - Added offline WinPE support for Browser Audit/Repair (profile files + `OFFLINE_SOFTWARE\Policies`), Network Repair (per-user `NTUSER.DAT` proxy/PAC reset + NRPT/hosts), Security Tampering Audit/Repair (Defender policies, `EnableLUA`, `mpssvc`), and Remote-Access Inventory (`Test-HijackRepairHelpers.ps1` & `Test-OfflineHostsPath.ps1` passed).
- **Offline `PostOp` Parity (`Scripts\Workflows\PostOp.ps1`):**
  - Enabled offline Browser Cache Cleanup across `$env:OFFLINE_WINDOWS_ROOT\Users\*` and offline Service Start-Type Restoration in `HKLM:\OFFLINE_SYSTEM\<ControlSet>\Services\*` (`15/15` passed in `Test-PostOpCleanup.ps1`).
- **Interactive Process Explorer Upgrade (`App\ToolkitGUI\Services\ProcessControlService.cs`, `ProcessAnalyzerViewModel.cs`, `ProcessAnalyzerView.xaml`, `ProcessAnalyzerView.xaml.cs`, `ProcessControlServiceTests.cs`):**
  - Added Suspend/Resume (`NtSuspendProcess`/`NtResumeProcess`), bottom-up Kill Process Tree with protected/self-PID guards, shared right-click `ContextMenu` on flat grid & parent/child tree, catalog-aware DLL signature verification (`wintrust.dll`) with **Unsigned / Suspicious Only** filter, and cached SHA-256 + opt-in VirusTotal browser lookup with WinPE clipboard fallback (`173/173` `ToolkitGUI.Tests` passed).

## Session Update (2026-12-14 — Windows 10/11 Workflow & Tool Dependability Hardening)

- **Shared Process Timeout Helper (`Scripts\Core\Toolkit.Core.psm1`):**
  - Added and exported `Invoke-CdeExternalProcessWithTimeout` (async stdout/stderr reads + `WaitForExit($TimeoutMs)` + `Kill()` on timeout) so external tools cannot hang workflows or deadlock output pipes.
- **System Health Check (`Scripts\Workflows\SystemHealthCheck.ps1`, `Scripts\Core\HealthChecks.ps1`, `SystemAuditChecks.ps1`, `SecurityAuditChecks.ps1`, `HijackRepairChecks.ps1`, `HealthCheckOrchestrator.ps1`):**
  - Isolated per-check execution and post-processing passes in `try/catch` blocks; added outer `try/catch` to `Invoke-StartupAudit`, `Invoke-RansomwareRecoveryAudit`, `Invoke-MinerBehaviorAudit`, `Invoke-ClickFixStealerAudit`, `Invoke-AdvancedPersistenceAudit`, and `Invoke-RootCaAudit`.
  - Added timeouts to `powercfg /a` & `/sleepstudy`, `CdeBehaviorCollector.exe`, `reagentc.exe`, `netsh winhttp`, `Invoke-DefenderScan` (900s cap), and `-OperationTimeoutSec 30` on `Get-CimInstance` queries.
  - Fixed non-English `Get-WinEvent` empty-result detection (`FullyQualifiedErrorId`), `InvariantCulture` decimal parsing in `modern_standby_health`, and `$env:SystemDrive` profile path resolution.
- **Malware Cleanup (`Scripts\Workflows\MalwareSweep.ps1`, `HijackRepair.ps1`, `Scripts\Core\HijackRepairHelpers.ps1`, `HijackRepairFindings.ps1`):**
  - Isolated `All` bundle steps in `MalwareSweep.ps1` and `HijackRepair.ps1`; added `$env:TEMP` fallbacks for read-only media in `Get-HijackBackupRoot`, `Get-HijackScansRoot`, and `Save-HijackScanSnapshot`.
  - Added `-OperationTimeoutSec 30` to `root\SecurityCenter2` AV queries, guarded `"session": null` in Chromium prefs, wrapped `Repair-HijackFirefoxPrefs`, `Get-LnkShortcutTarget`, `Invoke-HijackNetworkRepair`, `Get-HijackStructuredFindings` collectors, and `Invoke-HijackRepairSelectedFindings`.
- **OS Repair (`Scripts\Workflows\OSRepair.ps1`, `ResetWindowsHelloNgc.ps1`):**
  - Fixed `ResetWindowsHelloNgc.ps1` pre-flight `UnauthorizedAccessException` on `SYSTEM`-protected `Ngc` folders, switched ACL commands to locale-independent SID `*S-1-5-32-544`, and added `$env:TEMP` backup fallback.
  - Hardened `OSRepair.ps1` `Invoke-CommandCaptured` with `Invoke-CdeExternalProcessWithTimeout`, added bounded 20s `Invoke-OsRepairServiceAction` for Windows Update / WSearch services, added `ProfileBakRepair` to elevation relay, defaulted `$WindowsDir` to `$env:SystemRoot` on live Windows, and isolated `All` mode & `OfflineUpdateUninstall` `ListPackages`.
- **Disk & Boot Repair (`Scripts\Workflows\Bootloader.Common.ps1`, 5 `Bootloader*.ps1` wrappers, `DriverBootLoopBreaker.ps1`, `PartitionTableBackup.ps1`, `StorageRecovery.ps1`):**
  - Updated `Invoke-BootloaderCommandCaptured` and `PartitionTableBackup.ps1` (`diskpart.exe`) to use `Invoke-CdeExternalProcessWithTimeout`; forwarded `-SkipConfirmation:$Confirmed.IsPresent` in `BootloaderBcdRepair`, `BootloaderFixBoot`, `BootloaderFixMbr`, `BootloaderRebuildBcd`, and `BootloaderRebuildEfi`.
  - Replaced `& $bcdedit 2>&1` in `DriverBootLoopBreaker.ps1` with `Invoke-CdeExternalProcessWithTimeout`, added `$env:TEMP` fallback and empty/corrupt JSON manifest guards; hardened `StorageRecovery.ps1` against 0-byte reads, read-only media, and non-admin physical drive access.
- **Storage Recovery, Backup & SMART (`App\ToolkitGUI\Services\StorageRecoveryService.cs`, `Scripts\Workflows\BackupAndImage.ps1`, `SmartAnalyzer.ps1`):**
  - Fixed stdout/stderr deadlock and added 5s/30s timeouts + `%TEMP%` fallbacks and enumeration error handling in `StorageRecoveryService.cs`.
  - Fixed `BackupAndImage.ps1` `Resolve-BackupDest` to require `Free -gt 0` and exclude `$env:SystemDrive`; wrapped `SmartAnalyzer.ps1` `Query` mode in `try/catch` and broadened access-denied detection.
- **Post-Op Cleanup, Uninstall Manager, Tools Library & Fast Fixes (`Scripts\Core\PostOpCleanup.ps1`, `Scripts\Workflows\PostOp.ps1`, `UninstallManager.ps1`, `FastFixes.ps1`, `ValidateTools.ps1`, `Scripts\Invoke-PreBootTool.ps1`, `App\ToolkitGUI\Views\ToolsLibraryView.xaml.cs`):**
  - Fixed pipe deadlock/timeouts in `PostOpCleanup.ps1`, isolated `All` mode & dynamic OS drive paths in `PostOp.ps1`, and added 45s command / 20s service timeouts, error handling, and locale-safe `SetHighPerf` GUID parsing in `FastFixes.ps1`.
  - Fixed PS 5.1 single-token `InspectLeftovers` crash, non-numeric `EstimatedSize`, empty/single-item JSON array, `.ps1` uninstaller launch, timed-out process kill, `ForceRemove` error handling, and MSI `1605` handling in `UninstallManager.ps1`.
  - Added 3-minute 7-Zip timeout and `try/catch` around `LaunchTool_Click` / `TryResolveOfflineWindowsRoot` in `ToolsLibraryView.xaml.cs`; isolated `ValidateTools.ps1` `Run-Tool` and fixed `Invoke-PreBootTool.ps1` reboot fallback on full Windows.
- **Offline WinPE DISM `/ScratchDir` & Summary (`Scripts\Workflows\OSRepair.ps1`):**
  - Creates a temporary `Temp\CDE_DISM_Scratch` folder on the target Windows drive for offline DISM `/CheckHealth` and `/RestoreHealth` (preventing WinPE `X:` scratch-space warnings/failures) and appends a plain-English `DISM Summary:` fallback when offline `CBS.log` has no servicing summary.
- **Tools Library Custom Tools & Visual UX Upgrade (`App\ToolkitGUI\Services\CustomToolsService.cs`, `Views\ToolsLibraryView.xaml*`, `App\ToolkitGUI.Tests\CustomToolsServiceTests.cs`):**
  - Added **Browse File (.exe / .zip)...** and **Browse Folder...** import support for `.exe` (portable & setup installers), folders, and `.zip` archives into `Tools\Custom\` with automatic newer-version overwrite, multi-`.exe` picker, Zip-Slip/`.lnk`/read-only guards, wider Categories sidebar with count badges, and compact `● Ready` status pills (7/7 `CustomToolsServiceTests` passing; published via `App\Publish-ToolkitGUI.ps1`).
- **Verification:** PowerShell 5.1 AST parse checks passed across all modified scripts; `Test-SystemHealthCheck*`, `Test-HealthCheck*`, `Test-SkippedHealthChecks`, `Test-WorkflowHealthSemantics`, `Test-HijackRepairHelpers`, `Test-CstStructuredResults`, `Test-SecurityAuditOutputFormat`, `Test-BootloaderCommon` (16/16), `Test-StorageRecovery` (7/7), `Test-PostOpCleanup` (15/15), `Test-UninstallManager` (11/11), `dotnet test --filter StorageRecoveryTests` (20/20), and `dotnet build ToolkitGUI.csproj` (0 errors) all passed.

## Session Update (2026-12-13 — Taskbar Tabbed Workspace, PDF/Obfuscar Fixes & Diagnostic Accuracy)

- **Taskbar-Style Tabbed Workspace Shell (`App\ToolkitGUI\Services\WorkspaceTabManager.cs`, `MainWindow.xaml*`, `Views\CstLiveScanView.xaml*`, `Views\WorkflowExecutionView.xaml*`, `ViewModels\WorkflowViewModelBase.cs`, `WorkflowViewModels.cs`, `MainViewModel.cs`):**
  - Replaced separate modal workflow/CST scan windows with an in-shell tabbed workspace hosted in `MainWindow` (`ActiveTabContent`) and a permanent 40px bottom taskbar with `◀`/`▶` scroll buttons, mouse-wheel scrolling, `MaxWidth="150"` ellipsis, an `All Open Tabs` / `Close Inactive` overflow menu, and a running-task close guardrail.
  - Added `CstLiveScanView` (with an always-visible **SUPPRESSED AUDIT FINDINGS** panel) and `WorkflowExecutionView` as genuine `UserControl`s, fixed inherited black text on dark surfaces (`TextElement.Foreground` in `MainWindow.xaml`), and added an `OverallHealth` rollup fallback from `Findings` in `SystemHealthViewModel.cs`.
- **Reporting & Obfuscar Serialization Fixes (`App\ToolkitGUI\Services\TabularScanReportService.cs`, `DefenderScanResultService.cs`, `ProcessAnalyzerCstResultService.cs`, `App\CdeGpuDiagCli\Program.cs`):**
  - Replaced obfuscated anonymous/record serialization in `TabularScanReportService.WriteJsonReport` and `CdeGpuDiagCli.RunTestAll` with `Dictionary<string, object?>` projections, resolving `A.A+B` / `ILLink` parameter-trimming crashes under Obfuscar (`CdeGpuDiagCli.exe test-all` verified passing all 6 GPU tests).
  - Aligned CST and Windows Defender **Open Report** buttons to generate and open `.pdf` reports rather than raw `.json`.
- **Diagnostics & Security Audit Accuracy (`Scripts\Core\EventFindingClusters.ps1`, `HealthChecks.ps1`, `SecurityAuditChecks.ps1`):**
  - Added `Get-CdeVolumeGuidLabelMap` and `Resolve-EventVolumeGuidLabels` to annotate `\\?\Volume{...}` GUIDs with drive letters/labels or `[Unmounted / Disconnected Volume - not currently attached]`, and downgraded unmounted-only File System Corruption clusters from `Fail` to `Warn`.
  - Removed informational Event ID `3089` from `hvci_driver_conflicts` and excluded CDE's own executables (`ToolkitGUI`, `CDE`, `CDE-Manager`, `Cde*`, `Cst*`) from triggering `ReliabilityMonitor` instability warnings.
  - Fixed `"Argument types do not match"` in `sec_clickfix_stealer`, `sec_advanced_persistence`, and `sec_root_ca_audit` (`$findings.ToArray()`) and added `Equifax`, `SECOM`, `Hotspot 2.0`, and `Malwarebytes` to `sec_root_ca_audit`'s known-issuer allowlist.
- **Verification:** `App\Publish-ToolkitGUI.ps1` succeeded (0 errors), `CdeGpuDiagCli.exe test-all` passed all 6 GPU tests with valid JSON, PowerShell syntax parsed cleanly, and read-only audit sweeps of `SystemHealthCheck.ps1`, `StartupManager.ps1` (22 items, 0 false positives), `ProcessAnalyzer.ps1` (242 processes, 0 false positives), and `Cde*Cli.exe` helpers passed.

## Session Update (2026-12-13 — Modern Windows 11 Diagnostics, BSOD/BitLocker/ClickFix & OS Repairs)

- **Phase 1 — BSOD Forensics & WinPE Driver Boot-Loop Breaker (`App\CdeDumpCli\`, `Scripts\Core\HealthChecks.ps1`, `HealthFindingCorroboration.ps1`, `Scripts\Workflows\DriverBootLoopBreaker.ps1`, `App\ToolkitGUI\Views\BootloaderRepairView.xaml*`):**
  - Added `CdeDumpCli` (.NET 8 native `DbgEng` wrapper staging Windows SDK `dbgeng.dll`/`dbghelp.dll`/`dbgcore.dll`/`symsrv.dll` under `Native\x64\` with `NativeLibrary.Load` preloading, dump header validation, per-dump timeout, and opt-in `--online-symbols`), wired into `App\Publish-ToolkitGUI.ps1`.
  - Added `bsod_minidump_analysis` (corroborated with `BugCheck 1001`) and `hvci_driver_conflicts` (`Win32_DeviceGuard` + `CodeIntegrity/Operational` `3077/3089/3004`).
  - Added `DriverBootLoopBreaker.ps1` (WinPE-gated `DisableDriver`/`RestoreDriver` with boot-critical driver/group allowlists and JSON rollback manifests) and folded controls into `BootloaderRepairView`.
- **Phase 2 — BitLocker Support & Platform Security Readiness (`Scripts\Customize-WinPE.ps1`, `Scripts\Core\BitLockerSupport.psm1`, `WinPE_OfflineStartup.ps1`, `HealthChecks.ps1`, `BootloaderRepairView.xaml*`):**
  - Added `WinPE-SecureStartup` and `WinPE-FMAPI` to `Customize-WinPE.ps1`, created `BitLockerSupport.psm1` (`manage-bde.exe`-backed), wired WinPE locked-volume detection into `WinPE_OfflineStartup.ps1`, and added **BITLOCKER SAFETY** controls to `BootloaderRepairView`.
  - Added `platform_security_readiness` (TPM 2.0, UEFI Secure Boot, and Windows UEFI CA 2023 `db` enrollment).
- **Phase 3 — ClickFix/InfoStealer, Stateful Persistence, Root CA & Offline Winlogon (`Scripts\Core\SecurityAuditChecks.ps1`, `HijackRepairChecks.ps1`, `Scripts\Workflows\StartupManager.ps1`):**
  - Added `sec_clickfix_stealer` (`RunMRU` + `PSReadLine` history), `sec_advanced_persistence` (IFEO, LSA `Security Packages`, Print Monitors, live WMI `root\subscription`), `sec_root_ca_audit`, and WinHTTP/DoH checks inside `sec_network_hijack`.
  - Enabled offline Winlogon (`Userinit`/`Shell`) reset & undo in `StartupManager.ps1`.
- **Phase 4 — Modern Windows 11 Repairs (`Scripts\Workflows\ResetWindowsHelloNgc.ps1`, `OSRepair.ps1`, `App\ToolkitGUI\ViewModels\WorkflowViewModels.cs`):**
  - Added `ResetWindowsHelloNgc.ps1` (Live & WinPE, backup-before-clear), `ProfileBakRepair` (`.bak` collision restore with `reg.exe export` backups), and `ModernShellRepair` (core inbox Appx re-registration + `WSearch` restart), wired into `OSRepairViewModel`.
- **Phase 5 — Modern Hardware & Power Diagnostics (`Scripts\Core\HealthChecks.ps1`, `Config\HealthCheckCatalog.json`):**
  - Added `modern_standby_health` (`powercfg /sleepstudy` S0ix drain >5%/hr with graceful `N/A`), `firmware_microcode_audit` (SMBIOS BIOS age & Intel 13th/14th Gen desktop `< 0x12B` microcode), and `nvme_pcie_link_health` (downgraded PCIe link width/speed).
- **Verification:** `CdeDumpCli` and `ToolkitGUI` Release builds passed (0 errors); `Test-ScriptSyntax.ps1` (131/131), `Test-HealthCheckCatalog.ps1`, `Test-EnvironmentCapabilityMatrix.ps1`, `Test-StartupManagerCoverage.ps1` (70/70), `Test-SystemHealthCheckPresets.ps1`, and all 5 new phase test scripts passed.

## Session Update (2026-12-13 — Background Workflow Execution, WinPE Offline DISM Hive-Lock Fix & Uninstall Manager Batch Queue)

- **Background Workflow Execution & Concurrency Safeguards (`App\ToolkitGUI\Services\WorkflowConcurrencyService.cs`, `Views\WorkflowExecutionWindow.xaml*`, `ViewModels\WorkflowViewModelBase.cs`, `MainWindow.xaml*`):**
  - Added **Run in Background** to `WorkflowExecutionWindow`, an **Active Jobs** pill in `MainWindow`'s header bar (with live progress and finished/failed restore), a centralized resource-lock conflict matrix preventing incompatible concurrent workflows while keeping read-only/independent tools accessible, and an exit guard in `MainWindow.OnClosing` (`dotnet build App\ToolkitGUI\ToolkitGUI.csproj -c Debug`: 0 errors).
- **WinPE Offline DISM Hive-Lock Fix & Hardening (`Scripts\Workflows\OSRepair.ps1`):**
  - Added `Invoke-WithOfflineHivesTemporarilyUnloaded` to temporarily unload and restore `Offline_SYSTEM`, `Offline_SOFTWARE`, and `Offline_SAM` across all WinPE offline DISM paths (`ListPackages`, `Invoke-SFC` WinPE fallback, `Invoke-DISM` offline, and `Invoke-OfflineUpdateUninstall`), preventing `DISM Error: 32` (`ERROR_SHARING_VIOLATION`) when the Offline OS is loaded.
  - Added `/ScratchDir` support on the target drive, actionable `Error: 32` / `hiberfil.sys` guidance, and `RemovePackage` short-circuiting when the offline image is locked (verified via PowerShell parser: 0 errors).
- **Uninstall Manager Leftover Race-Condition Fix (`Scripts\Workflows\UninstallManager.ps1`):**
  - Added `-AllowNonExistent` to `Test-SafeUninstallFolderPath` and updated `Remove-UninstallFolderSafe` so already-deleted leftover folders under safe roots return `"Folder already removed: ..."` instead of throwing `"Refusing to delete unsafe or blocked path"`.
  - Added two regression assertions to `SelfTest` (`Scripts\Tests\Test-UninstallManager.ps1` passed with 0 failures).
- **Multi-Select Sequential Uninstall & Auto-Remove Leftovers (`App\ToolkitGUI\Views\UninstallManagerView.xaml`, `UninstallProgressDialog.xaml`, `UninstallProgressDialog.xaml.cs`, `App\ToolkitGUI\ViewModels\ManagerViewModels.cs`):**
  - Added **Uninstall Selected (N)** toolbar button, **Auto-remove leftovers** toggle, scrollable queue progress dialog with **Cancel Remaining** support, and sequential queue runner with a single end-of-queue refresh (`dotnet build App\ToolkitGUI\ToolkitGUI.csproj -c Debug` passed with 0 errors).

## Session Update (2026-12-12 — Regression/Verification Hardening, Batch Exit-Code Propagation & Build-Advisor Audit)

- **Regression & Verification Pipeline (`Scripts\Tests\Test-ToolkitElevation.ps1`, `Test-SymptomFlowsE2E.ps1`, `Invoke-CdeRegressionSuite.ps1`, `App\Publish-Verify-Toolkit.ps1`, `App\Publish-ToolkitGUI-FullVerify.ps1`):**
  - Updated `Test-ToolkitElevation.ps1` to pass in both elevated (Administrator) and standard-user sessions.
  - Replaced Pester v4/v5 `Should` assertions in `Test-SymptomFlowsE2E.ps1` with native PowerShell 5.1 assertions and explicit `exit 0`/`exit 1`.
  - Reset `$global:LASTEXITCODE = 0` before each tier/smoke invocation in `Invoke-CdeRegressionSuite.ps1`, added `-SummaryJsonPath` (`last_regression_summary.json`) to surface exact failed tiers in `Publish-Verify-Toolkit.ps1`, and added an end-of-run `=== Verification Summary ===` block.
  - Upgraded `last-verify.json` (`schemaVersion = 2`) in `Publish-ToolkitGUI-FullVerify.ps1` to hash `ToolkitGUI.dll`, `ToolkitGUI.exe`, `CDE.exe`, `CDE-Manager.exe`, `CdeSmartCli.exe`, `CdeCpuSimdCli.exe`, `CdeGpuDiagCli.exe`, `CdeBehaviorCollector.exe`, `CstFileScanner.dll`, and `EFI\CDE\CoreDiag.efi`.
- **Batch Exit-Code Propagation & USB Sync Stamp (`Build-WinPE.bat`, `Create-ISO.bat`, `Prepare-USB.bat`, `SyncUSB.bat`, `Scripts\Prepare-BootableUSB.ps1`):**
  - Preserved real `%ERRORLEVEL%` / `SYNC_EXIT` / `RCODE` across `pause`, cancel, and error paths in all 4 `.bat` wrappers.
  - Added `.cde_sync_stamp.json` (`{ syncedUtc, gitHead, version }`) generation on the USB root after clean `SyncUSB.bat` and `Prepare-BootableUSB.ps1` completion.
- **Bootloader Repair XAML Event Binding Fix (`App\ToolkitGUI\Views\BootloaderRepairView.xaml`, `BootloaderRepairView.xaml.cs`):**
  - Moved `DiskMap.PartitionSelected += DiskMap_PartitionSelected` from XAML into code-behind so Obfuscar assembly obfuscation does not break event delegate binding.

## Session Update (2026-12-11 — JMicron USB S.M.A.R.T. Passthrough, Diag & Repair Custom Tests & Dynamic Dev Build-Advisor)

- **JMicron (`0xDF`) USB-to-SATA S.M.A.R.T. & Self-Test Support (`App\CdeSmartCli\Probes\SmartProbeEngine.cs`, `SmartDstRunner.cs`, `Scripts\Workflows\HardwareStorageTests.ps1`):**
  - Added JMicron (`0xDF`, ports `0xA0`/`0xB0`) vendor-specific SCSI ATA passthrough fallback after SAT-16/SAT-12 in `CdeSmartCli`, unlocking full S.M.A.R.T. attributes, temperature, and Short/Extended Drive Self-Tests on JMicron USB docking stations (verified on `VID_152D&PID_2352` / `PhysicalDrive4`).
  - Updated `HardwareStorageTests.ps1` so `SMART Thresholds Test` and `SMART Status Test` evaluate the `CdeSmartCli --scan` snapshot first (falling back to `CdeSmartReader` only when unavailable), and `SMART Short Self Test` skips cleanly as `N/A` on USB bridges that block all ATA commands.
- **Storage Recovery S.M.A.R.T. Enrichment (`App\ToolkitGUI\Services\StorageRecoveryService.cs`):**
  - Enriched `DiscoverPhysicalDiskTargets()` with `CdeSmartCli.exe --scan` status so USB drives with blocked passthrough report `Unavailable (USB bridge)` instead of falsely displaying `Healthy`, and drives with readable S.M.A.R.T. (e.g., `Warn`) display their real health status.
- **CST `CustomScan` Drive-Root & Error Surfacing (`Scripts\Core\SecurityAuditChecks.ps1`, `App\ToolkitGUI\Services\ProcessAnalyzerCstResultService.cs`):**
  - Normalized bare drive-letter targets (`J:` → `J:\`) before invoking `CoreSecurityTool.ps1` and surfaced `CST Error:` / `[WARN]` / `[ERROR]` stdout lines when no result artifact is produced.
- **Diag & Repair Per-Component Custom Tests (`App\ToolkitGUI\Views\DiagAndRepairView.xaml`, `ViewModels\WorkflowViewModels.cs`, `Scripts\Workflows\HardwareDiagnostics.ps1`, `HardwareStorageTests.ps1`):**
  - Added per-component checkboxes (`CPU`, `Memory`, each recognized `Hard Drive`, and `CST`) plus a highlighted **Custom Tests** button that runs only the checked categories/drive indices via `-ToolName Custom -CustomCategories ... -DriveIndices ...`.
- **Dynamic CDE Dev Build-Advisor (`App\DevBuildAdvisor\`):**
  - Added local artifact freshness checks (`publish-cde`, `build-winpe`, `chu-build`), live plugged-in CDE USB detection and file diff (`Find-CdeUsbDrive`, `Get-CdeUsbDiff`), always-selectable `create-iso` and `verify-full`, greyed-out disabled `Run` buttons for `Up to Date`/`Optional` situational actions, and a wider, non-clipping header layout (`1220×860`).
- **File Manager Hot-Plug Drive Detection & Hardening (`App\ToolkitGUI\Views\FileManagerView.xaml`, `FileManagerView.xaml.cs`):**
  - Added automatic `WM_DEVICECHANGE` hot-plug drive detection (`AttachDeviceChangeHook`, debounced + follow-up refresh for slow-mounting USB docks) with in-place `Computer` tree reconciliation, unified **Refresh** / `F5` / context-menu drive refresh (`RefreshPaneAndDrives`), and automatic pane clearing when an open drive is disconnected (`ClearPaneIfDriveRemoved`).
  - Added WinPE-safe **Show/Open in Windows Explorer** gating (`IsExplorerAvailable()`) with `try/catch` error reporting, O(N) batched bulk check/uncheck (`SuppressItemCheckUpdates`) with Assistant `ContextChanged` sync, Split View Cut → Paste source-pane refresh, and in-place left-hand `FolderTree` branch reconciliation (`ReloadChildFolders`, `RefreshTreeBranchesForPath`) after New Folder, Rename, Delete, Move, or Paste.
  - Changed skipped folder sizes (drive roots, `X:\`, large WinPE OS folders) to display `—` instead of `...`, fixed `_cstScanInProgress` to reset in `ShowLiveScan`'s `onFinished` callback, deferred `_topPath`/`_bottomPath` updates until directory load succeeds, unified toolbar and context-menu **Open** (`OpenSelectedInPane`), added ellipsis trimming + tooltip to `StatusText`, and gated background-menu **Copy/Move to other pane** on active selection.
- **Deterministic Dev Build-Advisor & Obfuscated CLI / PowerShell 5.1 Fixes (`App\DevBuildAdvisor\`, `App\Invoke-CdeObfuscation.ps1`, `App\CdeCpuSimdCli\`, `App\CdeGpuDiagCli\`, `App\CdeBehaviorCollector\`, `Scripts\Workflows\HardwareStorageTests.ps1`):**
  - Replaced `git status`-only heuristics in `Invoke-CdeBuildAdvisor.ps1` with deterministic canonical-source vs. built-output reconciliation (`publish-cde` against `ToolkitGUI.dll`/`CDE-Manager.exe`/`CDE_User_Guide.pdf` + `CDELauncher` against `CDE.exe`, `build-winpe` against `boot.wim`, live USB `Required`/`Up to Date`/`Not Connected`, ISO freshness, and `%LocalAppData%\CoreDiagnosticEngine\DevBuildAdvisor\last-verify.json` SHA-256 verification stamp written by `Publish-ToolkitGUI-FullVerify.ps1`).
  - Excluded self-generated KB files (`cde_kb.json`, `cde_kb_vectors.bin`) and transient SQLite sidecars (`*.db-shm`, `*.db-wal`, `*.db-journal`), reordered verification before USB/ISO in `dev-advisor-rules.json`, added the **Run in this exact order** banner, suppressed `#< CLIXML` progress spam + capped `ConsoleTextBox` at 200k chars, added a `requireAdministrator` UAC manifest (`app.manifest`) to `CDE-Dev-Advisor.exe`, and added Scenario 9 to `Test-CdeBuildAdvisor.ps1` (**27/27 passed**).
  - Replaced anonymous/internal serialized types with `Dictionary<string, object?>` / `public` DTO records in `CdeCpuSimdCli`, `CdeGpuDiagCli`, and `CdeBehaviorCollector` (fixing `System.Text.Json` `NotSupportedException` after Obfuscar) and replaced a UTF-8 em-dash on line 78 of `HardwareStorageTests.ps1` with ASCII `-` for clean PowerShell 5.1 parsing.
- **CDE Manager USB Exclusion & Removable-Drive Self-Target Guards (`Scripts\Prepare-BootableUSB.ps1`, `App\CdeManager\Services\UsbDriveDetector.cs`, `MainWindow.xaml`, `MainWindow.xaml.cs`):**
  - Added `"CDE-Manager.exe"` to `$excludedFiles` in `Prepare-BootableUSB.ps1` (matching `SyncUSB.bat`) so newly created bootable USB drives never receive a copy of CDE Manager.
  - Added `GetDriveLetter()` and `IsOnRemovableDrive()` to `UsbDriveDetector`, excluded the source toolkit's drive letter from `GetRemovableUsbDrives()`, added a `RemovableSourceBanner` warning when `CDE-Manager.exe` is launched from a removable drive, and added a same-drive target guard in `RunActionButton_Click()`.
- **CST Scan Results Post-Remediation UI Updates (`App\ToolkitGUI\Services\ProcessAnalyzerCstResultService.cs`, `Views\ProcessAnalyzerCstResultDialog.xaml`, `ProcessAnalyzerCstResultDialog.xaml.cs`):**
  - Updated `ProcessAnalyzerCstFindingRow` with `INotifyPropertyChanged` for `SelectionNote`, `CanRemediate`, `IsRemediated`, and `IsPickEnabled`, plus `MarkRemediated(statusLabel)`.
  - After **Remove** or **Quarantine**, succeeded rows are immediately unchecked, disabled, dimmed (`Opacity="0.55"`), and updated to `"Removed"` or `"Quarantined"` in the Note column; failed items report `"<Action> failed — file still present"`.
  - Updated `RefreshSelectionSummary()` to display `Remediated: N` and switch the top verdict pill to green **Remediated** once all actionable findings are resolved.
- **Dev Build-Advisor Verification Failure Reporting (`App\DevBuildAdvisor\Invoke-CdeBuildAdvisor.ps1`):**
  - When `verify-full` is not verified and a newer `CDE\Runtime\Data\publish_verify_*.json` report exists for the current binaries, surface the exact failed check name(s) (e.g., `Last verification failed: RegressionSuite (...)`) instead of the generic `"have not yet passed"` message.

## Session Update (2026-12-10 — Proprietary EULA, Clickwrap Gate, .NET Obfuscation & Private Source Repo Split)

- **Proprietary EULA (`LICENSE`, `EULA.txt`, `README.md`, `Toolkit\README.md`):**
  - Replaced the MIT License with a Proprietary Freeware End User License Agreement (`v1.0`, `All Rights Reserved`) granting free personal and IT/technician diagnostic use while prohibiting redistribution, commercial resale/bundling, reverse engineering/decompilation, and rebranding.
  - Added `Toolkit\EULA.txt` for Release `.zip` packaging and updated root and `Toolkit\README.md` license badges and disclaimers.
- **Clickwrap EULA Gate (`App\CdeManager\`, `App\ToolkitGUI\`):**
  - Added first-launch modal EULA acceptance dialogs (`EulaWindow` + `EulaAcceptanceService`) to both `CDE-Manager.exe` and `CDE.exe`, requiring explicit checkbox + **I Agree** confirmation before launching.
  - Persists acceptance (`eulaVersion`, `acceptedUtc`, `app`) to `%LocalAppData%\CoreDiagnosticEngine\eula-accepted.json` with a `<toolkitRoot>\Config\eula-accepted.json` fallback for WinPE/portable sessions.
- **.NET Obfuscation & PDB Stripping (`App\Invoke-CdeObfuscation.ps1`, `App\Publish-ToolkitGUI.ps1`, `App\CdeManager\CdeManager.csproj`):**
  - Integrated `Obfuscar.GlobalTool` (`2.2.40`) into `App\Publish-ToolkitGUI.ps1` (for `ToolkitGUI.dll`, `CdeRecovery.Core.dll`, and CLI helpers) and `CdeManager.csproj` (`ObfuscateBeforeBundle` target before single-file bundling) using WPF/JSON-safe settings (`KeepPublicApi=true`, `HidePrivateApi=true`, `RenameProperties=false`, `RenameEvents=false`, `HideStrings=true`).
  - Added `-p:DebugType=None -p:DebugSymbols=false` and stripped `*.pdb` files from published outputs (with `-SkipObfuscation` opt-out switch for local debugging).
- **Private Source / Public Releases Split (`scripts\publish-github-release.mjs`):**
  - Created private source repository `GenNowGamer/Core-Diagnostic-Engine-Source` (`origin`) with full git history and tags (`v1.0.1`–`v1.0.37`).
  - Stripped public `GenNowGamer/Core-Diagnostic-Engine` (`public-releases`) to a Releases-only landing page (`README.md`, `LICENSE`, `CHANGELOG.md`, `THIRD_PARTY_NOTICES.md`) and added `target_commitish: 'main'` to `scripts\publish-github-release.mjs` so `CDE-Manager.exe` auto-updates continue seamlessly.
- **Verification:** `App\Publish-ToolkitGUI.ps1` completed with 0 errors and 0 `*.pdb` files in `CDE\ToolkitGUI\bin\Release\net8.0-windows\`; `CdeManager.Core.Tests` passed **19/19**; obfuscated `CDE-Manager.exe` and `ToolkitGUI.exe` passed startup smoke tests; public `/releases/latest` verified HTTP `200` (`v1.0.37`).

## Session Update (2026-12-10 — Public CDE Manager GUI, Diff Engine & GitHub Release Updater)

- **Public Technician-Only CDE Manager (`App\CdeManager\`, `App\CdeManager.Core\`, `Config\cde-manager-rules.json`):**
  - Built a self-contained (`win-x64`) WPF deployment & update center (`CDE-Manager.exe` at Toolkit root) exposing public deployment actions (`SyncUSB.bat`, `Build-WinPE.bat`, `Prepare-USB.bat`, `Create-ISO.bat`) with plain-English **When & Why to Run** guidance and live console output.
  - Added a removable-only **Target USB Drive** picker (`UsbDriveDetector.cs`) with existing CDE version detection and physical disk number lookup for `Prepare-USB.bat`, plus a read-only **Source Toolkit** verification bar.
  - Separated `CDE.exe` vs. `sources\boot.wim` payload checks so **Sync Existing USB** works immediately from a GitHub Release `.zip` (which omits `boot.wim`), while `Prepare-USB.bat` and `Create-ISO.bat` show a `Needs boot.wim` badge until **Build WinPE Boot Image** (`Build-WinPE.bat`) is run; missing `CDE.exe` triggers the raw-source warning banner with an **Open GitHub Releases** button.
  - Configured auto-fit initial window sizing (`SizeToContent="Height"` clamped to screen work area) so all action cards, USB picker, and log pane are visible on launch without scrolling.
  - Added a complete WinPE pre-flight checklist (Windows ADK Deployment Tools / `bootsect.exe`, Windows PE Add-on / `winpe.wim`, and >= 2.0 GB free disk space), a post-run health & warning summary (`ShowPostRunSummary`) verifying output artifacts and surfacing captured warnings/errors, and explicit `bootsect.exe` availability detection (`Resolve-BootsectExecutablePath`) in `Scripts\Workflows\Bootloader.Common.ps1`.
  - Added the 3-step **WinPE Guided Setup Wizard** (`WinPeSetupWizardWindow`) with a Pin-on-Top toggle, visual "Deployment Tools only" feature-selection preview, 2-second auto-detection polling, and a bright teal **Open WinPE Setup Guide** button in `MainWindow` (without blocking immediate access to **Sync Existing USB**).
- **GitHub Releases Updater & Deterministic Diff Engine (`GitHubUpdateService.cs`, `DirectoryDiffAnalyzer.cs`, `RecommendationEngine.cs`):**
  - Wired **Check for Updates** to query `releases/latest`, download & extract releases to a temporary staging directory, run a SHA-256 directory diff against `Config\cde-manager-rules.json`, highlight recommended action cards (`REQUIRED`, `RECOMMENDED`, `OPTIONAL`), and apply updates with a temp swapper script for locked `CDE-Manager` files.
- **Portability, Git Tracking & Packaging (`SyncUSB.bat`, `.gitignore`, `App\Publish-ToolkitGUI.ps1`, `AGENTS.md`, `README.md`):**
  - Removed `SyncUSB.bat` from the parent `.gitignore` and fixed UAC self-elevation argument forwarding (`--elevated %ORIG_ARGS%`) in `SyncUSB.bat`.
  - Excluded `CDE-Manager.exe` from `SyncUSB.bat` and `Toolkit\.gitignore`, wired `CDE-Manager.exe` publishing into `App\Publish-ToolkitGUI.ps1`, and added a GitHub Releases download callout to `README.md`.
- **Verification:** `dotnet run --project "App\CdeManager.Core.Tests\CdeManager.Core.Tests.csproj"` (**19/19** passing); `dotnet publish "App\CdeManager\CdeManager.csproj" -c Release -r win-x64` succeeded with 0 warnings and 0 errors.

## Session Update (2026-12-10 — Unified S.M.A.R.T. Engine, WinPE Storage Drivers, CHU Skip-Reason & MemTest86 Cleanup)

- **Native S.M.A.R.T. Engine (`App\CdeSmartCli\`, `App\Publish-ToolkitGUI.ps1`, `App\ToolkitGUI\`):**
  - Built self-contained `CdeSmartCli.exe` (`win-x64`) emitting `CdeSmartReport.v1` JSON with a 5-tier probe fallback chain: NVMe (`IOCTL_STORAGE_QUERY_PROPERTY` Log Page `0x02`), SATA AHCI/IDE (`ATA_PASS_THROUGH_EX`), RAID/RST (`IOCTL_SCSI_MINIPORT` CSMI), USB-to-SATA/NVMe (`SCSI_PASS_THROUGH_DIRECT` SAT-16 `0x85` / SAT-12 `0xA1`), and WMI fallback (`MSStorageDriver_FailurePredictData`).
  - Added Short/Extended Drive Self-Test (DST) execution (`--dst-start`, `--dst-status`) for NVMe (`0x14` / Log `0x06`), ATA (`0xD4`), and USB SAT-16, wired into `SmartAnalyzerViewModel` and `SmartAnalyzerView.xaml` (with `ProbeMethod` badge, `SkipReason` surfacing, and fallback to `SmartAnalyzer.ps1`).
  - Verified live elevated `--scan` and `--dst-start` across SATA (`WDC WD20EZRZ-00Z5HB0`, `Samsung SSD 870 EVO 1TB`) and USB (`Seagate Game Drive Xbox` via `Sat16`).
- **Active Before/After S.M.A.R.T. Error Delta (`App\CdeSmartCli\Probes\SmartDeltaEvaluator.cs`, `Scripts\Workflows\HardwareStorageTests.ps1`):**
  - Added `--diff <before> <after> [--drive <index>]` (`CdeSmartDelta.v1`) tracking critical ATA counters (`0x05`, `0xB8`, `0xBB`, `0xC4`, `0xC5`, `0xC6`, `0xC7`), NVMe `MediaErrors`, and `CriticalWarning` flags.
  - Integrated into `HardwareStorageTests.ps1` (emitting a `S.M.A.R.T. Error Delta` step per drive) and routed `SmartSelfTest` through `CdeSmartCli.exe` so USB SAT-16 drives run Short DST to completion alongside SATA/NVMe drives.
- **WinPE Storage Driver Readiness (`Scripts\Customize-WinPE.ps1`, `Drivers\Storage\`):**
  - Added `WinPE-EnhancedStorage` optional component detection and a `Drivers\Storage` pre-flight summary for Intel VMD/RST and AMD RAID `.inf` packages.
  - Staged 64-bit Intel VMD (11th Gen + 12th–15th Gen `iaStorVD.inf`), Intel RST (8th–10th Gen `iaStorAC.inf`), and AMD RAID (`9.3.3.00291`: `rcbottom.inf`, `rccfg.inf`, `rcraid.inf`) drivers into `Drivers\Storage\` and rebuilt `boot.wim`.
- **Bare-Metal UEFI Skip-Reason Detection (`Core Hardware Utility\UEFI\CoreDiagPkg\Application\CoreDiag\StorageTest.c` & `CoreDiag.inf`):**
  - Added `EFI_PCI_IO_PROTOCOL` mass-storage class inspection (`0x01/0x04` → `RAID_VMD_MASKED`, `0x01/0x01` → `IDE_EMULATION_MODE`, else `NO_PASSTHRU_PROTOCOL`) when pre-boot `BlockIo` succeeds but `ATA`/`NVMe` PassThru yields zero devices; rebuilt and staged production `CoreDiag.efi` (`CHU_FAULT_INJECT=0`).
- **MemTest86 Cleanup:**
  - Removed unused `Diagnostics\Memory\MemTest86\` (`memtest86-usb.img`, `MemTest86_User_Guide_UEFI.pdf`) and cleaned up leftover references in `Scripts\Core\HardwareTestEngine.cs`, `Scripts\BenchLab\Setup-StorageRecoveryHyperVLab.ps1`, `Tools\PLACEHOLDER_ACQUISITION.md`, and `Tools\THIRD_PARTY_TOOL_ONBOARDING.md`.
- **Verification:** `dotnet test App\ToolkitGUI.Tests\ToolkitGUI.Tests.csproj -c Release` (**158/158** passing); `Publish-ToolkitGUI.ps1` staged `CDE.exe`, `CdeSmartCli.exe`, and `CDE_User_Guide.pdf`; `BUILD_CHU_UEFI.ps1` staged `CoreDiag.efi`.

## Session Update (2026-12-09 — Afternoon: SFC UI & CST FullScan Parallelization)

- **SFC Workflow Execution Fixes (`Scripts\Workflows\OSRepair.ps1`, `App\ToolkitGUI\ViewModels\`):**
  - Updated `Invoke-ProcessStreamed` in `OSRepair.ps1` to decode `sfc.exe` stdout/stderr as UTF-16LE (`[System.Text.Encoding]::Unicode`) and strip stray `\0` characters, eliminating spaced-out characters in the Live Execution Stream.
  - Fixed `TryExtractSfcResultItem` in `WorkflowViewModelBase.cs` so words are not collapsed together before matching `"did not find any integrity violations"`, restoring full Structured Results output.
  - Finalized `Progress = 100`, `ProgressPercentText = "100%"`, and `PhaseText = ResultStatusLabel` in `CompleteExecutionState()`, and added `!IsRunning` guards to `ProgressSmoothTimer_Tick` (`WorkflowViewModels.cs`) and `SfcSmoothTimer_Tick` (`ManagerViewModels.cs`) so queued timer ticks cannot leave progress stuck at `86%`.
- **CST Native Parallel Scanner Packaging (`App\Publish-ToolkitGUI.ps1`):**
  - Added self-contained `CstFileScanner.csproj` publish (`win-x64`) colocated with `ToolkitGUI.exe` in `CDE\ToolkitGUI\bin\Release\net8.0-windows\` for zero-dependency Windows and WinPE execution.

## Session Update (2026-12-09)

- **CPU & Memory Optimizations (`App\ToolkitGUI\`):**
  - **System Metrics & PowerShell 7 Runspace Pooling (`ViewModels\PowerShellService.cs`):** Replaced per-tick `PerformanceCounter` + `Thread.Sleep(250)` in `GetCpuUsage()` with a lock-protected Win32 `GetSystemTimes` P/Invoke delta sampler (one-time 50ms warmup); added a bounded PowerShell 7 runspace pool (max 2 runspaces, `ResetRunspaceState()`, immediate disposal on cancelled/unhealthy runs, and 60s idle teardown).
  - **Dashboard Polling & Minimize Pause (`ViewModels\MainViewModel.cs`, `MainWindow.xaml.cs`):** Added static frozen SMART status brushes, `Interlocked` re-entrancy guard, non-blocking `Dispatcher.InvokeAsync`, and automatic polling pause/resume when the main window is minimized/restored.
  - **ONNX Assistant Lazy Check & Idle Unload (`Services\Assistant\LocalEmbeddingService.cs`):** Updated `IsAvailable` to check model/vocab file existence without eagerly loading the ONNX `InferenceSession`, and added a lock-guarded 5-minute idle-unload timer with transparent reload on the next query.
  - **.NET 8 GC Tuning (`ToolkitGUI.csproj`):** Enabled Workstation GC (`ServerGarbageCollection=false`), DATAS (`GarbageCollectionAdaptationMode=1`), and `RetainVMGarbageCollection=false`.
  - **Active-Scan Log Batching & Post-Scan Trim (`ViewModels\WorkflowViewModelBase.cs`, `Services\MemoryTrimHelper.cs`):** Coalesced `AppendLog` updates on an 80ms `DispatcherTimer` (flushing immediately on scan finish/stop) to eliminate O(N²) `LogText` string churn during scans, and added throttled (30s) non-blocking post-scan Gen2/LOH compaction when `IsRunning` transitions to `false`.
- **Performance & Regression Test Harness (`App\ToolkitGUI.Tests\PerformanceOptimizationTests.cs`, `Scripts\Tests\Measure-CdeResourceProfile.ps1`):**
  - Added xUnit regression tests covering CPU sampler latency/bounds, frozen brushes & minimize pause, PowerShell runspace state isolation & cancellation safety, ONNX lazy check & idle unload/reload, coalesced log batching, and post-scan trim throttling.
  - Added `Measure-CdeResourceProfile.ps1` for automated Release build, xUnit verification, and 20s soak profiling (`-UseExe` supported for elevated runs).
- **Verification:** `dotnet test App\ToolkitGUI.Tests\ToolkitGUI.Tests.csproj -c Release` (**144/144** passing); 20s Release soak improved from `205.55 MB` settled private RAM / `6250 ms` CPU (baseline) to `188.00 MB` / `5218.75 ms`; live published `CDE.exe` observed in Task Manager at `163.8 MB` / `0.2%` CPU idle, `212.3 MB` / `3.9%` CPU mid-System Health scan, and `205.3 MB` / `0.9%` CPU 5–10s post-scan.

## Session Update (2026-12-08)

- **CHU Pre-Boot Fault-Detection Upgrades (`Core Hardware Utility\UEFI\CoreDiagPkg\Application\CoreDiag\` → `Toolkit\EFI\CDE\CoreDiag.efi`, `Toolkit\Tools\Boot\CoreHardwareUtility\CoreDiag.efi`):**
  - **1A Memory (`MemoryTest.c`):** Added `AsmWbinvd()` cache flush between write and verify per 2 MB chunk and bit-fade, Extended 64-bit `xorshift64*` PRNG pass (`TestPrngPattern`), and Extended multi-core memory bus pressure (`RunMpMemPressureOnce`).
  - **1B CPU (`CpuStress.c`):** Replaced the 1-second blocking idle sleep with a continuous `TimerPeriodic` + `CheckEvent` stress loop; added 3-second rolling throughput thermal-throttling detection (`EvaluateThrottling`) and x86 MCA bank snapshot/delta checks (`IA32_MCG_CAP` / `IA32_MCi_STATUS`).
  - **1C Storage (`StorageTest.c`, `TscTimer.h`):** Added portable TSC calibration (`ChuCalibrateTscPerMs`) and per-read latency tracking in `ReadBlockAt()` (`MaxLat`, `Slow`, `warn=1` when `>2000ms` or `>=5` reads `>500ms`, plus lab-only `CHU_FAULT_INJECT` 600ms stall hook).
  - **Build Guardrail (`BUILD_CHU_UEFI.ps1`, `Toolkit\AGENTS.md`):** Staging with `-CdeManifestPath` now refuses to stage `CoreDiag.efi` if `CoreDiag.inf` has an active `CHU_FAULT_INJECT=1`.
  - **Verification:** `CoreDiag.efi` built (`300,032` bytes, SHA256 `7B76A5F715F753EF2A82A718001A5C842103E2AA7E7983BADB545A2CEEB94E2D`), staged, synced to USB, and Quick-validated on the older HP desktop (`20261208_120053.json`); published CDE `v1.0.25`.
- **GitHub Release Automation (`scripts\publish-github-release.mjs`, `.agents\skills\git-push\SKILL.md`):**
  - Added per-release plain-English `What's New` changelog injection from `scripts/release-notes.md` (overwritten on each release) and Step 4 **Updating an Existing Bootable USB** guidance under `Getting Started`, plus `--update-notes-only` support.
- **System Health Check False-Positive Fixes (`Scripts\Core\StartupRisk.ps1`, `Scripts\Core\SystemAuditChecks.ps1`, `Scripts\Core\HealthChecks.ps1`):**
  - **Startup Entry Audit:** Passed `-CommandLine $entry.Command` from `Invoke-StartupAudit` to `Test-PostOpStartupSuspicious` and allowed Microsoft `cmd.exe /c del` `RunOnce` cleanup targets under `\AppData\Local\Microsoft\` (e.g., OneDrive `Delete Cached Update Binary`), while preserving strict LOLBin/chaining/Temp blocks.
  - **Disk Space:** Filtered `Invoke-HealthCheck_disk_space` to fixed local drives (`Win32_LogicalDisk` `DriveType=3`, `Size >= 2GB`) so mounted ISOs, optical drives, and tiny OEM partitions are not flagged.
  - **Services & Drivers Audits:** Excluded Delayed-Start (`DelayedAutostart=1`) and Trigger-Start (`TriggerInfo`) services from `Invoke-ServicesAudit`, and benign idle inbox drivers (`cdrom`, `fdc`, `flpydisk`, `serenum`, `serial`, `parport`, `sfloppy`, `vdrvroot`) from `Invoke-DriversAudit`.
  - **Driver Filter Audit:** Downgraded validly Authenticode-signed 3rd-party `fltmc` minifilters and `UpperFilters`/`LowerFilters` entries from `Medium` to `Low` (`Confidence=45`).
  - **Verification:** PowerShell AST syntax parse (`0` errors) across all 3 scripts; `Test-PostOpStartupSuspicious` synthetic OneDrive/malicious checks passed; `Scripts\Tests\Test-SystemHealthCheck.ps1` passed (`4 steps, health=HealthyWithNotes`).

## Session Update (2026-12-04)

- **Ask Assistant UI-Grounding & Anti-Hallucination Hardening (`App\ToolkitGUI\Services\Assistant\GeminiCloudClient.cs`, `AssistantEngine.cs`, `Models\Assistant\AssistantModels.cs`):**
  - Strengthened Gemini `SystemInstructionText` with explicit UI-grounding rules (never invent CDE UI elements, admit uncertainty when UI layout is not provided, treat internal advisor verdicts as advisory guidance rather than assumed table badges, and never expose raw internal prompt tags) and lowered `temperature` from `0.3` to `0.15`.
  - Added optional `IAssistantContextProvider.UiSummary` injected into `BuildCloudContext` as `Active View UI:` and formatted checked-item advisor verdicts as `Internal Advisor Verdict: ...` instead of bracketed `[CAUTION]` tags.
- **Uninstall Manager Selected Program Information Bar (`App\ToolkitGUI\Views\UninstallManagerView.xaml`, `App\ToolkitGUI\ViewModels\ManagerViewModels.cs`):**
  - Added a bottom Information Bar in Uninstall Manager (without adding a verdict column to the program list) displaying the selected program's color-coded safety evaluation badge (`ToolItemAdvisor.EvaluateInstalledProgram`), metadata, description/summary, removal recommendation, and install path / uninstaller method.
  - Implemented `UninstallManagerViewModel.UiSummary` and `Selected` item metadata so Ask Assistant accurately reflects the Uninstall Manager layout and selected row.
  - **Verification:** `dotnet build "App\ToolkitGUI\ToolkitGUI.csproj" -c Debug --no-restore` (`0 Error(s)`).

- **Uninstall Manager Progress Dialog & ARP Settle Polling (`Scripts\Workflows\UninstallManager.ps1`, `App\ToolkitGUI\Views\UninstallProgressDialog.xaml/.cs`, `App\ToolkitGUI\ViewModels\ManagerViewModels.cs`):**
  - Added `Wait-UninstallArpKeyRemoval` / `-Action WaitArpRemoval` (up to 12s settle polling at 500ms intervals) so stub/child uninstallers finish removing their ARP key before leftover inspection runs.
  - Wrapped `UninstallAsync` in a themed modal `UninstallProgressDialog` displaying live step-by-step progress (vendor uninstaller, background cleanup wait, leftover check, leftover folder removal, and list refresh), parsed clean error messages from JSON payloads instead of dumping raw JSON, and removed redundant `OK`-only leftover popups when no safe folders matched.
  - **Verification:** `Scripts\Workflows\UninstallManager.ps1 -Action SelfTest` (**9/9** passing); `dotnet build "App\ToolkitGUI\ToolkitGUI.csproj"` (`0 Error(s)`).
- **Ask Assistant Gemini Auto-Continuation & Token Limit Fix (`App\ToolkitGUI\Services\Assistant\GeminiCloudClient.cs`):**
  - Raised `maxOutputTokens` from `800` to `4096` and `SharedHttp.Timeout` from `20s` to `45s` so Gemini thinking tokens do not truncate visible replies.
  - Filtered `thought` parts, tracked `finishReason`, and added up to 2 automatic seamless continuations on `MAX_TOKENS` (with a clear fallback note if a reply still hits the length limit).
  - **Verification:** `dotnet build "App\ToolkitGUI\ToolkitGUI.csproj"` (`0 Error(s)`).

- **Global UI Visual Upgrade (`App\ToolkitGUI\App.xaml`, `Services\ThemeService.cs`, `MainWindow.xaml`, `Views\DashboardView.xaml/.cs`, `Views\SystemHealthView.xaml`):**
  - Elevated Dark Theme visual depth without moving any UI elements: deepened canvas (`#0D1118`), elevated cards (`#171F2B`) with `DropShadowEffect` and crisp steel-blue borders (`#2C3B50`), blue-gradient primary `ActionButtonStyle`, new `SecondaryButtonStyle` and `AssistantButtonStyle` for clear button hierarchy, rounded dark-slate `CheckBox` with vector checkmark, recessed focus-highlighted `TextBox`, and rounded `ProgressBar` with native `PART_GlowRect` indeterminate sweep animation.
  - Polished the shell telemetry bar (`EnvironmentMode` bordered pill and `SMART` status badge), `DashboardView` symptom chips and secondary work-order buttons, and `SystemHealthView` preset hierarchy.
  - **Verification:** `dotnet build "App\ToolkitGUI\ToolkitGUI.csproj" -c Release --no-restore` (`0 Error(s)`); `dotnet test "App\ToolkitGUI.Tests\ToolkitGUI.Tests.csproj" --no-restore` (**133/133** passing); published via `App\Publish-ToolkitGUI.ps1`.
- **Repository Root Cleanup & AAA Checklist Sync (`AAA_Quality_Checklist.md`):**
  - Removed obsolete May 2026 phase/manifest docs (`PHASE_1_2_COMPLETION_SUMMARY.md`, `PHASE_3_BOOT_ARCHITECTURE.md`, `CDE_BOOT_FILES_MANIFEST.md`, `CDE_Folder_Structure_Map.md`) and one-off scratch scripts/logs (`do_update.ps1`, `update_script.ps1`, `script_output.txt`) from the `Toolkit\` root.
  - Updated `AAA_Quality_Checklist.md` to `v1.0.21` (`beta`) as of `2026-12-04`, recording completed milestones across `v1.0.15`–`v1.0.21` (Ask Assistant offline BM25/ONNX + optional Gemini Cloud AI, CST Win10/Win11 known-good baselines, Storage Recovery `.cdemap` imaging, Startup Manager Scheduled Tasks tab & FP/WinPE fixes, File Manager progress window, and Dark Theme default).
- **Optional Cloud AI (Gemini) in Ask Assistant (`App\ToolkitGUI\Services\Assistant\CloudAiConfigService.cs`, `CloudAiPiiScrubber.cs`, `GeminiCloudClient.cs`, `SessionWorkflowSummaryStore.cs`, `AssistantEngine.cs`, `App\ToolkitGUI\Views\SettingsView.xaml/.cs`, `App\ToolkitGUI\Controls\AssistantDrawerControl.xaml/.cs`, `App\ToolkitGUI\ViewModels\SystemHealthViewModel.cs`, `App\ToolkitGUI\Services\WorkOrderService.cs`, `App\ToolkitGUI.Tests\CloudAiTests.cs`):**
  - Added optional, strictly read-only Google Gemini REST integration (default `gemini-flash-latest` alongside `gemini-2.5-flash-lite`; `gemini-2.5-pro` blocked in `CloudAiConfigService.Normalize`) with USB-portable, git-ignored config (`Config\assistant_cloud.json`) and automatic fallback to the offline engine when disconnected, unconfigured, or in WinPE.
  - Added deterministic client-side PII scrubbing (`CloudAiPiiScrubber`) redacting user profile paths, emails, IPv4s, and user/host names before sending; Work Order client fields are never sent.
  - Added **Active View Visibility** (passing checked items or the active view's summary, selected finding, and flagged items — enriched with `Detail`/`Selected` in `SystemHealthViewModel`) and **Cross-Tool Visibility** (`SessionWorkflowSummaryStore` hooked into `WorkOrderService.TryRecordWorkflowReport`, capped at 1,500 chars and attached on Dashboard or cross-tool summary queries).
  - Updated `AssistantDrawerControl` with async query handling, **Copy** / **Add to Work Order** buttons on Cloud AI responses, and an **`● Offline Fallback`** header badge when Cloud AI falls back to the offline engine.
  - Excluded `assistant_cloud.json` from Git (`.gitignore`), ISOs (`Scripts\CreateISO.ps1`), and GitHub Release zips (`scripts\publish-github-release.mjs`).
- **WinPE Startup Manager Null-Path Fix (`Scripts\Core\StartupRisk.ps1`, `Scripts\Workflows\StartupManager.ps1`):**
  - Guarded `$env:LOCALAPPDATA`, `${env:ProgramFiles}`, `${env:ProgramFiles(x86)}`, and `$env:ProgramData` before `Join-Path` / `Test-Path` so WinPE no longer throws `Cannot bind argument to parameter 'Path' because it is null` when loading offline OS User Logon entries.
- **Verification:** `dotnet build "App\ToolkitGUI\ToolkitGUI.csproj" -c Release --no-restore` (`0 Error(s)`); `dotnet test "App\ToolkitGUI.Tests\ToolkitGUI.Tests.csproj" --filter "FullyQualifiedName~CloudAiTests|FullyQualifiedName~AssistantEngineTests"` (**69/69** passing); `Scripts\Tests\Test-StartupManagerCoverage.ps1` (**70/70** passing); verified Cloud AI and offline fallback live in Windows and WinPE from USB.

- **Ask Assistant UX Polish (`App\ToolkitGUI\Controls\AssistantDrawerControl.xaml/.cs`, `App\ToolkitGUI\Models\Assistant\AssistantModels.cs`, `App\ToolkitGUI\Services\Assistant\AssistantEngine.cs`, `KnowledgeBaseService.cs`, `App\ToolkitGUI\Services\WorkOrderService.cs`, `ViewModels\*`, `Views\FileManagerView.xaml.cs`, `Views\ProcessAnalyzerCstResultDialog.xaml.cs`):**
  - Wrapped long quick-prompt and follow-up chips with full-text tooltips, and stripped raw Markdown backticks from assistant/card text and Copy/Work Order export.
  - Added contextual follow-up chips below analyzed items (`"Will it break anything?"`, `"How do I undo this?"`) and tool prompts below error/runbook cards.
  - Upgraded the type-ahead suggestion popup with Up/Down/Tab/Enter/Esc keyboard navigation, plus drawer auto-focus, `Esc` to close, `Up`/`Down` query history recall, a header `Semantic Search` vs. `Keyword Mode` status badge, and a `Clear` link next to `Attached: N checked items` across checked-item providers.
  - Added a one-click **Add to Work Order** card button (visible when an active Work Order is open) backed by `WorkOrderService.AppendTechnicianNote`.
- **Ask Assistant Audit & Performance Hardening (`App\ToolkitGUI\Services\Assistant\AssistantEngine.cs`, `App\ToolkitGUI\Controls\AssistantDrawerControl.xaml.cs`, `App\ToolkitGUI\ViewModels\ManagerViewModels.cs`):**
  - Shared `Lazy<T>` singleton instances of stateless services (`KnowledgeBaseService`, `StartupEntryAdvisor`, `ToolItemAdvisor`, `ErrorCodeAdvisor`, `SymptomRunbookAdvisor`) across all `AssistantEngine` instances so opening Ask Assistant across multiple views no longer loads duplicate ONNX sessions or KB copies.
  - Moved `RefreshSearchModeIndicator()` to a background thread (`Task.Run`) and updated `StartupManagerViewModel.FindItemsByName` to reuse `ToStartupContextItem` / `ToServiceContextItem`.
- **Startup Manager & Ask Assistant Accuracy Fixes (`Scripts\Workflows\StartupManager.ps1`, `App\ToolkitGUI\Services\Assistant\AssistantEngine.cs`, `StartupEntryAdvisor.cs`):**
  - Excluded already-disabled `StartupEntry` and `ServiceEntry` items from whole-list `"safe-to-stop/disable"` recommendations and labeled explicitly checked disabled items `ALREADY DISABLED`.
  - Fixed `New-StartupRow` in `Scripts\Workflows\StartupManager.ps1` to resolve `$AnalysisFilePath` instead of the synthetic display `$FilePath` before calling `Test-PostOpStartupSuspicious`, eliminating false-positive `IsHijackSuspicious` flags on Microsoft-signed `\SoftLanding\*` COM-handler scheduled tasks.
- **Uninstall Manager Disabled-Button `?` Badge & FAQ (`App\ToolkitGUI\Views\UninstallManagerView.xaml`, `App\ToolkitGUI\Services\Assistant\TechnicianFaqCatalog.cs`):**
  - Added a corner **`?`** hover badge and disabled-button tooltip on greyed-out `Uninstall` buttons (`HasUninstaller == False`), plus a matching Ask Assistant FAQ entry explaining parent suite uninstallers vs. orphaned ARP entries (`Force Remove`).
- **Verification:** `dotnet build "App\ToolkitGUI\ToolkitGUI.csproj" -c Release --no-restore` (`0 Error(s)`); `Scripts\Tests\Test-ScheduledTasksAuditSuspicion.ps1` (**25/25** passing); `Scripts\Tests\Test-StartupManagerCoverage.ps1` (**70/70** passing).

## Session Update (2026-12-03)

- **Ask Assistant Local ONNX Semantic Search & Multi-Source Indexing (`App\ToolkitGUI\Services\Assistant\WordPieceTokenizer.cs`, `LocalEmbeddingService.cs`, `KnowledgeBaseService.cs`, `App\CdeKbIndexer\`, `App\Build-AssistantKnowledgeBase.ps1`, `App\ToolkitGUI\ToolkitGUI.csproj`):**
  - Bundled quantized `bge-small-en-v1.5` INT8 (`Data\Assistant\Embeddings\model_quantized.onnx` + `vocab.txt`) via `Microsoft.ML.OnnxRuntime` (`1.20.1`) for CPU-only semantic search with silent fallback to BM25-only when unavailable (e.g., WinPE).
  - Extended `Build-AssistantKnowledgeBase.ps1` to index **User Guide** chapters, **XAML UI Views & Tooltips**, and the **CHU Hardware Test Catalog** (`Config\HardwareTestCatalog.json`) into `cde_kb.json` (**127** articles, with PowerShell 5.1 em-dash encoding fix), and added `App\CdeKbIndexer` to precompute `cde_kb_vectors.bin` (**147** vectors).
  - Upgraded `KnowledgeBaseService.Search` to hybrid **BM25 + cosine-similarity Reciprocal Rank Fusion (RRF)** with absolute/relative confidence cutoffs to filter unrelated tail cards.

- **Ask Assistant Safety, Routing & FAQ Hardening (`App\ToolkitGUI\Services\Assistant\ToolItemAdvisor.cs`, `AssistantEngine.cs`, `TechnicianFaqCatalog.cs`, `Docs\UserGuide\02_Getting_Started.md`, `App\ToolkitGUI\Views\FileManagerView.xaml.cs`, `DashboardView.xaml`, `ProcessAnalyzerView.xaml`, `FileManagerView.xaml`):**
  - Documented **Export Field Feedback Zip** vs. **Generate Work Order** in `Docs\UserGuide\02_Getting_Started.md` and `TechnicianFaqCatalog.cs`, and added comparison filler words to `KnowledgeBaseService.StopWords`.
  - Updated `ToolItemAdvisor.EvaluateProcess` so `msedgewebview2` and 18 system-adjacent processes return `CAUTION` (plus `webview2` in `EssentialProgramPatterns`), unknown/unverified processes (`Signed != "Yes"`) default to `CAUTION` instead of `SAFE TO END`, and unverified processes in user-writable paths prompt for Deep scan / CST.
  - Updated `AssistantEngine.cs` and `FileManagerView.xaml.cs` to prioritize File Manager guide cards over live folder substring matches, guard live-data views (`FileManager`, `ProcessAnalyzer`, `StartupManager`, `UninstallManager`) against general how-to hijacking, cap & triage-rank large (>10) checked-item batches to top 8, prevent checked items from intercepting general `"What is..."` feature questions, and tighten follow-up memory.
  - Added concise `ToolTip` descriptions to key action buttons in `DashboardView.xaml`, `ProcessAnalyzerView.xaml`, and `FileManagerView.xaml`.

- **CST Scan Results Selection & `WIMMount` Allowlist (`App\ToolkitGUI\Services\ProcessAnalyzerCstResultService.cs`, `App\ToolkitGUI\Views\ProcessAnalyzerCstResultDialog.xaml/.cs`, sibling `Core Security Tool\CST\rules\rules.json`):**
  - Enabled selecting `Review Only` findings in the top CST Scan Results grid for **Ask Assistant** analysis while keeping **Quarantine / Remove / Restore** strictly scoped to `CanRemediate` rows.
  - Added `"WIMMount"` to `allowlistedFilterNames` in `Core Security Tool\CST\rules\rules.json` so Windows ADK/DISM systems are not flagged as an unexpected minifilter.

- **Verification:** `dotnet test "App\ToolkitGUI.Tests\ToolkitGUI.Tests.csproj"` — **130/130** passing; `Validate-CstDriverFilterInventory.ps1` — **5/5** passing.

- **Ask Assistant Intelligence & UX Upgrades — Triage, Error Decoder, Smarter KB Search, Follow-Up Memory, Runbooks (`App\ToolkitGUI\Services\Assistant\*`, `App\ToolkitGUI\Data\Assistant\error_codes.json`, `App\ToolkitGUI\Data\Assistant\symptom_runbooks.json`, `App\ToolkitGUI\Models\Assistant\AssistantModels.cs`, `App\ToolkitGUI\Controls\AssistantDrawerControl.xaml/.cs`, `App\ToolkitGUI\ToolkitGUI.csproj`)** — Improved answer quality for technician questions while remaining 100% offline and deterministic (no AI model):
  - **Severity-ranked whole-list triage (`AssistantEngine.cs`):** Whole-list scans (e.g., *"is there anything safe to stop?"*, *"any suspicious items?"*) now scan and deduplicate **all** items instead of stopping at the first 6, rank candidates via `ComputeTriagePriority` (verdict, bloatware, `RiskBand`, unsigned binaries, user-writable paths, high CPU/RAM, startup presence), and report summary counts (e.g., `2 suspicious, 7 caution`).
  - **Offline Error Code / BSOD / Event ID / Exit Code decoder (`ErrorCodeAdvisor.cs`, `Data\Assistant\error_codes.json`):** Decodes BSOD stop codes (hex and symbolic names such as `0x0000007B`, `CRITICAL_PROCESS_DIED`), Windows/DISM/Update hex errors (`0x800F081F`, `0x80070005`, etc.), Event Viewer IDs (`41`, `7`/`11`/`51`, `55`, `1001`, `6008`, `7031`/`7034`), and Robocopy exit codes, each with common causes and the recommended CDE tool.
  - **Smarter Knowledge Base search (`KnowledgeBaseService.cs`):** Added stop-word filtering, BM25/IDF scoring with heading boosts, weighted synonym expansion, lightweight suffix stemming, bounded Levenshtein typo tolerance, and query-aware snippet extraction (best-matching sentence(s) instead of a fixed 337-character prefix).
  - **Session follow-up memory (`AssistantEngine.cs`, `StartupEntryAdvisor.cs`, `AssistantDrawerControl.xaml.cs`):** Follow-ups such as *"Will it break anything?"* or *"How do I undo that?"* now resolve against the last evaluated item(s) or named entry, append undo/re-enable guidance when requested, and reset on **Clear** or when switching tools (`ResetSession()`).
  - **Symptom-to-Workflow runbooks (`SymptomRunbookAdvisor.cs`, `Data\Assistant\symptom_runbooks.json`):** 10 curated ordered CDE troubleshooting workflows (black screen/boot loop, 100% disk/lag, RAW partition, stuck Windows Update, no internet/proxy hijack, malware/scam, random BSODs, C: drive full, BitLocker, overheating) returned for symptom-style questions.
  - **Card "Copy" work-order button (`AssistantModels.cs`, `AssistantDrawerControl.xaml/.cs`):** Added `AssistantResponseCard.BuildWorkOrderCopyText()` and a **Copy** button on every response card that copies formatted notes to the clipboard.
  - Registered `error_codes.json` and `symptom_runbooks.json` as `CopyToOutputDirectory=PreserveNewest` content in `ToolkitGUI.csproj`.

- **Ask Assistant on the Dashboard (`App\ToolkitGUI\Views\DashboardView.xaml/.cs`)** — Added the **💬 Ask Assistant** header button, a collapsible 380px `AssistantDrawerControl` side drawer, and an `IAssistantContextProvider` (`ToolId = "Dashboard"`) with Dashboard-focused quick prompts (symptom triage, work orders/reports, CHU vs. Diag & Repair).

- **Robocopy Backup Configuration "Standard Copy" Option (`App\ToolkitGUI\Views\RobocopyConfigDialog.xaml/.cs`)** — Added an explicit **Standard Copy** checkbox (checked by default) alongside **Dry Run** and **Mirror Mode**. Checking **Standard Copy** unchecks **Mirror Mode** and vice versa; unchecking either simply clears it. `MirrorMode` still maps to `MirrorCheckBox.IsChecked`.

- **Verification:** `dotnet test App\ToolkitGUI.Tests\ToolkitGUI.Tests.csproj` — **111/111** passing; `dotnet build App\ToolkitGUI\ToolkitGUI.csproj` — `0 Error(s)`.

- **Ask Assistant Expansion Across All Remaining Views & Offline Technician FAQ (`Docs\Ask_Assistant_Expansion_Plan.md`, `App\ToolkitGUI\Views\*`, `App\ToolkitGUI\ViewModels\*`, `App\ToolkitGUI\Services\Assistant\*`)** — Completed Phases 1–10 to bring the offline **Ask Assistant** drawer to all 9 remaining utility/secondary views and expand the offline Knowledge Base:
  - Added the **Ask Assistant** button, `AssistantDrawerControl` side drawer, `IAssistantContextProvider` implementation, concise `QuickPrompts`, and dedicated `ToolItemAdvisor` evaluators (wired in `AssistantEngine`) for **Fast Fixes** (`FastFixesView`), **Backup & Imaging** (`BackupAndImagingView`), **Post-Op Cleanup** (`PostOpView`), **Diag & Repair** (`DiagAndRepairView`), **Tools Library** (`ToolsLibraryView`), **Temp File Cleaner** (`TempFileCleanerView` with live checkbox sync), **CHU Pre-Boot Results** (`ChuResultsView` with whole-list failure/warning scan), **Storage Recovery** (`StorageRecoveryView` with snapshot-first safety and GPT/MBR/VBR/$MFT guidance), and **File Manager** (`FileManagerView` with live checkbox sync, strict OS/boot/profile-root protection, `\Temp\` subfolder rules, special Windows drive-folder rules for `$RECYCLE.BIN` / `System Volume Information` / `Recovery` / `Windows.old`, and on-demand `FileVersionInfo`).
  - Added `ToolItemAdvisor.DescribeHardwareTest` for plain-English CPU, Memory, and Storage test explanations shared by **Diag & Repair** and **CHU Pre-Boot Results**.
  - Added `TechnicianFaqCatalog.cs` (25 curated, CDE-grounded Technician FAQ & Glossary articles) and expanded `KnowledgeBaseService.cs` synonyms and `ToolBoostTerms` across all 19 views.
  - Verified with `dotnet build App\ToolkitGUI\ToolkitGUI.csproj -c Release --no-restore` (`0 Error(s)`) and `dotnet test App\ToolkitGUI.Tests\ToolkitGUI.Tests.csproj --filter "FullyQualifiedName~Assistant|FullyQualifiedName~RecycleBin|FullyQualifiedName~KnowledgeBase|FullyQualifiedName~StartupEntryAdvisor"` (**30/30** passing).

- **File Manager `$RECYCLE.BIN` Friendly-Name Decoding (`App\ToolkitGUI\Services\RecycleBinMetadataHelper.cs`, `App\ToolkitGUI\Views\FileManagerView.xaml.cs`)** — Added offline-compatible Windows `$I` metadata parsing (v1 Vista/7/8 and v2 Windows 10/11) when browsing `\$RECYCLE.BIN\<SID>` folders: pairs `$R*` items with their `$I*` metadata to show `<OriginalName>  [from <OriginalDirectory>]`, hides redundant paired `$I*` index files, and labels orphaned `$I*` stubs cleanly.

- **Startup Manager Microsoft `RunOnce` Cleanup False-Positive Fix (`Scripts\Core\StartupRisk.ps1`, `Scripts\Workflows\StartupManager.ps1`, `App\ToolkitGUI\Services\Assistant\StartupEntryAdvisor.cs`)** — Updated `Test-PostOpStartupSuspicious` to trust signed Microsoft `RunOnce` installers and `cmd.exe /c del|erase|rmdir` self-cleanup commands targeting `Program Files\Microsoft*` (such as OneDrive `Delete Cached Update Binary`), while still flagging chained commands, scripts, or `Temp`/`AppData` targets. Updated `StartupEntryAdvisor` to classify matching OneDrive `RunOnce` cleanup entries as `SafeToDisable` instead of `Suspicious`.

## Session Update (2026-12-02)

- **Built-in Offline Ask Assistant (`App\ToolkitGUI\Controls\AssistantDrawerControl.xaml/.cs`, `App\ToolkitGUI\Services\Assistant\*`, `App\ToolkitGUI\Data\Assistant\*`, `App\Build-AssistantKnowledgeBase.ps1`)** — Added a 100% offline, deterministic built-in Assistant (no AI model required) across CDE's core tools and workflows:
  - Implemented `AssistantEngine`, `KnowledgeBaseService` (indexed from `Docs\UserGuide\*.md` into `App\ToolkitGUI\Data\Assistant\cde_kb.json` during `App\Publish-ToolkitGUI.ps1`, with Markdown table cleanup and synonym expansion), `StartupEntryAdvisor` (`Data\Assistant\startup_rules.json` + live signature/path/hijack heuristics), and `ToolItemAdvisor` (processes with parent/file-description/security guards and permanent-disable notes, installed programs with conservative bloatware/PUP scanning, S.M.A.R.T. attributes with companion sector cross-checks, System Health findings, and CST findings).
  - Added the single **Ask Assistant** header button and collapsible `AssistantDrawerControl` side drawer (with `✓` result-row checkboxes and whole-list scanning) to **Startup Manager**, **Process Analyzer**, **Uninstall Manager**, **S.M.A.R.T. Analyzer**, **CST Scan Results**, **System Health Check**, **Malware Cleanup**, **OS Repair**, **Disk & Boot Repair**, and **Hijack & Scam Repair**.
  - Verified with `dotnet build App\ToolkitGUI\ToolkitGUI.csproj` (`0 Error(s)`) and `dotnet test App\ToolkitGUI.Tests\ToolkitGUI.Tests.csproj --filter "FullyQualifiedName~Assistant"` (**20/20** passing).

- **CST Scan Results Maximize & Horizontal Scroll Fixes (`App\ToolkitGUI\Services\WindowSizingHelper.cs`, `App\ToolkitGUI\Views\ProcessAnalyzerCstResultDialog.xaml/.cs`)** — Fixed resizable dialogs refusing to maximize and missing horizontal scroll on the **Suppressed audit Findings** grid:
  - Updated `WindowSizingHelper.ApplyBounds` to only lock `MaxWidth`/`MaxHeight` on `NoResize` / `CanMinimize` windows, leaving `CanResize` dialogs free to maximize to full screen.
  - Added `SuppressedExpander_Expanded` in `ProcessAnalyzerCstResultDialog` to re-constrain `SuppressedGrid` to `SuppressedGridHost` and re-assert horizontal scrollbar visibility after expanding.

- **CST `C:\ProgramData` Directory Walk Fix (`Core Security Tool\CST\CoreSecurityTool.psm1`)** — Replaced the `[System.IO.SearchOption]::AllDirectories` fallback in `Get-CstEnumerateCandidateFilePaths` (triggered under Windows PowerShell 5.1 where `[System.IO.EnumerationOptions]` is unavailable) with a reparse-point-safe `Stack[string]` walk that skips NTFS junctions/symlinks and inaccessible directories (verified at `1.83s` for 787 candidates in `C:\ProgramData` with 0 parse errors).

- **Startup Manager Browser Helper Object (`RegistryKey`) Subkey Resolution Fix (`Scripts\Core\ExtensionDiscovery.ps1`, `Scripts\Workflows\StartupManager.ps1`, `App\ToolkitGUI\ViewModels\ManagerViewModels.cs`)** — Fixed `DisableEntry`, `EnableEntry`, and `DeleteEntry` failing with `Active subkey not found` on Browser Helper Objects whose display name differs from their `{CLSID}` registry subkey name:
  - Updated `Get-LegacyIeExtensionDiscoveryRows` in `Scripts\Core\ExtensionDiscovery.ps1` to populate `ValueName` with `$_.PSChildName` (the raw registry subkey name) for both active and `CDE_Disabled` `RegistryKey` rows instead of `''`.
  - Updated `EnableEntry`, `DisableEntry`, and `DeleteEntry` in `Scripts\Workflows\StartupManager.ps1` to pass `$ValueName` (falling back to `$EntryName` if blank) as `-SubKeyName` to `Set-RegistrySubKeyEntryState`, and updated `Set-RegistrySubKeyEntryState` to use `-LiteralPath` on `Test-Path`, `Copy-Item`, and `Remove-Item`.
  - Added a `Clsid` fallback in `App\ToolkitGUI\ViewModels\ManagerViewModels.cs` so `RegistryKey` entries with a blank `ValueName` pass `entry.Clsid` as `-ValueName` before falling back to `entry.Name`.
  - Verified with PowerShell AST syntax checks on `Scripts\Core\ExtensionDiscovery.ps1` and `Scripts\Workflows\StartupManager.ps1` (0 parse errors) and `dotnet build App\ToolkitGUI\ToolkitGUI.csproj` (`0 Error(s)`).

## Session Update (2026-11-25)

- **Title Bar CDE Logo Sizing & Clarity (`App\ToolkitGUI\MainWindow.xaml`, `App\ToolkitGUI\App.xaml`)** — Enlarged the top-left CDE logo in the 44px navy title bar so the hexagon emblem and "CDE" lettering are clearly legible while fitting cleanly inside the ribbon:
  - Increased the `BtnNavMenu` logo `<Image>` (`Assets/appicon_1024.png`) from `18×18` to `36×36`, added `RenderOptions.BitmapScalingMode="HighQuality"`, and set `VerticalAlignment="Center"` on `BtnNavMenu`.
  - Reduced `NavMenuButtonStyle` vertical padding in `App\ToolkitGUI\App.xaml` from `8,6` to `8,2` so the button fits comfortably within the 44px title bar height.
  - Verified with `dotnet build App\ToolkitGUI\ToolkitGUI.csproj` (0 errors).

- **Build & WinPE Script Safeguards (`App\Publish-ToolkitGUI.ps1`, `Scripts\Customize-WinPE.ps1`, `AGENTS.md`)** — Added guardrails so build and WinPE packaging scripts do not silently overwrite local edits or omit new core scripts:
  - Added a newer-file safety check in `App\Publish-ToolkitGUI.ps1` before syncing `Core Security Tool\CST\` into `Toolkit\Security\CST\` (across top-level CST scripts, `rules\rules.json`, `rules\baselines\*`, and `lib\*`): aborts with an error listing newer destination files (>2 s ahead of source) unless `-Force` is passed.
  - Updated `Scripts\Customize-WinPE.ps1` to dynamically discover and copy all companion `*.ps1` / `*.psm1` scripts in `Scripts\Core\` (excluding `Toolkit.Core.psm1`, copied as `CDECore.psm1`, and `Sync-HardwareTestCatalog.ps1`) into `boot.wim` instead of a hardcoded 3-file list.
  - Added `AGENTS.md` documenting canonical source-of-truth folders vs. generated/overwritten paths (`App\*`, `Core Security Tool\CST\*`, `VERSION.json`, `Docs\UserGuide\*`, `EFI\refind\refind_x64.efi`, and `SyncUSB.bat` additive sync behavior).
  - Verified PowerShell AST syntax on `App\Publish-ToolkitGUI.ps1` and `Scripts\Customize-WinPE.ps1` (0 parse errors).

- **Startup Manager Analysis Column False-Positive Cleanup (`Scripts\Core\StartupRisk.ps1`, `Scripts\Core\StartupCorrelation.ps1`)** — Eliminated noisy yellow warnings on validly signed software across all Startup Manager tabs (**User logon**, **Drivers**, **Extensions**, **Scheduled tasks**, and **Services**) while keeping broken/missing path and unsigned anomaly warnings active:
  - Updated `Get-FileAnalysisInfo` in `Scripts\Core\StartupRisk.ps1` to evaluate `Get-AuthenticodeSignature` on all resolved files regardless of extension (fixing non-standard binary names such as `C:\Program Files\Docker\Docker\com.docker.service`) and skip `'Modified date predates creation date'` when the file is validly Authenticode-signed, while preserving `Authenticode hash mismatch` and missing/orphaned path warnings.
  - Updated `Add-StartupEntryCorrelations` in `Scripts\Core\StartupCorrelation.ps1` so `HasAnalysisWarning` and `AnalysisLevel = 'Caution'` are only set for unsigned entries, keeping `Also persists via: ...` informational in the **RELATED** column for signed entries.
  - Verified directly on `com.docker.service` (`Level = OK`, `Detail = No inconsistencies detected`, `HasWarning = False`) and ran `Scripts\Tests\Test-StartupManagerCoverage.ps1` (70/70 passing).

- **Startup Manager Dedicated Scheduled Tasks Tab & Performance Optimization (`StartupManagerView.xaml/.cs`, `ManagerViewModels.cs`, `StartupManager.ps1`, `StartupScheduledTask.ps1`, `StartupCorrelation.ps1`, `Test-StartupManagerCoverage.ps1`)** — Separated all Windows scheduled tasks out of **User logon** into a dedicated **Scheduled tasks** tab and eliminated multi-minute enumeration delays:
  - Removed `Get-StartupScheduledTaskRows` from `Get-StartupEntries` / `Get-UserLogonEntries` so **User logon** no longer displays scheduled tasks, and added `Get-ScheduledTaskEntries` (`-Action ListScheduledTasks`) with `-IncludeAllTriggers` to surface all trigger types (logon, boot, time/daily, idle, event).
  - Added `TabScheduledTasks` (**Scheduled tasks**) in `StartupManagerView.xaml/.cs` and `LoadScheduledTasksAsync` in `StartupManagerViewModel`, scoping the **Include Microsoft/Windows tasks** checkbox (`IsScheduledTasksTabActive`) to that tab.
  - Added `Test-IsWindowsCoreScheduledTaskPath` (`\Microsoft\Windows\...`) so core Windows OS tasks remain read-only while Microsoft application tasks outside `\Microsoft\Windows\` (such as `\Microsoft\VisualStudio\Updates\BackgroundDownload`) can be enabled/disabled while remaining delete-protected.
  - Guarded `GetFileNameWithoutExtension` in `Scripts\Core\StartupCorrelation.ps1` against command-line strings containing illegal path characters.
  - Optimized `Scripts\Core\StartupScheduledTask.ps1` by early-skipping hidden `\Microsoft\*` tasks before COM resolution, caching `Resolve-ComHandlerServerPath` by CLSID, and replacing slow PowerShell Registry Provider calls with direct `[Microsoft.Win32.Registry]` lookups and fast Appx/WindowsApps/SystemApps paths (cutting load times from ~3–5 minutes down to ~6.2 s unchecked and ~10.7 s checked).
  - Verified with `dotnet build App\ToolkitGUI\ToolkitGUI.csproj` (0 errors), `Scripts\Tests\Test-StartupManagerCoverage.ps1` (70/70 passing), `ListStartupItems` (0 scheduled task rows), and `ListScheduledTasks -IncludeWindowsScheduledTasks` (212 tasks, 0 stderr errors).

## Session Update (2026-11-24)

- **Machine Baseline SMART Delta False-Positive Fix (`Scripts\Core\MachineBaseline.ps1`, `Scripts\Tests\Test-MachineBaseline.ps1`)** — Fixed a PowerShell array-wrapping bug that produced phantom `SMART counter increased:` warnings with blank `Previous=`, `Current=`, and `Delta=+` fields when no SMART counters had increased:
  - Removed the unary comma in `Compare-CdeSmartBaselineDelta` (`return @($deltas.ToArray())`) so an empty delta list is not wrapped as a 1-element array containing `@()`.
  - Added a defensive guard in `Invoke-HealthBaselineDelta` skipping null or empty-key delta entries.
  - Added a zero-delta regression assertion in `Scripts\Tests\Test-MachineBaseline.ps1` and verified `Test-MachineBaseline.ps1` (9/9 assertions passing).

- **Automatic Workflow & Hijack Scan PDF Generation + Work Order PDF Backfill (`WorkflowReportPdfService.cs`, `WorkflowViewModels.cs`, `WorkOrderService.cs`, `WorkflowViewModelBase.cs`, `ToolkitGuiCoreTests.cs`)** — Fixed operator PDF generation into `Logs\` when a Work Order is active and ensured scan PDFs are generated automatically on completion:
  - Fixed a QuestPDF single-child container exception in `WorkflowReportPdfService.ComposeSummaryCards` (wrapped both summary rows inside `container.Column(...)`) that silently prevented workflow PDFs from rendering whenever an active Work Order added the `Case ID` / `Client` row.
  - Updated `HijackRepairViewModel`'s `SCAN` completion handler to automatically generate the operator PDF in `Logs\` (`TryEnsureHijackScanPdfOnCompleteAsync`) and link `ReportPdf` in the active Work Order instead of writing JSON only.
  - Updated `WorkOrderService.TryRecordWorkflowReport` to backfill `ReportPdf` on an existing run entry matching `ReportJson` (created by PowerShell's `Add-WorkOrderRun`) when `ReportPdf` is missing or empty.
  - Added `AppendLog` error reporting in `WorkflowViewModelBase.EnsurePdfReportAsync` so any PDF generation failure is surfaced in the workflow log.
  - Added unit tests in `App\ToolkitGUI.Tests\ToolkitGuiCoreTests.cs` (`WorkflowReportPdfService_TryGeneratePdf_CreatesNonEmptyPdfFromReport` and `WorkOrderService_TryRecordWorkflowReport_BackfillsReportPdfOnExistingRun`) and verified with `dotnet test` (64/64 passing).

- **Benign Per-User Service Startup Timeout Downgrade (`Config\EventFindingClusters.json`, `Scripts\Core\EventFindingClusters.ps1`, `Scripts\Tests\Test-EventSuppressorPacks.ps1`)** — Prevented routine Windows per-user service startup timeouts (such as `GameDVR and Broadcast User Service_*`) from flagging as actionable `Warn` findings:
  - Added `benignMessagePatterns` to the `service_startup_failure` cluster in `Config\EventFindingClusters.json` covering `GameDVR and Broadcast User Service`, `BcastDVRUserService`, `CDPUserSvc`, `OneSyncSvc`, `WpnUserService`, `PrintWorkflowUserSvc`, and `UdkUserSvc`.
  - Updated `Invoke-EventFindingClustering` in `Scripts\Core\EventFindingClusters.ps1` to downgrade `service_startup_failure` findings to `Status = 'Info'`, `Severity = 'Info'`, and `Classification = 'ExpectedLimitation'` when all matched events match `benignMessagePatterns`, while keeping real service failures (e.g., `wuauserv`) at `Warn` / `Medium` / `SingleSignal`.
  - Added unit tests in `Scripts\Tests\Test-EventSuppressorPacks.ps1` and verified `Test-EventSuppressorPacks.ps1` (7/7 passing) and `Test-HealthFindingsAndEventClusters.ps1` (PASS).

## Session Update (2026-11-23)

- **Startup Audit & Startup Manager `RunOnce` False-Positive Fix (`Scripts\Core\StartupRisk.ps1`, `Scripts\Tests\Test-StartupAuditReviewUx.ps1`)** — Prevented signed Microsoft `RunOnce` post-update installer/cleanup entries in `Program Files` (such as `msedge_cleanup_{...}` for Microsoft Edge and Copilot) from being flagged for review:
  - Updated `Test-PostOpStartupSuspicious` in `Scripts\Core\StartupRisk.ps1` (shared by System Health Check's `StartupAudit`, Startup Manager's **Suspicious only** filter, and Hijack Repair) to skip the blanket `'RunOnce key'` flag when the entry is signed, target-present, scored `Safe`, published by `Microsoft`, located under `Program Files\Microsoft\` or `Program Files (x86)\Microsoft\`, and matches an `\Installer\*.exe` or installer/cleanup executable pattern.
  - Added regression tests in `Scripts\Tests\Test-StartupAuditReviewUx.ps1` covering signed Microsoft Edge/Copilot `RunOnce` cleanup entries and confirming unsigned/non-Microsoft `Program Files` `RunOnce` entries remain flagged.
  - Verified with `Test-StartupAuditReviewUx.ps1` (22/22 passing) and `Test-StartupManagerCoverage.ps1` (64/64 passing).

- **File Manager Operation Progress Window (`FileOperationService.cs`, `FileOperationProgressWindow.xaml/.cs`, `FileManagerView.xaml.cs`, `FileOperationServiceTests.cs`)** — Added a Windows Explorer-style progress dialog for File Manager delete, copy, and move/paste operations:
  - Implemented `FileOperationService.ExecuteAsync` with `Preparing` (item/byte discovery) and `Running` phases, 1 MB buffered file copy streaming for byte-level progress, speed, and ETA, per-item post-order deletion, pause/resume support via `FileOperationPauseToken`, and partial destination file cleanup on mid-copy cancellation.
  - Created `FileOperationProgressWindow` displaying operation title, percentage, `From:`/`To:` paths (hidden for Delete), indeterminate-to-determinate `ProgressBar`, current item name, items/bytes remaining, transfer speed, estimated time remaining, and **Pause/Resume** + **Cancel** controls.
  - Wired `PasteIntoPane`, `DeleteSelected_Click`, and `CopyOrMoveSelected` in `FileManagerView.xaml.cs` through `RunFileOperationWithProgressAsync`, forcing a `DispatcherPriority.Render` pass on show and a 450 ms minimum display window for fast non-cancelled operations so quick folder deletions visibly render before closing.
  - Verified with `dotnet test` (`ToolkitGUI.Tests`: 62/62 passing, including 5 new tests in `FileOperationServiceTests.cs`) and published via `App\Publish-ToolkitGUI.ps1`.

- **CST Rule False-Positive Fixes (`Security\CST\rules\rules.json`, canonical `Core Security Tool\CST\rules\rules.json`)** — Reduced false positives in CST ThreatScan:
  - Tightened `PS_Download_And_Encoded_Exec` `containsText` from `"-enc"` to `"-enc "` so benign scripts using `-Encoding` (such as Cursor terminal UTF-8 wrapper scripts) do not trigger false positives.
  - Added `"FsDepends"` (Microsoft File System Dependency Minifilter) to `driverFilterPolicies.allowlistedFilterNames`.
  - Verified both JSON files parse cleanly with `ConvertFrom-Json`.

## Session Update (2026-11-22)

- **CST Known-Good OS Baselines for Windows 10 22H2 & Windows 11 23H2/26H2 (`Build-CstBaselineFromIso.ps1`, `rules/baselines/*.json`, `rules.json`)** — Expanded CST known-good hash coverage from minimal seed sets to full core-OS ISO baselines across Windows 10 and Windows 11:
  - Created `Core Security Tool\CST\scripts\Build-CstBaselineFromIso.ps1` to mount Windows ISOs read-only, extract core OS/vendor binaries (`System32`, `SysWOW64`, `Program Files\Windows*`) via `wimlib-imagex.exe` without requiring elevation or VM boot, and emit deduplicated SHA-256 JSON sidecars.
  - Generated and mirrored three full baselines to `Toolkit\Security\CST\rules\baselines\`:
    - `win10_22h2_amd64.json` (10,668 unique hashes, 1.50 MB, Build `19045` / `19041.3803`)
    - `win11_23h2_amd64.json` (10,816 unique hashes, 1.52 MB, Build `22631.7714`)
    - `win11_26300_amd64.json` (11,184 unique hashes, 1.57 MB, Build `26300.9974`)
  - Wired 4 `knownGoodPolicy.hashAllowlistProfiles` (`Win10_22H2_AMD64`, `Win11_23H2_AMD64`, `Win11_26200_AMD64`, `Win11_26300_AMD64`) into `rules.json` across CST, `Toolkit\Security\CST\rules\rules.json`, and `CDE-threat-rules\rules.json`.
  - Verified with `Validate-CstRuleQuality.ps1` (PASS, 0 failures) and `Validate-CstReleaseGates.ps1` (9/9 PASS, `release_gate_20261122_233459_*`).

## Session Update (2026-11-19)

- **CST Inspector Policy Restoration & Threat Feed Sync (`rules.json`, `driverFilterPolicies`, `defenderExclusionPolicies`, `ransomwareTamperPolicies`, `Merge-DriverFilterAllowlist.ps1`)** — Restored critical capability inspector policies to `rules.json` and synchronized with the remote threat feed:
  - Fixed a regression where an automated/manual update on 2026-11-11 had overwritten `rules.json` with an older schema base that dropped `defenderExclusionPolicies`, `ransomwareTamperPolicies`, and `driverFilterPolicies`.
  - Restored all three policy blocks (including `applockerfltr` and Malwarebytes minifilters) into `Toolkit\Security\CST\rules\rules.json`, standalone CST source, and local clone `CDE-threat-rules\rules.json`.
  - Pushed the restored schema to the remote threat rules repository [CDE-threat-rules](https://github.com/GenNowGamer/CDE-threat-rules) (commit `cc3987e`) so downstream in-app updates receive the complete configuration.
  - Resolved `Merge-DriverFilterAllowlist.ps1` throwing `rules.json missing driverFilterPolicies`.
  - Verified with a full 9/9 release gate pass (`Validate-CstReleaseGates.ps1`).

- **CST Update Pipeline Schema Integrity & Threat Tracking Hardening (`Update-CstHashIOCs.ps1`, `Update-CstRulesFromGitHub.ps1`, `Update-CoreSecurityRules.ps1`)** — Hardened rule updating scripts with mandatory schema validation:
  - Enforced pre-write and post-write validation of all 17 required policy sections in `Update-CstHashIOCs.ps1`, `Update-CstRulesFromGitHub.ps1`, and `Update-CoreSecurityRules.ps1`. If a downloaded or source payload is truncated or missing policy blocks, the update aborts immediately to protect local policy integrity.
  - Added non-empty checks for hash IOC counts and `driverFilterPolicies.allowlistedFilterNames`.
  - Expanded `Update-CstHashIOCs.ps1` tracked malware families from 8 to 18 (added modern threats: `Lumma`, `Vidar`, `Stealc`, `Pikabot`, `XLoader`, `Qakbot`, `IcedID`, `Sliver`, `Danabot`, and `SmokeLoader`).
  - Tested live against the GitHub raw feed and verified error handling on malformed inputs.

- **Build Hygiene & Staging Exclusion Hardening (`CreateISO.ps1`, `Prepare-BootableUSB.ps1`, `Publish-ToolkitGUI.ps1`)** — Prevented temporary and backup artifacts from packaging into bootable ISO and USB media:
  - Removed stale 2.4 MB `rules.json.bak_20260720_085234` from `Toolkit\Security\CST\rules\`.
  - Added explicit pattern exclusions (`*.bak`, `*.bak_*`, `*.tmp`, `*.tmp.*`) to robocopy `/XF` lists in `CreateISO.ps1` and `Prepare-BootableUSB.ps1`.
  - Added automated cleanup of stale `.bak*` and `.tmp*` files in `Publish-ToolkitGUI.ps1` during CST synchronization.
  - Verified with `Test-PostOpCleanup.ps1` (15/15 passing), `Test-CstStructuredResults.ps1`, and `Test-HardwareDiagnosticsCst.ps1`.

- **Post-Op Browser Cache Cleaner Verification (`PostOp.ps1`)** — Audited the `BrowserCacheClean` workflow:
  - Verified that `Invoke-BrowserCacheClean` and `Get-BrowserCacheTargetPaths` only target disposable disk and shader caches (`Cache`, `Code Cache`, `GPUCache` for Chromium Edge/Chrome; `cache2`, `startupCache`, `thumbnails` in `AppData\Local` for Firefox).
  - Confirmed all user profile data (saved passwords, logins, cookies, bookmarks, history, and Firefox `AppData\Roaming` directories) are completely protected and untouched.

- **Default Dark Theme with Settings Toggle (`ThemeService.cs`, `App.xaml`, `WorkflowViewModels.cs`, `ToolkitGuiCoreTests.cs`, `08_Tools_Library_Settings.md`)** — Configured Dark Theme as the out-of-the-box default theme across the Core Diagnostic Engine interface while preserving the manual toggle in Settings:
  - Updated `ThemeService.CurrentTheme` and all fallback theme resolution paths (`LoadSavedTheme()`, `TryGetThemeConfigPath()`, unreadable/unrecognized theme file parsing) to resolve to `AppTheme.Dark`.
  - Re-anchored `App.xaml` root color definitions and brush resources to the Dark theme palette so that windows, dialogs, and controls default to Dark mode upon initial XAML parse, before theme initialization, and during design-time rendering.
  - Aligned `WorkflowViewModels.cs` fallback row backgrounds and text foreground brushes with the dark theme palette tokens.
  - Retained the manual **APPEARANCE** radio toggle (`☀ Light Theme` / `🌙 Dark Theme`) in **Settings** (`SettingsView.xaml` / `SettingsView.xaml.cs`) with persistence to `CDE\Runtime\theme.txt` (and `%LOCALAPPDATA%\CoreDiagnosticEngine\theme.txt` read-only media fallback) preserved across restarts and WinPE transitions.
  - Updated test coverage in `ToolkitGuiCoreTests.cs` to verify default Dark theme resolution on missing/corrupt configs alongside persistence when toggling between Light and Dark themes (all 57 tests passing).

- **Hardware Memory Test Parameter Alignment & Pass Reporting (`Core_Hardware_Utility.json`, `HardwareTestCatalog.json`, `HardwareMemoryTests.ps1`, `Sync-HardwareTestCatalog.ps1`)** — Restored expected hardware memory pass/fail reporting and synchronized memory test size caps across CDE and CHU:
  - Updated Quick profile memory size cap from `192 MB` to `1024 MB` and Extended profile memory size cap from `1536 MB` to `4096 MB` in both sibling repository `Core Hardware Utility\Core_Hardware_Utility.json` and `Toolkit\Config\HardwareTestCatalog.json`.
  - Running `Publish-ToolkitGUI.ps1` (which invokes `Sync-HardwareTestCatalog.ps1`) now permanently retains the `1024 MB` / `4096 MB` memory caps instead of overwriting them with legacy 192 MB defaults.
  - Removed the `$script:HwMemoryCoverageIncomplete` override in `HardwareMemoryTests.ps1` (`Invoke-MemoryTests`) that previously coerced successful test runs into an `Incomplete` status. Windows user-mode memory tests that successfully verify their memory pattern allocations now report `Passed: <coverage>` (e.g., `Passed: 1024 MB tested (~3.1% of 32690 MB installed) (1s)`).
  - Verified with live execution of `HardwareDiagnostics.ps1 -ToolName MemoryTests -TestProfile Quick` (all 10 sub-tests passing), `Test-HardwareTestCatalogSync.ps1`, and `Test-HwIncompleteAndConfirmOnFail.ps1`.
- **Light / Dark Theme Persistence Across Windows & WinPE (`ThemeService.cs`, `ToolkitPaths.cs`, `OfflineRuntimePaths.cs`, `OfflineRuntime.ps1`, `MainWindow.xaml.cs`, `CDELauncher\Program.cs`)** — Fixed theme persistence so the selected Light or Dark theme reliably survives across CDE restarts in live Windows, WinPE Normal, and WinPE Offline modes:
  - Added `ToolkitPaths.NormalizeRootPath()` so bare drive roots (`D:` or `E:\` when launched from USB root) retain their trailing backslash (`E:\`) instead of collapsing to a drive-relative path (`E:CDE\Runtime\theme.txt`).
  - Exempted `CDE\Runtime\theme.txt` from `OfflineRuntimePaths.ClearSessionFiles()` and `Clear-OfflineSessionFiles` so WinPE boot/offline transitions do not wipe the saved theme preference.
  - Added a `%LOCALAPPDATA%\CoreDiagnosticEngine\theme.txt` fallback in `ThemeService.cs` when running from read-only media (such as a mounted ISO), and synchronized `MainWindow` title-bar/Win32 chrome colors on theme initialization.
- **Temp File Cleaner Regression & Data-Safety Fixes (`ManagerViewModels.cs`, `TempFileCleaner.ps1`, `TempFileCleanerView.xaml`, `ToolModels.cs`, `Test-TempFileCleaner.ps1`)** — Resolved a regression where `TempFileCleaner.ps1 -Action Clean` cleaned 0 items when launched via `powershell.exe -File`:
  - Switched `BuildCleanArguments` from single-quoted `-PathsFile` / `-WhitelistFile` arguments (which `powershell.exe -File` treats as literal characters in the filename when paths contain spaces) to double-quoted `PowerShellArgumentHelper.QuotePathParameterForProcess`.
  - Moved temporary control JSON files (`cde_tempcleaner_*.json`) out of `%TEMP%` into `%LOCALAPPDATA%\CoreDiagnosticEngine\TempCleanerState` so cleaning `User Temp` cannot delete its own active control files.
  - Changed Firefox cache discovery in `TempFileCleaner.ps1` and `PostOp.ps1` from `AppData\Roaming\Mozilla\Firefox\Profiles` (which holds bookmarks, logins, and cookies) to `AppData\Local\Mozilla\Firefox\Profiles\*\cache2`, added Chromium Edge cache targets, skipped reparse points/junctions (`Temporary Internet Files`), cleared `ReadOnly` attributes before file deletion, and kept the post-clean re-scan from overwriting the open Workflow Execution Window's status/logs.
- **Full Suite Bug & Regression Audit Fixes (Batches 1–3, Findings #1–#42)**:
  - **Batch 1 — Critical GUI, Workflow, Elevation & Data-Safety Fixes (`DiskBootRepairViewModel.cs`, `Bootloader.Common.ps1`, `BootloaderRebuildEfi.ps1`, `FileManagerView.xaml.cs`, `SettingsView.xaml.cs`, `App.xaml.cs`, `Toolkit.Elevation.psm1`, `Toolkit.Core.psm1`, `SecurityAuditChecks.ps1`, `MalwareSweep.ps1`, `WorkflowViewModels.cs`, `BackupAndImage.ps1`, `OSRepair.ps1`, `CdeSmartReader.cs`, `CdeBehaviorCollector\Program.cs`, `CoreSecurityTool.ps1/.psm1`, `NtfsMftRecordParser.cs`, `FileExportEngine.cs`, `OfflineWindowsResolver.cs`, `ToolsLibraryView.xaml.cs`, `WinPeStartupLog.cs`, `CstRemediationService.cs`, `startnet.cmd`)**:
    - Fixed `Rebuild EFI` volume matching (`EfiDriveRoot`), excluded the CDE WinPE boot media from `Get-EfiSystemVolumes`, and discovered mounted GPT ESPs even when `BCD` is missing.
    - Inverted `FileManagerView.GetSelectedItems` precedence so checked checkboxes (and "Select All") take priority over row highlight.
    - Fixed Settings **Unmount OS** (`reg.exe query`-driven hive discovery + `ClearOfflineProcessEnv` + `ClearSessionFiles`) and cleared stale `offline_env.txt` environment variables on live Windows startup.
    - Fixed `Toolkit.Elevation.psm1` so `if (Invoke-*ElevationRelay)` streams child output via `[Console]::Out.WriteLine` without swallowing stdout or corrupting `Start-Workflow` return objects, separated child stderr logs, and reset `$global:LASTEXITCODE = 0`.
    - Added `-ScanTargetsFile` JSON array passing for multi-folder CST `CustomScan` in `MalwareSweep.ps1`.
    - Quoted `'System Volume Information'` in `BackupAndImage.ps1` `/XD` arguments and parsed `FilesSkipped` so up-to-date incremental Robocopy backups succeed.
    - Fixed `OSRepair.ps1` Windows Update folder renames (leaf-only `-NewName`), synchronous `Stop-Service`/`Start-Service` handling for idle services, and `ConvertTo-Json -InputObject @($packages)`.
    - Corrected NVMe Self-Test log page `0x06` result code mapping (`0x0` = Pass, `0xF` = Unused, `0x1..0x4/0x8/0x9` = Aborted/Warn, `0x5..0x7` = Fail) and rejected protocol status `3` in `CdeSmartReader.cs`.
    - Replaced classic `EventLog.Exists` in `CdeBehaviorCollector` with `EventLogSession.GlobalSession.GetLogInformation` so Defender, PowerShell, WMI-Activity, and Sysmon Operational channels are collected.
    - Fixed `CoreSecurityTool.ps1` `-AutoElevate` ordering and `-EncodedCommand` relaunch, and fixed `Invoke-CstRollback` (`CoreSecurityTool.psm1`) to restore all correlated `RunKey` entries **and** the quarantined file.
    - Fixed NTFS compressed-file export in `FileExportEngine.cs` and `NtfsMftRecordParser.cs` for final partial incompressible compression units.
  - **Batch 2 — High-Severity Diagnostic, Repair, Storage Recovery & Reporting Fixes (`WorkflowViewModelBase.cs`, `ManagerViewModels.cs`, `PostOp.ps1`, `FastFixes.ps1`, `HijackRepairFindings.ps1`, `HijackRepairHelpers.ps1`, `StartupRisk.ps1`, `StartupApproved.ps1`, `StartupManager.ps1`, `ProcessAnalyzer.Core.ps1`, `HealthChecks.ps1`, `MachineBaseline.ps1`, `CdeGpuDiagCli\Program.cs`, `Test-SmartAttributeTiers.ps1`, `BootloaderBcdRestore.ps1`, `BootloaderBcdRepair.ps1`, `PartitionTableBackup.ps1`, `ShadowCopyBrowse.ps1`, `CdeRecovery.Core\*`, `StorageRecoveryViewModel.cs`, `StorageRecoveryService.cs`, `StorageRecovery.ps1`, `WinPE_OfflineStartup.ps1`, `PowerShellService.cs`, `ShadowCopyBrowseService.cs`, `WorkOrderService.cs`, `WorkOrder.ps1`)**:
    - Added `CancelCommand` to `WorkflowViewModelBase`; checked `action.Success`/`ExitCode` in `UninstallManagerViewModel.UninstallAsync`.
    - Fixed `PostOp.ps1` 0-file temp cleanup status and `cmd.exe` stderr handling; parenthesized `-Details (@(...) + ...)` and guarded WinPE `N/A` in `FastFixes.ps1`.
    - Allowed `network.hosts.restore` when `-ConfirmHostsRestore` is set and prevented benign browser profile flags (`--profile-directory=...`) from false-flagging shortcuts in `HijackRepair`.
    - Fixed `Get-PeLinkerTimestamp` COFF offset (`+8`) in `StartupRisk.ps1`, added `HKLM` vs `HKCU` `-ScopeHint` support in `StartupApproved.ps1`, added `exit 1` on `StartupManager.ps1` failures, and guarded non-elevated `reagentc.exe` in CST `RansomwareTamperInspector`.
    - Fixed invalid `return if (...)` syntax and `Set-StrictMode -Version Latest` property/collection guards in `Toolkit.Core.psm1`, handled 0 events in `critical_events_7d` as `Pass`, used `Add-Member -Force` in `MachineBaseline.ps1`, and parsed fractional NVIDIA GPU temperatures in `CdeGpuDiagCli`.
    - Resolved active BIOS System Reserved partitions, allowed restoring BCD backups when the target BCD file was deleted, guarded `bootsect /mbr` on GPT disks, and aligned raw GPT sector reads to `LogicalSectorSize` (4Kn).
    - Fixed `ShadowCopyBrowse.ps1` CIM volume-to-drive-letter resolution; hardened `CdeRecovery.Core` (Full `$MFT` scan fallback when record 0 is damaged, `FileMode.Create` on fresh images, FAT32/exFAT Backup VBR fallbacks, pre-repair snapshot coverage for all planned patch regions, relative export path traversal sanitization, BitLocker byte-offset matching, and `-ToolName Snapshot` in `StorageRecovery.ps1`).
    - Standardized WinPE detection via `PowerShellService.IsWinPeEnvironment()` and populated `ClosedAt` before rendering closed Work Order PDFs.
  - **Batch 3 — Build, Publish, WinPE, ISO, USB, Pre-Boot & Config Pipelines (`Publish-ToolkitGUI.ps1`, `Publish-Verify-Toolkit.ps1`, `Build-CDE-Toolkit.ps1`, `UserGuideGenerator\Program.cs`, `CreateISO.ps1`, `CreateISO.vbs`, `Prepare-BootableUSB.ps1`, `SyncUSB.bat`, `Customize-WinPE.ps1`, `Invoke-PreBootTool.ps1`, `ValidateTools.ps1`, `EnvironmentCapabilityService.cs`, `EnvironmentCapabilityMatrix.json`, `SystemHealthReviewHelper.cs`, `HealthCheckCatalog.json`, `Ensure-BootArtifacts.ps1`)**:
    - Fixed `Publish-ToolkitGUI.ps1` wildcard copy (`-Path`) for CST `lib\` and `rules\baselines\`, passed `-p:Version=$version` across all published projects (`1.0.14`), cleaned `Config\global.ini` trailing blank lines, switched GUI payload sync to `robocopy /MIR`, and added `CdeBehaviorCollector.exe` verification to `Publish-Verify-Toolkit.ps1`.
    - Added headless `--workorder-pdf` generation to `UserGuideGenerator.exe` for PowerShell 5.1 `Close-WorkOrder` / `Export-WorkOrderReport`.
    - Fixed `CreateISO.ps1` UEFI El Torito boot image (`HALP\efisys_noprompt.bin`), staging exclusions, and `CreateISO.vbs` `-NoExit -File` invocation.
    - Fixed `Prepare-BootableUSB.ps1` post-`clean` `convert gpt`/`convert mbr`, capped FAT32 partitions at 32 GB on >32 GB USB drives, matched nested folder exclusions in space checks, and wrapped ISO mounts in `try/finally`.
    - Fixed `SyncUSB.bat` UAC self-elevation on spaced paths, pointed `STARTNET_PATH` to `Scripts\WinPE\startnet.cmd`, and added non-interactive CLI flags (`<Drive> --yes --nopause`).
    - Staged `OfflineRuntime.ps1`, `WorkOrder.ps1`, and `Toolkit.Elevation.psm1` alongside `CDECore.psm1` in `Customize-WinPE.ps1`; fixed `Invoke-PreBootTool.ps1` BCD GUID cleanup (`$Matches[0]`) and `CHUPrep.efi` path; made `ValidateTools.ps1` read-only by default; expanded `$TOOLKIT_ROOT` in `Load-Config`; and removed orphaned `CDE\Tools_Management\`.
- **Verification** — `dotnet test App\ToolkitGUI.Tests\ToolkitGUI.Tests.csproj` (**56/56** passing), `Invoke-CdeRegressionSuite.ps1` (**48/48** tiers passing), and **146/146** PowerShell scripts across the repository verified with 0 syntax errors.

## Session Update (2026-11-18)

- **Light / Dark Theme Toggle (`ThemeService.cs`, `App.xaml`, `App.xaml.cs`, `MainWindow.xaml`, `SettingsView.xaml`, `SettingsView.xaml.cs`, `DashboardView.xaml.cs`, `WorkflowViewModels.cs`)** — Added an **APPEARANCE** card (`☀ Light Theme` / `🌙 Dark Theme`) in **Settings** backed by `ThemeService` (`CDE\Runtime\theme.txt` persistence, initialized in `App.OnStartup`):
  - Converted theme brush references across 32 XAML views/dialogs to `{DynamicResource ...}` and replaced hardcoded light/dark surface and status text colors with semantic theme tokens.
  - Added implicit theme-aware styles in `App.xaml` for `Button`, `TabControl`, `TabItem`, `ComboBox`, `ComboBoxItem`, `TextBox`, `CheckBox`, `RadioButton`, `DataGrid`, `DataGridCell`, `DataGridColumnHeader`, `GridViewColumnHeader`, `ListBox`, `ListView`, `ListViewItem`, `TreeView`, `TreeViewItem`, `Expander`, `ContextMenu`, `MenuItem`, and `ToolTip`, plus `TextElement.Foreground` across all standalone dialogs/windows (`AcquirePreflightWindow`, `CoreSecurityToolConfigDialog`, `CstFindingsOperatorDialog`, `CstRemediationProgressWindow`, `ProcessAnalyzerCstResultDialog`, `RobocopyConfigDialog`, `UnmountOnCloseDialog`, `WorkflowExecutionWindow`, `WorkOrderDetailWindow`), `SystemHealthView` Results cards, `FastFixesView` (`SurfaceSuccessRowBrush`), and `StorageRecoveryView` 5-stage bar so Dark Mode maintains readable contrast across every UI.
- **Settings Power Actions (`SettingsView.xaml`, `SettingsView.xaml.cs`)** — Fixed broken `\"` escaping in `GetOfflineHiveCleanupScript()` (`Start-Process 'reg.exe' -ArgumentList @('unload', $HivePath)`), added dynamic `HKLM\Offline_*` and `HKU\Offline_*` discovery with failure reporting on `Unmount OS`, added `$LASTEXITCODE` checks for `wpeutil.exe` / `shutdown.exe` on `Reboot Windows`, and added `_isPowerActionInProgress` button guards.
- **File Manager Reliability & UX (`FileManagerView.xaml`, `FileManagerView.xaml.cs`)** — Added self/descendant folder copy/move guards (`IsSameOrSubdirectory`, `IsSameParentDirectory`), same-volume `Directory.Move` / `File.Move`, `FileAttributes.ReadOnly` clearing on delete, directory dot-preservation in `GetUniquePath`, `_fileOpInProgress` concurrency guard, async `LoadDirectoryAsync` with per-pane cancellation and `SelectTreeViewItem` early-return, clipboard retry + `DriveInfo.VolumeLabel` try/catch, per-file copy error context, and `Enter` / `Delete` / `F2` / `F5` / `Ctrl+C` / `Ctrl+X` / `Ctrl+V` keyboard shortcuts.
- **Startup Manager, Process Analyzer, Temp File Cleaner & Uninstall Manager Audits** — Hardened `StartupManager` (`ServicesGrid` read-only text columns, `SetStartTypeAsync` rollback on failure, `_loadGeneration` / `_isMutating` guards, `IsSameStartupEntry` matching, `OrdinalIgnoreCase` filtering, unquoted interpreter payload resolution in `StartupCommandPathResolver.cs`, read-only dropper cleanup in `StartupTargetFileCleanup.cs`), `ProcessAnalyzer` (`StatusText` visible in `InvestigationMode`, `_loadGeneration` + `_reportGate` + conditional WMI enrichment, `BuildProcessTree` empty-filter fix, single-quoted PS paths, `_isKilling` / `_isCstScanning` guards), `TempFileCleaner` (protected leaf checkboxes disabled, `try/finally` temp-file safety, streaming `DirectoryInfo` scan traversal, no `SkippedInUse` directory double-counting), and `UninstallManager` (unquoted path-with-spaces & env-var parsing in `Split-UninstallCommandLine`, WinPE guard, `_isMutating` + `IsLoading` guards, single-pass `Get-UninstallLeftovers`, and batched `-FolderPathsJson` removal).
- **Verification & Release Sync** — `dotnet test "App\ToolkitGUI.sln"` (`34/34` passing), `UninstallManager.ps1 -Action SelfTest` (`0 failures`), `TempFileCleaner.ps1` PowerShell 5.1 syntax check, and `Release` build synced to `CDE\ToolkitGUI\bin\Release\net8.0-windows`.

## Session Update (2026-11-17)

- **System Health Check Signal Tightening (`StartupScheduledTask.ps1`, `DriverFilterAllowlist.ps1`, `HealthChecks.ps1`, `Test-BatteryThermalReliabilityChecks.ps1`)** — Reduced false positives and improved failure attribution across three System Health Check audits (`122/122` `Test-ScriptSyntax.ps1` checks passing):
  - **PackagedCom Scheduled Task Resolution (`StartupScheduledTask.ps1`)**: Added `Get-PackagedComInstallLocation` and `Resolve-PackagedComServerPath` fallback to `Resolve-ComHandlerServerPath` (`HKLM`/`HKCU\SOFTWARE\Classes\PackagedCom`), resolving Store/SystemApp COM handlers (e.g., `\SoftLanding\...`) to their on-disk binary so `ScheduledTasksAudit` and `StartupManager` verify Authenticode signatures instead of flagging `unresolved COM handler` (`25/25` `Test-ScheduledTasksAuditSuspicion.ps1` assertions passing).
  - **Microsoft-Signed Minifilter Verification (`DriverFilterAllowlist.ps1`, `HealthChecks.ps1`)**: Added `Resolve-CdeDriverFilterBinaryPath` and `Test-CdeDriverFilterMicrosoftSigned` to resolve `Services\<Name>\ImagePath` (normalizing `\??\`, `\SystemRoot\`, and `system32\`) and verify Microsoft Authenticode signatures for non-allowlisted `fltmc` minifilters and class `UpperFilters`/`LowerFilters` (eliminating false positives on Microsoft-signed inbox/ADK drivers like `FsDepends` and `WIMMount`, while enriching remaining findings with resolved `Path` and `Signer`).
  - **Reliability Monitor Grouping & Burst Deduplication (`HealthChecks.ps1`, `Test-BatteryThermalReliabilityChecks.ps1`)**: Added `Group-ReliabilityFailureRecords` to extract `Windows BugCheck <hex>` labels, deduplicate paired same-process crash bursts within 15 seconds, evaluate the `>= 5` threshold on `DistinctCount`, and surface the top `5` grouped failure sources in `Output` and `Evidence` (`12/12` `Test-BatteryThermalReliabilityChecks.ps1` assertions passing).
- **Storage Recovery Expansion (`CdeRecovery.Core` + `ToolkitGUI`)** — Implemented 4 enhancements across Storage Recovery (`34/34` xUnit tests passing):
  - **Partition-Scoped Imaging (`StorageRecoveryView.xaml`, `StorageRecoveryViewModel.cs`, `ImagingJobEngine.cs`)**: Added **Target Scope** dropdown in Tab 4 (`Whole Disk` or any discovered partition) with scope-specific default `.img` filenames and `.cdemap` `TargetScopeLabel` + byte-range validation on resume.
  - **NTFS `$ATTRIBUTE_LIST` (`0x20`), `LZNT1` Decompression & EFS Flagging (`NtfsMftRecordParser.cs`, `NtfsFileRecoveryEngine.cs`, `NtfsLznt1Decompressor.cs`, `FileExportEngine.cs`)**: Merged extension MFT `$DATA` runs in VCN order, transparently decompressed `LZNT1` units on export, added `\\?\` long-path export support, and badged `[Compressed]`, `[ExtMFT]`, and `[Encrypted]` (EFS) in Tab 6.
  - **FAT32 & exFAT File Browser & Export (`Fat32FileRecoveryEngine.cs`, `ExFatFileRecoveryEngine.cs`, `StorageRecoveryService.cs`)**: Added unified Tab 6 directory/cluster-chain recovery for FAT32 (LFN + 8.3 + deleted `0xE5` contiguous fallback) and exFAT (`0x85`/`0xC0`/`0xC1` sets + `NoFatChain`/FAT chains + deleted `0x05` contiguous fallback).
  - **Work Order Attachment & Cancellation (`StorageRecoveryService.cs`, `StorageRecoveryViewModel.cs`, `StorageRecoveryView.xaml`)**: Automatically records `WorkflowExecutionReport` JSON/PDF entries to the active Work Order on Report Export, Repair, Imaging, and File Export completion, and wired **Cancel** buttons for Inspect and File Export.
- **Cross-Cutting Audit & Pipeline Reliability Fixes** — Systematically resolved broken/bottlenecked pipelines identified during the feature-by-feature audit (excluding `memtest.efi` payload):
  - **Elevation Relay & Threading (`Toolkit.Elevation.psm1`, `PowerShellService.cs`, `WorkflowViewModelBase.cs`)**: Replaced buffered `Start-Transcript`/`Write-Host` replay with live unbuffered stdout/stderr log streaming (`Write-Output`), accurate exit-code propagation, and cooperative `cancel.flag` child-process termination; dispatched workflow output updates to the WPF UI thread with a `DispatcherPriority.Background` drain before structured report loading; restored UTF-8 BOMs across modified PowerShell scripts for Windows PowerShell 5.1 compatibility.
  - **Main & Repair Workflows (`MainViewModel.cs`, `WorkOrderService.cs`, `DashboardView.xaml.cs`, `WorkflowViewModels.cs`, `DiskBootRepairViewModel.cs`, `OSRepair.ps1`, `SecurityAuditChecks.ps1`, `HijackRepairHelpers.ps1`, `Bootloader.Common.ps1`)**: Mapped `"WindowsUpdateRepair"` and `"CoreSecurityTool"` recommendation links in `MainViewModel.NavigateTo`; added 10s retry + `.lock` cleanup to `case_counter.json.lock` and offloaded Dashboard PDF/feedback export to `Task.Run`; wired S.M.A.R.T. Analyzer reports into `WorkOrderService.TryRecordWorkflowReport`; fixed multi-drive `_catalogIdIndex` collisions in Diag & Repair and offloaded CHU result scanning from constructor UI thread; removed `BootloaderScanOs.ps1` destructive prompt and added non-interactive `Read-Host` guards; fixed Firefox `browser.startup.page = 3` false positive and dynamic `Users` root resolution in `HijackRepairHelpers.ps1`; fixed `OSRepair.ps1` `WindowsUpdateRepair` path resolution and `@"X:\"` WinPE checks; added `Cancel` buttons to `OSRepairView`, `HijackRepairView`, and `BootloaderRepairView`.
  - **Storage Recovery (`NtfsFileRecoveryEngine.cs`, `StorageRecoveryViewModel.cs`, `StorageRecoveryView.xaml`)**: Added `Full $MFT scan` toggle (`maxRecords = 0`), truncation notice when quick-scan limit (16,384) is reached, `CancelFileScanCommand` button, and raised the sparse-tail empty-record threshold from `128` to `4096`.
  - **Maintenance & Utilities (`FastFixes.ps1`, `ManagerViewModels.cs`, `StartupManager.ps1`, `ProcessAnalyzer.ps1`, `ProcessAnalyzerViewModel.cs`, `UninstallManager.ps1`, `BackupAndImage.ps1`, `PostOp.ps1`, `PostOpCleanup.ps1`, `ToolsLibraryView.xaml.cs`, `FileManagerView.xaml.cs`, `EnableOfflineAdministrator.ps1`, `DisableOfflineAdministrator.ps1`)**: Fixed Fast Fixes `Desc` → `Description` and stale keys; exited `1` on `StartupManager.ps1` / `PostOp.ps1` failures and eliminated the 6s `ALREADY_IN_DESIRED_STATE` poll stall; cached PE arch/signature lookups and checked `Stop-Process` errors in `ProcessAnalyzer`; gated WinPE-incompatible `TempFileCleaner`, `ProcessAnalyzer`, and `PostOp` tools; added 5-minute uninstaller timeout guard in `UninstallManager.ps1`; reset proxy across loaded `HKEY_USERS` hives in `PostOpCleanup.ps1`; enforced `ValidateManifestHash`, `RequiresAdmin` (`Verb = "runas"`), and async 7-Zip stream reads in `ToolsLibraryView`; offloaded File Manager copy/move/delete to `Task.Run` and skipped reparse points; kept `Offline_SAM` attached across consecutive WinPE Offline Admin runs.
  - **CST Elevation Import, OneDrive Path Guard & Regression Suite (`SecurityAuditChecks.ps1`, `StartupRisk.ps1`, `SystemHealthCheck.ps1`, `Scripts\Tests\`)**: Auto-imported `Toolkit.Elevation.psm1` inside `Invoke-CoreSecurityTool` when not loaded by `MalwareSweep.ps1`; stripped quotes and guarded `Test-Path` in `StartupRisk.ps1` OneDrive path resolution; reset `$global:LASTEXITCODE = 0` on `SystemHealthCheck.ps1` completion; updated `Test-WorkOrderCaseEvents.ps1`, `Test-HealthCheckOutputDetail.ps1`, `Test-SkippedHealthChecks.ps1`, and `Test-SystemHealthCheckPresets.ps1` so `Invoke-CdeRegressionSuite.ps1` passes **48/48** (`121/121` syntax checks).
- **Storage Recovery BitLocker Unlock & WinPE 1024×768 Layout (`StorageRecoveryService.cs`, `StorageRecoveryViewModel.cs`, `StorageRecoveryView.xaml`)** — Added guided BitLocker unlock in Tab 5 (`manage-bde` Recovery Key ID lookup, automatic drive-letter assignment if needed, and 48-digit recovery key unlock) plus a Tab 6 unlock shortcut banner; added `ScrollViewer`, `WrapPanel`, `Enter` key bindings, and header spacing across Tabs 4, 5, and 6 so all controls and file tables remain visible at 1024×768 (`20/20` `StorageRecoveryTests` passing).
- **Boot Artifacts Backup Fix (`Bootloader.Common.ps1`, `Test-BootloaderCommon.ps1`)** — Fixed `Merge-BootloaderChildWorkflow` (`BootArtifactsBackup.ps1`) failing with `Cannot bind argument to parameter 'Path' because it is null` when `HealthCheckOrchestrator.ps1` was not pre-loaded (switched from `$MyInvocation.MyCommand.Path` inside a function to `$PSScriptRoot` with `ScriptBlock.File` fallback) and added a fresh-process regression test (`12/12` passing).
- **USB Sync Exclusions & Hyper-V Storage Recovery Lab (`SyncUSB.bat`, `Prepare-BootableUSB.ps1`, `publish-github-release.mjs`, `.gitignore`, `Setup-StorageRecoveryHyperVLab.ps1`)** — Excluded `dist`, `WinPE`, `Docs`, `.agents`, `Scripts\Tests`, `Scripts\BenchLab`, `CDE\Runtime`, `*.rtf`, and dev/backup files from USB sync and release packaging; added `Setup-StorageRecoveryHyperVLab.ps1` to build a UEFI-bootable Hyper-V Gen 2 lab VM with all `DiskFixtureBuilder` scenarios and a real BitLocker-encrypted test VHDX (`10_Real_BitLocker_Sample.vhdx`).

## Session Update (2026-11-16)

- **Storage Recovery — Partition & File System Diagnostics, Guided Repair, Resumable Imaging & NTFS File Recovery (`CdeRecovery.Core` + `ToolkitGUI`)** — Added a dedicated, strictly read-only-first storage recovery engine and 7-tab technician workspace (`StorageRecoveryView.xaml` / `StorageRecoveryViewModel.cs`), accessible from the main **Tools → Repair → 🗄 Storage Recovery** menu and cross-linked from **S.M.A.R.T. Analyzer** and **Backup & Imaging**:
  - **Protected Read-Only Storage Access Layer (`IReadOnlyBlockSource`, `PhysicalDiskReader.cs`, `DiskImageReader.cs`)**: Native Win32 `CreateFileW` (`GENERIC_READ`), `IOCTL_DISK_GET_DRIVE_GEOMETRY_EX`, `IOCTL_DISK_GET_LENGTH_INFO`, and `IOCTL_STORAGE_QUERY_PROPERTY` (`StorageAccessAlignmentProperty` + `StorageAdapterProperty` for `MaximumTransferLength`). Enforces `4096`-byte physical sector alignment and USB-safe chunk splitting (`<= 256 KiB`) to prevent unaligned or past-EOF SCSI reads on `512e`/`4Kn` USB Attached SCSI (`UASPStor`) bridges.
  - **Partition & File System Diagnostics (`MbrAnalyzer.cs`, `GptAnalyzer.cs`, `PartitionDiscovery.cs`, `NtfsAnalyzer.cs`, `ExFatAnalyzer.cs`, `Fat32Analyzer.cs`)**: Independently validates Sector 0 MBR / `0xEE` Protective MBR (`S20`/`S21`), Primary and Backup GPT headers & 128-entry arrays (IEEE 802.3 CRC32), lost/unreferenced NTFS & exFAT partition boundaries, Primary & Backup Volume Boot Records (VBR), `$MFT` & `$MFTMirr` Record 0 headers, BitLocker (`-FVE-FS-`) encryption headers, exFAT 12-sector boot checksums, FAT32 FSInfo, and Linux `ext4` superblocks (`0xEF53`).
  - **Binary Metadata Preservation (`MetadataSnapshotService.cs` & `PartitionTableBackup.ps1`)**: Captures byte-for-byte binary snapshots of Sector 0, GPT regions, partition VBRs, and initial `$MFT` records with a SHA-256 verified `manifest.json` while blocking writes to the source drive. Extended `PartitionTableBackup.ps1` to capture raw sector metadata (`LBA 0..33`) alongside `diskpart`/JSON layout exports.
  - **Guided Repair Engine (`RecoveryPlanner.cs` & `RepairExecutor.cs`)**: Generates evidence-based `VerifiedRepairPlan` patches with before/after hex previews (Primary/Backup GPT reconstruction, Protective MBR restoration, NTFS Primary VBR restoration from verified Backup VBR, and lost-partition GPT reconstruction). Supports both `.img` repair and authorized in-place physical disk repair (`REPAIR DISK N` confirmation + device identity re-verification + stale-plan SHA-256 check + mandatory pre-repair snapshot + `IOCTL_DISK_UPDATE_PROPERTIES` + post-write sector verification). Automatically blocks writes when S.M.A.R.T./read errors or BitLocker encryption are present.
  - **Native Read-Only NTFS `$MFT` File Browser & Extractor (`NtfsMftRecordParser.cs`, `NtfsFileRecoveryEngine.cs`, `FileExportEngine.cs`)**: Parses `$MFT` file records directly from raw sectors (including on unmounted/`RAW` volumes using Backup VBR geometry), applies Multi-Sector Update Sequence Array (USA) fixup, decodes resident and non-resident fragmented/sparse `$DATA` (`0x80`) runlists, reconstructs full directory hierarchies (`$FILE_NAME` `0x30` parent walking), optionally recovers deleted file entries, salvages healthy sectors around bad sectors during export, and writes a SHA-256 `recovery_export_manifest.json`.
  - **Resumable Mapfile-Backed Disk Imager (`ImagingJobEngine.cs`)**: Two-phase block-level disk/partition imager with `.cdemap` progress tracking (Phase 1: `256 KiB` fast copy skipping failed blocks; Phase 2: `4096`-byte sector scraping of failed blocks) and automatic pause on USB disconnection (`Win32 error 1117`).
  - **Workflow, Config & Automated Tests**: Added `Scripts/Workflows/StorageRecovery.ps1`, `Config/StorageRecoveryRules.json`, `StorageRecovery` row in `Config/EnvironmentCapabilityMatrix.json`, `Scripts/Tests/Test-StorageRecovery.ps1` (**7/7** passing), and `App/ToolkitGUI.Tests/StorageRecoveryTests.cs` (**30/30** xUnit tests passing).

## Session Update (2026-11-12)

- **CDE Brand Icon Asset Modernization** — Fully replaced all legacy CDE application and brand icon assets across the workspace with the modernized high-contrast hexagonal CDE brand emblem:
  - **Multi-Resolution Windows Icons (`appicon.ico`, `cde_brand.ico`)**: Generated clean multi-frame ICO packages containing 16×16, 20×20, 24×24, 32×32, 48×48, 64×64, 128×128, and 256×256 frames, ensuring sharp scaling across Windows desktop, taskbar, Alt+Tab, and high-DPI displays.
  - **Standalone PNG Resolution Hierarchy**: Generated full-ladder PNG assets (`cde_icon_16.png` through `cde_icon_512.png`, `appicon_1024.png`, and `cde_icon_master_2048.png`) in `App\ToolkitGUI\Assets\` using Lanczos resampling.
  - **rEFInd Bootloader Icon**: Updated `Toolkit\EFI\boot\icons\cde_brand.png` (128×128) for the "CDE WinPE" graphical UEFI boot menu entry.
- **Startup Splash Screen Refresh (`splash_1920x1080.png`)** — Re-composed the 1920×1080 black-canvas splash asset with the new badge centered at proportional aspect ratio (`w=496, h=580`), preserving necessary vertical clearance for the bottom notification and progress bars across WPF startup (`StartupSplashWindow.xaml`), offline environment loading (`OfflineLoadProgressWindow.xaml`), and WinPE boot choice (`WinPEBootMenuWindow.xaml`).
- **Publish & Payload Sync (`Publish-ToolkitGUI.ps1`)** — Recompiled and published the updated payload to `Toolkit\CDE\ToolkitGUI\bin\Release\net8.0-windows\ToolkitGUI.exe` and refreshed the canonical root launcher executable `Toolkit\CDE.exe`. Verified successful builds with 0 errors.

## Session Update (2026-11-11)

- **Hardware Diag & Repair Storage Test Execution & Packaging Fix** — Resolved an issue where running Storage line tests from standalone/downloaded distributions resulted in all tests reporting `"Warn"` with detail `"Live status update was missed; see the workflow report for details."`:
  - **7-Zip Exclusion Collision (`publish-github-release.mjs`)**: Fixed recursive exclusion `-xr!scripts` and `-xr!bin` in release packaging automation. Because 7-Zip is case-insensitive, `-xr!scripts` inadvertently pruned the entire `Toolkit\Scripts\` runtime directory (containing `HardwareDiagnostics.ps1`, `SystemHealthCheck.ps1`, etc.) from distributed `.zip` packages. Converted directory exclusions from recursive (`-xr!`) to root-anchored (`-x!`) so essential subdirectories like `Scripts\` and `Scripts\WinPE\` are preserved.
  - **Report Step Name Mapping in Finalizer (`WorkflowViewModels.cs`)**: Fixed `FinalizeStuckHardwareTests` key resolution. In the GUI test tree, storage tests use composite lookup keys (`"{driveIndex}|{testName}"`, e.g. `"0|SMART Thresholds Test"`), whereas workflow reports log steps as `"Drive {driveIndex}: {testName}"`. Updated the dictionary resolution to try the alternate `"Drive {index}: {name}"` format, and added fallback parsing from `ResultJson` (runner stdout) so real execution results are never masked by generic missed update warnings.
  - **Live Tag Regex Resiliency**: Removed rigid `^` start-of-line anchors from `HwTaggedPayloadRegex` and `CstTaggedPayloadRegex` (`\[HW:(?<kind>[A-Z_]+)\]...`), preventing line drops caused by leading whitespace or console buffering.
- **CST Scan Results & Suppressed Trace UX (`ProcessAnalyzerCstResultDialog`)** — Resolved confusing scan result dialog presentation where low-confidence audit traces (such as `SignerTrust` 0.50 confidence unsigned DLLs) triggered an alarming orange `"Review recommended"` badge and verdict string reporting `"4 finding row(s) to review"` while the primary actionable findings table displayed 0 rows.
  - Added new `HealthyWithNotes` verdict state in `ProcessAnalyzerCstResultService.cs` when 0 actionable findings exist alongside suppressed audit traces.
  - Decoupled actionable finding counts from suppressed audit counts in verdict detail messages (e.g. `"No confirmed threats (4 low-confidence audit trace(s) suppressed below)."` or `"{n} finding row(s) to review ({m} audit trace(s) suppressed). No confirmed threats."`).
  - Mapped `HealthyWithNotes` to a green `#16A34A` badge reading `"Pass (audit notes)"` in `ProcessAnalyzerCstResultDialog.xaml.cs`.
  - Added dynamic count indicators to the suppressed findings drawer (`Suppressed audit Findings ({n}) — low confidence / outside threat scope`) and configured auto-expansion when the main actionable findings list is empty.
- **GitHub Release Automation & Exclusion Policy (`publish-github-release.mjs`)** — Hardened the automated GitHub Release script with automatic semantic patch version bumping (e.g., `v1.0.1` -> `v1.0.2`), single-release tag pruning, 7-Zip packaging, and strict exclusion guarantees preventing internal developer documents (`AAA_Quality_Checklist.md`, `CDE_BOOT_FILES_MANIFEST.md`, `CDE_Folder_Structure_Map.md`, `CHANGELOG.md`, `PHASE_*.md`, `Docs/`, `*.pdf`) from entering public release archives.
- **Root Script & Packaging Hygiene** — Cleaned root batch entry points across distributions. Retained native `.bat` launchers (`Build-WinPE.bat`, `Prepare-USB.bat`, `Create-ISO.bat`) with automatic UAC self-elevation, while phasing out redundant launch scripts.
- **Threat Intelligence IOC Database Refresh** — Updated MalwareBazaar hash IOC integration in `Security/CST/rules/rules.json` via `Refresh-CstHashIOCs.vbs` across core malware families (AgentTesla, FormBook, RedLine, Remcos, Lumma, etc.).
- **1-Click Bootable Media Creation** — Staged root batch shortcuts `Build-WinPE.bat`, `Prepare-USB.bat`, and `Create-ISO.bat`. Integrated UAC self-elevation check across `Customize-WinPE.ps1`, `Prepare-BootableUSB.ps1`, and `CreateISO.ps1` to ensure seamless execution without manual PowerShell administrator console setup.
- **Automated ADK Base & Boot Scaffolding Staging (`Customize-WinPE.ps1`)** — Resolves Windows ADK and WinPE Add-on paths automatically. Dynamically stages a fresh `winpe.wim` to `sources\boot.wim` when missing, and extracts essential BIOS/UEFI boot scaffolding (`bootmgr`, `bootmgr.efi`, `Boot\BCD`, `boot.sdi`, and `EFI\boot\bootx64.efi`) directly from ADK Deployment Tools if not present in the workspace. Injects PowerShell/WMI optional components, network/storage drivers, and CDE `startnet.cmd`, with an interactive prompt at completion to chain directly into USB preparation.
- **Interactive USB Preparation (`Prepare-BootableUSB.ps1`)** — Made `$DiskNumber` optional (`-1` default). When invoked interactively (such as via `Prepare-USB.bat`), displays all connected disks via `Get-Disk`, validates technician input, and formats FAT32 with full rEFInd UEFI boot files and CDE runtime payload.
- **User Guide Root Discovery & Regeneration** — Updated `Publish-ToolkitGUI.ps1` to copy generated `CDE_User_Guide.pdf` to the toolkit root in addition to `HALP\CDE_User_Guide.pdf`. Enhanced `ToolkitPaths.cs` to probe root first. Updated documentation in `Docs/UserGuide/02_Getting_Started.md`, `08_Tools_Library_Settings.md`, and `10_Reference.md` and regenerated the master PDF (`HALP\CDE_User_Guide.pdf` and root `CDE_User_Guide.pdf`).
- **Release Documentation & Download Badges** — Refactored root `README.md` and `Toolkit/README.md` with official GitHub release badges, total download counters, direct portable `.zip` download links, and a dedicated "Creating Bootable Media" section covering out-of-the-box CHU bare-metal booting and ADK WinPE image building.

## Session Update (2026-07-22)

- **File Manager** — Removed Offline OS / Users / Toolkit tree aliases (letter drives only). Drive-root and WinPE `X:\` folder-size enumeration skipped (sizes stay `...`); soft size caps; unique tree placeholders. Fixes WinPE GUI crash on those aliases. `SyncUSB.bat` after publish.
- **CHU** — Soft-float FPU false-positive fixed; `cpu_stress` wired (Quick 20s / Extended 120s). `CoreDiag.efi` SHA256 `FDB5C7135245BBC12FA120D49016055608E7E1C5D1B321AC2E7A0AA720072562`, 295 936 bytes.
- **Publish** — `App/Publish-ToolkitGUI.ps1` → `Toolkit\CDE.exe` **2026-07-22 8:31:44 AM**. Details — `Toolkit\session_handoff.md`; `Core Hardware Utility\session_handoff.md`.

## Session Update (2026-07-21)

- **CHU fault-detection** — Staged deeper UEFI tests (CPU verify, SMART D1h/DST, distinct storage reads, Extended memory extras). Prior `CoreDiag.efi` SHA256 `CFF7F6B52FD371CE865ECE538D80E3F15BA96850025BE4654C200C2808AD20AF`, 291 840 bytes — superseded 2026-07-22. Details — `Toolkit\session_handoff.md`; `Core Hardware Utility\session_handoff.md`.

## Session Update (2026-07-20)

- **AAA quality checklist** — Ongoing upgrade tracker at `Toolkit\AAA_Quality_Checklist.md` (priority P1–P10, trust/signing, packaging, GUI, CST, CHU, WinPE, CI/docs). Mark items there as work completes; resume chats from §1. Created this session from full suite audit — no P1–P10 items completed yet.
- **Fault-vs-noise (P0–P2)** — Finding Classification + Attention filter; event frequency/WHEA split/residual cap; multi-sample CPU/RAM (+ miner); SMART media vs interconnect tiers; post-run corroboration; publisher-aware autorun/task scoring; soft/hard `OverallHealth` (`HealthyWithNotes`); confidence floors/caps; Diag & Repair `Incomplete` + confirm-on-Fail; battery/thermal/reliability Health checks; per-machine baselines (`CDE\Runtime\Data\baselines\`); lab event suppressor packs. Details — `Toolkit\session_handoff.md`, `Docs\OUTPUT_CONTRACT.md`.
- **Health Check Results** — Finding review text is drag-selectable/copyable (`SelectableTextStyle` read-only TextBoxes).
- **Driver Signature Audit** — Uses shared CST `allowlistedFilterNames` (incl. Volume class + `applockerfltr`). Harvest/merge scripts under `Scripts\Tools\`; lab helper `D:\Hyper-V\w11-infect-lab\Harvest-DriverFilters.ps1`.
- **Security Tampering Audit** — Active third-party AV (Security Center enabled) explains Defender-passive Pass; firewall/UAC/SmartScreen and Defender-off-without-AV still Warn.
- **Work orders** — Opened/Closed/run Completed times show as `Jul 20, 2026 9:48 AM`-style local text; JSON stays ISO.
- **Publish** — `App/Publish-ToolkitGUI.ps1` → `Toolkit\CDE.exe` (**2026-07-20 10:59 AM**); GUI payload **2026-07-20 11:31 AM** (fault-vs-noise ship); earlier same-day UX/allowlist publish **10:17 AM**.


## Session Update (2026-07-17)

- **CST capability closure** — Defender exclusions, ransomware recovery tampering, and driver/minifilter inventory are available through System Health/Hijack/CST. Process and behavior collection add network, credential-access, injection, and miner indicators for CST correlation.
- **Process Analyzer detail** — Selected-process details now render network connections and module anomalies in addition to command line, parent chain, modules, hash, and signature.
- **CST results/noise** — **Suppressed audit Findings** is a collapsed expander row at the bottom of the primary Findings card (not a separate 2:1 panel). Timeout-only Authenticode checks do not create findings; unsigned DLLs in risky paths are weak Low/0.50 signals requiring corroboration; verified Windows/Malwarebytes filters and Defender-unavailable state no longer create noise.
- **Structured System Health findings** — Workflow steps persist Finding, Impact, Severity, deterministic Confidence (0–100), Evidence, Recommendations, and actions. Event-log checks correlate known failure clusters while retaining unmatched significant events.
- **Hybrid review UI/PDF** — Structured findings are additive to the previous grouped technical output, so adapter/device/service/event details remain available. The selected result card is blue-highlighted with a left accent and **VIEWING** badge; duplicate **DETAILED RESULTS** label removed.
- **GPU functional tests** — New Deep System `gpu_functional_tests` check uses self-contained `CdeGpuDiagCli.exe` for driver, D3D11, OpenGL, Vulkan, capped VRAM, and best-effort thermal checks. Unsupported environments report **N/A**.
- **Reliability** — Fixed PowerShell 5.1 generic-list conversion that caused `Argument types do not match` in Hijack/GPU finding paths. Regression coverage added in `Test-HealthFindingsAndEventClusters.ps1`.
- **Publish** — `App/Publish-ToolkitGUI.ps1` → `Toolkit\CDE.exe`; latest GUI payload **2026-07-17 1:51:42 PM**, with final CST runtime synced afterward.

## Session Update (2026-07-16)

- **System Health Check** — Findings list sorts by `findingsDisplayOrder` in `Config/HealthCheckCatalog.json`. Removed duplicate `audit_system_info` (use `system_info`). Startup Entry Audit review panel shows each entry once (Needs review cards + compact Verified).
- **Scheduled Tasks Audit** — Smarter suspicion heuristics (Microsoft-signed AppData paths OK); COM handler resolution for ClassId actions; **Review Reason** column. `Test-ScheduledTasksAuditSuspicion.ps1`.
- **Windows Update stack** — **Pass** when `wuauserv` is **Manual** or **Automatic** and `UsoSvc` is **Automatic**; idle **Stopped** is normal. `Test-WindowsUpdateStackStatus.ps1`.
- **Startup Manager — Services** — Service-specific risk/suspicion analysis with **RISK** display; **Suspicious only** filters Services; eligible suspicious or unprotected third-party services support confirmed **Delete** (`sc.exe delete`, binary retained). Protected Windows service hosts/services, drivers, Windows-folder services, and offline sessions remain blocked. Registry metadata fallback avoids an embedded-runspace `CimCmdlets` dependency; the blank WPF new-item row is disabled. `Test-StartupManagerCoverage.ps1` (**64/64**).
- **Startup Manager — Drivers** — ImagePath normalization for `\??\` and relative system32 paths before signature lookup.
- **Post-Op Restore Hosts File** — Uses live `%SystemRoot%`, clears read-only, writes defaults directly, carries toolkit/offline context through elevation, and records failed-step output. `Test-PostOpCleanup.ps1` (**15/15**).
- **Uninstall Manager** — Quiet/MSI uninstall preference, leftover detection, optional folder cleanup. `Test-UninstallManager.ps1`.
- **Hyper-V lab** — Push via `D:\Hyper-V\w11-infect-lab\Push-CDE-Toolkit.ps1`; C06 inject via `Inject-C06.ps1`. Details — `Toolkit\session_handoff.md`.
- **C06 verification** — All injected infection artifacts removed on `w11-infect-lab`; only inert BenchLab scenario-state JSON remained. Latest GUI/service build pushed successfully (`HV_CDE_PUSH_OK`).
- **Publish** — `App/Publish-ToolkitGUI.ps1` → `Toolkit\CDE.exe` after GUI/script changes; latest GUI payload from this update: **2026-07-16 1:38 PM**.

## Session Update (2026-07-15)

- **Code review Pass 1 & 2 — shipped** — Correctness/security/UX fixes across Startup Manager, CST/Malware glue, workflow elevation, Hijack repair, OS Repair/Fast Fixes, File Manager/Robocopy, Diag & Repair/hardware tests, and work orders/logging. Regression helpers: `Test-StartupManagerCoverage.ps1`, `Test-ToolkitElevation.ps1`, `Test-HijackRepairHelpers.ps1` (also in `Invoke-CdeRegressionSuite.ps1` where wired).
- **CST Scan Results UI (historical)** — Findings and Suppressed grids initially shared height 2:1; footer coverage/action-summary text was removed from the dialog. **Superseded 2026-07-17:** Suppressed rows now live under one collapsed expander at the bottom of the main Findings card.
- **Code review Pass 3 — deferred** — Publish/launcher/packaging reviewed (14 documented findings); operator keeping current workflow. No changes to `Publish-ToolkitGUI.ps1`, `CDE.exe`, or `SyncUSB.bat` from that review.
- **Publish** — `App/Publish-ToolkitGUI.ps1` → `Toolkit\CDE.exe`; full validation `App/Publish-ToolkitGUI-FullVerify.ps1`. Details — `session_handoff.md`.

## Session Update (2026-07-10)

- **CST CIRCL (live Windows)** — ThreatScan/FullScan/CustomScan use CIRCL Hashlookup when not WinPE/`OfflineOnly`; content scans defer until batch known-good map is ready. Synced via `Publish-ToolkitGUI.ps1`.
- **Diag & Repair catalog** — CPU 13 / Memory 10 / Storage 6 (29 total); `mem_coverage` removed from tree (CHU guidance banner only); `cpu_stress` added.
- **Stuck Running fix** — ASCII-safe `[HW:TEST]` details + `FinalizeStuckHardwareTests` after Diag & Repair runs.
- **CST PDF** — Findings expander **Open full CST report (PDF)** opens the workflow PDF.
- **Details** — `session_handoff.md` (repo root + `Toolkit/`).

## Session Update (2026-07-09)

- **Temp File Cleaner** — Locked, in-use, and access-denied deletes (sharing violation, `UnauthorizedAccessException`, Win32 `0x0005`) count as **skipped**, not **Warn**. Typical when `VBCSCompiler` / Roslyn holds analyzer DLLs during Cursor or `dotnet build`. Genuine I/O failures still warn. `Scripts/Workflows/TempFileCleaner.ps1`.
- **User guide** — `Docs/UserGuide/07_Maintenance_Utilities.md` (Temp File Cleaner completion behavior).

## Session Update (2026-07-06)

- **CHU boot chain** — rEFInd CHU entry loads `EFI\CDE\CHUPrep.efi` (console prep), which chainloads `CoreDiag.efi`. Staged by `Core Hardware Utility\UEFI\BUILD_CHU_UEFI.ps1`.
- **CHU display** — PC-Check text default (HP desktop verified); GOP fallback on portable hardware when ConOut text is not visible (Samsung laptop verified).
- **CHU results scroll** — Post-test review uses real viewport height; Run All scroll reaches last HDD row on HP (field-verified).
- **CHU logging** — Early `LogOpen` + per-line flush before UI init.
- **Deploy** — CHU rebuild → `SyncUSB.bat` (no GUI publish unless CDE app changed). `CoreDiag.efi` (2026-07-06 display build) SHA256 `EBC5D75F8687C3A1F9822B02B7B3877A992054DE5F6DD21250A70E32D732E35A`. **Superseded for logic depth by 2026-07-21** (`CFF7F6B5…`, 291 840 bytes — see Session Update above).
- **User guide** — `Docs/UserGuide/04_Diagnostics.md`, `08_Tools_Library_Settings.md`, `10_Reference.md`.

## Session Update (2026-07-03)

- **WinPE shell handoff** — Boot menu options **1** / **2** open main CDE GUI in-process (opaque WinPE `MainWindow`; no DWM transparency). Maximize/restore stable. Trace: `CDE\Runtime\winpe_startup.log`. GUI-only deploy: `Publish-ToolkitGUI.ps1` + `SyncUSB.bat`.
- **CdeCpuSimdCli** — Real CPU SIMD tests on PowerShell 5.1 (Win10/11 inbox). Published self-contained beside `ToolkitGUI.exe`; `HardwareTestEngine.ps1` invokes CLI on PS 5.1. Regression: `Scripts/Tests/Test-CpuSimdEnginePs5.ps1`.
- **CST remediation** — `CstRemediationService.cs` fixed for USB toolkit at drive root (`TOOLKIT_ROOT=G:\`).
- **Diag & Repair CST row** — Warnings show **Warn** (not **N/A**); `WorkflowViewModels.FinalizeCstTestFromReport`.
- **Git** — Single-repo layout (no nested `Toolkit/.git`); slim GitHub history; large artifacts gitignored — see repo root `.gitignore`.
- **Publish** — `App/Publish-ToolkitGUI.ps1` → `Toolkit\CDE.exe`; `SyncUSB.bat` before field USB tests.

## Session Update (2026-07-01)

- **Removable media hardware policy** — Diag & Repair storage, S.M.A.R.T. Analyzer, and CHU storage tests exclude USB flash, memory cards, and boot USB. CDE: `Scripts/Core/PhysicalDiskCatalog.psm1` + `PhysicalDiskCatalogHelper.cs`. CHU: `StorageDrive.c` filters `RemovableMedia` at enumeration. Disk & Boot Repair still lists all disks. See `Docs/UserGuide/04_Diagnostics.md`.
- **Report policy** — Operator PDFs only in `Logs\`; internal JSON under `CDE\Runtime\Data\` (`workflows`, `scans`, `cst`, `sessions`); PowerShell session logs no longer written to `Logs\`. GUI unified on **Open Report** (removed Open HTML, Open PDF, Save report). `ReportPathHelper.cs` centralizes paths.
- **Dashboard suggested path** — **Verify case** removed; **What are you seeing?** highlights the inferred symptom on **Generate Work Order** via keyword scoring in `SymptomFlows.json` (`keywords` per flow). `GuidanceContext` persisted on create; re-infers on **Save** unless the tech explicitly clicked a symptom chip.
- **Case timeline** — Light-theme cards for readability on the Dashboard.
- **Hijack & Scam Repair** — Removed redundant **Toggle FIX** and **Copy** from the detail panel (grid + **Select repairable** remain).
- **User guide** — `Docs/UserGuide/` chapters 02, 03, 04, 05, 07, 08, 09, 10 updated.
- **Publish** — `App/Publish-ToolkitGUI.ps1` → `Toolkit\CDE.exe`.

## Session Update (2026-06-30)

- **Hijack & Scam Repair** — HiJackThis-style scanner under sidebar **REPAIR**: full-width findings grid, bottom detail panel, **Select repairable**, Quick Repairs bottom drawer, scan persistence across navigation, **Re-Scan** label, Startup Manager-style loading overlay. **Open Report** (PDF) via `TabularScanReportService`. Startup rows review-only with **Manage** → Startup Manager (**Suspicious only** filter).
- **Reports** — System Health, Process Analyzer, Hijack, and workflow windows use **Open Report** for operator PDFs.
- **Startup Manager — MSIX executable resolution** — `MsixStartup.ps1` resolves startup-task image paths from `Get-AppxPackageManifest` (`windows.startupTask` `TaskId` matched to registry folder name; extension or application `Executable` under `InstallLocation`). Fixes **Not found** / false analysis warnings on MSIX rows (Teams, Copilot, etc.) that previously used the install folder only.
- **Startup Manager — MSIX package signature display** — When the resolved path is not directly accessible (WindowsApps ACL), **Signed** shows `Package (Publisher)` (`SignatureStatus=PackagePublisher`, blue) instead of **Not found**. Accessible binaries use normal Authenticode. `StartupManager.ps1` routes `MsixStartupTask` rows through `Get-MsixStartupSignatureInfo` / `Get-MsixStartupAnalysisInfo`.
- **Process Analyzer — Investigation UI** — Toolbar status line hidden during **Investigation ON**; removed `Investigation active (3s refresh)` status prefix so Tree view and Deep scan checkboxes are not overlapped.
- **User guide** — `Docs/UserGuide/` chapters 03, 05, 07, 09, 10 updated.
- **Tests** — `Test-MsixStartupTasks.ps1` expanded (23 tests).
- **Publish** — `App/Publish-ToolkitGUI.ps1` → `Toolkit\CDE.exe`.

## Session Update (2026-06-26)

- **Phase 3 — diagnostic depth** — CHU catalog parity test (`Test-HardwareTestCatalogSync.ps1`); CHU Pre-Boot Results rollup + per-failure **Open matching Diag & Repair test** links; Diag & Repair `highlight:{catalogId}` navigation; tiered CST findings (`CstFindingsExpander` in workflow execution window — actionable default unchanged); Dashboard **suggested path** + **Case timeline**; work-order optional fields `EventKind`, `DisplayLabel`, `SourceArtifact`, `GuidanceContext`; CHU/CST/Process Analyzer recording hooks.
- **Startup Manager — persistence depth** — Scheduled logon/boot tasks, `StartupApproved` parity for Run/folder entries, GPO Run keys, cross-mechanism correlation (SOURCE/RELATED columns), MSIX startup tasks in list + `audit_startup` (manifest executable resolution + package publisher signature). `\Microsoft\*` scheduled tasks hidden by default (optional checkbox; read-only when shown). Non-Microsoft scheduled tasks support **Delete** (unregister). Core: `StartupApproved.ps1`, `StartupScheduledTask.ps1`, `StartupCorrelation.ps1`, `MsixStartup.ps1`; tests `Test-StartupManagerCoverage.ps1`, `Test-MsixStartupTasks.ps1`.
- **Post-Op Cleanup — eight tools** — Added icon/thumbnail cache, DNS flush, proxy reset, hosts restore (confirmation), restart Explorer via `PostOpCleanup.ps1`. Removed duplicate fixes from **Fast Fixes** (Flush DNS, icon/thumb cache) and **OS Repair** network reset (DNS flush). Hosts **audit** remains in System Health Check only.
- **Fast Fixes** — Catalog trimmed to **14** verified one-click fixes (DNS/icon/thumb cache moved to Post-Op).
- **Regression** — `Test-WorkOrderCaseEvents.ps1`, `Test-CstStructuredResults.ps1`, `Test-PostOpCleanup.ps1` wired into `Invoke-CdeRegressionSuite.ps1`.
- **Work-order bugfix** — `Add-WorkOrderRun` ReportJson dedupe used invalid PowerShell precedence; caused exit code 1 after successful workflows (e.g. Temp File Cleaner) when a work order was active. Fixed in `Scripts/Core/WorkOrder.ps1`.
- **User guide** — `Docs/UserGuide/` chapters updated (Post-Op, Startup Manager, Fast Fixes dedup, workflow verify, case timeline, CHU correlation, CST expander). **2026-06-30:** `07_Maintenance_Utilities.md` — MSIX signing, Process Analyzer Investigation UI.
- **Publish** — `App/Publish-ToolkitGUI.ps1` → `Toolkit\CDE.exe`.

## Session Update (2026-06-19)

- **System Health Check — grouped review output** — All catalog checks use grouped property cards in the GUI and PDF (`Format-GroupedBlockHeader` / `Format-GroupedPropertyLine` in `Toolkit.Core.psm1`; `WorkflowResultFormatter.FormatGroupBlockOutput`). Fixed regression where checks with 8–9 character titles (e.g. driver names) threw on string-length comparison and appeared as **Skip** (Windows Update stack, Drivers, Critical Events, Scheduled Tasks).
- **Maintenance deduplication — System Audit sidebar removed** — The separate **System Audit** Maintenance view and `Scripts/Workflows/SystemAudit.ps1` were removed. Shared implementations remain in `Scripts/Core/SystemAuditChecks.ps1` and run only via **System Health Check** (`SystemHealthCheck.ps1`, catalog category **System Audit**: `audit_*` check ids). Recommendation actions that previously opened System Audit now navigate to **System Health Check**.
- **Malware Cleanup scope reduced** — Removed **Autoruns Audit**, **Hosts File Check**, **Browser Extensions Scan**, and **Scheduled Tasks Audit** from the Malware Cleanup tool list. `MalwareSweep.ps1` now dispatches **Windows Defender Scan**, **Core Security Tool**, and **Update Hash IOCs** only. Shared security audit functions remain in `Scripts/Core/SecurityAuditChecks.ps1` and run via **System Health Check** (catalog category **Security Audits**: `sec_*` check ids).
- **Regression** — `Scripts/Tests/Test-SkippedHealthChecks.ps1` (also in `Invoke-CdeRegressionSuite.ps1`). `ValidateTools.ps1` validates audit/security checks through `SystemHealthCheck.ps1`.
- **Publish** — `App/Publish-ToolkitGUI.ps1` → `Toolkit\CDE.exe`.

## Session Update (2026-06-18)

- **System Health Check catalog trim** — `Config/HealthCheckCatalog.json` no longer lists: Disk SMART (WMI), CPU Temperature, Memory Diagnostic History, S.M.A.R.T. Attribute Analysis, Diag & Repair hardware tests (CPU/Memory/Storage), Windows Defender Scan, or Core Security Tool (scan only). **Recommended** preset: CPU Load, RAM, Disk Free Space, Startup Entry Audit. HW profile Quick/Extended removed from System Health toolbar. Use sidebar **Diag & Repair** and **Malware Cleanup** for those capabilities.
- **Update Hash IOCs** — Moved from Malware Cleanup tool list to **Core Security Tool** config dialog (**Threat Signature Database** card; primary blue button). Still `MalwareSweep.ps1 -ToolName UpdateHashIOCs`.
- **CST run artifacts** — Unified session timestamp; typical run leaves ~3 files (`.log`, `CST_Result_*.json`, `MalwareSweep_*.json`); no HTML; PDF on demand; skip summary inline (no `_skiplog.json` sidecar by default).
- **Malware Cleanup Structured Results** — Populated from final `CST_Result_*.json` only; actionable types Malware/Virus/PUP/PUM.
- **Cursor sandbox FP** — CST Tier1 path exclusion for `cursor-sandbox-cache`; weak PathHeuristic suppressed-audit filter (&lt; 0.55 confidence).
- **Publish** — `App/Publish-ToolkitGUI.ps1` → `Toolkit\CDE.exe`.

## Session Update (2026-06-16)

- **Diag & Repair (HW + CST)** — Sidebar **Diag & Repair** (nav `DiagAndRepair`; alias `HardwareDiagnostics`) replaces **Hardware Diagnostics**. **Run All Tests** = CPU → Memory → Storage → CST (`ScanOnly`; Quick = ThreatScan, Extended = FullScan). Separate **CST Scan** toolbar button. Static **Security Scan → Core Security Tool** row in the results table; live CST file path updates in one streaming line via `[CST:PROGRESS]` (no per-file log scroll). Post-scan remediation via shared `CstRemediationService` + `CstFindingsOperatorDialog`. Workflow script filename unchanged: `Scripts/Workflows/HardwareDiagnostics.ps1` (`-ToolName All|CpuTests|MemoryTests|StorageTests|CstScan`). GUI: `DiagAndRepairView`, `DiagAndRepairViewModel`. Regression: `Scripts/Tests/Test-HardwareDiagnosticsCst.ps1`.
- **Windows Update stack diagnostics** — System Health Check `windows_update_service` (`HealthChecks.ps1`) now reports **`wuauserv`**, **`UsoSvc`**, **`bits`**, and **`WaaSMedicSvc`** with **Status** and **Start Type** in a formatted table (`Format-WindowsUpdateStack` in `Toolkit.Core.psm1`). **Stopped** while idle is **Pass** when startup type is healthy; only **Disabled** startup type fails the check. Clarifies the common confusion between **Stopped** (runtime) and **Disabled** (startup type). *(2026-07-16: **Manual** `wuauserv` is **Pass** — normal Win10/11 default; `UsoSvc` must be **Automatic**.)*
- **Post-Op Cleanup** — **Restore Default Services** (`PostOp.ps1`) sets `wuauserv` to **Automatic** (optional operator posture; health check no longer Warns solely because Manual was left in place).
- **Health check catalog** — `Config/HealthCheckCatalog.json`: System Health Check categories (Quick Vitals, Deep System, System Audit, Security Audits), check ids/labels, presets, recommendations. *(2026-06-18: hardware/Diag & Repair, Storage SMART analyzer, Defender, and CST scan-only removed from catalog — use dedicated sidebar workflows.)* `windows_update_service` lists full WU stack.
- **Operator** — GUI + script changes: canonical publish `App/Publish-ToolkitGUI.ps1` → `Toolkit\CDE.exe`; relaunch after publish.

## Session Update (2026-06-15)

- **PDF workflow reports** — QuestPDF generates professional PDFs under `Logs\` (`WorkflowReportPdfService.cs`). Workflow execution and **System Health Check** expose **Open PDF** (JSON/HTML remain for internal/technician merge via `Generate-Report`).
- **Elevated PDF open** — `ShellFileOpenHelper.cs` opens PDFs via `explorer.exe` so default viewers foreground correctly when CDE runs as administrator.
- **Readable structured results** — `WorkflowResultFormatter.cs` formats raw step output into scannable cards in the GUI (`FormattedResultItemTemplate` in `App.xaml`) and in PDF step sections. System Health review panel adds **DETAILED RESULTS** for all check statuses.
- **System Health Check PDF labeling** — `WorkflowStepLabelHelper.cs` resolves friendly names from `Config/HealthCheckCatalog.json` per step `CheckId`; repeats test name on each item card in health-check PDFs.
- **Startup Entry Audit** — `[REVIEW]` tags and review-panel UX aligned with health check (`SystemAuditChecks.ps1`, `StructuredResultItemViewModel`, `SystemHealthReviewHelper`).
- **Publish** — `App/Publish-ToolkitGUI.ps1` after GUI changes; relaunch `Toolkit\CDE.exe`.

```powershell
dotnet build App\ToolkitGUI\ToolkitGUI.csproj -c Release
.\App\Publish-ToolkitGUI.ps1
```

## Session Update (2026-06-25)

- **Process Analyzer** — Expanded from a simple process list to live triage: CPU/RAM sampling, risk heuristics, filters (high CPU/RAM, unsigned, suspicious path, in startup, **Investigation** mode with NEW highlighting), tree view, freeze snapshot, **Open Report** (PDF). Investigation mode uses the **Investigation ON** button for state (no overlapping toolbar status banner). Detail pane: command line, session, parent PID, parent chain, loaded modules, module anomalies, network connections, SHA256, signature; credential-access / injection / miner risk flags (2026-07-17); **CST scan file** with structured results dialog; shortcuts to Startup Manager and Malware Cleanup. System Health Check recommendations can open Process Analyzer with high CPU/RAM presets (`HealthCheckCatalog.json`).
- **WMI + UI fix** — `Services/ProcessWmiEnricher.cs` enriches list/detail from `Win32_Process`; detail updates clone `ProcessDetail` so the pane refreshes. Release publish sets **`PublishTrimmed=false`** (partial trim had broken JSON deserialization for session/command line in the field).
- **Scripts** — `Scripts/Workflows/ProcessAnalyzer.ps1`, `Scripts/Core/ProcessAnalyzer.Core.ps1`. CST leaf-file enumeration fix synced on publish.
- **Publish** — `App/Publish-ToolkitGUI.ps1` → `Toolkit\CDE.exe`; relaunch after publish (kill stale `ToolkitGUI` if needed).

## Session Update (2026-06-23)

- **File Manager** — Skips reparse-point/junction folders (fixes infinite `Application Data` loops and runaway folder sizes under `C:\ProgramData`). Custom right-click menus (Open, Cut/Copy/Paste, Rename, Delete, Properties, Show in Explorer, New folder). Checkbox column + header select-all for multi-select copy/move/delete.
- **Prepare-BootableUSB.ps1** — USB drive letter can be **reused** when it belongs only to the target disk (e.g. keep `E:` on the SanDisk stick). Partition/format uses **diskpart first** (Storage module fallback). Fixed `Set-Disk` parameter-set bug that blocked diskpart fallback. Robocopy exclusions aligned with `SyncUSB.bat`: `Run-CustomizeWinPE.vbs`, `.venv`, `.vscode`.
- **OS Repair — DISM** — Optional `install.wim` / `install.esd` source when Windows Update cannot supply repair files (**error 0x800f081f**). GUI prompts before DISM run; script auto-picks WIM index when possible (`-DismSource`, `-DismSourceIndex`).
- **Publish** — `App/Publish-ToolkitGUI.ps1` after GUI changes; script-only fixes via `SyncUSB.bat` or relaunch `CDE.exe`.

## Session Update (2026-06-22)

- **WinPE boot menu** — Removed CST Malware Scan shortcuts (former options 8–9); menu is keys **1–7** only. CST remains in **Diag & Repair** and **Malware Cleanup**.
- **Settings — Clear Test & Scan Logs** — Clears `EFI\CoreDiag\Logs`, `EFI\CoreDiag\Results` (discovered on ready drives), `{TOOLKIT_ROOT}\Logs` (PDFs), and `CDE\Runtime\Data\` with confirmation. Work order JSON: **Dashboard → Clear Recent**. `App/ToolkitGUI/Services/ResultLogCleanupService.cs`, `WorkOrderService.ClearRecentInternalWorkOrderRecords()`.
- **PDF User Guide** — Operator manual: edit `Docs/UserGuide\` (`manifest.json` + chapter `.md`); publish runs `App/UserGuideGenerator` → `HALP\CDE_User_Guide.pdf`. **Settings → Open User Guide**. Generator is a separate console app (Markdig + QuestPDF) to avoid ToolkitGUI Markdig.Signed conflicts.
- **Publish** — `App/Publish-ToolkitGUI.ps1` → `Toolkit\CDE.exe` + user guide PDF; `HALP\` syncs to USB with `SyncUSB.bat`.

## Session Update (2026-06-12)

- **Phase 1 trust & polish** — Centralized workflow health helpers (`Get-WorkflowOverallHealth`, fixes PS 5.1 scalar `.Count` trap). `OverallHealth` persisted in JSON reports. Deep Diagnostics adds grouped `EventSummary` + optional full events export. Temp File Cleaner tracks `FailedItems` and actual `FreedBytes`. **Work orders** capture workflow runs and produce a case PDF on close. Dashboard copy updated (OS Repair / Backup). Local regression suite: `Scripts\Tests\Invoke-CdeRegressionSuite.ps1`.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Toolkit\Scripts\Tests\Invoke-CdeRegressionSuite.ps1
# Optional read-only workflow smoke:
powershell -NoProfile -ExecutionPolicy Bypass -File Toolkit\Scripts\Tests\Invoke-CdeRegressionSuite.ps1 -IncludeWorkflowSmoke
```

- **File Manager** — **Directories** pane starts empty on open; **Computer** tree auto-expands. Right pane populates when a technician selects a **drive** or **shadow copy** (letter drives only — Offline OS / Users / Toolkit aliases removed 2026-07-22). Split-view bottom pane also starts empty.
- **Startup Entry Audit** — runs from **System Health Check** (`audit_startup`); `[POSTOP:STARTUP]` structured results. **Post-Op Cleanup** is eight remediation tools (browser cache, services, associations, DNS/proxy reset, shell caches, optional hosts restore, restart Explorer) — see Session Update 2026-06-26.
- **System Audit** — `Invoke-StartupAudit` uses `$r.Steps.Add` (not `Add-ToolkitWorkflowStep` from elevation module). `ValidateTools.ps1` includes `StartupAudit`.
- **Shadow Copies** — `ShadowCopyBrowse.ps1` lists every snapshot per VSS set (not only the first drive); sort newest-first by real datetime.
- **Bootloader Repair** — EFI volume discovery, `bootsect /nt60` targeting, BCD restore backup pickers, scan-without-drive-picker; `Test-BootloaderCommon.ps1`.
- **Startup Manager — Extensions** — CLSID→DLL resolution for legacy BHO/toolbars; Chromium + Firefox extension discovery across profiles.
- **Banner uptime** — single line `Uptime: Xd Xh Xm` (`BootUptimeHelper.cs`; Kernel-General Event 12 → Event 6005 → WMI). System Audit still reports session + cold-boot detail and source via `Get-CdeBootUptimeInfo`.
- **Publish** — `App/Publish-ToolkitGUI.ps1` after GUI changes; script-only fixes after relaunch or `SyncUSB.bat`.

## Session Update (2026-06-11)

- **WinPE offline session state** — `offline_env.txt` and `offline_progress.log` live under **`CDE\Runtime\`** (not toolkit root). `OfflineRuntime.ps1` / `OfflineRuntimePaths.cs` validate `OFFLINE_REGISTRY_LOADED` only when `HKLM\Offline_SOFTWARE\...\Winlogon` exists. `SyncUSB.bat` clears runtime artifacts after sync. Fixes missing **Userinit** / **Shell** in Startup Manager when a stale USB session file was present.
- **File Manager** — read-only **Shadow Copies** tree (`ShadowCopyBrowse.ps1`) on full Windows; mount under `%TEMP%\CDE_ShadowBrowse\`.
- **Backup & Imaging** — **VSS Shadow Copy** workflow removed (unreliable on client Windows). **Robocopy Backup** only. Path quoting fixed for drive roots (`E:\`), spaces in paths (GUI → PowerShell and script → `robocopy.exe`), dry-run `/L`, and clearer log summaries (file/byte counts).
- **Publish** — `App/Publish-ToolkitGUI.ps1` after GUI changes; script-only fixes take effect after relaunch or `SyncUSB.bat`.

## Session Update (2026-06-10)

- **Fast Fixes verification** — 14 one-click fixes in `Scripts/Workflows/FastFixes.ps1` log via `Write-FixLog` and set workflow step **Pass/Fail** from post-action checks (DNS flush and icon/thumb cache moved to Post-Op 2026-06-26). `Invoke-FixCommand` uses `ProcessStartInfo` redirect (PS 5.1-safe). Clear Event Logs verification tolerates small residual counts after `wevtutil cl`; Renew IP reports the default-route adapter.
- **Uptime** — Banner shows `Uptime: …` (`BootUptimeHelper.cs`; Event 12 / 6005 / WMI). System Audit lists session + cold-boot uptimes with event source via `Get-CdeBootUptimeInfo` in `Toolkit.Core.psm1`.
- **Account recovery** — Tools Library **ACCOUNT RECOVERY → Enable Offline Administrator** (`executionMode="cde_workflow"`). WinPE + offline OS (boot menu option 2) only; enables built-in `.\Administrator` on offline SAM via `OfflineSamAccount.psm1`. Does not reset Microsoft account, PIN, or Entra ID.
- **Publish** — `App/Publish-ToolkitGUI.ps1` run after GUI changes (2026-06-10). Run `SyncUSB.bat` before USB/WinPE validation. No `Customize-WinPE.ps1` needed for these changes.

## Session Update (2026-06-09)

- **PowerShell script encoding** — Several workflow scripts were UTF-16 LE, which breaks `powershell.exe -File` and surfaces bogus parse errors in CDE (Malware Cleanup, Fast Fixes). All scripts under `Scripts/` are now **UTF-8 with BOM**. **Do not save Toolkit scripts as UTF-16.** Validate with `Parser::ParseFile` after encoding changes.
- **Startup audit hardening (items 1–8)** — Shared `Get-PostOpStartupEntries` in `StartupRisk.ps1` (Winlogon + offline hives); PostOp Startup Audit and MalwareSweep Autoruns Audit use it; Startup Manager Winlogon/Delete/driver/CST paths hardened. Details in `session_handoff.md`.
- **Operator:** Relaunch `Toolkit\CDE.exe` after script-only changes. `App/Publish-ToolkitGUI.ps1` only required for GUI or CST source updates.

## Session Update (2026-06-05)

- **Startup Manager — Winlogon reset/undo** — User logon tab surfaces `Userinit` and `Shell` from `HKLM\...\Winlogon`. Deviations from Windows defaults show red styling; **Reset** restores the default value (with JSON backup under `%ProgramData%\CDE\WinlogonBackups\`); **Undo** restores the pre-reset value. Enable/Disable/Delete are hidden for these two rows (not merely disabled).
- **CST hash + CIRCL fixes (synced to `Security/CST/`)** — Empty/unreadable SHA-256 paths (AppX stubs, reparse points) no longer throw `PerFileAnalysis` binding errors; CIRCL bulk reputation now POSTs `{"hashes":["<sha1>",...]}` to `/bulk/sha1` (fixes prior 404 on every batch). Negative cache for hashes missing from bulk responses.
- **Publish** — `App/Publish-ToolkitGUI.ps1` rebuilt ToolkitGUI after Startup Manager UI changes; launch `Toolkit\CDE.exe` (elevated) to pick up the new payload.

## Session Update (2026-06-04)

- **CST false-positive reduction** — Source in `Core Security Tool\CST\`: known-good hash skip + trusted-signer early exit before YARA/pattern work; scan summary fields `knownGoodSkips`, `trustedSignerSkips`, `contentScansPerformed`.
- **Publish sync** — `App/Publish-ToolkitGUI.ps1` mirrors `Cst.KnownGood.ps1`, `rules/baselines/**`, and optional `rules/goodware.db` to `Security/CST/` (in addition to `.ps1`, `.psm1`, `rules.json`).
- **Validation (CST source):** `Validate-CstPolicyContract`, `Validate-CstRuleQuality`, `Validate-CstReleaseGates` (4 gates) — pass as of 2026-06-04.

## Session Update (2026-06-03)

- **Structured Results** — Quick Health / Deep Diagnostics: Warn/Fail findings at workflow end (`PopulateDiagnosticStructuredResults`). System Audit **Event Logs**: unique 24h errors via `[AUDIT:EVENT]` in `SystemAudit.ps1`. **All workflows** with line-item output use `WorkflowResultFormatter` for card-style rows (location, path, status badges) in the execution window and PDF. System Health review shows **DETAILED RESULTS** for every check status.
- **CST UI** — `CoreSecurityToolConfigDialog`: scan config plus **Update Hash IOCs** (Threat Signature Database, 2026-06-18). Right-column build notes / scan summary / scope preview removed (2026-06-03).
- **Post-Op Cleanup** — Eight tools in `Scripts/Workflows/PostOp.ps1` + `Scripts/Core/PostOpCleanup.ps1` (browser cache, restore default services, file associations, icon/thumb cache, DNS flush, proxy reset, hosts restore, restart Explorer). *(Startup Entry Audit relocated to System Health Check 2026-06-19.)*
- **Startup Entry Audit** *(2026-06-03 in Post-Op; relocated to System Audit 2026-06-12)* — Review/OK cards in **Structured Results** and PDF via `WorkflowResultFormatter`; `[POSTOP:STARTUP]` JSON for live parsing; now runs from `SystemAudit.ps1`.
- Helpers: `Scripts/Core/Toolkit.Elevation.psm1`, `Scripts/Core/StartupRisk.ps1` (shared with Startup Manager).

## Session Update (2026-06-02)

- **Diag & Repair** — PC-Doctor-style workflow in ToolkitGUI (CPU 13 / Memory 10 / Storage 6 line tests — 29 total; no `mem_coverage` tree row, Quick and Extended profiles, CST ThreatScan/FullScan scan-only, inline results table, no workflow popup).
- Script: `Scripts/Workflows/HardwareDiagnostics.ps1` (`-ToolName All|CpuTests|MemoryTests|StorageTests|CstScan`, `-TestProfile Quick|Extended`).
- UEFI CHU: rEFInd loads `EFI\CDE\CHUPrep.efi` → `CoreDiag.efi`. Rebuild with `Core Hardware Utility\UEFI\BUILD_CHU_UEFI.ps1`, then `SyncUSB.bat`. Use rEFInd for pre-boot hardware; ToolkitGUI for WinPE/Windows line-item suite.
- Publish after GUI changes: `App/Publish-ToolkitGUI.ps1` → `CDE.exe`. Administrator recommended for storage physical-read tests.

## Session Update (2026-06-01)

- CST FullScan responsiveness and completion telemetry behavior were stabilized in this workspace session.
- Artifact correlation was updated to a guarded indexed path in CST, with validator parity re-confirmed.
- Canonical publish path (`App/Publish-ToolkitGUI.ps1`) now resolves and syncs CST source files cleanly to runtime without stale-source warnings.
- Current validation snapshot after these changes:
  - `Validate-CstPolicyContract.ps1`: 51 passed, 0 failed
  - `Validate-CstOfflineCorrelation.ps1`: 27 passed, 0 failed, 3 skipped (WinPE-only runtime checks)
  - `Validate-CstBootScanner.ps1`: 6 passed, 0 failed

---

## Boot Flow

### UEFI Graphical Menu (rEFInd)

| # | Entry | Description |
|---|-------|-------------|
| 1 | CDE WinPE | Chainloads `EFI\Microsoft\Boot\bootmgfw.efi` into the CDE WinPE environment |
| 2 | Core Hardware Utility (CHU) | Loads `EFI\CDE\CHUPrep.efi` from rEFInd (prep launcher → `CoreDiag.efi`) |
| 3 | Windows Memory Diagnostic | `EFI\CDE\memtest.efi` (not in current `refind.conf`; use `Ensure-BootArtifacts.ps1`, WinPE MemDiag launch, or add rEFInd menuentry) |

### WinPE Boot Menu (WPF GUI — hosted in ToolkitGUI.exe)

`startnet.cmd` auto-launches `ToolkitGUI.exe` on boot. The app displays a full-screen branded menu.
Keys 1–7 or mouse clicks select options.

| # | Option | Description |
|---|--------|-------------|
| 1 | Launch CDE Toolkit GUI | Normal CDE launch — no offline OS loading |
| 2 | Launch CDE + Load Offline OS | CDE with offline Windows drive detection and hive load |
| 3 | WinPE Command Prompt | Raw CMD shell in WinPE |
| 4 | PowerShell (WinPE) | PowerShell 5.1 in WinPE |
| 5 | Network Setup | Runs `wpeinit` for network initialization |
| 6 | Reboot | System reboot (confirms before acting) |
| 7 | Shutdown | Clean system shutdown (confirms before acting) |

CST offline malware scans are available inside CDE via **Diag & Repair** and **Malware Cleanup** — not from the WinPE boot menu.

After option **1** or **2**, the same `ToolkitGUI.exe` process opens the main CDE shell (`MainWindow`). On WinPE the shell uses an opaque window frame (not transparent chrome). If launch fails, check `CDE\Runtime\winpe_startup.log` on the USB.

If `ToolkitGUI.exe` is missing, `startnet.cmd` falls back to a minimal text menu (options 1–6).

---

## Repository Structure

```
CDE Beta_Test/
├── README.md                       # This file
├── CDE.exe                         # Default Windows launcher (root entrypoint)
├── Run-CustomizeWinPE.vbs          # Root helper that elevates and runs Scripts\Customize-WinPE.ps1
├── autorun.inf                     # ISO auto-execution stub
├── bootmgr / bootmgr.efi           # BIOS and UEFI boot managers (root copies)
│
├── boot/                           # BIOS/MBR boot files
│   ├── BCD                         # Boot Configuration Database (BIOS)
│   ├── BOOT.SDI                    # System Deployment Image signature
│   └── en-us/, resources/          # WBM localization and resource DLLs
│
├── EFI/                            # UEFI boot files
│   ├── boot/
│   │   ├── bootx64.efi             # rEFInd fallback launcher (UEFI removable path)
│   │   ├── refind.conf             # Active deterministic CDE rEFInd menu
│   │   └── icons/                  # Required for graphical rEFInd menu rendering
│   ├── refind/
│   │   └── refind_x64.efi          # rEFInd source binary copied to EFI\boot\bootx64.efi
│   ├── CDE/
│   │   ├── CHUPrep.efi             # rEFInd CHU entry (console prep → CoreDiag)
│   │   ├── CoreDiag.efi            # CHU main UEFI application (EDK2, unsigned)
│   │   ├── CDEBoot.efi             # Windows BCD BOOTAPP chainload (alternate)
│   │   └── memtest.efi             # Windows Memory Diagnostic payload
│   └── microsoft/boot/
│       ├── BCD                     # USB Boot Configuration Database for WinPE
│       ├── bootmgfw.efi            # Windows Boot Manager used to enter WinPE
│       └── memtest.efi             # Microsoft memtest payload retained with boot files
│
├── sources/
│   └── boot.wim                    # WinPE image (rebuilt by Customize-WinPE.ps1)
│
├── Scripts/                        # Build and runtime PowerShell scripts
│   ├── Launch/
│   │   └── CDE_Portable.bat        # Fallback Windows launcher
│   ├── Customize-WinPE.ps1         # Builds boot.wim: adds PS OCs, injects startnet.cmd, injects Drivers\Storage + Drivers\Network
│   ├── Prepare-BootableUSB.ps1     # Formats USB and deploys all CDE files
│   ├── Invoke-PreBootTool.ps1      # Legacy/manual pre-boot launcher helper (not on default WinPE menu)
│   ├── CreateISO.ps1               # Creates bootable ISO from CDE tree
│   ├── Core/                       # Shared PowerShell modules
│   └── Workflows/                  # Automation workflows
│
├── CDE/                            # Main application (ToolkitGUI + supporting files)
│   ├── ToolkitGUI/                 # .NET diagnostic GUI application
│   ├── Data/                       # Application data
│   └── Tools_Management/           # Tool discovery and management
│
├── Config/
│   ├── global.ini                  # Runtime configuration (language, logging, boot)
│   └── settings.json               # Path and environment settings
│
├── Diagnostics/                    # Diagnostic tools
│   ├── Hardware/                   # Hardware diagnostics
│   ├── Memory/                     # Memory test tools
│   ├── Storage/                    # Disk and storage tools
│   ├── Malware/                    # Malware scanners
│   └── Utils/                      # General diagnostic utilities
│
├── Windows Tools/                  # Windows utilities and repair tools
├── Tools/                          # Tools Library payloads (ToolCatalog.xml; Firefox/, AccountRecovery/, etc.)
├── Drivers/                        # Optional .inf packages injected into boot.wim
│   ├── Storage/                    # Storage controller (RAID/VMD) drivers
│   └── Network/                    # Ethernet/NIC drivers (Wi-Fi not supported in WinPE)
├── Deploy/                         # Deployment artifacts (Hyper-V, etc.)
├── Mount/                          # WinPE DISM mount point (transient — not committed)
├── Logs/                           # Operator PDF deliverables (transient — not committed)
│   # Internal JSON/session logs: CDE/Runtime/Data/
└── WinPE/                          # WinPE build scripts and customizations
```

---

## Build & Deployment

### Prerequisites
- Windows 10 ADK + WinPE Add-On installed  
  (`C:\Program Files (x86)\Windows Kits\10\...`)
- PowerShell 5.1, run as Administrator
- Target USB drive (minimum 2 GB). The prepare script repartitions and formats the selected disk as FAT32.

### PowerShell script encoding (required)

All `Scripts/**/*.ps1` and `Scripts/**/*.psm1` must be **UTF-8 with BOM**. UTF-16 (with or without BOM) breaks `powershell.exe -File` in CDE and produces misleading parse errors (missing `)`, illegal `&`, etc.). After editing or bulk-converting scripts, verify:

```powershell
$e = $null
[void][Management.Automation.Language.Parser]::ParseFile('Scripts\Workflows\FastFixes.ps1', [ref]$null, [ref]$e)
$e.Count  # expect 0
```

### 1 — Build WinPE (`boot.wim`)

Run elevated:
```powershell
.\Scripts\Customize-WinPE.ps1
```

Optional helper from the Toolkit root:
```text
Run-CustomizeWinPE.vbs
```

What it does:
1. Copies a fresh `winpe.wim` from the ADK as the base
2. Mounts it and installs four PowerShell optional components:  
   `WinPE-WMI`, `WinPE-NetFx`, `WinPE-Scripting`, `WinPE-PowerShell`
3. Injects `Mount\WinPEWork\startnet.cmd` (the CDE boot menu)
4. Injects `CDECore.psm1` (Toolkit.Core PowerShell module)
5. Injects any `.inf` driver packages found under `Drivers\Storage` (RAID/VMD controllers) and `Drivers\Network` (Ethernet/NIC) — skipped if those folders are empty/absent
6. Commits to `sources\boot.wim` (~476 MB)

**Re-run this script any time `startnet.cmd` is modified.**

> Tip: For network access in WinPE (e.g. the bundled Firefox browser), drop your machine's extracted Ethernet driver `.inf` packages into `Drivers\Network\` before building. Wi-Fi is not supported in WinPE — Ethernet / USB-Ethernet only.

Note: `Run-CustomizeWinPE.vbs` is a local build helper and is excluded from USB copies (`SyncUSB.bat` and `Prepare-BootableUSB.ps1`).

### 2 — Prepare USB Drive

Run elevated (will prompt for target drive — destructive):
```powershell
.\Scripts\Prepare-BootableUSB.ps1
```

What it does:
1. Prompts for a drive letter before wipe (reuses the USB's current letter when it belongs to the target disk).
2. Partitions and formats the selected target disk as FAT32 (GPT or MBR) via **diskpart** (Windows Storage module fallback).
3. Applies `active` only on MBR disks.
4. Copies CDE files from the project root (same dev-folder/file exclusions as `SyncUSB.bat`).
5. Sets UEFI fallback launcher to rEFInd and validates rEFInd loader paths.
6. Applies BIOS boot sector (`bootsect /mbr`) only for MBR disks.

Optional launcher: `PrepareUSB.vbs` (elevates and runs the script interactively).

### 3 — Quick Update (rEFInd config only)

If only `EFI\boot\refind.conf` changed, copy it directly — no `boot.wim` rebuild needed:
```powershell
Copy-Item ".\EFI\boot\refind.conf" "H:\EFI\boot\refind.conf" -Force
```

### 4 - Windows Portable Launch Path

Default Windows launch entrypoint is now:

```text
CDE.exe
```

Behavior summary:
1. `CDE.exe` resolves `TOOLKIT_ROOT` from its own directory.
2. It launches `CDE\ToolkitGUI\bin\Release\net8.0-windows\ToolkitGUI.exe`.
3. If elevation is required, it retries via elevated `CDE.exe` self-relaunch.

Fallback launcher remains available at:

```text
Scripts\Launch\CDE_Portable.bat
```

Publish/deploy workflow remains:
1. Edit source in `App\ToolkitGUI\`.
2. Run `App\Publish-ToolkitGUI.ps1` for compile/sync publish (builds ToolkitGUI and launcher, syncs to `CDE\`, regenerates `HALP\CDE_User_Guide.pdf` from `Docs\UserGuide\`).
3. Run `App\Publish-ToolkitGUI-FullVerify.ps1` when full validation is required (regression, ValidateTools, CST release gates, CHU hash, SIMD payload, GUI unit tests).
4. Run `SyncUSB.bat` to copy to USB (including `PrepareUSB.vbs` and `Scripts\Prepare-BootableUSB.ps1`).

After sync, `SyncUSB.bat` removes **`CDE\Runtime\`** and any legacy root **`offline_env.txt`** / **`offline_progress.log`** (WinPE session state is runtime-only, not part of the payload).

`SyncUSB.bat` and `Prepare-BootableUSB.ps1` exclude development/editor-only paths from USB copy:

**Folders:** `Deploy`, `Mount`, `Logs`, `App`, `.git`, `.venv`, `.vscode`, `Tools\Deploy`, `Tools\.staging`

**Files (examples):** `*.md`, `CreateISO.vbs`, `Run-CustomizeWinPE.vbs`, `PrepareUSB.vbs`, `SyncUSB.bat`, `Customize-WinPE.ps1`, `Prepare-BootableUSB.ps1`, and other build-only scripts.

### USB Prep Troubleshooting

Use this section if `PrepareUSB.vbs` fails while partitioning or formatting a GPT USB.

1. Error: `The ACTIVE command can only be used on fixed MBR disks.`
  - Cause: MBR-only `active` command was used on GPT media.
  - Fixed behavior: `Prepare-BootableUSB.ps1` only runs `active` for MBR disks.

2. Error: `There is no volume selected. Please select a volume and try again.`
  - Cause: DiskPart did not have the new partition selected before `format`/`assign`.
  - Fixed behavior: diskpart script runs `format` before `assign`, with `select partition 1` after `create partition primary`.

3. Error: `Parameter set cannot be resolved using the specified named parameters` (Storage module) or diskpart exits immediately with `This disk is already online`.
  - Cause: invalid combined `Set-Disk -IsReadOnly -IsOffline` call; redundant `online disk` in diskpart.
  - Fixed behavior: diskpart is primary; Storage module uses separate `Set-Disk` calls only when needed.

4. Symptom: wanted to keep the USB's existing drive letter (e.g. `E:`) but script rejected it as "in use."
  - Fixed behavior: letters on the **target USB disk** may be reused; letters on other disks are still rejected.

5. Symptom: `SyncUSB.bat` appears to copy nothing, and USB keeps old prep behavior.
  - Verify `SOURCE:` in sync output is your Toolkit path on local disk, not removable media.
  - Confirm destination drive is the USB letter.
  - Current behavior: `SyncUSB.bat` now copies `PrepareUSB.vbs` and `Scripts\Prepare-BootableUSB.ps1` to USB (they are no longer excluded).

6. On GPT targets, BIOS boot sector is intentionally skipped.
  - Expected output: success message indicating `bootsect.exe` is skipped on GPT and UEFI boot path is used.

---

## UEFI Menu Architecture

The default UEFI boot path is now owned by rEFInd at `EFI\boot\bootx64.efi` with its active configuration at `EFI\boot\refind.conf`.

- `CDE WinPE` chainloads `EFI\Microsoft\Boot\bootmgfw.efi`, which uses the adjacent UEFI BCD to load `sources\boot.wim`.
- `Core Hardware Utility (CHU)` loads `EFI\CDE\CHUPrep.efi` from rEFInd, which chainloads `EFI\CDE\CoreDiag.efi`.
- `Windows Memory Diagnostic` launches `EFI\CDE\memtest.efi` directly from rEFInd.

`EFI\boot\icons\` is required for graphical rendering. If the icons directory is missing, rEFInd falls back to text-only mode.

> **Secure Boot must be DISABLED** for CHU because `CoreDiag.efi` is unsigned.

---

## WinPE Notes

- **PowerShell path in WinPE:** `X:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe`
- **CDE_ROOT detection:** `startnet.cmd` auto-detects the USB drive letter by searching for `autorun.inf` across all drive letters, then falls back to searching for `ToolkitGUI.exe`, then prompts manually.
- **Live BCD in WinPE:** When booting from USB, `HKLM\BCD00000000` is loaded from the USB BCD. The laptop's internal BCD is **not** the live BCD.
- **Rebooting from WinPE:** Use `wpeutil reboot` (not `shutdown /r /t 0`).
- **Offline-aware workflows:** When an offline Windows install is loaded, CDE binds `OFFLINE_WINDOWS_ROOT`, `HKLM\Offline_SOFTWARE`, `HKLM\Offline_SYSTEM`, `HKLM\Offline_SAM`, and offline user hives for workflows that support offline inspection.
- **Offline driver load fail-safe (2026-05-22):** `Scripts\Core\WinPE_OfflineStartup.ps1` now loads each matching DriverStore package via a timed `drvload` call (8s timeout). If a package hangs, times out, or returns non-zero, startup logs a warning and continues.
- **Known package blocklist:** To prevent a confirmed startup hang on some hardware, package folders matching `^mt7612us_` are skipped during offline driver loading.
- **Attach behavior on driver failures:** Offline OS attachment is not gated on every driver package succeeding. If registry hives load successfully, CDE still writes **`CDE\Runtime\offline_env.txt`** and continues with the attached offline session.
- **Session file location (2026-06-11):** Do not leave `offline_env.txt` at the USB root from older builds — use `CDE\Runtime\` only; `SyncUSB.bat` clears both.
- **Parity contract:** WinPE actions that depend on the live Windows session are now surfaced as `N/A` in the UI instead of presenting misleading runnable actions.
- **System Audit in WinPE:** Installed software, services, and event log audit paths can now read offline registry hives and offline `System.evtx` / `Application.evtx` data when available. *(Run these checks from **System Health Check** → **System Audit** category; standalone Maintenance System Audit removed 2026-06-19.)*

---

## USB BCD Entries

| Entry | Type | Path | Description |
|-------|------|------|-------------|
| `{bootmgr}` | Boot Manager | — | USB Windows Boot Manager; `displayorder` points to WinPE `{default}` |
| `{default}` | OSLOADER | `\sources\boot.wim` (ramdisk) | WinPE — main CDE boot entry |
| `{memdiag}` | WINDOWSMEMORYDIAGNOSTIC | `\efi\microsoft\boot\memtest.efi` | Retained in USB BCD; default UEFI menu uses rEFInd `EFI\CDE\memtest.efi` |

---

## Key Scripts Reference

| Script | Purpose | Requires Elevation |
|--------|---------|-------------------|
| `Customize-WinPE.ps1` | Build `boot.wim` | Yes (DISM) |
| `Prepare-BootableUSB.ps1` | Format and deploy USB | Yes |
| `Invoke-PreBootTool.ps1` | Legacy/manual pre-boot launcher helper | No |
| `CreateISO.ps1` | Generate bootable ISO | No |

---

## Backup & Imaging — Robocopy Backup

Backup & Imaging exposes a single workflow tool: **Robocopy Backup** (`BackupAndImage.ps1` → `RobocopyBackup`). Configure source/destination in `RobocopyConfigDialog` (dry-run preview uses robocopy `/L`).

**Notes:**

- Robocopy exit codes **0–7** are success; **1** commonly means files were copied.
- Paths with **spaces** and drive roots like **`E:\`** are normalized/quoted for both `powershell.exe` and `robocopy.exe` (see `PowerShellArgumentHelper.cs`, `Format-RobocopyPathArgument` in `BackupAndImage.ps1`).
- The former **VSS Shadow Copy** create/browse workflow was removed from this section; use **File Manager → Shadow Copies** to browse existing volume snapshots on full Windows.

---

## Startup Manager — Winlogon Reset / Undo

The **User logon** tab lists Winlogon values `Userinit` and `Shell` alongside Run keys and startup-folder items. Shared deviation logic lives in `Scripts/Core/StartupRisk.ps1`; actions are implemented in `Scripts/Workflows/StartupManager.ps1`.

| Value | Windows default |
|-------|-----------------|
| `Userinit` | `%SystemRoot%\system32\userinit.exe,` (trailing comma is normal) |
| `Shell` | `explorer.exe` |

**Deviation examples:** extra comma-separated components after `userinit.exe` (common malware persistence), or `Shell` not resolving to `explorer.exe`.

**UI behavior (ToolkitGUI):**

- Deviated rows use red text on NAME / RISK / PATH.
- **Userinit** and **Shell** show only **Reset** and **Undo** — Enable, Disable, and Delete are not rendered for these rows.
- **Reset** is available only when a deviation is detected; writes a backup JSON before applying the default.
- **Undo** is available after a reset while the registry still matches the default (restores `previousValue` from backup).

**Backup path:** `%ProgramData%\CDE\WinlogonBackups\Userinit.json` and `Shell.json`

> Run CDE elevated so Reset/Undo can write `HKLM`. Winlogon **reset/undo** in Startup Manager remains live-Windows oriented; **read/audit** paths (System Health Check **Startup Entry Audit**, formerly standalone System Audit / Malware Autoruns) use offline Winlogon when `OFFLINE_REGISTRY_LOADED=1`.

---

## Startup Manager — Disabled Entry Storage

The Startup Manager in ToolkitGUI disables startup folder shortcuts (e.g., from
`%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup`) by moving them to an
external holding folder rather than deleting them, so they can be re-enabled later.

**Storage paths for disabled entries:**

| Source | Disabled path |
|--------|--------------|
| User Startup | `%LOCALAPPDATA%\CDE\DisabledStartup` |
| All Users Startup | `%ProgramData%\CDE\DisabledStartup` |
| Offline — per user | `<UserProfile>\AppData\Local\CDE\DisabledStartup` |
| Offline — all users | `<OfflineRoot>\ProgramData\CDE\DisabledStartup` |

> **Why not a subfolder of the Startup folder?**  
> Windows Shell opens any subfolder found inside the Startup folder as an Explorer window
> on every boot. Storing disabled entries inside `<StartupFolder>\CDE_AutorunsDisabled\`
> (the previous approach) caused an Explorer window to appear at every startup.
> The holding folder is intentionally placed outside the Startup folder tree.

**Migration behavior (hardened):** `StartupManager.ps1` now runs legacy migration on
every Startup Manager action (List/Enable/Disable/Delete), not only on first list load.
It moves all legacy items from `<StartupFolder>\CDE_AutorunsDisabled\` to the external
disabled store, resolves filename collisions safely, and then force-removes the legacy
folder recursively to prevent Explorer windows from opening at sign-in.

---

## Current Status (Beta)

- [x] WinPE boots from USB with full PowerShell 5.1 support
- [x] WPF WinPE boot menu hosted in `ToolkitGUI.exe` is operational (7 options; CST boot shortcuts removed 2026-06-22)
- [x] WinPE boot menu options **1** / **2** hand off to main CDE GUI; maximize/restore stable (opaque shell, 2026-07-03)
- [x] Settings **Clear Test & Scan Logs** — one-click cleanup of CHU `EFI\CoreDiag\Logs`/`Results`, CDE `Logs\` (PDFs), and `CDE\Runtime\Data\` (2026-06-22; expanded 2026-07-01)
- [x] Dashboard **Clear Recent** — removes work order case JSON from `CDE\Runtime\WorkOrders\` without deleting closed-case PDFs (2026-07-01)
- [x] PDF **User Guide** in `HALP\CDE_User_Guide.pdf`; **Settings → Open User Guide**; regenerated on canonical publish (2026-06-22)
- [x] System Audit has partial offline-aware parity in WinPE for installed software, services, and offline EVTX logs
- [x] OS Repair, Malware Cleanup, Bootloader Repair, and Fast Fixes now use explicit `N/A` gating for WinPE-inapplicable actions
- [x] Startup Manager disabled-entry storage moved outside Startup folder (2026-05-18)
- [x] Startup Manager legacy folder cleanup hardened to prevent Explorer auto-open at sign-in (2026-05-19)
- [x] Startup Manager now includes top category tabs (Services, Startup Apps, Drivers, User Logon, Extensions) with tab-aware actions (2026-05-29)
- [x] Startup Manager first-open non-maximized layout compression issue stabilized (2026-05-29)
- [x] Startup Manager Winlogon Userinit/Shell reset and undo with deviation styling; standard actions hidden on Winlogon rows (2026-06-05)
- [x] WinPE offline driver loading hardened with per-package timeout + non-blocking continuation (2026-05-22)
- [x] Temp File Cleaner supports dynamic drive-scoped discovery with user/profile-first grouping and cross-drive clean validation (2026-05-29)
- [x] Temp File Cleaner Workflow Execution structured results now include itemized per-folder cleanup details (2026-05-29)
- [x] ToolkitGUI .NET application is the primary WinPE front end
- [x] Diag & Repair — PC-Doctor-style CPU/Memory/Storage + CST ThreatScan/FullScan (scan-only, post-scan dialog); Quick/Extended; static Security Scan row with streaming path (2026-06-16; supersedes 2026-06-02 Hardware Diagnostics)
- [x] Post-Op Cleanup — eight tools incl. DNS/proxy reset, shell caches, hosts restore, restart Explorer; deduped from Fast Fixes/OS Repair (2026-06-26); browser cache, services (`wuauserv` = Automatic), file associations (2026-06-03; WU default fix 2026-06-16)
- [x] Startup Manager — scheduled tasks, StartupApproved parity, GPO Run, MSIX, correlation; `\Microsoft\*` tasks hidden by default (2026-06-26)
- [x] Startup Manager — MSIX manifest executable resolution + `Package (Publisher)` signature fallback; Process Analyzer Investigation toolbar status hidden (2026-06-30)
- [x] Hijack & Scam Repair — scan/repair workflow, detail panel, Quick Repairs drawer, HTML/PDF reports, Startup Manager integration (2026-06-30)
- [x] Fast Fixes — 14 verified fixes (DNS/icon/thumb moved to Post-Op 2026-06-26); per-fix verification, Pass/Fail workflow steps, PS 5.1 `Invoke-FixCommand` redirect fix (2026-06-10)
- [x] Banner uptime — `Uptime: Xd Xh Xm` (Event 12 / 6005 / WMI); System Audit retains boot source detail (2026-06-12)
- [x] Tools Library `cde_workflow` — Enable Offline Administrator (WinPE + offline SAM; publish 2026-06-10; USB sync pending)
- [x] WinPE offline session under `CDE\Runtime\`; Startup Manager Userinit/Shell visible after stale `offline_env.txt` fix (2026-06-11)
- [x] File Manager shadow copy browse (read-only); Backup & Imaging Robocopy path quoting (2026-06-11)
- [x] File Manager — empty Directories on open; drive/shadow-copy tree selection only; Computer auto-expand (2026-06-12)
- [x] System Audit — Startup Entry Audit with `[POSTOP:STARTUP]` structured results (relocated from Post-Op 2026-06-12)
- [x] Shadow copy browse — all snapshots per set, newest-first sort (2026-06-12)
- [x] Bootloader Repair — EFI targeting, backup pickers, shared common helpers hardened (2026-06-12)
- [x] Workflow PDF reports (QuestPDF) + **Open PDF**; de-elevated viewer launch; readable formatted results in GUI/PDF (2026-06-15)
- [x] System Health Check PDF — per-check catalog labels via `CheckId`; multi-page item cards repeat test name (2026-06-15)
- [x] System Health Check catalog trim — hardware/Diag & Repair, SMART analyzer, Defender, CST scan-only removed from picker; Update Hash IOCs in CST config dialog (2026-06-18)
- [x] Health Check Results selectable/copyable review text; Driver Signature Audit shared CST filter allowlist + harvest tools; Security Tampering third-party AV coexistence; work-order friendly timestamps (2026-07-20)
- [x] Fault-vs-noise hardening P0–P2 — Classification/Attention, HealthyWithNotes, event gates/WHEA, multi-sample vitals, SMART tiers, corroboration, publisher-aware autorun/tasks, Incomplete+confirm-on-Fail, battery/thermal/reliability, baselines, lab suppressor packs (2026-07-20)
- [x] Security capability closure — Defender exclusions, ransomware recovery, driver/minifilter inventory, miner behavior audit; Process Analyzer network/module anomalies; CST suppressed findings expander (2026-07-17)
- [x] CST false-positive hardening — timeout-only Authenticode no finding; unsigned DLL risky-path Low/0.50 weak signal; stock Windows/Malwarebytes filter allowlist; Defender `0x800106BA` N/A (2026-07-17)
- [x] File Manager — junction/reparse skip, custom context menus, checkbox multi-select (2026-06-23)
- [x] Prepare-BootableUSB — drive letter reuse, diskpart-primary partition, aligned USB copy exclusions (2026-06-23)
- [x] OS Repair DISM — optional install.wim source + 0x800f081f guidance (2026-06-23)
- [ ] ISO generation — pending
