using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using ToolkitGUI.Models.Assistant;

namespace ToolkitGUI.Services.Assistant
{
    public sealed class SymptomRunbookDefinition
    {
        [JsonProperty("id")]
        public string Id { get; set; } = string.Empty;

        [JsonProperty("title")]
        public string Title { get; set; } = string.Empty;

        [JsonProperty("triggers")]
        public List<string> Triggers { get; set; } = new();

        [JsonProperty("summary")]
        public string Summary { get; set; } = string.Empty;

        [JsonProperty("steps")]
        public List<string> Steps { get; set; } = new();

        [JsonProperty("recommendation")]
        public string Recommendation { get; set; } = string.Empty;
    }

    /// <summary>
    /// Maps technician symptom descriptions to ordered CDE troubleshooting workflows.
    /// </summary>
    public sealed class SymptomRunbookAdvisor
    {
        private readonly List<SymptomRunbookDefinition> _runbooks;

        public SymptomRunbookAdvisor(string? customPath = null)
        {
            _runbooks = LoadRunbooks(customPath);
        }

        public AssistantResponseCard? EvaluateQuery(string query)
        {
            if (string.IsNullOrWhiteSpace(query) || _runbooks.Count == 0)
                return null;

            SymptomRunbookDefinition? bestRunbook = null;
            int bestScore = 0;

            foreach (var runbook in _runbooks)
            {
                int score = 0;
                foreach (var trigger in runbook.Triggers)
                {
                    if (string.IsNullOrWhiteSpace(trigger))
                        continue;

                    if (query.Contains(trigger, StringComparison.OrdinalIgnoreCase))
                    {
                        score += trigger.Contains(' ') ? 3 : 1;
                    }
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    bestRunbook = runbook;
                }
            }

            if (bestRunbook == null || bestScore < 2)
                return null;

            return new AssistantResponseCard
            {
                Title = bestRunbook.Title,
                Verdict = AssistantVerdict.KeepRecommended,
                VerdictLabel = "WORKFLOW RUNBOOK",
                Summary = bestRunbook.Summary,
                Evidence = bestRunbook.Steps
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select((s, i) => $"Step {i + 1}: {s}")
                    .ToList(),
                Recommendation = bestRunbook.Recommendation,
                SourceReference = "CDE Symptom Runbook"
            };
        }

        private static List<SymptomRunbookDefinition> LoadRunbooks(string? customPath)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(customPath))
            {
                candidates.Add(customPath);
            }
            else
            {
                candidates.Add(Path.Combine(AppContext.BaseDirectory, "Data", "Assistant", "symptom_runbooks.json"));
                candidates.Add(Path.Combine(ToolkitPaths.GetToolkitRoot(), "App", "ToolkitGUI", "Data", "Assistant", "symptom_runbooks.json"));
            }

            foreach (var path in candidates)
            {
                if (!File.Exists(path))
                    continue;

                try
                {
                    var json = File.ReadAllText(path);
                    var parsed = JsonConvert.DeserializeObject<List<SymptomRunbookDefinition>>(json);
                    if (parsed != null && parsed.Count > 0)
                        return parsed;
                }
                catch
                {
                    // Ignore malformed file and try next candidate
                }
            }

            return new List<SymptomRunbookDefinition>();
        }
    }
}
