using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using ToolkitGUI.Models.Assistant;

namespace ToolkitGUI.Services.Assistant
{
    public sealed class ErrorCodeDefinition
    {
        [JsonProperty("id")]
        public string Id { get; set; } = string.Empty;

        [JsonProperty("category")]
        public string Category { get; set; } = string.Empty;

        [JsonProperty("codes")]
        public List<string> Codes { get; set; } = new();

        [JsonProperty("title")]
        public string Title { get; set; } = string.Empty;

        [JsonProperty("severity")]
        public string Severity { get; set; } = "Caution";

        [JsonProperty("summary")]
        public string Summary { get; set; } = string.Empty;

        [JsonProperty("commonCauses")]
        public List<string> CommonCauses { get; set; } = new();

        [JsonProperty("recommendedTool")]
        public string RecommendedTool { get; set; } = string.Empty;

        [JsonProperty("recommendation")]
        public string Recommendation { get; set; } = string.Empty;
    }

    /// <summary>
    /// Offline decoder for BSOD stop codes, Windows/DISM/SFC hex errors, Event Viewer IDs, and tool exit codes.
    /// </summary>
    public sealed class ErrorCodeAdvisor
    {
        private static readonly Regex HexCodeRegex = new(
            @"\b0x[0-9a-fA-F]{2,8}\b",
            RegexOptions.Compiled);

        private static readonly Regex EventIdRegex = new(
            @"\b(?:event\s*(?:id)?|evtid)\s*[:#]?\s*(\d{1,5})\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RobocopyExitRegex = new(
            @"\brobocopy\b.*?\b(?:exit\s*code|code|error|returned)\s*[:#]?\s*(\d{1,2})\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private readonly List<ErrorCodeDefinition> _definitions;
        private readonly Dictionary<string, ErrorCodeDefinition> _index;
        private readonly List<(string Code, string SpacedCode, ErrorCodeDefinition Def)> _symbolicCodes;

        public ErrorCodeAdvisor(string? customPath = null)
        {
            _definitions = LoadDefinitions(customPath);
            _index = new Dictionary<string, ErrorCodeDefinition>(StringComparer.OrdinalIgnoreCase);
            _symbolicCodes = new List<(string, string, ErrorCodeDefinition)>();

            foreach (var def in _definitions)
            {
                foreach (var code in def.Codes)
                {
                    if (string.IsNullOrWhiteSpace(code))
                        continue;

                    _index.TryAdd(code.Trim(), def);
                    if (code.Contains('_', StringComparison.Ordinal))
                    {
                        var trimmed = code.Trim();
                        _symbolicCodes.Add((trimmed, trimmed.Replace('_', ' '), def));
                    }
                }
            }
        }

        public IReadOnlyList<AssistantResponseCard> EvaluateQuery(string query)
        {
            if (string.IsNullOrWhiteSpace(query) || _definitions.Count == 0)
                return Array.Empty<AssistantResponseCard>();

            var matched = new List<ErrorCodeDefinition>();
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void TryAdd(ErrorCodeDefinition? def)
            {
                if (def != null && seenIds.Add(def.Id))
                    matched.Add(def);
            }

            // 1. Hex error / stop codes (e.g. 0x800F081F, 0x0000007B, 0x7B)
            foreach (Match m in HexCodeRegex.Matches(query))
            {
                var raw = m.Value;
                if (_index.TryGetValue(raw, out var exact))
                {
                    TryAdd(exact);
                    continue;
                }

                if (uint.TryParse(raw.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed))
                {
                    var normalized = $"0x{parsed:X8}";
                    if (_index.TryGetValue(normalized, out var normMatch))
                        TryAdd(normMatch);
                }
            }

            // 2. Event Viewer IDs (e.g. "Event ID 41", "evtid 7031")
            foreach (Match m in EventIdRegex.Matches(query))
            {
                var key = $"EVENT:{m.Groups[1].Value}";
                if (_index.TryGetValue(key, out var evtMatch))
                    TryAdd(evtMatch);
            }

            // 3. Robocopy exit codes (e.g. "Robocopy returned exit code 8")
            foreach (Match m in RobocopyExitRegex.Matches(query))
            {
                var key = $"ROBOCOPY:{m.Groups[1].Value}";
                if (_index.TryGetValue(key, out var roboMatch))
                    TryAdd(roboMatch);
            }

            // 4. BSOD symbolic names (e.g. CRITICAL_PROCESS_DIED or "critical process died")
            foreach (var (code, spaced, def) in _symbolicCodes)
            {
                if (query.Contains(code, StringComparison.OrdinalIgnoreCase)
                    || query.Contains(spaced, StringComparison.OrdinalIgnoreCase))
                {
                    TryAdd(def);
                }
            }

            return matched
                .Take(3)
                .Select(ToCard)
                .ToList();
        }

        private static AssistantResponseCard ToCard(ErrorCodeDefinition def)
        {
            var evidence = new List<string>(def.CommonCauses.Count + 1);
            foreach (var cause in def.CommonCauses)
            {
                if (!string.IsNullOrWhiteSpace(cause))
                    evidence.Add($"Cause: {cause}");
            }

            if (!string.IsNullOrWhiteSpace(def.RecommendedTool))
                evidence.Add($"Recommended CDE Tool: {def.RecommendedTool}");

            var verdict = ParseVerdict(def.Severity);
            return new AssistantResponseCard
            {
                Title = def.Title,
                Verdict = verdict,
                VerdictLabel = string.IsNullOrWhiteSpace(def.Category)
                    ? StartupEntryAdvisor.FormatVerdict(verdict)
                    : def.Category.ToUpperInvariant(),
                Summary = def.Summary,
                Evidence = evidence,
                Recommendation = def.Recommendation,
                SourceReference = $"CDE Error Decoder — {def.Category}"
            };
        }

        private static AssistantVerdict ParseVerdict(string? severity)
        {
            if (string.IsNullOrWhiteSpace(severity))
                return AssistantVerdict.Caution;

            return severity.Trim().ToLowerInvariant() switch
            {
                "suspicious" => AssistantVerdict.Suspicious,
                "caution" => AssistantVerdict.Caution,
                "keeprecommended" => AssistantVerdict.KeepRecommended,
                "essential" => AssistantVerdict.Essential,
                "safetodisable" => AssistantVerdict.SafeToDisable,
                "none" => AssistantVerdict.None,
                _ => AssistantVerdict.Caution
            };
        }

        private static List<ErrorCodeDefinition> LoadDefinitions(string? customPath)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(customPath))
            {
                candidates.Add(customPath);
            }
            else
            {
                candidates.Add(Path.Combine(AppContext.BaseDirectory, "Data", "Assistant", "error_codes.json"));
                candidates.Add(Path.Combine(ToolkitPaths.GetToolkitRoot(), "App", "ToolkitGUI", "Data", "Assistant", "error_codes.json"));
            }

            foreach (var path in candidates)
            {
                if (!File.Exists(path))
                    continue;

                try
                {
                    var json = File.ReadAllText(path);
                    var parsed = JsonConvert.DeserializeObject<List<ErrorCodeDefinition>>(json);
                    if (parsed != null && parsed.Count > 0)
                        return parsed;
                }
                catch
                {
                    // Ignore malformed file and try next candidate
                }
            }

            return new List<ErrorCodeDefinition>();
        }
    }
}
