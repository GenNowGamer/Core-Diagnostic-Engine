using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ToolkitGUI.Models;

namespace ToolkitGUI.Services.Assistant
{
    /// <summary>
    /// Thread-safe, bounded in-memory store of the latest completed workflow summaries
    /// in the current CDE session for optional Cloud AI cross-tool visibility.
    /// </summary>
    public static class SessionWorkflowSummaryStore
    {
        private const int MaxWorkflows = 12;

        private sealed class WorkflowSummaryEntry
        {
            public string WorkflowName { get; init; } = string.Empty;
            public string HealthOrStatus { get; init; } = string.Empty;
            public int TotalSteps { get; init; }
            public DateTime RecordedAt { get; init; }
            public List<string> FlaggedFindings { get; init; } = new();
        }

        private static readonly object _lock = new();
        private static readonly Dictionary<string, WorkflowSummaryEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

        public static void Record(WorkflowExecutionReport? report)
        {
            if (report == null || string.IsNullOrWhiteSpace(report.WorkflowName))
                return;

            var name = report.WorkflowName.Trim();
            var health = !string.IsNullOrWhiteSpace(report.OverallHealth)
                ? report.OverallHealth.Trim()
                : (string.IsNullOrWhiteSpace(report.Status) ? "Completed" : report.Status.Trim());

            var flagged = new List<string>();
            if (report.Steps != null)
            {
                foreach (var step in report.Steps)
                {
                    if (step == null || !IsFlaggedStatus(step.Status))
                        continue;

                    var detail = (step.Detail ?? string.Empty).Replace("\r\n", " ").Replace("\n", " ").Trim();
                    if (detail.Length > 140)
                        detail = detail[..140] + "...";

                    var line = string.IsNullOrWhiteSpace(detail)
                        ? $"{step.Name} [{step.Status}]"
                        : $"{step.Name} [{step.Status}]: {detail}";
                    flagged.Add(line);

                    if (flagged.Count >= 5)
                        break;
                }
            }

            if (report.Errors != null)
            {
                foreach (var err in report.Errors.Where(e => !string.IsNullOrWhiteSpace(e)).Take(2))
                {
                    var clipped = err.Trim();
                    if (clipped.Length > 140)
                        clipped = clipped[..140] + "...";
                    flagged.Add($"Error: {clipped}");
                }
            }

            lock (_lock)
            {
                _entries[name] = new WorkflowSummaryEntry
                {
                    WorkflowName = name,
                    HealthOrStatus = health,
                    TotalSteps = report.Steps?.Count ?? 0,
                    RecordedAt = DateTime.Now,
                    FlaggedFindings = flagged
                };

                while (_entries.Count > MaxWorkflows)
                {
                    var oldestKey = _entries.OrderBy(kv => kv.Value.RecordedAt).First().Key;
                    _entries.Remove(oldestKey);
                }
            }
        }

        public static string BuildCompactSummary(int maxChars = 1500)
        {
            if (maxChars <= 0)
                return string.Empty;

            List<WorkflowSummaryEntry> snapshot;
            lock (_lock)
            {
                if (_entries.Count == 0)
                    return string.Empty;

                snapshot = _entries.Values
                    .OrderByDescending(e => e.RecordedAt)
                    .ToList();
            }

            var sb = new StringBuilder();
            foreach (var entry in snapshot)
            {
                var block = new StringBuilder();
                block.Append($"- {entry.WorkflowName} ({entry.HealthOrStatus}, {entry.TotalSteps} steps)");
                if (entry.FlaggedFindings.Count == 0)
                {
                    block.AppendLine(": no flagged issues");
                }
                else
                {
                    block.AppendLine(":");
                    foreach (var f in entry.FlaggedFindings)
                        block.AppendLine($"  • {f}");
                }

                if (sb.Length + block.Length > maxChars)
                {
                    int remaining = maxChars - sb.Length;
                    if (remaining > 20)
                        sb.Append(block.ToString(0, remaining - 3).TrimEnd()).Append("...");
                    break;
                }

                sb.Append(block);
            }

            return sb.ToString().TrimEnd();
        }

        public static void Clear()
        {
            lock (_lock)
            {
                _entries.Clear();
            }
        }

        private static bool IsFlaggedStatus(string? status)
        {
            if (string.IsNullOrWhiteSpace(status))
                return false;

            return status.Contains("Warn", StringComparison.OrdinalIgnoreCase)
                || status.Contains("Fail", StringComparison.OrdinalIgnoreCase)
                || status.Contains("Error", StringComparison.OrdinalIgnoreCase)
                || status.Contains("Suspicious", StringComparison.OrdinalIgnoreCase)
                || status.Contains("Caution", StringComparison.OrdinalIgnoreCase);
        }
    }
}
