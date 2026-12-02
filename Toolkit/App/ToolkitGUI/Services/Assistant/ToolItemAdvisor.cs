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
                ["msedgewebview2"] = ("Embedded Microsoft Edge browser engine used by Windows Widgets, Teams, and desktop apps.", false, null),
                ["NVDisplay.Container"] = ("NVIDIA display driver service managing monitor output, resolution, and GPU settings.", true, null),
                ["nvcontainer"] = ("NVIDIA background container managing GPU telemetry, ShadowPlay, and driver services.", true, null),
                ["NVIDIA Overlay"] = ("NVIDIA GeForce Experience / NVIDIA App in-game overlay and screen recording.", false, "To keep it off permanently, disable NVIDIA Overlay inside the NVIDIA App settings."),
                ["CrossDeviceService"] = ("Windows Phone Link / Cross-Device sync service for mobile notifications and files.", false, "Note: Launched by svchost/COM — Windows may restart it later. To keep it off permanently, toggle off Settings → Bluetooth & devices → Mobile devices → Allow this PC to access your mobile devices."),
                ["Widgets"] = ("Windows 11 Widgets board and taskbar news/weather feed.", false, "To keep it off permanently, toggle off Settings → Personalization → Taskbar → Widgets."),
                ["OneDrive"] = ("Microsoft OneDrive cloud file synchronization client.", false, "To keep it off permanently, disable OneDrive in Startup Manager or unlink it in OneDrive Settings."),
                ["Teams"] = ("Microsoft Teams desktop communications client.", false, "To keep it off permanently, disable Microsoft Teams in Startup Manager or turn off Auto-start in Teams Settings."),
                ["dotnet"] = (".NET runtime host executing a .NET application, build tool, or background service.", false, null)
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
            "asp.net", "directx", "vulkan", "openal", "chipset", "graphics driver",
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
                return new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.KeepRecommended,
                    VerdictLabel = "KEEP RECOMMENDED",
                    Summary = knownInfo.Description,
                    Evidence = evidence,
                    Recommendation = "Windows Shell / system component — keep running unless this specific UI is frozen (Windows will usually restart it automatically if ended).",
                    SourceReference = "Process Analyzer Knowledge Base"
                };
            }

            if (isWindowsComponentDir || (publisher.Contains("Microsoft", StringComparison.OrdinalIgnoreCase)
                && signed.Equals("Yes", StringComparison.OrdinalIgnoreCase)))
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
