using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using ToolkitGUI.Models.Assistant;

namespace ToolkitGUI.Services.Assistant
{
    /// <summary>
    /// Deterministic advisors for Process Analyzer, Uninstall Manager, and S.M.A.R.T. Analyzer items.
    /// </summary>
    public sealed class ToolItemAdvisor
    {
        private static readonly HashSet<string> EssentialProcesses = new(StringComparer.OrdinalIgnoreCase)
        {
            "System", "Idle", "Registry", "smss", "smss.exe", "csrss", "csrss.exe",
            "wininit", "wininit.exe", "services", "services.exe", "lsass", "lsass.exe",
            "svchost", "svchost.exe", "dwm", "dwm.exe", "winlogon", "winlogon.exe",
            "explorer", "explorer.exe", "MsMpEng", "MsMpEng.exe",
            "SecurityHealthService", "SecurityHealthService.exe", "fontdrvhost", "fontdrvhost.exe"
        };

        private static readonly Dictionary<string, (string Description, bool KeepRecommended, string? KeepOffTip)> KnownProcessDescriptions =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["TextInputHost"] = ("Powers the Windows touch keyboard, emoji/GIF panel, and clipboard history (Win+V).", true, null),
                ["StartMenuExperienceHost"] = ("Powers the Windows Start Menu UI and pinned app launcher.", true, null),
                ["SearchHost"] = ("Powers Windows taskbar Search and Start Menu search results.", true, null),
                ["SearchApp"] = ("Powers Windows Search UI.", true, null),
                ["ShellExperienceHost"] = ("Hosts Windows shell flyouts (Action Center, clock/calendar, volume, and taskbar UI).", true, null),
                ["ApplicationFrameHost"] = ("Hosts modern Windows Store / UWP app windows (including Windows Settings).", true, null),
                ["RuntimeBroker"] = ("Manages permissions (camera, mic, location) for modern Windows apps.", true, null),
                ["TabTip"] = ("Windows Touch Keyboard and Handwriting Panel service.", true, null),
                ["msedgewebview2"] = ("Embedded Microsoft Edge WebView2 browser engine used by Windows 11 Search/Widgets, Microsoft 365 login screens, Teams, and desktop apps. Multiple processes are normal (multi-process architecture for rendering, GPU, network, and per-app instances).", true, "Only terminate a specific instance if it is clearly frozen or leaking CPU/RAM (the host app or Windows will usually respawn it). Do not uninstall or block msedgewebview2.exe — doing so breaks login screens, Windows 11 features, and desktop app UIs."),
                ["OfficeClickToRun"] = ("Microsoft 365 / Office Click-to-Run virtualization and update service.", true, "Do not terminate while Office apps are open or updating — ending it can crash open Word/Excel/Outlook documents or interrupt Office repairs."),
                ["TiWorker"] = ("Windows Modules Installer Worker (applies Windows Updates, SFC, and DISM servicing changes).", true, "Do not terminate while Windows Update, SFC, or DISM is running — interrupting servicing can corrupt pending updates."),
                ["TrustedInstaller"] = ("Windows Modules Installer service that owns protected Windows system files and update servicing.", true, "Do not terminate during Windows Update or system repairs — wait for servicing to finish."),
                ["MoUsoCoreWorker"] = ("Windows Update Orchestrator worker managing background Windows Update downloads and installs.", true, "Avoid terminating while Windows Updates are downloading or installing; let the update cycle complete."),
                ["WUDFHost"] = ("Windows User-Mode Driver Framework host for USB, audio, biometric, and peripheral drivers.", true, "Keep running — terminating it can disconnect USB/hardware peripherals or cause driver resets."),
                ["sihost"] = ("Shell Infrastructure Host managing Windows taskbar, Start Menu, and modern shell visuals.", true, "Keep running — terminating it breaks the Windows shell and taskbar until restarted."),
                ["ctfmon"] = ("Windows CTF Loader managing keyboard layouts, language bar, IME, and text input.", true, "Keep running — ending it can break typing in Windows Search, Settings, and UWP apps."),
                ["taskhostw"] = ("Host Process for Windows Tasks running scheduled Windows background tasks.", true, "Keep running unless a specific task is confirmed stuck; ending it can interrupt Windows maintenance tasks."),
                ["smartscreen"] = ("Windows Defender SmartScreen reputation check for downloaded apps and files.", true, "Keep running — SmartScreen protects against malicious downloads and unrecognized executables."),
                ["SearchIndexer"] = ("Windows Search Indexer maintaining the file and email search index.", true, "Avoid terminating directly; if disk/CPU usage is high, pause or rebuild the index via Indexing Options instead."),
                ["RtkAudUService64"] = ("Realtek Audio Universal Service managing sound output, jack detection, and audio enhancements.", true, "Keep running — terminating it can mute audio or break headphone/microphone jack detection."),
                ["AMDRSServ"] = ("AMD Radeon Software host service managing display and GPU features.", true, "Keep running — terminating it can disrupt display settings or GPU monitoring."),
                ["atiesrxx"] = ("AMD External Events Utility service for display driver hotkeys and power events.", true, "Keep running — part of the AMD display driver stack."),
                ["atieclxx"] = ("AMD External Events Client Module for display driver management.", true, "Keep running — part of the AMD display driver stack."),
                ["igfxEM"] = ("Intel Graphics Executable Main Module managing display profiles and hotkeys.", true, "Keep running — part of the Intel display driver stack."),
                ["igfxCUIService"] = ("Intel HD Graphics Control Panel Service.", true, "Keep running — part of the Intel display driver stack."),
                ["OneApp.IGCC.WinService"] = ("Intel Graphics Command Center background service.", true, "Keep running — manages Intel display and graphics settings."),
                ["IntelCpHDCPSvc"] = ("Intel Content Protection HDCP Service for HDMI/DisplayPort protected video playback.", true, "Keep running — ending it can break HDMI/DisplayPort video playback in streaming apps."),
                ["NVDisplay.Container"] = ("NVIDIA display driver service managing monitor output, resolution, and GPU settings.", true, null),
                ["nvcontainer"] = ("NVIDIA background container managing GPU telemetry, ShadowPlay, and driver services.", true, null),
                ["NVIDIA Overlay"] = ("NVIDIA GeForce Experience / NVIDIA App in-game overlay and screen recording.", false, "To keep it off permanently, disable NVIDIA Overlay inside the NVIDIA App settings."),
                ["CrossDeviceService"] = ("Windows Phone Link / Cross-Device sync service for mobile notifications and files.", false, "Note: Launched by svchost/COM — Windows may restart it later. To keep it off permanently, toggle off Settings → Bluetooth & devices → Mobile devices → Allow this PC to access your mobile devices."),
                ["Widgets"] = ("Windows 11 Widgets board and taskbar news/weather feed.", false, "To keep it off permanently, toggle off Settings → Personalization → Taskbar → Widgets."),
                ["OneDrive"] = ("Microsoft OneDrive cloud file synchronization client.", false, "To keep it off permanently, disable OneDrive in Startup Manager or unlink it in OneDrive Settings."),
                ["Teams"] = ("Microsoft Teams desktop communications client.", false, "To keep it off permanently, disable Microsoft Teams in Startup Manager or turn off Auto-start in Teams Settings."),
                ["dotnet"] = (".NET runtime host executing a .NET application, build tool, or background service.", true, "Inspect the Command line first to see which .NET app, service, or build tool it is hosting before terminating.")
            };

        private static readonly string[] SecurityProcessPatterns =
        {
            "mbamservice", "malwarebytes", "ekrn", "egui", "eset",
            "avp", "kaspersky", "bdagent", "bitdefender", "norton",
            "mcafee", "sophos", "sentinel", "crowdstrike", "csfalcon",
            "cylance", "defender"
        };

        private static readonly string[] EssentialProgramPatterns =
        {
            "visual c++", "microsoft .net", ".net runtime", "windows desktop runtime",
            "asp.net", "webview2", "directx", "vulkan", "openal", "chipset", "graphics driver",
            "audio driver", "realtek", "intel(r) management", "amd software", "nvidia graphics"
        };

        private static readonly string[] BloatwarePatterns =
        {
            "wildtangent", "candy crush", "bubble witch", "farm heroes", "hidden city",
            "march of empires", "booking.com", "toolbar", "webadvisor", "search protect",
            "conduit", "mypc backup", "segurazo", "santivirus", "wave browser",
            "onelaunch", "shift browser", "pc optimizer", "pc app store",
            "driver booster", "driver easy", "driverfix", "driver updater",
            "outbyte", "restoro", "reimage", "bytefence", "hp jumpstarts"
        };

        private static readonly string[] SafeUninstallPatterns =
        {
            "onedrive", "skype", "spotify", "steam",
            "epic games", "discord", "bonjour",
            "adobe refresh", "dropbox", "zoom"
        };

