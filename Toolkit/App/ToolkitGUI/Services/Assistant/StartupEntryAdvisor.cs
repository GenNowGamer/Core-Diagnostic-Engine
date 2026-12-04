using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using ToolkitGUI.Models;
using ToolkitGUI.Models.Assistant;

namespace ToolkitGUI.Services.Assistant
{
    public sealed class StartupRuleDefinition
    {
        [JsonProperty("id")]
        public string Id { get; set; } = string.Empty;

        [JsonProperty("patterns")]
        public List<string> Patterns { get; set; } = new();

        [JsonProperty("verdict")]
        public string Verdict { get; set; } = "Caution";

        [JsonProperty("summary")]
        public string Summary { get; set; } = string.Empty;

        [JsonProperty("impactIfDisabled")]
        public string ImpactIfDisabled { get; set; } = string.Empty;

        [JsonProperty("recommendation")]
        public string Recommendation { get; set; } = string.Empty;
    }

    /// <summary>
    /// Deterministic rule + live heuristic advisor for Startup Manager entries and Windows services.
    /// </summary>
    public sealed class StartupEntryAdvisor
    {
        private static readonly Regex SuspiciousCommandRegex = new(
            @"(powershell.*-enc|mshta\.exe|wscript\.exe|cscript\.exe|regsvr32.*/i:|certutil.*-urlcache|bitsadmin)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private readonly List<StartupRuleDefinition> _rules;

        public StartupEntryAdvisor(string? customRulesPath = null)
        {
            _rules = LoadRules(customRulesPath);
        }

        public AssistantResponseCard EvaluateStartupEntry(StartupEntry entry, string? userQuery = null)
        {
            var evidence = new List<string>();
            AddCommonEvidence(evidence, entry.Publisher, entry.SignedDisplay, entry.IsSigned, entry.FilePath, entry.SourceGroup);

            if (!string.IsNullOrWhiteSpace(entry.AnalysisDetail))
                evidence.Add($"CDE Analysis: {entry.AnalysisDetail}");
            if (entry.IsDeviated && !string.IsNullOrWhiteSpace(entry.DeviationReason))
                evidence.Add($"Deviation: {entry.DeviationReason}");

            // 0. Known-benign Microsoft OneDrive RunOnce post-update cleanup (trips generic cmd-in-RunOnce heuristic)
            var cmdCombined = $"{entry.FilePath} {entry.OriginalData}";
            if (!entry.HasAnalysisWarning && !entry.IsDeviated
                && entry.Name.Contains("Delete Cached", StringComparison.OrdinalIgnoreCase)
                && entry.Name.Contains("Update Binary", StringComparison.OrdinalIgnoreCase)
                && cmdCombined.Contains("Microsoft OneDrive", StringComparison.OrdinalIgnoreCase)
                && cmdCombined.Contains("OneDriveSetup.exe", StringComparison.OrdinalIgnoreCase)
                && cmdCombined.Contains("cmd.exe", StringComparison.OrdinalIgnoreCase)
                && cmdCombined.Contains("del", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = entry.Name,
                    Verdict = AssistantVerdict.SafeToDisable,
                    VerdictLabel = FormatVerdict(AssistantVerdict.SafeToDisable),
                    Summary = "Legitimate Microsoft OneDrive post-update cleanup task (RunOnce). It deletes the leftover OneDriveSetup.exe installer after an update; generic cmd.exe-in-RunOnce heuristics can false-positive on it.",
                    Evidence = evidence,
                    Recommendation = "Benign — safe to leave alone (it runs once and removes itself) or disable/delete if OneDrive is not used. No malware scan needed.",
                    SourceReference = "Startup Manager Known-Benign Guard"
                };
            }

            // 1. High-priority safety / hijack flags from CDE's own live inspection
            if (entry.IsHijackSuspicious || entry.HasAnalysisWarning || entry.IsDeviated)
            {
                return new AssistantResponseCard
                {
                    Title = entry.Name,
                    Verdict = AssistantVerdict.Suspicious,
                    VerdictLabel = FormatVerdict(AssistantVerdict.Suspicious),
                    Summary = "Flagged by CDE's live hijack/deviation heuristics. This entry shows indicators commonly associated with persistence tampering or unexpected modification.",
                    Evidence = evidence,
                    Recommendation = "Inspect the target file and command line before keeping it. Disable or delete it if unrecognized, and consider running a CST/Malware scan.",
                    SourceReference = "Startup Manager Live Heuristics"
                };
            }

            if (entry.IsCritical)
            {
                return new AssistantResponseCard
                {
                    Title = entry.Name,
                    Verdict = AssistantVerdict.Essential,
                    VerdictLabel = FormatVerdict(AssistantVerdict.Essential),
                    Summary = "Marked critical by Windows/CDE for normal system operation.",
                    Evidence = evidence,
                    Recommendation = "Do not disable or delete this entry.",
                    SourceReference = "Startup Manager Critical Guard"
                };
            }

            // 2. Check curated rule database
            var rule = MatchRule(entry.Name, entry.ServiceName, entry.FilePath, entry.Publisher);
            if (rule != null)
            {
                var verdict = ParseVerdict(rule.Verdict);
                return ApplyDisabledStatusIfNeeded(new AssistantResponseCard
                {
                    Title = entry.Name,
                    Verdict = verdict,
                    VerdictLabel = FormatVerdict(verdict),
                    Summary = BuildRuleSummary(rule, verdict, userQuery),
                    Evidence = evidence,
                    Recommendation = rule.Recommendation,
                    SourceReference = $"Rule: {rule.Id}"
                }, !entry.IsEnabled);
            }

            // 3. Live heuristic fallback for unknown entries
            return ApplyDisabledStatusIfNeeded(EvaluateUnknownByHeuristics(
                title: entry.Name,
                filePath: entry.FilePath,
                commandText: $"{entry.FilePath} {entry.OriginalData}",
                isSigned: entry.IsSigned,
                signedBy: entry.SignedBy,
                signatureStatus: entry.SignatureStatus,
                riskLevel: entry.RiskLevel,
                evidence: evidence), !entry.IsEnabled);
        }

        public AssistantResponseCard EvaluateServiceEntry(ServiceEntry service, string? userQuery = null)
        {
            var title = string.IsNullOrWhiteSpace(service.DisplayName)
                ? service.ServiceName
                : $"{service.DisplayName} ({service.ServiceName})";

            var evidence = new List<string>();
            if (!string.IsNullOrWhiteSpace(service.Status))
                evidence.Add($"Status: {service.Status} | Startup: {service.StartupType}");
            AddCommonEvidence(evidence, service.Publisher, service.SignedDisplay, service.IsSigned, service.FilePath, null);

            if (!string.IsNullOrWhiteSpace(service.SuspicionSummary))
                evidence.Add($"CDE Service Check: {service.SuspicionSummary}");
            if (!string.IsNullOrWhiteSpace(service.AnalysisDetail))
                evidence.Add($"CDE Analysis: {service.AnalysisDetail}");

            if (service.IsSuspicious || service.HasAnalysisWarning)
            {
                return new AssistantResponseCard
                {
                    Title = title,
                    Verdict = AssistantVerdict.Suspicious,
                    VerdictLabel = FormatVerdict(AssistantVerdict.Suspicious),
                    Summary = "Flagged by CDE's service inspection heuristics (path, signature, or command pattern anomaly).",
                    Evidence = evidence,
                    Recommendation = "Verify the service binary before leaving it enabled. Stop and set to Disabled if unauthorized.",
                    SourceReference = "Services Live Heuristics"
                };
            }

            bool isServiceDisabled = string.Equals(service.StartupType, "Disabled", StringComparison.OrdinalIgnoreCase);

            var rule = MatchRule(service.ServiceName, service.DisplayName, service.FilePath, service.Publisher);
            if (rule != null)
            {
                var verdict = ParseVerdict(rule.Verdict);
                return ApplyDisabledStatusIfNeeded(new AssistantResponseCard
                {
                    Title = title,
                    Verdict = verdict,
                    VerdictLabel = FormatVerdict(verdict),
                    Summary = BuildRuleSummary(rule, verdict, userQuery),
                    Evidence = evidence,
                    Recommendation = rule.Recommendation,
                    SourceReference = $"Rule: {rule.Id}"
                }, isServiceDisabled);
            }

            return ApplyDisabledStatusIfNeeded(EvaluateUnknownByHeuristics(
                title: title,
                filePath: service.FilePath,
                commandText: service.FilePath,
                isSigned: service.IsSigned,
                signedBy: service.SignedBy,
                signatureStatus: service.SignatureStatus,
                riskLevel: service.RiskLevel,
                evidence: evidence), isServiceDisabled);
        }

        private static AssistantResponseCard ApplyDisabledStatusIfNeeded(AssistantResponseCard card, bool isDisabled)
        {
            if (isDisabled && card.Verdict == AssistantVerdict.SafeToDisable)
            {
                bool hasDisabledStatus = card.Evidence.Any(e =>
                    e.StartsWith("Status:", StringComparison.OrdinalIgnoreCase) &&
                    e.Contains("disabled", StringComparison.OrdinalIgnoreCase));
                if (!hasDisabledStatus)
                    card.Evidence.Insert(0, "Status: Currently disabled");

                card.VerdictLabel = "ALREADY DISABLED";
                card.Recommendation = "Already disabled — no action needed unless you want to delete the entry.";
            }

            return card;
        }

        public AssistantResponseCard? EvaluateByName(string query, string? userQuery = null)
        {
            if (string.IsNullOrWhiteSpace(query))
                return null;

            var rule = MatchRule(query, query, query, string.Empty);
            if (rule == null)
                return null;

            var verdict = ParseVerdict(rule.Verdict);
            return new AssistantResponseCard
            {
                Title = query.Trim(),
                Verdict = verdict,
                VerdictLabel = FormatVerdict(verdict),
                Summary = BuildRuleSummary(rule, verdict, userQuery ?? query),
                Evidence = new List<string> { "Matched curated startup/service knowledge base (live row not selected)." },
                Recommendation = rule.Recommendation,
                SourceReference = $"Rule: {rule.Id}"
            };
        }

        private static string BuildRuleSummary(StartupRuleDefinition rule, AssistantVerdict verdict, string? userQuery)
        {
            if (IsImpactQuestion(userQuery))
            {
                var impact = !string.IsNullOrWhiteSpace(rule.ImpactIfDisabled)
                    ? rule.ImpactIfDisabled
                    : verdict switch
                    {
                        AssistantVerdict.Essential => "Yes — disabling this core component can break Windows functionality.",
                        AssistantVerdict.KeepRecommended => "Possibly — disabling this may remove hardware/driver helper features.",
                        AssistantVerdict.SafeToDisable => "No — disabling this startup entry will not stop core functionality; the app can still be launched manually.",
                        _ => "Review the details below before disabling."
                    };
                return $"{impact} ({rule.Summary})";
            }

            return rule.Summary;
        }

        private static bool IsImpactQuestion(string? query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return false;

            return query.Contains("stop working", StringComparison.OrdinalIgnoreCase)
                || query.Contains("break", StringComparison.OrdinalIgnoreCase)
                || query.Contains("affect", StringComparison.OrdinalIgnoreCase)
                || query.Contains("still work", StringComparison.OrdinalIgnoreCase)
                || query.Contains("will it", StringComparison.OrdinalIgnoreCase)
                || query.Contains("will the", StringComparison.OrdinalIgnoreCase);
        }

        private AssistantResponseCard EvaluateUnknownByHeuristics(
            string title,
            string filePath,
            string commandText,
            bool isSigned,
            string signedBy,
            string signatureStatus,
            string riskLevel,
            List<string> evidence)
        {
            var pathLower = (filePath ?? string.Empty).ToLowerInvariant();
            bool inUserWritableDir = pathLower.Contains(@"\appdata\")
                || pathLower.Contains(@"\temp\")
                || pathLower.Contains(@"\programdata\")
                || pathLower.Contains(@"\users\public\");
            bool inSystemDir = pathLower.Contains(@"\windows\system32\")
                || pathLower.Contains(@"\windows\syswow64\");
            bool inProgramFiles = pathLower.Contains(@"\program files");
            bool hasSuspiciousCmd = SuspiciousCommandRegex.IsMatch(commandText ?? string.Empty);

            if (hasSuspiciousCmd || (!isSigned && inUserWritableDir))
            {
                return new AssistantResponseCard
                {
                    Title = title,
                    Verdict = AssistantVerdict.Suspicious,
                    VerdictLabel = FormatVerdict(AssistantVerdict.Suspicious),
                    Summary = hasSuspiciousCmd
                        ? "Uses a script/living-off-the-land command pattern frequently abused for persistence."
                        : "Unsigned executable launching from a user-writable directory (AppData/Temp/ProgramData).",
                    Evidence = evidence,
                    Recommendation = "Treat as suspicious until verified. Disable first rather than deleting if unsure, and scan with Malware Cleanup.",
                    SourceReference = "Startup Heuristic Engine"
                };
            }

            if (isSigned && (signedBy.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) || inSystemDir)
                && !signatureStatus.Equals("Unsigned", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = title,
                    Verdict = AssistantVerdict.KeepRecommended,
                    VerdictLabel = FormatVerdict(AssistantVerdict.KeepRecommended),
                    Summary = "Signed Microsoft / Windows system component in a protected directory.",
                    Evidence = evidence,
                    Recommendation = "Keep enabled unless you are specifically troubleshooting this component.",
                    SourceReference = "Startup Heuristic Engine"
                };
            }

            if (isSigned && inProgramFiles)
            {
                return new AssistantResponseCard
                {
                    Title = title,
                    Verdict = AssistantVerdict.SafeToDisable,
                    VerdictLabel = FormatVerdict(AssistantVerdict.SafeToDisable),
                    Summary = "Digitally signed third-party application installed in Program Files. Typically an updater, tray icon, or companion launcher.",
                    Evidence = evidence,
                    Recommendation = "Safe to disable if the user does not need it running at boot; disabling does not uninstall the app.",
                    SourceReference = "Startup Heuristic Engine"
                };
            }

            if (riskLevel.Equals("Warning", StringComparison.OrdinalIgnoreCase))
            {
                return new AssistantResponseCard
                {
                    Title = title,
                    Verdict = AssistantVerdict.Caution,
                    VerdictLabel = FormatVerdict(AssistantVerdict.Caution),
                    Summary = "Marked with a Warning risk level, but no specific rule matched.",
                    Evidence = evidence,
                    Recommendation = "Review the file path and publisher before keeping enabled. Disable temporarily to test if it is needed.",
                    SourceReference = "Startup Heuristic Engine"
                };
            }

            return new AssistantResponseCard
            {
                Title = title,
                Verdict = AssistantVerdict.Caution,
                VerdictLabel = FormatVerdict(AssistantVerdict.Caution),
                Summary = "Unrecognized entry without a matching rule. No immediate malware indicators were triggered, but signature/path should be reviewed.",
                Evidence = evidence,
                Recommendation = "If the user does not recognize this software, disable it (reversible) rather than deleting it immediately.",
                SourceReference = "Startup Heuristic Engine"
            };
        }

        private StartupRuleDefinition? MatchRule(params string?[] fields)
        {
            var combined = string.Join(" ", fields.Where(f => !string.IsNullOrWhiteSpace(f)));
            if (string.IsNullOrWhiteSpace(combined))
                return null;

            foreach (var rule in _rules)
            {
                foreach (var pattern in rule.Patterns)
                {
                    if (!string.IsNullOrWhiteSpace(pattern)
                        && combined.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                    {
                        return rule;
                    }
                }
            }

            return null;
        }

        private static void AddCommonEvidence(
            List<string> evidence,
            string publisher,
            string signedDisplay,
            bool isSigned,
            string filePath,
            string? sourceGroup)
        {
            var sigText = !string.IsNullOrWhiteSpace(signedDisplay)
                ? signedDisplay
                : (isSigned ? "Signed" : "Unsigned");
            evidence.Add($"Signature: {sigText}" + (string.IsNullOrWhiteSpace(publisher) ? string.Empty : $" ({publisher})"));

            if (!string.IsNullOrWhiteSpace(sourceGroup))
                evidence.Add($"Source: {sourceGroup}");

            if (!string.IsNullOrWhiteSpace(filePath))
                evidence.Add($"Path: {filePath}");
        }

        private static AssistantVerdict ParseVerdict(string value)
        {
            return Enum.TryParse<AssistantVerdict>(value, ignoreCase: true, out var parsed)
                ? parsed
                : AssistantVerdict.Caution;
        }

        public static string FormatVerdict(AssistantVerdict verdict) => verdict switch
        {
            AssistantVerdict.Essential => "ESSENTIAL",
            AssistantVerdict.KeepRecommended => "KEEP RECOMMENDED",
            AssistantVerdict.SafeToDisable => "SAFE TO DISABLE",
            AssistantVerdict.Caution => "CAUTION",
            AssistantVerdict.Suspicious => "SUSPICIOUS",
            _ => "INFO"
        };

        private static List<StartupRuleDefinition> LoadRules(string? customRulesPath)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(customRulesPath))
                candidates.Add(customRulesPath);

            candidates.Add(Path.Combine(AppContext.BaseDirectory, "Data", "Assistant", "startup_rules.json"));
            candidates.Add(Path.Combine(ToolkitPaths.GetToolkitRoot(), "App", "ToolkitGUI", "Data", "Assistant", "startup_rules.json"));

            foreach (var path in candidates)
            {
                if (File.Exists(path))
                {
                    try
                    {
                        var json = File.ReadAllText(path);
                        return JsonConvert.DeserializeObject<List<StartupRuleDefinition>>(json)
                            ?? new List<StartupRuleDefinition>();
                    }
                    catch
                    {
                        // Fall back to empty ruleset if JSON is malformed.
                    }
                }
            }

            return new List<StartupRuleDefinition>();
        }
    }
}