        public AssistantResponseCard EvaluateProcess(AssistantContextItem item, string? userQuery = null)
        {
            var name = GetMeta(item, "Name", item.Title);
            var path = GetMeta(item, "Path", item.Subtitle);
            var publisher = GetMeta(item, "Publisher");
            var signed = GetMeta(item, "Signed");
            var riskBand = GetMeta(item, "RiskBand");
            var cpu = GetMeta(item, "Cpu");
            var ram = GetMeta(item, "Memory");
            var cmd = GetMeta(item, "CommandLine");
            var parentName = GetMeta(item, "ParentName");
            var fileDesc = GetMeta(item, "Description");
            var product = GetMeta(item, "Product");
            var inStartup = GetMeta(item, "InStartup");

            var normalizedName = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? name.Substring(0, name.Length - 4)
                : name;
            KnownProcessDescriptions.TryGetValue(normalizedName, out var knownInfo);

            var evidence = new List<string>();
            if (!string.IsNullOrWhiteSpace(fileDesc)) evidence.Add($"What it is: {fileDesc}");
            else if (!string.IsNullOrWhiteSpace(product)) evidence.Add($"Product: {product}");
            if (!string.IsNullOrWhiteSpace(parentName)) evidence.Add($"Launched by: {parentName}");
            if (!string.IsNullOrWhiteSpace(publisher)) evidence.Add($"Publisher: {publisher}");
            if (!string.IsNullOrWhiteSpace(signed)) evidence.Add($"Signed: {signed}");
            if (!string.IsNullOrWhiteSpace(cpu) || !string.IsNullOrWhiteSpace(ram))
                evidence.Add($"Usage: CPU {cpu} | RAM {ram}");
            if (!string.IsNullOrWhiteSpace(path)) evidence.Add($"Path: {path}");
            if (!string.IsNullOrWhiteSpace(cmd))
            {
                var cmdDisplay = cmd.Length > 160 ? cmd.Substring(0, 157).TrimEnd() + "..." : cmd;
                evidence.Add($"Command: {cmdDisplay}");
            }

            if (EssentialProcesses.Contains(name))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.Essential,
                    VerdictLabel = "ESSENTIAL",
                    Summary = IsImpactQuestion(userQuery)
                        ? "Yes — terminating this core Windows process can immediately crash or blue-screen Windows, or drop the desktop shell."
                        : "Core Windows system process required for OS stability, security, or the desktop session.",
                    Evidence = evidence,
                    Recommendation = "Do not terminate this process.",
                    SourceReference = "Process Analyzer Rules"
                };
            }

            var pathLower = path.ToLowerInvariant();
            bool inUserWritable = pathLower.Contains(@"\appdata\")
                || pathLower.Contains(@"\temp\")
                || pathLower.Contains(@"\programdata\")
                || pathLower.Contains(@"\users\public\");
            bool isUnsigned = signed.Equals("No", StringComparison.OrdinalIgnoreCase)
                || signed.Equals("Unsigned", StringComparison.OrdinalIgnoreCase);

            if (riskBand.Equals("Warning", StringComparison.OrdinalIgnoreCase) || (isUnsigned && inUserWritable))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.Suspicious,
                    VerdictLabel = "SUSPICIOUS",
                    Summary = "Flagged with warning risk or running unsigned from a user-writable directory (Temp/AppData/ProgramData).",
                    Evidence = evidence,
                    Recommendation = "Inspect the file path and run a CST scan on this process before terminating or deleting its binary.",
                    SourceReference = "Process Analyzer Heuristics"
                };
            }

            if (inUserWritable && string.IsNullOrEmpty(knownInfo.Description))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.Caution,
                    VerdictLabel = "CAUTION",
                    Summary = "Running from a user-writable directory (AppData/Temp/ProgramData/Public) without verified signature status.",
                    Evidence = evidence,
                    Recommendation = "Enable Deep scan (Signatures) or run a CST scan on this process before trusting or terminating it.",
                    SourceReference = "Process Analyzer Heuristics"
                };
            }

            var procCombined = $"{name} {path} {publisher}";
            foreach (var secPattern in SecurityProcessPatterns)
            {
                if (procCombined.Contains(secPattern, StringComparison.OrdinalIgnoreCase))
                {
                    return new AssistantResponseCard
                    {
                        Title = item.Title,
                        Verdict = AssistantVerdict.KeepRecommended,
                        VerdictLabel = "KEEP RECOMMENDED",
                        Summary = IsImpactQuestion(userQuery)
                            ? "Yes — this is an active security/antivirus process; terminating it can leave the system unprotected."
                            : "Active security / antivirus protection process.",
                        Evidence = evidence,
                        Recommendation = "Keep running unless intentionally troubleshooting an AV conflict.",
                        SourceReference = "Process Analyzer Security Guard"
                    };
                }
            }

            if (riskBand.Equals("Caution", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.Caution,
                    VerdictLabel = "CAUTION",
                    Summary = "Marked as Caution (for example, a protected system/service process without a readable image path). Verify what it belongs to before terminating.",
                    Evidence = evidence,
                    Recommendation = "Inspect details before ending; protected Windows or security processes should generally be left alone.",
                    SourceReference = "Process Analyzer Heuristics"
                };
            }

            bool isWindowsComponentDir = pathLower.Contains(@"\windows\systemapps\")
                || pathLower.Contains(@"\windows\system32\")
                || pathLower.Contains(@"\windows\syswow64\");

            if (!string.IsNullOrEmpty(knownInfo.Description) && knownInfo.KeepRecommended)
            {
                bool hasCustomCautionNote = !string.IsNullOrWhiteSpace(knownInfo.KeepOffTip);
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = hasCustomCautionNote ? AssistantVerdict.Caution : AssistantVerdict.KeepRecommended,
                    VerdictLabel = hasCustomCautionNote ? "CAUTION" : "KEEP RECOMMENDED",
                    Summary = knownInfo.Description,
                    Evidence = evidence,
                    Recommendation = hasCustomCautionNote
                        ? knownInfo.KeepOffTip!
                        : "Windows Shell / system component — keep running unless this specific UI is frozen (Windows will usually restart it automatically if ended).",
                    SourceReference = "Process Analyzer Knowledge Base"
                };
            }

            if (string.IsNullOrEmpty(knownInfo.Description)
                && (isWindowsComponentDir || (publisher.Contains("Microsoft", StringComparison.OrdinalIgnoreCase)
                    && signed.Equals("Yes", StringComparison.OrdinalIgnoreCase))))
            {
                var summary = !string.IsNullOrEmpty(knownInfo.Description)
                    ? knownInfo.Description
                    : (!string.IsNullOrWhiteSpace(fileDesc)
                        ? $"{fileDesc} (built-in Windows / Microsoft component)."
                        : "Built-in Windows / Microsoft system or shell component.");

                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.KeepRecommended,
                    VerdictLabel = "KEEP RECOMMENDED",
                    Summary = summary,
                    Evidence = evidence,
                    Recommendation = "Keep running unless troubleshooting a specific Windows feature or frozen UI.",
                    SourceReference = "Process Analyzer Heuristics"
                };
            }

            var appSummary = !string.IsNullOrEmpty(knownInfo.Description)
                ? knownInfo.Description
                : (!string.IsNullOrWhiteSpace(fileDesc)
                    ? $"{fileDesc}."
                    : (!string.IsNullOrWhiteSpace(product)
                        ? $"Background or user process belonging to {product}."
                        : "Standard user or third-party application process."));

            bool isKnownOptionalApp = !string.IsNullOrEmpty(knownInfo.Description);
            bool isVerifiedSignedThirdPartyApp = signed.Equals("Yes", StringComparison.OrdinalIgnoreCase) && !inUserWritable;
            if (isKnownOptionalApp || isVerifiedSignedThirdPartyApp)
            {
                if (IsImpactQuestion(userQuery))
                {
                    appSummary = $"No — ending this user application process only closes that app without damaging Windows. ({appSummary})";
                }

                var baseRec = "Safe to terminate if frozen or consuming excessive CPU/RAM (save any open work in that app first).";
                var note = BuildProcessNote(knownInfo.KeepOffTip, inStartup, cmd, parentName, pathLower);

                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.SafeToDisable,
                    VerdictLabel = "SAFE TO END",
                    Summary = appSummary,
                    Evidence = evidence,
                    Recommendation = string.IsNullOrEmpty(note) ? baseRec : $"{baseRec} {note}",
                    SourceReference = "Process Analyzer Heuristics"
                };
            }

            var unknownRec = "Verify what this process belongs to (and enable Deep scan (Signatures) if Signed is '—') before terminating; save any open work first.";
            var unknownNote = BuildProcessNote(null, inStartup, cmd, parentName, pathLower);

            return new AssistantResponseCard
            {
                Title = item.Title,
                Verdict = AssistantVerdict.Caution,
                VerdictLabel = "CAUTION",
                Summary = appSummary,
                Evidence = evidence,
                Recommendation = string.IsNullOrEmpty(unknownNote) ? unknownRec : $"{unknownRec} {unknownNote}",
                SourceReference = "Process Analyzer Heuristics"
            };
        }

        private static string BuildProcessNote(
            string? curatedKeepOffTip,
            string inStartup,
            string cmd,
            string parentName,
            string pathLower)
        {
            if (!string.IsNullOrWhiteSpace(curatedKeepOffTip))
                return curatedKeepOffTip;

            if (inStartup.Equals("True", StringComparison.OrdinalIgnoreCase))
                return "Note: Configured to auto-start at logon — disable it in Startup Manager to keep it from returning after a reboot.";

            if (cmd.Contains("-Embedding", StringComparison.OrdinalIgnoreCase)
                || cmd.Contains("-RegisterProcessAsComServer", StringComparison.OrdinalIgnoreCase)
                || parentName.StartsWith("svchost", StringComparison.OrdinalIgnoreCase))
                return "Note: Launched by Windows (svchost/COM) — ending it now may be temporary; Windows can restart it on demand.";

            if (pathLower.Contains(@"\program files\windowsapps\"))
                return "Note: Store/MSIX app — to keep it off permanently, disable its background permission in Windows Settings → Apps → Installed apps.";

            return string.Empty;
        }

        public bool IsBloatwareProgram(AssistantContextItem item)
        {
            var name = GetMeta(item, "Name", item.Title);
            var publisher = GetMeta(item, "Publisher");
            var combined = $"{name} {publisher}";
            foreach (var pattern in BloatwarePatterns)
            {
                if (combined.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public AssistantResponseCard EvaluateInstalledProgram(AssistantContextItem item, string? userQuery = null)
        {
            var name = GetMeta(item, "Name", item.Title);
            var publisher = GetMeta(item, "Publisher");
            var version = GetMeta(item, "Version");
            var installDate = GetMeta(item, "InstallDate");

            var evidence = new List<string>();
            if (!string.IsNullOrWhiteSpace(publisher)) evidence.Add($"Publisher: {publisher}");
            if (!string.IsNullOrWhiteSpace(version)) evidence.Add($"Version: {version}");
            if (!string.IsNullOrWhiteSpace(installDate)) evidence.Add($"Installed: {installDate}");

            var combined = $"{name} {publisher}";
            foreach (var pattern in BloatwarePatterns)
            {
                if (combined.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                {
                    return new AssistantResponseCard
                    {
                        Title = name,
                        Verdict = AssistantVerdict.SafeToDisable,
                        VerdictLabel = "BLOATWARE / PUP",
                        Summary = IsImpactQuestion(userQuery)
                            ? "No — Windows does not depend on this preinstalled trialware, toolbar, or potentially unwanted program."
                            : "Commonly preinstalled trialware, toolbar, or potentially unwanted program (PUP).",
                        Evidence = evidence,
                        Recommendation = "Safe to uninstall unless the customer specifically uses it.",
                        SourceReference = "Uninstall Manager Bloatware Rules"
                    };
                }
            }

            foreach (var pattern in EssentialProgramPatterns)
            {
                if (combined.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                {
                    return new AssistantResponseCard
                    {
                        Title = name,
                        Verdict = AssistantVerdict.Essential,
                        VerdictLabel = "KEEP / RUNTIME",
                        Summary = IsImpactQuestion(userQuery)
                            ? "Yes — uninstalling shared runtimes or hardware drivers can break installed applications, games, or device functionality."
                            : "Shared system runtime or hardware driver package used by Windows and installed software.",
                        Evidence = evidence,
                        Recommendation = "Keep installed unless intentionally reinstalling or repairing this specific driver/runtime.",
                        SourceReference = "Uninstall Manager Rules"
                    };
                }
            }

            foreach (var pattern in SafeUninstallPatterns)
            {
                if (combined.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                {
                    return new AssistantResponseCard
                    {
                        Title = name,
                        Verdict = AssistantVerdict.SafeToDisable,
                        VerdictLabel = "SAFE TO UNINSTALL",
                        Summary = IsImpactQuestion(userQuery)
                            ? "No — Windows does not depend on this third-party application."
                            : "Optional third-party application, utility, or launcher.",
                        Evidence = evidence,
                        Recommendation = "Safe to uninstall if the user no longer needs it.",
                        SourceReference = "Uninstall Manager Rules"
                    };
                }
            }

            return new AssistantResponseCard
            {
                Title = name,
                Verdict = AssistantVerdict.Caution,
                VerdictLabel = "CAUTION",
                Summary = "Installed user application. Confirm with the customer before removing.",
                Evidence = evidence,
                Recommendation = "Use standard Uninstall first; reserve Force Remove for broken or leftover ARP entries.",
                SourceReference = "Uninstall Manager Rules"
            };
        }

        public AssistantResponseCard EvaluateSmartAttribute(AssistantContextItem item, string? userQuery = null)
        {
            var name = GetMeta(item, "Name", item.Title);
            var status = GetMeta(item, "Status", "OK");
            var raw = GetMeta(item, "Raw");
            var current = GetMeta(item, "Current");
            var worst = GetMeta(item, "Worst");
            var threshold = GetMeta(item, "Threshold");
            var drive = GetMeta(item, "Drive");
            var companion = GetMeta(item, "CompanionSectorErrors");
            long.TryParse(raw, out var rawCount);

            var evidence = new List<string>();
            if (!string.IsNullOrWhiteSpace(drive)) evidence.Add($"Drive: {drive}");
            evidence.Add($"Status: {status} | Raw: {raw}");
            evidence.Add($"Current: {current} | Worst: {worst} | Threshold: {threshold}");
            if (companion.Equals("None", StringComparison.OrdinalIgnoreCase))
                evidence.Add("Companion sector counters (Reallocated / Pending / Uncorrectable): all 0");

            var meaning = DescribeSmartAttribute(name);
            var statusLower = status.Trim().ToLowerInvariant();

            if (statusLower.Contains("fail") || statusLower.Contains("critical"))
            {
                return new AssistantResponseCard
                {
                    Title = name,
                    Verdict = AssistantVerdict.Suspicious,
                    VerdictLabel = "FAILING / CRITICAL",
                    Summary = $"{meaning} This attribute is currently reporting a failure/critical state.",
                    Evidence = evidence,
                    Recommendation = "Back up important data immediately and plan drive replacement (use Storage Recovery if needed).",
                    SourceReference = "S.M.A.R.T. Attribute Advisor"
                };
            }

            if (statusLower.Contains("warn"))
            {
                string summaryPrefix;
                if (rawCount == 1)
                {
                    summaryPrefix = IsWorryQuestion(userQuery)
                        ? "Mild concern — an isolated single error (Raw: 1) is worth watching, not an immediate emergency on its own."
                        : "Isolated single error (Raw: 1) flagged as Warning.";
                }
                else if (rawCount >= 5)
                {
                    summaryPrefix = IsWorryQuestion(userQuery)
                        ? $"Yes — an elevated error count (Raw: {rawCount}) is a stronger sign of media degradation; back up and plan replacement soon."
                        : $"Elevated warning reading (Raw: {rawCount}).";
                }
                else
                {
                    summaryPrefix = IsWorryQuestion(userQuery)
                        ? $"Moderate concern — Raw count is {raw}; keep an eye on whether it climbs."
                        : $"Non-zero warning reading (Raw: {raw}).";
                }

                var companionNote = companion.Equals("None", StringComparison.OrdinalIgnoreCase)
                    ? " Other critical sector counters are currently 0, which is reassuring."
                    : string.Empty;

                return new AssistantResponseCard
                {
                    Title = name,
                    Verdict = AssistantVerdict.Caution,
                    VerdictLabel = "WARNING",
                    Summary = $"{summaryPrefix}{companionNote} ({meaning})",
                    Evidence = evidence,
                    Recommendation = rawCount >= 5
                        ? "Back up important data now and consider replacing the drive."
                        : "Back up data as a precaution and monitor whether the Raw count increases over time.",
                    SourceReference = "S.M.A.R.T. Attribute Advisor"
                };
            }

            return new AssistantResponseCard
            {
                Title = name,
                Verdict = AssistantVerdict.KeepRecommended,
                VerdictLabel = "HEALTHY",
                Summary = meaning,
                Evidence = evidence,
                Recommendation = "Reading is within normal limits.",
                SourceReference = "S.M.A.R.T. Attribute Advisor"
            };
        }

        public AssistantResponseCard EvaluateHealthFinding(AssistantContextItem item, string? userQuery = null)
        {
            var name = GetMeta(item, "Name", item.Title);
            var status = GetMeta(item, "Status", "Pass");
            var category = GetMeta(item, "Category");
            var overview = GetMeta(item, "Overview", item.Subtitle);

            var evidence = new List<string>();
            if (!string.IsNullOrWhiteSpace(category)) evidence.Add($"Category: {category}");
            evidence.Add($"Status: {status}");
            if (!string.IsNullOrWhiteSpace(overview)) evidence.Add($"Details: {overview}");

            var statusLower = status.Trim().ToLowerInvariant();
            if (statusLower.Contains("fail") || statusLower.Contains("error") || statusLower.Contains("critical"))
            {
                return new AssistantResponseCard
                {
                    Title = name,
                    Verdict = AssistantVerdict.Suspicious,
                    VerdictLabel = "ISSUE / FAIL",
                    Summary = string.IsNullOrWhiteSpace(overview)
                        ? "This health check reported a failure or critical error."
                        : overview,
                    Evidence = evidence,
                    Recommendation = "Select this finding in System Health Check to review its detailed output and recommended repair actions.",
                    SourceReference = "System Health Check"
                };
            }

            if (statusLower.Contains("warn"))
            {
                return new AssistantResponseCard
                {
                    Title = name,
                    Verdict = AssistantVerdict.Caution,
                    VerdictLabel = "WARNING",
                    Summary = string.IsNullOrWhiteSpace(overview)
                        ? "This health check reported a warning that should be reviewed."
                        : overview,
                    Evidence = evidence,
                    Recommendation = "Select this finding in System Health Check to review its impact and recommended follow-up.",
                    SourceReference = "System Health Check"
                };
            }

            return new AssistantResponseCard
            {
                Title = name,
                Verdict = AssistantVerdict.KeepRecommended,
                VerdictLabel = "PASS",
                Summary = string.IsNullOrWhiteSpace(overview) ? "Check passed with no issues." : overview,
                Evidence = evidence,
                Recommendation = "No action needed.",
                SourceReference = "System Health Check"
            };
        }

        public AssistantResponseCard EvaluateCstFinding(AssistantContextItem item, string? userQuery = null)
        {
            var name = GetMeta(item, "Name", item.Title);
            var severity = GetMeta(item, "Severity", "Medium");
            var type = GetMeta(item, "Type");
            var detector = GetMeta(item, "Detector");
            var warning = GetMeta(item, "Warning");
            var confidenceStr = GetMeta(item, "Confidence");
            var location = GetMeta(item, "Location", item.Subtitle);
            var rawEvidence = GetMeta(item, "Evidence");
            var isSuppressed = GetMeta(item, "IsSuppressed").Equals("True", StringComparison.OrdinalIgnoreCase);

            double.TryParse(confidenceStr.TrimEnd('%', ' '), out var confidencePct);

            var evidence = new List<string>();
            evidence.Add($"Severity: {severity} | Confidence: {(string.IsNullOrWhiteSpace(confidenceStr) ? "—" : confidenceStr)}");
            if (!string.IsNullOrWhiteSpace(detector))
                evidence.Add($"Detector: {detector} — {ExplainCstDetector(detector)}");
            if (!string.IsNullOrWhiteSpace(warning))
                evidence.Add($"Note: {warning}");
            if (!string.IsNullOrWhiteSpace(location))
                evidence.Add($"Location: {location}");
            if (!string.IsNullOrWhiteSpace(rawEvidence))
            {
                var evTrimmed = rawEvidence.Length > 180 ? rawEvidence.Substring(0, 177).TrimEnd() + "..." : rawEvidence;
                evidence.Add($"Evidence: {evTrimmed}");
            }

            var pathLower = (location + " " + name).ToLowerInvariant();
            string? devArtifactReason = null;
            if (pathLower.Contains(@"\temp\vbcscompiler\"))
                devArtifactReason = "Temporary .NET Roslyn compiler analyzer cache (VBCSCompiler), created automatically when building C#/.NET projects.";
            else if (pathLower.Contains(@"\.nuget\"))
                devArtifactReason = "Local NuGet package cache DLL used by .NET developer tools.";
            else if (pathLower.Contains(@"\obj\") || pathLower.Contains(@"\bin\debug\") || pathLower.Contains(@"\bin\release\"))
                devArtifactReason = "Local build output DLL inside a project's bin/obj folder.";

            if (devArtifactReason != null && (isSuppressed || (confidencePct > 0 && confidencePct <= 55)))
            {
                return new AssistantResponseCard
                {
                    Title = name,
                    Verdict = AssistantVerdict.KeepRecommended,
                    VerdictLabel = "LIKELY BENIGN",
                    Summary = devArtifactReason,
                    Evidence = evidence,
                    Recommendation = "Safe to leave alone if you build .NET/software projects on this PC. No quarantine needed.",
                    SourceReference = "CST Finding Advisor"
                };
            }

            if (!string.IsNullOrWhiteSpace(location) && File.Exists(location))
            {
                try
                {
                    var info = FileVersionInfo.GetVersionInfo(location);
                    var desc = !string.IsNullOrWhiteSpace(info.FileDescription)
                        ? info.FileDescription.Trim()
                        : info.ProductName?.Trim();
                    if (!string.IsNullOrWhiteSpace(desc))
                        evidence.Insert(0, $"File info: {desc}");
                }
                catch
                {
                    // Ignore inaccessible metadata.
                }
            }

            if (severity.Equals("High", StringComparison.OrdinalIgnoreCase)
                || severity.Equals("Critical", StringComparison.OrdinalIgnoreCase)
                || detector.Contains("HashIOC", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = name,
                    Verdict = AssistantVerdict.Suspicious,
                    VerdictLabel = "QUARANTINE RECOMMENDED",
                    Summary = detector.Contains("HashIOC", StringComparison.OrdinalIgnoreCase)
                        ? "Matched a known malicious hash indicator (HashIOC) or high-severity threat signature."
                        : "High-severity CST threat finding that should be isolated.",
                    Evidence = evidence,
                    Recommendation = "Use Quarantine Selected first (reversible via Restore from Manifest). Reserve Remove Selected for permanent deletion.",
                    SourceReference = "CST Finding Advisor"
                };
            }

            if (isSuppressed)
            {
                return new AssistantResponseCard
                {
                    Title = name,
                    Verdict = AssistantVerdict.Caution,
                    VerdictLabel = "SUPPRESSED AUDIT NOTE",
                    Summary = "Low-confidence audit trace (unsigned file in a user/monitored folder without a corroborating threat detector).",
                    Evidence = evidence,
                    Recommendation = "Safe to leave alone if you recognize the software or folder; otherwise inspect the file path.",
                    SourceReference = "CST Finding Advisor"
                };
            }

            return new AssistantResponseCard
            {
                Title = name,
                Verdict = AssistantVerdict.Caution,
                VerdictLabel = "REVIEW / QUARANTINE",
                Summary = string.IsNullOrWhiteSpace(type)
                    ? "Flagged by CST heuristics for technician review."
                    : $"Flagged as {type} by CST heuristics for technician review.",
                Evidence = evidence,
                Recommendation = "Verify the file path and publisher. Use Quarantine Selected (reversible via Restore from Manifest) rather than permanent Remove if unsure.",
                SourceReference = "CST Finding Advisor"
            };
        }

        public AssistantResponseCard EvaluateFastFix(AssistantContextItem item, string? userQuery = null)
        {
            var key = GetMeta(item, "Key");
            var category = GetMeta(item, "Category", "General");
            var risk = GetMeta(item, "Risk", "Safe");
            var description = GetMeta(item, "Description", item.Subtitle);
            var isApplicable = GetMeta(item, "IsApplicable", "Yes");
            bool isCaution = risk.Equals("Caution", StringComparison.OrdinalIgnoreCase);

            var (summary, recommendation) = key.ToLowerInvariant() switch
            {
                "resetwinsock" => (
                    "Runs `netsh winsock reset` to rebuild the Windows Sockets (Winsock) Layered Service Provider (LSP) catalog. It is labeled Caution because it temporarily drops active network connections, can remove third-party VPN/proxy/firewall LSP hooks, and usually requires a reboot to take full effect.",
                    "Run when experiencing broken internet after malware/VPN removal or Winsock corruption, then reboot the PC."
                ),
                "disableipv6" => (
                    "Disables IPv6 binding across all network adapters. Labeled Caution because IPv6-only networks, DirectAccess, some VPNs, and certain local Windows services rely on IPv6.",
                    "Only apply if you are specifically troubleshooting IPv6 connectivity conflicts or ISP routing issues."
                ),
                "cleareventlogs" => (
                    "Wipes all Application, System, and Security Windows Event Logs. Labeled Caution because it permanently deletes diagnostic and forensic history needed for troubleshooting.",
                    "Avoid clearing logs until after you have finished diagnosing crashes, boot errors, or security incidents."
                ),
                "resetedge" => (
                    "Clears Microsoft Edge cache, cookies, and local browser state. Labeled Caution because it signs you out of websites and removes unsynced local browser state.",
                    "Use when Edge is hijacked, sluggish, or corrupted—make sure important bookmarks/passwords are backed up or synced first."
                ),
                "resetchrome" => (
                    "Clears Google Chrome cache and local browser state. Labeled Caution because it signs you out of websites and clears unsynced local state.",
                    "Use for browser hijack or profile corruption cleanup after confirming bookmarks/passwords are synced or backed up."
                ),
                "fixbrowserassoc" => (
                    "Resets `.htm`, `.html`, and `.url` file associations back to defaults. Labeled Caution because it overrides any custom default browser associations the user previously configured.",
                    "Apply if malware or a broken uninstall hijacked web file associations."
                ),
                "renewip" => (
                    "Runs `ipconfig /release` followed by `ipconfig /renew` to refresh the DHCP lease from the router.",
                    "Safe to run anytime you have stale IP/DHCP connectivity; briefly interrupts network traffic during renewal."
                ),
                "enablewuauserv" => (
                    "Sets the Windows Update service (`wuauserv`) startup type to Automatic and starts it.",
                    "Safe to apply when Windows Update is stuck or was disabled by malware/tweaks."
                ),
                "enablebits" => (
                    "Sets Background Intelligent Transfer Service (`BITS`) to Automatic and starts it.",
                    "Safe to apply alongside Enable Windows Update Svc when updates or Store downloads fail."
                ),
                "enabledefender" => (
                    "Restores the Windows Defender (`WinDefend`) service, real-time protection, and tamper protection (requires Admin/UAC).",
                    "Safe and recommended to apply if Defender was disabled by malware or policy."
                ),
                "disableanimations" => (
                    "Disables window and menu visual animations to improve UI responsiveness on slower hardware.",
                    "Safe to apply on older or sluggish systems; purely visual and reversible."
                ),
                "cleanstartmenu" => (
                    "Refreshes the Start Menu / shell tile cache to resolve broken icons or unresponsive Start Menu behavior.",
                    "Safe to apply if Start Menu search or tiles are corrupted."
                ),
                "sethighperf" => (
                    "Switches the active Windows power plan to High Performance.",
                    "Safe to apply on desktops or plugged-in laptops during diagnostics; switch back to Balanced afterward on battery-powered laptops."
                ),
                _ => (
                    string.IsNullOrWhiteSpace(description)
                        ? $"Fast Fix in the {category} category (Risk: {risk})."
                        : $"{description}. Risk level: {risk}.",
                    isCaution
                        ? "Review what this fix modifies before applying, as it changes persistent state, clears data, or requires a reboot."
                        : "Safe for routine troubleshooting in this category."
                )
            };

            var evidence = new List<string>
            {
                $"Category: {category}",
                $"Risk level: {risk}",
                $"Available in current environment: {isApplicable}"
            };
            if (!string.IsNullOrWhiteSpace(description))
                evidence.Add($"Action: {description}");

            return new AssistantResponseCard
            {
                Title = item.Title,
                Verdict = isCaution ? AssistantVerdict.Caution : AssistantVerdict.KeepRecommended,
                VerdictLabel = isCaution ? "Caution" : "Safe to Apply",
                Summary = summary,
                Evidence = evidence,
                Recommendation = recommendation,
                SourceReference = "Fast Fixes Advisor"
            };
        }

        public AssistantResponseCard EvaluateBackupTool(AssistantContextItem item, string? userQuery = null)
        {
            var key = GetMeta(item, "Key");
            var description = GetMeta(item, "Description", item.Subtitle);

            if (key.Equals("RobocopyBackup", StringComparison.OrdinalIgnoreCase))
            {
                bool mentionsDryRun = !string.IsNullOrWhiteSpace(userQuery) &&
                    userQuery.Contains("dry run", StringComparison.OrdinalIgnoreCase);
                bool mentionsMirror = !string.IsNullOrWhiteSpace(userQuery) &&
                    userQuery.Contains("mirror", StringComparison.OrdinalIgnoreCase);

                if (mentionsDryRun && !mentionsMirror)
                {
                    return new AssistantResponseCard
                    {
                        Title = "Robocopy Backup — Dry Run",
                        Verdict = AssistantVerdict.KeepRecommended,
                        VerdictLabel = "Safe Preview",
                        Summary = "Runs Robocopy with /L (list-only mode) so it logs every file that would be copied, skipped, or deleted without modifying or deleting anything on the destination drive.",
                        Evidence = new List<string>
                        {
                            "Zero files are written or deleted during a Dry Run.",
                            "Shows exact file counts, sizes, and any extra destination files that Mirror mode would purge.",
                            $"Tool action: {description}"
                        },
                        Recommendation = "Always run a Dry Run first — especially before enabling Mirror mode — to confirm your source and destination paths are right.",
                        SourceReference = "Backup & Imaging Advisor"
                    };
                }

                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = mentionsMirror ? AssistantVerdict.Caution : AssistantVerdict.KeepRecommended,
                    VerdictLabel = mentionsMirror ? "Caution (Mirror Mode)" : "Safe with Dry Run",
                    Summary = "Copies or mirrors files to an external drive using Robocopy. Standard Copy adds/updates files in the destination, whereas Mirror mode deletes any files in the destination that no longer exist in the source.",
                    Evidence = new List<string>
                    {
                        "Dry Run (/L): Simulates the copy/mirror without writing or deleting any files.",
                        "Mirror Mode (/MIR): Purges extra files/folders in the destination — never target a drive root or active OS folder.",
                        $"Tool action: {description}"
                    },
                    Recommendation = "Always point Mirror mode at a dedicated backup subfolder and run a Dry Run first to verify the file list before committing changes.",
                    SourceReference = "Backup & Imaging Advisor"
                };
            }

            if (key.Equals("StorageRecoveryNav", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.KeepRecommended,
                    VerdictLabel = "Read-Only First",
                    Summary = "Opens Storage Recovery for physical disk/image sector inspection, Primary/Backup GPT & NTFS VBR validation, binary metadata snapshots, and guided partition/boot-sector repairs.",
                    Evidence = new List<string>
                    {
                        "Inspection & Snapshots: Read-only — safe for RAW, unallocated, or failing drives.",
                        "Guided Repairs: Writes partition/boot-sector changes only after explicit confirmation.",
                        $"Tool action: {description}"
                    },
                    Recommendation = "Use this before formatting or running chkdsk on a RAW/corrupted partition, and capture a binary metadata snapshot before any repair.",
                    SourceReference = "Backup & Imaging Advisor"
                };
            }

            return new AssistantResponseCard
            {
                Title = item.Title,
                Verdict = AssistantVerdict.KeepRecommended,
                VerdictLabel = "Backup Tool",
                Summary = description,
                Recommendation = "Verify destination free space and target folder path before starting.",
                SourceReference = "Backup & Imaging Advisor"
            };
        }

        public AssistantResponseCard EvaluatePostOpTool(AssistantContextItem item, string? userQuery = null)
        {
            var key = GetMeta(item, "Key");
            var description = GetMeta(item, "Description", item.Subtitle);
            var isEnabled = GetMeta(item, "IsEnabled", "Yes");
            var winPeSupported = GetMeta(item, "WinPeSupported", "No");
            var query = userQuery ?? string.Empty;
            bool asksDataLoss = IsImpactQuestion(query)
                || query.Contains("password", StringComparison.OrdinalIgnoreCase)
                || query.Contains("bookmark", StringComparison.OrdinalIgnoreCase)
                || query.Contains("cookie", StringComparison.OrdinalIgnoreCase)
                || query.Contains("lose", StringComparison.OrdinalIgnoreCase)
                || query.Contains("delete", StringComparison.OrdinalIgnoreCase);

            var (verdict, verdictLabel, summary, recommendation) = key.ToLowerInvariant() switch
            {
                "browsercacheclean" => (
                    AssistantVerdict.KeepRecommended,
                    "Safe Cleanup",
                    asksDataLoss
                        ? "No — this clears only browser disk cache for Edge, Chrome, and Firefox; cookies, bookmarks, and saved passwords are not deleted."
                        : "Clears temporary browser disk cache for Edge, Chrome, and Firefox while leaving cookies, bookmarks, and saved passwords intact.",
                    "Safe to run after malware cleanup or when browsers feel sluggish."
                ),
                "hostsfilerestore" => (
                    AssistantVerdict.Caution,
                    "Caution (Backup First)",
                    asksDataLoss
                        ? "Normal internet browsing won't break, and a backup is created first — however, any intentional custom entries in the hosts file (such as ad-block lists or local dev domains) will be removed."
                        : "Replaces the Windows hosts file (System32\\drivers\\etc\\hosts) with clean Windows defaults after creating a backup first and asking for confirmation. Any intentional custom ad-block or local dev entries will be removed.",
                    "Safe when malware or hijackers modified hosts; if you had custom entries, check the backup afterward. Also works offline in WinPE."
                ),
                "restartexplorer" => (
                    AssistantVerdict.KeepRecommended,
                    "Safe (Closes Explorer)",
                    asksDataLoss
                        ? "No files are deleted — restarting Windows Explorer briefly flashes the taskbar/desktop and closes open File Explorer windows to apply shell and icon cache changes."
                        : "Restarts explorer.exe to apply shell, file association, and icon/thumbnail cache changes. Briefly flashes the taskbar and closes open File Explorer windows.",
                    "Save any open file operations in Explorer windows first, then run to refresh the desktop shell."
                ),
                "restoredefaultservices" => (
                    AssistantVerdict.Caution,
                    "Caution (Admin)",
                    asksDataLoss
                        ? "No — normal Windows features won't break. It only resets commonly broken core Windows services back to Microsoft's default startup types; any built-in service you intentionally disabled (e.g., via a tweaker) may be re-enabled."
                        : "Resets commonly broken Windows services back to their default startup types (requires Administrator elevation; live Windows only).",
                    "Run after malware/tweaker damage if Windows Update, Defender, or networking services fail to start."
                ),
                "fileassociationfix" => (
                    AssistantVerdict.Caution,
                    "Recovery Action",
                    asksDataLoss
                        ? "No — normal apps won't break. It only repairs corrupted system handlers for .exe, .lnk, .bat, .cmd, and .com so executables and shortcuts launch normally again."
                        : "Repairs hijacked system file handlers for .exe, .lnk, .bat, .cmd, and .com files (recovery scenario; live Windows only).",
                    "Use when malware broke executable/shortcut launching."
                ),
                "iconthumbcacheclear" => (
                    AssistantVerdict.KeepRecommended,
                    "Safe Cleanup",
                    asksDataLoss
                        ? "No personal files are affected — deletes only Windows icon and thumbnail cache databases so Windows rebuilds them cleanly after Explorer restarts."
                        : "Deletes icon and thumbnail cache databases; Windows rebuilds them automatically after Explorer restarts.",
                    "Safe to run for blank, corrupted, or stale desktop/folder icons."
                ),
                "dnsflush" => (
                    AssistantVerdict.KeepRecommended,
                    "Safe Cleanup",
                    asksDataLoss
                        ? "No — nothing will break. Flushing the DNS cache only clears temporary cached lookups and forces Windows to fetch fresh DNS records."
                        : "Runs `ipconfig /flushdns` to clear the Windows DNS resolver cache (non-destructive; live Windows only).",
                    "Safe to run anytime after network/proxy changes or DNS hijacking cleanup."
                ),
                "proxyreset" => (
                    AssistantVerdict.Caution,
                    "Caution (Network)",
                    asksDataLoss
                        ? "Home and standard networks won't break — however, if this PC uses an intentional corporate or VPN proxy, that proxy will be disabled and will need to be re-enabled."
                        : "Disables the user Internet proxy and resets WinHTTP proxy settings to defaults (live Windows only). Intentional corporate or VPN proxy settings will need to be re-enabled.",
                    "Ideal for removing malicious proxy redirects; verify with the user before running on a managed corporate PC."
                ),
                _ => (
                    AssistantVerdict.KeepRecommended,
                    "Post-Op Tool",
                    description,
                    "Review tool description and environment availability before running."
                )
            };

            var evidence = new List<string>
            {
                winPeSupported.Equals("Yes", StringComparison.OrdinalIgnoreCase)
                    ? "WinPE support: Yes (Hosts File Restore works offline)"
                    : "WinPE support: No (live Windows only)",
                $"Available in current environment: {isEnabled}"
            };
            if (!string.IsNullOrWhiteSpace(description))
                evidence.Add($"Action: {description}");

            return new AssistantResponseCard
            {
                Title = item.Title,
                Verdict = verdict,
                VerdictLabel = verdictLabel,
                Summary = summary,
                Evidence = evidence,
                Recommendation = recommendation,
                SourceReference = "Post-Op Cleanup Advisor"
            };
        }

        public AssistantResponseCard EvaluateDiagItem(AssistantContextItem item, string? userQuery = null)
        {
            if (string.Equals(item.ItemType, "DiagGuide", StringComparison.OrdinalIgnoreCase))
            {
                var key = GetMeta(item, "Key");
                if (key.Equals("Profiles", StringComparison.OrdinalIgnoreCase))
                {
                    var active = GetMeta(item, "ActiveProfile", "Quick");
                    return new AssistantResponseCard
                    {
                        Title = item.Title,
                        Verdict = AssistantVerdict.KeepRecommended,
                        VerdictLabel = $"Active: {active}",
                        Summary = "Quick runs fast read-only hardware triage (ideal for routine checkups, slow PCs, or initial screening). Extended adds deeper stress, memory, and storage passes for intermittent freezes, BSODs, or suspected hardware faults.",
                        Evidence = new List<string>
                        {
                            $"Currently selected profile: {active}",
                            "Both profiles are non-destructive hardware diagnostic scans."
                        },
                        Recommendation = "Start with Quick for general triage; switch to Extended if the user reports random crashes, thermal throttling, or intermittent hardware issues.",
                        SourceReference = "Diag & Repair Advisor"
                    };
                }

                if (key.Equals("WinPE", StringComparison.OrdinalIgnoreCase))
                {
                    var isWinPe = GetMeta(item, "IsWinPe", "No");
                    var note = GetMeta(item, "WinPeNote");
                    var evidence = new List<string>
                    {
                        $"Currently running in WinPE offline mode: {isWinPe}",
                        "Offline mode avoids OS driver/background-app interference during hardware checks."
                    };
                    if (!string.IsNullOrWhiteSpace(note))
                        evidence.Add(note.Length > 180 ? note.Substring(0, 177).TrimEnd() + "..." : note);

                    return new AssistantResponseCard
                    {
                        Title = item.Title,
                        Verdict = AssistantVerdict.KeepRecommended,
                        VerdictLabel = isWinPe.Equals("Yes", StringComparison.OrdinalIgnoreCase) ? "WinPE Active" : "Live Windows",
                        Summary = "In WinPE, hardware diagnostics run offline without Windows driver or background-process interference, while live-Windows-only checks (like Windows service/OS-level checks) are skipped or limited.",
                        Evidence = evidence,
                        Recommendation = "For full bare-metal RAM and CPU coverage when a system won't boot or has intermittent faults, boot into CHU Pre-Boot from the USB menu.",
                        SourceReference = "Diag & Repair Advisor"
                    };
                }

                if (key.Equals("ChuGuidance", StringComparison.OrdinalIgnoreCase))
                {
                    var banner = GetMeta(item, "ChuBanner");
                    var evidence = new List<string>
                    {
                        "CHU Pre-Boot tests RAM, CPU, and storage outside Windows before the OS locks memory.",
                        "Results automatically save to CDEDATA and appear in CHU Pre-Boot Results."
                    };
                    if (!string.IsNullOrWhiteSpace(banner))
                        evidence.Add(banner.Length > 180 ? banner.Substring(0, 177).TrimEnd() + "..." : banner);

                    return new AssistantResponseCard
                    {
                        Title = item.Title,
                        Verdict = AssistantVerdict.KeepRecommended,
                        VerdictLabel = "Pre-Boot Recommended",
                        Summary = "Use CHU Pre-Boot when Windows locks too much RAM for full memory coverage, when physical disk reads require bare-metal access, or when chasing intermittent crashes/BSODs that don't reproduce inside Windows.",
                        Evidence = evidence,
                        Recommendation = "Boot from the CDE USB drive, run CHU (Core Hardware Utility), then open CHU Pre-Boot Results in CDE.",
                        SourceReference = "Diag & Repair Advisor"
                    };
                }

                if (key.Equals("CstScan", StringComparison.OrdinalIgnoreCase))
                {
                    return new AssistantResponseCard
                    {
                        Title = item.Title,
                        Verdict = AssistantVerdict.KeepRecommended,
                        VerdictLabel = "Security Scan",
                        Summary = "Runs the integrated Core Security Tool (CST) scan alongside hardware diagnostics to check for malware, PUPs, and suspicious persistence.",
                        Evidence = new List<string>
                        {
                            "Non-destructive scan; findings open in the CST Scan Results review dialog."
                        },
                        Recommendation = "Run after hardware triage or whenever symptoms could be caused by malware/PUAs rather than failing hardware.",
                        SourceReference = "Diag & Repair Advisor"
                    };
                }

                // AllClear
                var total = GetMeta(item, "TotalCount", "0");
                var passed = GetMeta(item, "PassedCount", "0");
                var queued = GetMeta(item, "QueuedCount", "0");
                return new AssistantResponseCard
                {
                    Title = "No Failed or Warning Tests",
                    Verdict = AssistantVerdict.KeepRecommended,
                    VerdictLabel = "All Clear",
                    Summary = $"No failed or warning hardware tests were found ({passed} passed, {queued} queued out of {total} tests).",
                    Evidence = new List<string>
                    {
                        $"Total tests in tree: {total}",
                        $"Passed: {passed} | Queued: {queued}"
                    },
                    Recommendation = queued != "0"
                        ? "Run the Quick or Extended hardware test pass to populate live results."
                        : "Hardware checks look clean. If intermittent faults persist, consider running CHU Pre-Boot.",
                    SourceReference = "Diag & Repair Advisor"
                };
            }

            // Individual DiagTest row
            var category = GetMeta(item, "Category", "Hardware");
            var status = GetMeta(item, "Status", "Queued");
            var statusLabel = GetMeta(item, "StatusLabel", status);
            var detail = GetMeta(item, "Detail");
            var duration = GetMeta(item, "Duration");

            bool isFail = status.Equals("FAILED", StringComparison.OrdinalIgnoreCase);
            bool isWarn = status.Equals("WARN", StringComparison.OrdinalIgnoreCase);
            bool isIncomplete = status.Equals("INCOMPLETE", StringComparison.OrdinalIgnoreCase)
                             || status.Equals("SKIPPED", StringComparison.OrdinalIgnoreCase);
            bool asksWorryOrImpact = IsWorryQuestion(userQuery) || IsImpactQuestion(userQuery);

            var testVerdict = isFail
                ? AssistantVerdict.Suspicious
                : (isWarn || isIncomplete ? AssistantVerdict.Caution : AssistantVerdict.KeepRecommended);

            var testLabel = isFail
                ? "FAIL — Action Needed"
                : (isWarn ? "Warning" : (isIncomplete ? "Incomplete / N/A" : statusLabel));

            string testDesc = DescribeHardwareTest(item.Title, category);
            string testSummary;
            if (isFail)
            {
                testSummary = asksWorryOrImpact
                    ? $"Yes — this {category} test failed and requires attention. {testDesc} Back up important data before stressing or replacing the component."
                    : $"Failed: {testDesc} Review the test detail below and verify whether the fault reproduces in CHU Pre-Boot.";
            }
            else if (isWarn || isIncomplete)
            {
                testSummary = asksWorryOrImpact
                    ? $"Mild concern — this {category} test reported {statusLabel}, which often indicates partial Windows coverage or a non-fatal threshold warning. {testDesc}"
                    : $"{statusLabel}: {testDesc}";
            }
            else
            {
                testSummary = asksWorryOrImpact
                    ? $"No — this {category} test is {statusLabel} with no hardware fault reported. {testDesc}"
                    : $"{testDesc} (Status: {statusLabel}).";
            }

            var testEvidence = new List<string>
            {
                $"Category: {category} | Status: {statusLabel}"
            };
            if (!string.IsNullOrWhiteSpace(duration))
                testEvidence.Add($"Duration: {duration}");
            if (!string.IsNullOrWhiteSpace(detail))
                testEvidence.Add(detail.Length > 180 ? $"Detail: {detail.Substring(0, 177).TrimEnd()}..." : $"Detail: {detail}");

            var testRec = isFail
                ? "Back up critical user data, inspect physical connections/cooling, and confirm with CHU Pre-Boot before replacing hardware."
                : (isWarn || isIncomplete
                    ? "Run CHU Pre-Boot from USB if you need full bare-metal coverage for this component."
                    : "No action required.");

            return new AssistantResponseCard
            {
                Title = item.Title,
                Verdict = testVerdict,
                VerdictLabel = testLabel,
                Summary = testSummary,
                Evidence = testEvidence,
                Recommendation = testRec,
                SourceReference = "Diag & Repair Advisor"
            };
        }

        public AssistantResponseCard EvaluateLibraryTool(AssistantContextItem item, string? userQuery = null)
        {
            var category = GetMeta(item, "Category", "Utility");
            var description = GetMeta(item, "Description", item.Subtitle);
            var winPe = GetMeta(item, "WinPESupport", "limited");
            var requiresAdmin = GetMeta(item, "RequiresAdmin", "No");
            var requiresNetwork = GetMeta(item, "RequiresNetwork", "No");
            var mode = GetMeta(item, "ExecutionMode", "Native");
            var query = userQuery ?? string.Empty;

            bool isWinPeFull = winPe.Equals("full", StringComparison.OrdinalIgnoreCase)
                || winPe.Equals("yes", StringComparison.OrdinalIgnoreCase)
                || winPe.Equals("supported", StringComparison.OrdinalIgnoreCase);
            bool isWinPeNone = winPe.Equals("none", StringComparison.OrdinalIgnoreCase)
                || winPe.Equals("no", StringComparison.OrdinalIgnoreCase);

            string summary;
            if (query.Contains("winpe", StringComparison.OrdinalIgnoreCase) ||
                query.Contains("offline", StringComparison.OrdinalIgnoreCase))
            {
                summary = isWinPeFull
                    ? $"Yes — {item.Title} is supported in WinPE offline mode. {(string.IsNullOrWhiteSpace(description) ? "" : description)}"
                    : (isWinPeNone
                        ? $"No — {item.Title} is not supported in WinPE (live Windows only). {(string.IsNullOrWhiteSpace(description) ? "" : description)}"
                        : $"Limited — {item.Title} has limited WinPE support ({winPe}). {(string.IsNullOrWhiteSpace(description) ? "" : description)}");
            }
            else
            {
                summary = string.IsNullOrWhiteSpace(description)
                    ? $"{item.Title} ({category} utility in the CDE Tools Library)."
                    : description;
            }

            var evidence = new List<string>
            {
                $"Category: {category}",
                $"WinPE support: {winPe}",
                $"Requires Admin: {requiresAdmin} | Requires Network: {requiresNetwork}"
            };
            if (!string.IsNullOrWhiteSpace(mode) && !mode.Equals("Native", StringComparison.OrdinalIgnoreCase))
                evidence.Add($"Launch mode: {mode}");

            var rec = requiresNetwork.Equals("Yes", StringComparison.OrdinalIgnoreCase)
                ? "Requires an active internet connection (or local cached download) before launching."
                : (requiresAdmin.Equals("Yes", StringComparison.OrdinalIgnoreCase)
                    ? "Run CDE as Administrator for full functionality."
                    : "Launch directly from the Tools Library card.");

            return new AssistantResponseCard
            {
                Title = item.Title,
                Verdict = isWinPeNone ? AssistantVerdict.Caution : AssistantVerdict.KeepRecommended,
                VerdictLabel = $"{category}",
                Summary = summary.Trim(),
                Evidence = evidence,
                Recommendation = rec,
                SourceReference = "Tools Library Advisor"
            };
        }

        public AssistantResponseCard EvaluateTempLocation(AssistantContextItem item, string? userQuery = null)
        {
            var key = GetMeta(item, "Key");
            var query = userQuery ?? string.Empty;
            bool asksDataLoss = IsImpactQuestion(query)
                || query.Contains("personal", StringComparison.OrdinalIgnoreCase)
                || query.Contains("login", StringComparison.OrdinalIgnoreCase)
                || query.Contains("password", StringComparison.OrdinalIgnoreCase)
                || query.Contains("cookie", StringComparison.OrdinalIgnoreCase)
                || query.Contains("bookmark", StringComparison.OrdinalIgnoreCase)
                || query.Contains("lose", StringComparison.OrdinalIgnoreCase)
                || query.Contains("delete", StringComparison.OrdinalIgnoreCase);

            if (key.Equals("DataLossGuide", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.KeepRecommended,
                    VerdictLabel = "Personal Data Safe",
                    Summary = "No — standard temp caches (User Temp, Windows Temp, Windows Update Cache, Thumbnail/Icon caches, and Browser Disk Caches) do not delete personal documents, bookmarks, or saved passwords.",
                    Evidence = new List<string>
                    {
                        "Safe caches: User Temp, Windows Temp, SoftwareDistribution\\Download, WER/Crash dumps, Browser disk cache.",
                        "Review first: Recycle Bin, Downloads, or browser cookies/session folders if listed."
                    },
                    Recommendation = "Check the specific rows you want analyzed after running Scan, and avoid checking Downloads or Recycle Bin unless the user confirmed.",
                    SourceReference = "Temp File Cleaner Advisor"
                };
            }

            if (key.Equals("WindowsUpdateCache", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.SafeToDisable,
                    VerdictLabel = "Safe to Clear",
                    Summary = asksDataLoss
                        ? "No — clearing Windows Update Cache (SoftwareDistribution\\Download) does not affect installed updates, personal files, or logins."
                        : "Stores downloaded Windows Update installer payloads that have already been installed or staged. Safe to clear to reclaim disk space or fix stuck updates.",
                    Evidence = new List<string>
                    {
                        "Location: C:\\Windows\\SoftwareDistribution\\Download",
                        "Installed updates remain intact; Windows re-downloads any pending updates automatically."
                    },
                    Recommendation = "Safe to check and clear, especially if Windows Update is failing or disk space is low.",
                    SourceReference = "Temp File Cleaner Advisor"
                };
            }

            if (key.Equals("ProtectedGuide", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.Essential,
                    VerdictLabel = "Protected — Skipped",
                    Summary = "Protected means CDE flagged that folder as system-critical, active-installer, or safety-protected and will automatically skip it during Clean Selected even if checked.",
                    Evidence = new List<string>
                    {
                        "Protects OS directories, active Windows setup/rollback files, and critical runtime folders."
                    },
                    Recommendation = "Leave Protected folders alone — they are excluded for system safety.",
                    SourceReference = "Temp File Cleaner Advisor"
                };
            }

            if (key.Equals("NoSelectionGuide", StringComparison.OrdinalIgnoreCase))
            {
                var totalScanned = GetMeta(item, "TotalScanned", "0");
                return new AssistantResponseCard
                {
                    Title = "No Locations Checked",
                    Verdict = AssistantVerdict.KeepRecommended,
                    VerdictLabel = "Select Rows",
                    Summary = totalScanned == "0"
                        ? "Click Scan first to discover temporary file locations, then check one or more rows to analyze them."
                        : $"{totalScanned} temp locations were scanned, but none are checked yet. Check one or more locations and ask again to inspect them.",
                    Recommendation = "Check the temp folders you want to review (or ask about a specific folder by name).",
                    SourceReference = "Temp File Cleaner Advisor"
                };
            }

            var category = GetMeta(item, "Category", "Temp");
            var path = GetMeta(item, "Path");
            var userAccount = GetMeta(item, "UserAccount");
            var fileCount = GetMeta(item, "FileCount", "0");
            var size = GetMeta(item, "Size", "0 B");
            var isProtected = GetMeta(item, "IsProtected").Equals("Yes", StringComparison.OrdinalIgnoreCase);
            var protectionReason = GetMeta(item, "ProtectionReason");

            var evidence = new List<string>
            {
                $"Category: {category} | Files: {fileCount} | Size: {size}"
            };
            if (!string.IsNullOrWhiteSpace(userAccount))
                evidence.Add($"Profile: {userAccount}");
            if (!string.IsNullOrWhiteSpace(path))
                evidence.Add(path.Length > 180 ? $"Path: {path.Substring(0, 177).TrimEnd()}..." : $"Path: {path}");

            if (isProtected)
            {
                if (!string.IsNullOrWhiteSpace(protectionReason))
                    evidence.Add($"Protection: {protectionReason}");

                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.Essential,
                    VerdictLabel = "Protected — Skipped",
                    Summary = asksDataLoss
                        ? "No — CDE marks this folder as Protected and automatically skips it during cleanup."
                        : "This location is marked Protected by CDE and will not be deleted during Clean Selected.",
                    Evidence = evidence,
                    Recommendation = "Leave alone — protected for OS or active-installer safety.",
                    SourceReference = "Temp File Cleaner Advisor"
                };
            }

            var combined = $"{category} {path}";
            bool isUserFilesRisk = combined.Contains("Download", StringComparison.OrdinalIgnoreCase) && !combined.Contains("SoftwareDistribution", StringComparison.OrdinalIgnoreCase)
                || combined.Contains("Recycle", StringComparison.OrdinalIgnoreCase)
                || combined.Contains("Cookie", StringComparison.OrdinalIgnoreCase)
                || combined.Contains("Session", StringComparison.OrdinalIgnoreCase);

            if (isUserFilesRisk)
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.Caution,
                    VerdictLabel = "Review Before Clearing",
                    Summary = asksDataLoss
                        ? "Possibly — this location can contain user-downloaded files, recycled items, or browser session/cookie data that cannot be recovered once purged."
                        : "May contain user downloads, Recycle Bin items, or saved browser session/cookie data rather than pure temp files.",
                    Evidence = evidence,
                    Recommendation = "Confirm with the user (or inspect the folder first) before clearing.",
                    SourceReference = "Temp File Cleaner Advisor"
                };
            }

            return new AssistantResponseCard
            {
                Title = item.Title,
                Verdict = AssistantVerdict.SafeToDisable,
                VerdictLabel = "Safe to Clear",
                Summary = asksDataLoss
                    ? "No — clearing this cache/temp folder does not delete personal documents, bookmarks, or saved passwords."
                    : $"Safe temporary/cache location ({category}). Windows and apps recreate needed cache files automatically.",
                Evidence = evidence,
                Recommendation = "Safe to check and clear to reclaim disk space.",
                SourceReference = "Temp File Cleaner Advisor"
            };
        }

        public AssistantResponseCard EvaluateChuResult(AssistantContextItem item, string? userQuery = null)
        {
            var key = GetMeta(item, "Key");

            if (key.Equals("AllPassed", StringComparison.OrdinalIgnoreCase))
            {
                var total = GetMeta(item, "TotalCount", "0");
                var pass = GetMeta(item, "PassCount", total);
                return new AssistantResponseCard
                {
                    Title = "All CHU Tests Passed",
                    Verdict = AssistantVerdict.KeepRecommended,
                    VerdictLabel = "All Passed",
                    Summary = $"No — all {total} loaded CHU pre-boot hardware tests passed ({pass} PASS, 0 failures or warnings).",
                    Evidence = new List<string>
                    {
                        $"Total hardware tests loaded: {total}",
                        "Failures: 0 | Warnings: 0"
                    },
                    Recommendation = "Pre-boot hardware checks look healthy. Focus troubleshooting on Windows OS, drivers, or software if issues remain.",
                    SourceReference = "CHU Results Advisor"
                };
            }

            if (key.Equals("NoData", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = "No CHU Results Loaded",
                    Verdict = AssistantVerdict.KeepRecommended,
                    VerdictLabel = "No Data",
                    Summary = "No CHU pre-boot result JSON files were found on the CDEDATA partition yet.",
                    Evidence = new List<string>
                    {
                        "CHU saves results to \\EFI\\CoreDiag\\Results\\ on CDEDATA."
                    },
                    Recommendation = "Boot from the CDE USB drive via rEFInd, run Core Hardware Utility (CHU), then return here and click Refresh.",
                    SourceReference = "CHU Results Advisor"
                };
            }

            if (key.Equals("StatusGuide", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.KeepRecommended,
                    VerdictLabel = "Status Guide",
                    Summary = "PASS means the test completed with 0 errors. WARN indicates a non-fatal threshold or thermal/fan warning. ABORTED/SKIP means the test was interrupted or not applicable. FAIL indicates a hard hardware error.",
                    Evidence = new List<string>
                    {
                        "FAIL (Red): Confirmed hardware error (e.g., bad RAM sector or storage read failure).",
                        "WARN (Amber): Non-fatal threshold/cooling warning or partial pass.",
                        "ABORTED / SKIP (Gray): User-cancelled or unsupported test."
                    },
                    Recommendation = "Back up data immediately on any RAM or storage FAIL before replacing hardware; inspect cooling/fans on thermal WARN.",
                    SourceReference = "CHU Results Advisor"
                };
            }

            if (key.Equals("HowToRun", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.KeepRecommended,
                    VerdictLabel = "Pre-Boot Guide",
                    Summary = "CHU runs bare-metal before Windows boots so it can test full system memory and storage without OS locks.",
                    Evidence = new List<string>
                    {
                        "1. Boot the PC from the CDE USB drive.",
                        "2. Select Core Hardware Utility (CHU) from the rEFInd boot menu.",
                        "3. Run CPU/Memory/Storage tests — results auto-save to CDEDATA.",
                        "4. Boot back into Windows/WinPE and click Refresh here."
                    },
                    Recommendation = "Use CHU whenever Windows Diag & Repair reports partial memory coverage or intermittent faults.",
                    SourceReference = "CHU Results Advisor"
                };
            }

            var category = GetMeta(item, "Category", "Hardware");
            var status = GetMeta(item, "Status", "PASS").ToUpperInvariant();
            var errorsStr = GetMeta(item, "Errors", "0");
            int.TryParse(errorsStr, out var errors);
            var details = GetMeta(item, "Details");
            bool asksWorryOrImpact = IsWorryQuestion(userQuery) || IsImpactQuestion(userQuery);
            string testDesc = DescribeHardwareTest(item.Title, category);

            bool isFail = status == "FAIL" || errors > 0;
            bool isWarn = status == "WARN" || status == "ABORTED";
            bool isSkip = status == "SKIP";

            var verdict = isFail
                ? AssistantVerdict.Suspicious
                : (isWarn || isSkip ? AssistantVerdict.Caution : AssistantVerdict.KeepRecommended);

            var verdictLabel = isFail
                ? "FAIL — Hardware Fault"
                : (status == "WARN" ? "Warning" : (status == "ABORTED" ? "Aborted" : (isSkip ? "Skipped / N/A" : "Passed")));

            string summary;
            if (isFail)
            {
                summary = asksWorryOrImpact
                    ? $"Yes — this pre-boot {category} test failed with {errors} error(s). {testDesc} Back up important data immediately."
                    : $"Hardware fault detected ({errors} error(s)): {testDesc}";
            }
            else if (isWarn)
            {
                summary = asksWorryOrImpact
                    ? $"Mild concern — this pre-boot {category} test reported {status}. {testDesc}"
                    : $"{status}: {testDesc}";
            }
            else if (isSkip)
            {
                summary = asksWorryOrImpact
                    ? $"No fault reported — this {category} test was skipped (N/A on this hardware or configuration). {testDesc}"
                    : $"Skipped / N/A: {testDesc}";
            }
            else
            {
                summary = asksWorryOrImpact
                    ? $"No — this pre-boot {category} test passed with 0 errors. {testDesc}"
                    : $"Passed (0 errors): {testDesc}";
            }

            var evidence = new List<string>
            {
                $"Category: {category} | Status: {status} | Errors: {errors}"
            };
            if (!string.IsNullOrWhiteSpace(details))
                evidence.Add(details.Length > 180 ? $"Details: {details.Substring(0, 177).TrimEnd()}..." : $"Details: {details}");

            bool isMemoryOrStorage = category.Contains("Memory", StringComparison.OrdinalIgnoreCase)
                || category.Contains("RAM", StringComparison.OrdinalIgnoreCase)
                || category.Contains("Storage", StringComparison.OrdinalIgnoreCase)
                || category.Contains("Disk", StringComparison.OrdinalIgnoreCase)
                || category.Contains("NVMe", StringComparison.OrdinalIgnoreCase);

            bool isThermalOrCooling = category.Contains("Thermal", StringComparison.OrdinalIgnoreCase)
                || category.Contains("Fan", StringComparison.OrdinalIgnoreCase)
                || category.Contains("CPU", StringComparison.OrdinalIgnoreCase)
                || details.Contains("temp", StringComparison.OrdinalIgnoreCase);

            string rec;
            if (isFail)
            {
                rec = isMemoryOrStorage
                    ? "Immediate data backup recommended, then reseat/test individual RAM sticks or replace the failing storage/memory hardware."
                    : "Verify cooling, power delivery, and BIOS settings, then re-test or replace the failing component.";
            }
            else if (isWarn)
            {
                rec = isThermalOrCooling
                    ? "Inspect cooling fans, heatsinks, and thermal paste; re-run after clearing dust or improving airflow."
                    : "Re-run this test in CHU to confirm whether the warning is reproducible.";
            }
            else
            {
                rec = "No action needed.";
            }

            return new AssistantResponseCard
            {
                Title = item.Title,
                Verdict = verdict,
                VerdictLabel = verdictLabel,
                Summary = summary,
                Evidence = evidence,
                Recommendation = rec,
                SourceReference = "CHU Results Advisor"
            };
        }

        public AssistantResponseCard EvaluateStorageFinding(AssistantContextItem item, string? userQuery = null)
        {
            var key = GetMeta(item, "Key");
            var hasSnapshot = GetMeta(item, "HasSnapshot", "No");

            if (key.Equals("DataSafetyGuide", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.Caution,
                    VerdictLabel = "Read-Only vs. Write",
                    Summary = "Inspecting a drive is 100% read-only and will never erase data. Guided repairs only patch targeted partition or boot-sector metadata (not user file clusters), but you should ALWAYS capture a raw metadata snapshot or disk image before writing to disk.",
                    Evidence = new List<string>
                    {
                        "Inspect Disk / Scan $MFT / Snapshots: Strictly read-only handles.",
                        $"Raw metadata snapshot captured this session: {hasSnapshot}",
                        "In-place repair writes only verified GPT/MBR/VBR sectors after confirmation."
                    },
                    Recommendation = hasSnapshot.Equals("Yes", StringComparison.OrdinalIgnoreCase)
                        ? "Snapshot is captured. Still back up critical user files (via File Extraction or Disk Imaging) before applying any write repair."
                        : "Capture a binary Raw Metadata Snapshot (and/or create a .img backup) before applying any guided write repair.",
                    SourceReference = "Storage Recovery Advisor"
                };
            }

            if (key.Equals("SnapshotGuide", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.KeepRecommended,
                    VerdictLabel = "Safety First",
                    Summary = "A binary Raw Metadata Snapshot saves an exact copy of the drive's original MBR, Primary/Backup GPT headers, and NTFS VBR sectors before any repair writes to disk.",
                    Evidence = new List<string>
                    {
                        $"Snapshot captured this session: {hasSnapshot}",
                        "Read-only operation: does not modify the source drive."
                    },
                    Recommendation = "Always capture a metadata snapshot first so you have an exact forensic/rollback record of the original partition layout.",
                    SourceReference = "Storage Recovery Advisor"
                };
            }

            if (key.Equals("StructureGuide", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.KeepRecommended,
                    VerdictLabel = "Partition & FS Guide",
                    Summary = "GPT stores Primary partition tables at the start of the disk and a redundant Backup GPT at the end. MBR is the legacy 4-entry table (or Protective MBR on GPT disks). NTFS VBR is the partition's Volume Boot Record (with a Backup VBR at the end of the volume), and $MFT is the NTFS Master File Table indexing every file.",
                    Evidence = new List<string>
                    {
                        "Damaged Primary GPT + Intact Backup GPT -> can often be restored safely after snapshot.",
                        "Damaged NTFS VBR + Intact Backup VBR -> boot sector can be restored without touching file data.",
                        "Damaged $MFT -> use File Extraction / $MFT scan to recover files before formatting."
                    },
                    Recommendation = "Capture a read-only metadata snapshot first, then review the Proposed Repairs tab to see exact byte-level patches.",
                    SourceReference = "Storage Recovery Advisor"
                };
            }

            if (key.Equals("FindingsSummary", StringComparison.OrdinalIgnoreCase))
            {
                var verdictText = GetMeta(item, "OverallVerdict", "Ready");
                var count = GetMeta(item, "FindingsCount", "0");
                return new AssistantResponseCard
                {
                    Title = "Storage Findings Summary",
                    Verdict = AssistantVerdict.KeepRecommended,
                    VerdictLabel = verdictText,
                    Summary = count == "0"
                        ? "No disk or image has been inspected yet. Select a target drive or .img file and click Inspect Disk (Read-Only)."
                        : $"No critical or warning findings flagged across {count} inspection items (Overall verdict: {verdictText}).",
                    Evidence = new List<string>
                    {
                        $"Overall verdict: {verdictText}",
                        $"Total findings: {count} | Snapshot captured: {hasSnapshot}"
                    },
                    Recommendation = count == "0"
                        ? "Run Inspect Disk (Read-Only) first — it never opens a writable handle."
                        : "If the drive still shows as RAW in Windows, check File Extraction / $MFT scan.",
                    SourceReference = "Storage Recovery Advisor"
                };
            }

            var category = GetMeta(item, "Category", "Storage");
            var status = GetMeta(item, "Status", "Info");
            var severity = GetMeta(item, "Severity", "Info");
            var classification = GetMeta(item, "Classification");
            var offset = GetMeta(item, "Offset");
            var evidenceText = GetMeta(item, "Evidence");
            var findingRec = GetMeta(item, "Recommendation");

            bool isCritical = severity.Contains("Critical", StringComparison.OrdinalIgnoreCase)
                || severity.Contains("Error", StringComparison.OrdinalIgnoreCase)
                || severity.Contains("Fail", StringComparison.OrdinalIgnoreCase)
                || status.Contains("Damaged", StringComparison.OrdinalIgnoreCase)
                || status.Contains("Corrupt", StringComparison.OrdinalIgnoreCase);

            bool isWarn = !isCritical && (severity.Contains("Warn", StringComparison.OrdinalIgnoreCase)
                || status.Contains("Mismatch", StringComparison.OrdinalIgnoreCase)
                || status.Contains("Degraded", StringComparison.OrdinalIgnoreCase));

            var cardVerdict = isCritical
                ? AssistantVerdict.Suspicious
                : (isWarn ? AssistantVerdict.Caution : AssistantVerdict.KeepRecommended);

            var cardLabel = isCritical
                ? "Critical Finding"
                : (isWarn ? "Warning" : "Healthy / Info");

            var evidence = new List<string>
            {
                $"Category: {category} | Status: {status} | Severity: {severity}"
            };
            if (!string.IsNullOrWhiteSpace(classification))
                evidence.Add($"Classification: {classification}");
            if (!string.IsNullOrWhiteSpace(offset))
                evidence.Add($"Offset: {offset}");
            if (!string.IsNullOrWhiteSpace(evidenceText))
                evidence.Add(evidenceText.Length > 180 ? $"Evidence: {evidenceText.Substring(0, 177).TrimEnd()}..." : $"Evidence: {evidenceText}");

            string summary = !string.IsNullOrWhiteSpace(evidenceText)
                ? evidenceText
                : $"{category} finding: {status}.";

            string rec = !string.IsNullOrWhiteSpace(findingRec)
                ? $"{findingRec} Always capture a read-only Raw Metadata Snapshot (or disk image) before writing any repair."
                : "Capture a read-only Raw Metadata Snapshot (or disk image) before applying any write repair.";

            return new AssistantResponseCard
            {
                Title = item.Title,
                Verdict = cardVerdict,
                VerdictLabel = cardLabel,
                Summary = summary,
                Evidence = evidence,
                Recommendation = rec,
                SourceReference = "Storage Recovery Advisor"
            };
        }

        public AssistantResponseCard EvaluateFileItem(AssistantContextItem item, string? userQuery = null)
        {
            var key = GetMeta(item, "Key");

            if (key.Equals("ProtectedPathsGuide", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.Essential,
                    VerdictLabel = "Never Delete",
                    Summary = "Never delete C:\\Windows\\ (including System32, SysWOW64, SystemApps, WinSxS), C:\\Program Files\\, EFI/Boot files (bootmgr, BCD, \\EFI\\), pagefile/hiberfil, or user profile roots (C:\\Users\\<name>).",
                    Evidence = new List<string>
                    {
                        "Deleting \\Windows\\ or \\Boot\\BCD\\ will prevent Windows from booting.",
                        "Deleting \\Users\\<name> removes Desktop, Documents, AppData, and profile settings."
                    },
                    Recommendation = "Use Temp File Cleaner for safe OS cache cleanup, or check specific files in File Manager to inspect them individually.",
                    SourceReference = "File Manager Advisor"
                };
            }

            if (key.Equals("SuspiciousFileGuide", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.Caution,
                    VerdictLabel = "Threat Triage",
                    Summary = "Unsigned executables (.exe, .dll) or scripts (.ps1, .bat, .vbs, .hta, .js) sitting directly in Temp, AppData, ProgramData, or Users\\Public are common malware/persistence droppers.",
                    Evidence = new List<string>
                    {
                        "Safe temp files: .tmp, .log, .dmp, .cache inside Temp/Logs.",
                        "Suspicious: random-named .exe/.ps1/.vbs/.hta with missing publisher metadata."
                    },
                    Recommendation = "Check suspicious files and ask Assistant to inspect them, or run CST Scan (Malware Cleanup) to quarantine safely.",
                    SourceReference = "File Manager Advisor"
                };
            }

            if (key.Equals("SplitViewGuide", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.KeepRecommended,
                    VerdictLabel = "Dual-Pane Mode",
                    Summary = "Split View opens a second independent folder browser below the main pane so you can copy, move, or compare files between two drives (such as an offline OS drive and a USB backup drive).",
                    Evidence = new List<string>
                    {
                        "Click Split View in the bottom bar to toggle the second pane."
                    },
                    Recommendation = "Use Split View when backing up user folders to an external drive in WinPE or comparing directories.",
                    SourceReference = "File Manager Advisor"
                };
            }

            if (key.Equals("NoSelectionGuide", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = "No Files or Folders Checked",
                    Verdict = AssistantVerdict.KeepRecommended,
                    VerdictLabel = "Select Rows",
                    Summary = "Check one or more checkboxes in the File Manager list, then ask again to check whether those specific files or folders are safe to delete.",
                    Recommendation = "Use the checkbox column on any file or folder row, or ask about a specific path/folder.",
                    SourceReference = "File Manager Advisor"
                };
            }

            var fullPath = GetMeta(item, "Path");
            var isDirectory = GetMeta(item, "IsDirectory").Equals("Yes", StringComparison.OrdinalIgnoreCase);
            var type = GetMeta(item, "Type", isDirectory ? "Folder" : "File");
            var size = GetMeta(item, "Size");
            var modified = GetMeta(item, "Modified");
            var ext = GetMeta(item, "Extension");
            if (string.IsNullOrWhiteSpace(ext) && !isDirectory && !string.IsNullOrWhiteSpace(fullPath))
                ext = Path.GetExtension(fullPath);

            var evidence = new List<string>
            {
                $"Type: {type}" + (string.IsNullOrWhiteSpace(size) ? "" : $" | Size: {size}")
            };
            if (!string.IsNullOrWhiteSpace(modified))
                evidence.Add($"Modified: {modified}");
            if (!string.IsNullOrWhiteSpace(fullPath))
                evidence.Add(fullPath.Length > 180 ? $"Path: {fullPath.Substring(0, 177).TrimEnd()}..." : $"Path: {fullPath}");

            // 0. Special Windows drive-level folders ($RECYCLE.BIN, System Volume Information, Recovery, Windows.old)
            if (item.Title.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase)
                || fullPath.Contains(@"\$RECYCLE.BIN\", StringComparison.OrdinalIgnoreCase)
                || fullPath.EndsWith(@"\$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase))
            {
                var binPath = !string.IsNullOrWhiteSpace(fullPath) ? fullPath : @"<drive>\$RECYCLE.BIN";
                evidence.Add($"Access in CDE: Double-click {binPath} in File Manager and open the user SID folder (S-1-5-21-...).");
                evidence.Add($"Access in Windows: Open Desktop Recycle Bin, or enable 'Show hidden files' + uncheck 'Hide protected OS files' in Explorer to open {binPath}.");
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.Caution,
                    VerdictLabel = "Review Before Deleting",
                    Summary = "Hidden Windows Recycle Bin folder for this drive. Deleting it permanently purges all recycled items on this drive (Windows will recreate an empty $RECYCLE.BIN automatically).",
                    Evidence = evidence,
                    Recommendation = "Inspect its contents first using the steps above and confirm the user doesn't need any recycled files before deleting.",
                    SourceReference = "File Manager Advisor"
                };
            }

            if (item.Title.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase)
                || fullPath.Contains(@"\System Volume Information\", StringComparison.OrdinalIgnoreCase)
                || fullPath.EndsWith(@"\System Volume Information", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.Essential,
                    VerdictLabel = "Do Not Delete",
                    Summary = "No — do not delete System Volume Information. It is a protected Windows folder storing System Restore points, Volume Shadow Copies (VSS), and drive indexing/tracking metadata.",
                    Evidence = evidence,
                    Recommendation = "Leave untouched — deleting it destroys restore points and shadow copies.",
                    SourceReference = "File Manager Advisor"
                };
            }

            if (item.Title.Equals("Recovery", StringComparison.OrdinalIgnoreCase)
                || fullPath.EndsWith(@"\Recovery", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.Essential,
                    VerdictLabel = "Do Not Delete",
                    Summary = "No — do not delete the Recovery folder. It stores the Windows Recovery Environment (WinRE) image (Winre.wim) used for Startup Repair and reset tools.",
                    Evidence = evidence,
                    Recommendation = "Leave untouched so Windows recovery options remain functional.",
                    SourceReference = "File Manager Advisor"
                };
            }

            if (item.Title.Equals("Windows.old", StringComparison.OrdinalIgnoreCase)
                || fullPath.EndsWith(@"\Windows.old", StringComparison.OrdinalIgnoreCase)
                || fullPath.Contains(@"\Windows.old\", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.Caution,
                    VerdictLabel = "Review Before Deleting",
                    Summary = "Contains the previous Windows installation saved after a feature upgrade or in-place reinstall. Safe to remove to reclaim space only if you no longer need to roll back or recover old profile files.",
                    Evidence = evidence,
                    Recommendation = "Check Users inside Windows.old for any missing documents first, then remove via Windows Disk Cleanup or File Manager if not needed.",
                    SourceReference = "File Manager Advisor"
                };
            }

            // 1. Strict OS, Boot, and User Profile Root Protection
            bool isProtectedSystemPath =
                fullPath.Contains(@"\Windows\", StringComparison.OrdinalIgnoreCase)
                || fullPath.EndsWith(@"\Windows", StringComparison.OrdinalIgnoreCase)
                || fullPath.Contains(@"\Program Files\", StringComparison.OrdinalIgnoreCase)
                || fullPath.EndsWith(@"\Program Files", StringComparison.OrdinalIgnoreCase)
                || fullPath.Contains(@"\Program Files (x86)\", StringComparison.OrdinalIgnoreCase)
                || fullPath.EndsWith(@"\Program Files (x86)", StringComparison.OrdinalIgnoreCase)
                || fullPath.Contains(@"\EFI\", StringComparison.OrdinalIgnoreCase)
                || fullPath.Contains(@"\Boot\", StringComparison.OrdinalIgnoreCase)
                || item.Title.Equals("bootmgr", StringComparison.OrdinalIgnoreCase)
                || item.Title.Equals("BCD", StringComparison.OrdinalIgnoreCase)
                || item.Title.Equals("pagefile.sys", StringComparison.OrdinalIgnoreCase)
                || item.Title.Equals("hiberfil.sys", StringComparison.OrdinalIgnoreCase)
                || item.Title.Equals("swapfile.sys", StringComparison.OrdinalIgnoreCase);

            // Check for user profile root (e.g., C:\Users\Alice)
            bool isUserProfileRoot = false;
            if (!isProtectedSystemPath && !string.IsNullOrWhiteSpace(fullPath))
            {
                var trimmed = fullPath.TrimEnd('\\');
                var usersIdx = trimmed.IndexOf(@"\Users\", StringComparison.OrdinalIgnoreCase);
                if (usersIdx >= 0)
                {
                    var afterUsers = trimmed.Substring(usersIdx + @"\Users\".Length);
                    if (!string.IsNullOrWhiteSpace(afterUsers) && !afterUsers.Contains('\\'))
                        isUserProfileRoot = true;
                }
            }

            if (isProtectedSystemPath || isUserProfileRoot)
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.Essential,
                    VerdictLabel = "Do Not Delete",
                    Summary = isUserProfileRoot
                        ? "No — do not delete a Windows user profile root folder. It contains Desktop, Documents, AppData, and account configuration."
                        : "No — do not delete this protected Windows OS, Program Files, or boot path. Removing it can break Windows or prevent the PC from booting.",
                    Evidence = evidence,
                    Recommendation = "Leave protected OS, boot, and profile root paths untouched.",
                    SourceReference = "File Manager Advisor"
                };
            }

            // 2. Suspicious executables/scripts in Temp / AppData / ProgramData / Public
            bool inUserWritableStaging =
                fullPath.Contains(@"\Temp\", StringComparison.OrdinalIgnoreCase)
                || fullPath.Contains(@"\AppData\", StringComparison.OrdinalIgnoreCase)
                || fullPath.Contains(@"\ProgramData\", StringComparison.OrdinalIgnoreCase)
                || fullPath.Contains(@"\Users\Public\", StringComparison.OrdinalIgnoreCase);

            bool isExecutableOrScript = !isDirectory && (
                ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".dll", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".bat", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".ps1", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".vbs", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".js", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".scr", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".msi", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".hta", StringComparison.OrdinalIgnoreCase));

            if (inUserWritableStaging && isExecutableOrScript)
            {
                string? publisherInfo = null;
                if (File.Exists(fullPath))
                {
                    try
                    {
                        var info = FileVersionInfo.GetVersionInfo(fullPath);
                        var company = info.CompanyName?.Trim();
                        var desc = info.FileDescription?.Trim();
                        if (!string.IsNullOrWhiteSpace(company) && !string.IsNullOrWhiteSpace(desc))
                            publisherInfo = $"{company} — {desc}";
                        else if (!string.IsNullOrWhiteSpace(company))
                            publisherInfo = company;
                        else if (!string.IsNullOrWhiteSpace(desc))
                            publisherInfo = desc;
                    }
                    catch
                    {
                        // Ignore inaccessible file metadata.
                    }
                }

                if (!string.IsNullOrWhiteSpace(publisherInfo))
                    evidence.Insert(0, $"File metadata: {publisherInfo}");
                else
                    evidence.Insert(0, "File metadata: No publisher/version info");

                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.Suspicious,
                    VerdictLabel = "Review / Suspicious",
                    Summary = $"Executable or script ({ext}) located inside a user-writable staging folder. Legitimate installers sometimes unpack here, but malware droppers and persistence scripts also hide here.",
                    Evidence = evidence,
                    Recommendation = "Do not run it. Scan with Malware Cleanup / CST (which quarantines safely) before deleting if you do not recognize it.",
                    SourceReference = "File Manager Advisor"
                };
            }

            // 3. Safe temp subfolders and temp/log/cache files
            if (isDirectory && fullPath.Contains(@"\Temp\", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.SafeToDisable,
                    VerdictLabel = "Safe to Delete",
                    Summary = size == "0 B"
                        ? "Empty temporary staging folder inside Temp (commonly left behind by Windows, .NET, or installers). Safe to delete."
                        : "Temporary staging folder inside Temp. Safe to delete if not currently locked by a running installer or app.",
                    Evidence = evidence,
                    Recommendation = "Safe to delete (or use Temp File Cleaner for bulk cleanup); Windows will skip any folder currently in use.",
                    SourceReference = "File Manager Advisor"
                };
            }

            bool isTempLogCacheExt = !isDirectory && (
                ext.Equals(".tmp", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".log", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".bak", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".old", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".dmp", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".cache", StringComparison.OrdinalIgnoreCase));

            bool inTempOrLogFolder =
                fullPath.Contains(@"\Temp\", StringComparison.OrdinalIgnoreCase)
                || fullPath.Contains(@"\Logs\", StringComparison.OrdinalIgnoreCase)
                || fullPath.Contains(@"\Cache\", StringComparison.OrdinalIgnoreCase);

            if (isTempLogCacheExt && inTempOrLogFolder)
            {
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.SafeToDisable,
                    VerdictLabel = "Safe to Delete",
                    Summary = $"Temporary/log file ({ext}) in a temp or cache directory. Safe to delete if not currently locked by an active app.",
                    Evidence = evidence,
                    Recommendation = "Safe to delete to free up space (or use Temp File Cleaner for bulk cleanup).",
                    SourceReference = "File Manager Advisor"
                };
            }

            return new AssistantResponseCard
            {
                Title = item.Title,
                Verdict = AssistantVerdict.Caution,
                VerdictLabel = "Verify Before Deleting",
                Summary = isDirectory
                    ? "User or application folder. File Manager deletion can be permanent depending on drive/WinPE state."
                    : "User or application file. Verify whether it is needed before deleting.",
                Evidence = evidence,
                Recommendation = "Confirm with the user or copy/back up to another drive in Split View before deleting.",
                SourceReference = "File Manager Advisor"
            };
        }

        internal static string DescribeHardwareTest(string testName, string category)
        {
            var n = testName ?? string.Empty;

            // CPU tests
            if (n.Contains("MMX", StringComparison.OrdinalIgnoreCase))
                return "Tests CPU MMX (multimedia/SIMD) integer vector instructions and registers for calculation accuracy.";
            if (n.Contains("SSE", StringComparison.OrdinalIgnoreCase) || n.Contains("AVX", StringComparison.OrdinalIgnoreCase))
                return "Tests CPU SIMD floating-point and vector instruction extensions (SSE/AVX) for math and data-parallel accuracy.";
            if (n.Contains("Cache", StringComparison.OrdinalIgnoreCase))
                return "Tests CPU on-die L2/L3 cache read/write integrity and data retention.";
            if (n.Contains("Math Register", StringComparison.OrdinalIgnoreCase) || n.Contains("Register", StringComparison.OrdinalIgnoreCase))
                return "Tests general-purpose and arithmetic CPU registers to catch stuck bits or instruction-decode errors.";
            if (n.Contains("Floating Point", StringComparison.OrdinalIgnoreCase) || n.Contains("FPU", StringComparison.OrdinalIgnoreCase))
                return "Tests the CPU Floating-Point Unit (FPU) with precision arithmetic operations.";
            if (n.Contains("Prime", StringComparison.OrdinalIgnoreCase))
                return "Exercises integer arithmetic, division, and branch logic by computing prime numbers under load.";
            if (n.Contains("Timed Stress", StringComparison.OrdinalIgnoreCase) || n.Contains("Stress", StringComparison.OrdinalIgnoreCase))
                return "Runs sustained multi-core CPU load to expose thermal throttling, voltage instability, or crashes under heat.";

            // Memory tests
            if (n.Contains("Address", StringComparison.OrdinalIgnoreCase))
                return "Verifies that every RAM address line maps to a unique physical location without address aliasing.";
            if (n.Contains("Checkerboard", StringComparison.OrdinalIgnoreCase))
                return "Writes alternating 0x55/0xAA bit patterns across RAM to detect adjacent memory-cell interference.";
            if (n.Contains("Bit High", StringComparison.OrdinalIgnoreCase) || n.Contains("Bit Low", StringComparison.OrdinalIgnoreCase))
                return "Writes all-1s or all-0s across memory to detect stuck-high or stuck-low RAM cells.";
            if (n.Contains("Modulo", StringComparison.OrdinalIgnoreCase))
                return "Writes patterns at strided offsets to catch memory-cell coupling faults that CPU caching can hide.";
            if (n.Contains("Moving Inversion", StringComparison.OrdinalIgnoreCase))
                return "Writes and inverts bit patterns forward and backward through RAM to expose timing and refresh faults.";
            if (n.Contains("Nibble Move", StringComparison.OrdinalIgnoreCase))
                return "Verifies 4-bit nibble transfers across memory data lines.";
            if (n.Contains("Walking Ones", StringComparison.OrdinalIgnoreCase) || n.Contains("Walking Zeros", StringComparison.OrdinalIgnoreCase))
                return "Shifts a single 1 or 0 bit across each memory word to catch shorted or bridged data lines.";
            if (n.Contains("Auxiliary Pattern", StringComparison.OrdinalIgnoreCase) || n.Contains("Random", StringComparison.OrdinalIgnoreCase))
                return "Exercises varied/pseudo-random bit patterns across system memory to catch pattern-sensitive faults.";

            // Storage tests
            if (n.Contains("SMART", StringComparison.OrdinalIgnoreCase) || n.Contains("S.M.A.R.T", StringComparison.OrdinalIgnoreCase))
                return "Reads drive controller S.M.A.R.T. health telemetry (reallocated sectors, wear, temperature, and error counters).";
            if (n.Contains("Seek", StringComparison.OrdinalIgnoreCase))
                return "Tests storage read/seek latency and head/controller responsiveness across the drive.";
            if (n.Contains("Read", StringComparison.OrdinalIgnoreCase) || n.Contains("Surface", StringComparison.OrdinalIgnoreCase) || n.Contains("Verify", StringComparison.OrdinalIgnoreCase))
                return "Performs non-destructive read verification across drive sectors to catch unreadable blocks or I/O errors.";
            if (n.Contains("Identify", StringComparison.OrdinalIgnoreCase) || n.Contains("Controller", StringComparison.OrdinalIgnoreCase) || n.Contains("NVMe", StringComparison.OrdinalIgnoreCase))
                return "Validates storage controller communication and drive identification.";

            return $"Runs a non-destructive {category} hardware diagnostic check.";
        }

        private static string ExplainCstDetector(string detector)
        {
            if (detector.Contains("SignerTrust", StringComparison.OrdinalIgnoreCase))
                return "unsigned or untrusted digital signature in a monitored path";
            if (detector.Contains("HashIOC", StringComparison.OrdinalIgnoreCase))
                return "known malicious file hash match";
            if (detector.Contains("Heuristic", StringComparison.OrdinalIgnoreCase))
                return "suspicious behavioral or static code pattern";
            if (detector.Contains("Persistence", StringComparison.OrdinalIgnoreCase))
                return "startup or autorun persistence mechanism";
            return "CST security rule match";
        }

        private static string DescribeSmartAttribute(string name)
        {
            if (name.Contains("Reallocated", StringComparison.OrdinalIgnoreCase))
                return "Tracks bad sectors that the drive had to remap to spare sectors. Any rising count indicates physical media wear.";
            if (name.Contains("Pending", StringComparison.OrdinalIgnoreCase))
                return "Tracks unstable sectors waiting to be remapped on the next write. Often causes freezes or read errors.";
            if (name.Contains("Uncorrectable", StringComparison.OrdinalIgnoreCase))
                return "Counts sectors that could not be recovered by ECC. Strong indicator of media degradation.";
            if (name.Contains("Media and Data Integrity", StringComparison.OrdinalIgnoreCase))
                return "NVMe counter of unrecovered data integrity errors.";
            if (name.Contains("Available Spare", StringComparison.OrdinalIgnoreCase))
                return "NVMe percentage of remaining spare blocks available for remapping.";
            if (name.Contains("Percentage Used", StringComparison.OrdinalIgnoreCase) || name.Contains("Wear", StringComparison.OrdinalIgnoreCase))
                return "Estimates SSD flash endurance consumed relative to the manufacturer's rated lifespan.";
            if (name.Contains("Temperature", StringComparison.OrdinalIgnoreCase))
                return "Current drive operating temperature; sustained temps above 60–70°C can accelerate wear or throttling.";
            if (name.Contains("Power-On", StringComparison.OrdinalIgnoreCase) || name.Contains("Power On", StringComparison.OrdinalIgnoreCase))
                return "Total cumulative hours the drive has been powered on.";
            if (name.Contains("Unsafe Shutdown", StringComparison.OrdinalIgnoreCase))
                return "Counts unexpected power losses or hard resets without a clean shutdown.";
            if (name.Contains("CRC", StringComparison.OrdinalIgnoreCase))
                return "Interface communication errors, most often caused by a loose or damaged SATA cable rather than the drive itself.";

            return "Drive health telemetry attribute reported by the storage controller.";
        }

        private static string GetMeta(AssistantContextItem item, string key, string fallback = "")
        {
            return item.Metadata.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
                ? value
                : fallback;
        }

        private static bool IsImpactQuestion(string? query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return false;

            return query.Contains("stop working", StringComparison.OrdinalIgnoreCase)
                || query.Contains("break", StringComparison.OrdinalIgnoreCase)
                || query.Contains("affect", StringComparison.OrdinalIgnoreCase)
                || query.Contains("still work", StringComparison.OrdinalIgnoreCase)
                || query.Contains("will it", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsWorryQuestion(string? query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return false;

            return query.Contains("worried", StringComparison.OrdinalIgnoreCase)
                || query.Contains("worry", StringComparison.OrdinalIgnoreCase)
                || query.Contains("bad", StringComparison.OrdinalIgnoreCase)
                || query.Contains("failing", StringComparison.OrdinalIgnoreCase)
                || query.Contains("serious", StringComparison.OrdinalIgnoreCase)
                || query.Contains("safe", StringComparison.OrdinalIgnoreCase);
        }
    }
}
