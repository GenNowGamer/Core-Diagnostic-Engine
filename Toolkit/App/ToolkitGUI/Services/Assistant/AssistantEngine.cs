using System;
using System.Collections.Generic;
using System.Linq;
using ToolkitGUI.Models;
using ToolkitGUI.Models.Assistant;

namespace ToolkitGUI.Services.Assistant
{
    /// <summary>
    /// Deterministic, offline coordinator routing user questions to item advisors or the CDE Knowledge Base.
    /// </summary>
    public sealed class AssistantEngine
    {
        private static readonly string[] ItemAnalysisKeywords =
        {
            "safe", "disable", "delete", "remove", "checked", "selected",
            "explain", "what is", "keep", "should i", "analyze", "check",
            "stop working", "break", "affect", "still work", "will it", "will the",
            "worried", "worry", "bad", "failing", "serious"
        };

        private readonly KnowledgeBaseService _kb;
        private readonly StartupEntryAdvisor _startupAdvisor;
        private readonly ToolItemAdvisor _toolAdvisor;

        public AssistantEngine(
            KnowledgeBaseService? kb = null,
            StartupEntryAdvisor? startupAdvisor = null,
            ToolItemAdvisor? toolAdvisor = null)
        {
            _kb = kb ?? new KnowledgeBaseService();
            _startupAdvisor = startupAdvisor ?? new StartupEntryAdvisor();
            _toolAdvisor = toolAdvisor ?? new ToolItemAdvisor();
        }

        public AssistantMessage Ask(string userQuery, IAssistantContextProvider? provider)
        {
            var query = (userQuery ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(query))
            {
                return new AssistantMessage
                {
                    IsUser = false,
                    Text = "Type a question about CDE or check one or more result rows to analyze them.",
                    SuggestedPrompts = provider?.QuickPrompts.ToList() ?? new List<string>()
                };
            }

            var checkedItems = provider?.GetCheckedItems() ?? Array.Empty<AssistantContextItem>();

            // 1. If items are checked and the user is asking about them (or asking for safety/explanation),
            //    evaluate every checked item directly.
            if (checkedItems.Count > 0 && IsItemAnalysisIntent(query))
            {
                var cards = checkedItems
                    .Select(item => EvaluateContextItem(item, query))
                    .Where(c => c != null)
                    .Cast<AssistantResponseCard>()
                    .ToList();

                if (cards.Count > 0)
                {
                    return new AssistantMessage
                    {
                        IsUser = false,
                        Text = $"Analyzed {cards.Count} checked {(cards.Count == 1 ? "item" : "items")} from {provider?.ToolDisplayName ?? "this tool"}:",
                        Cards = cards
                    };
                }
            }

            // 2. If user typed or pasted a specific entry name (e.g. "Is OneDrive safe to disable?"),
            //    check live items in the current tool first, then the curated startup/service rules.
            if (provider != null)
            {
                var matchedLive = provider.FindItemsByName(query);
                if (matchedLive.Count > 0)
                {
                    var cards = matchedLive
                        .Take(3)
                        .Select(item => EvaluateContextItem(item, query))
                        .Where(c => c != null)
                        .Cast<AssistantResponseCard>()
                        .ToList();

                    if (cards.Count > 0)
                    {
                        return new AssistantMessage
                        {
                            IsUser = false,
                            Text = $"Found {cards.Count} matching {(cards.Count == 1 ? "entry" : "entries")} in {provider.ToolDisplayName}:",
                            Cards = cards
                        };
                    }
                }
            }

            var byNameCard = _startupAdvisor.EvaluateByName(query);
            if (byNameCard != null && IsItemAnalysisIntent(query))
            {
                return new AssistantMessage
                {
                    IsUser = false,
                    Text = "Matched known startup/service entry:",
                    Cards = new List<AssistantResponseCard> { byNameCard }
                };
            }

            // 3. Whole-list scan when nothing is checked (e.g. "is there anything safe to stop?")
            if (checkedItems.Count == 0 && provider != null && IsListScanIntent(query))
            {
                var allItems = provider.GetAllItems();
                if (allItems.Count > 0)
                {
                    bool lookingForBloat = query.Contains("bloat", StringComparison.OrdinalIgnoreCase)
                        || query.Contains("pup", StringComparison.OrdinalIgnoreCase)
                        || query.Contains("unwanted", StringComparison.OrdinalIgnoreCase)
                        || query.Contains("junk", StringComparison.OrdinalIgnoreCase);

                    bool lookingForRisk = !lookingForBloat && (query.Contains("suspicious", StringComparison.OrdinalIgnoreCase)
                        || query.Contains("warning", StringComparison.OrdinalIgnoreCase)
                        || query.Contains("failing", StringComparison.OrdinalIgnoreCase)
                        || query.Contains("risk", StringComparison.OrdinalIgnoreCase)
                        || query.Contains("concern", StringComparison.OrdinalIgnoreCase)
                        || query.Contains("issue", StringComparison.OrdinalIgnoreCase)
                        || query.Contains("problem", StringComparison.OrdinalIgnoreCase)
                        || query.Contains("error", StringComparison.OrdinalIgnoreCase));

                    var seenTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var matchingCards = new List<AssistantResponseCard>();

                    foreach (var item in allItems)
                    {
                        if (item.Title.StartsWith("ToolkitGUI", StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (lookingForBloat && !_toolAdvisor.IsBloatwareProgram(item))
                            continue;

                        var card = EvaluateContextItem(item, query);
                        if (card == null)
                            continue;

                        bool matches = lookingForBloat
                            || (lookingForRisk
                                ? (card.Verdict == AssistantVerdict.Suspicious || card.Verdict == AssistantVerdict.Caution)
                                : card.Verdict == AssistantVerdict.SafeToDisable);

                        if (!matches)
                            continue;

                        var dedupKey = item.Metadata.TryGetValue("Name", out var metaName) && !string.IsNullOrWhiteSpace(metaName)
                            ? metaName
                            : card.Title;
                        if (!seenTitles.Add(dedupKey))
                            continue;

                        matchingCards.Add(card);
                        if (matchingCards.Count >= 6)
                            break;
                    }

                    if (matchingCards.Count > 0)
                    {
                        var label = lookingForBloat
                            ? "known bloatware/PUP"
                            : (lookingForRisk ? "flagged/caution" : "safe-to-stop/disable");
                        return new AssistantMessage
                        {
                            IsUser = false,
                            Text = $"Scanned {allItems.Count} items in {provider.ToolDisplayName} — top {matchingCards.Count} {label} candidates (check specific rows for targeted analysis):",
                            Cards = matchingCards
                        };
                    }

                    return new AssistantMessage
                    {
                        IsUser = false,
                        Text = lookingForBloat
                            ? $"Scanned {allItems.Count} items in {provider.ToolDisplayName} — no known bloatware or PUPs were detected."
                            : (lookingForRisk
                                ? $"Scanned {allItems.Count} items in {provider.ToolDisplayName} — no suspicious or warning items were flagged."
                                : $"Scanned {allItems.Count} items in {provider.ToolDisplayName} — no obvious safe-to-stop/disable candidates stood out. Check specific rows to analyze them individually.")
                    };
                }
            }

            // 4. Search the offline CDE User Guide Knowledge Base
            var kbCards = _kb.Search(query, provider?.ToolId, maxResults: 3).ToList();
            if (kbCards.Count > 0)
            {
                return new AssistantMessage
                {
                    IsUser = false,
                    Text = "Here is what I found in the CDE User Guide:",
                    Cards = kbCards
                };
            }

            // 4. Fallback when nothing matched
            return new AssistantMessage
            {
                IsUser = false,
                Text = "I couldn't find an exact match for that question. Try checking a result row first, naming a specific startup entry, or picking one of the topics below:",
                SuggestedPrompts = provider?.QuickPrompts.ToList() ?? new List<string>
                {
                    "How does Startup Manager work?",
                    "How do I run an offline scan?",
                    "Where are CDE reports saved?"
                }
            };
        }

        public IReadOnlyList<string> GetSuggestions(string partialInput, IAssistantContextProvider? provider)
        {
            var results = new List<string>();
            if (string.IsNullOrWhiteSpace(partialInput) || partialInput.Trim().Length < 2)
                return results;

            var trimmed = partialInput.Trim();
            if (provider != null)
            {
                foreach (var prompt in provider.QuickPrompts)
                {
                    if (prompt.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
                        results.Add(prompt);
                }
            }

            foreach (var topic in _kb.GetTopicSuggestions(trimmed, 4))
            {
                if (!results.Contains(topic, StringComparer.OrdinalIgnoreCase))
                    results.Add(topic);
            }

            return results.Take(5).ToList();
        }

        private AssistantResponseCard? EvaluateContextItem(AssistantContextItem item, string? userQuery = null)
        {
            if (item.SourceObject is StartupEntry startup)
                return _startupAdvisor.EvaluateStartupEntry(startup, userQuery);

            if (item.SourceObject is ServiceEntry service)
                return _startupAdvisor.EvaluateServiceEntry(service, userQuery);

            return item.ItemType switch
            {
                "Process" => _toolAdvisor.EvaluateProcess(item, userQuery),
                "InstalledProgram" => _toolAdvisor.EvaluateInstalledProgram(item, userQuery),
                "SmartAttribute" => _toolAdvisor.EvaluateSmartAttribute(item, userQuery),
                "HealthFinding" => _toolAdvisor.EvaluateHealthFinding(item, userQuery),
                "CstFinding" => _toolAdvisor.EvaluateCstFinding(item, userQuery),
                "FastFix" => _toolAdvisor.EvaluateFastFix(item, userQuery),
                "BackupTool" => _toolAdvisor.EvaluateBackupTool(item, userQuery),
                "PostOpTool" => _toolAdvisor.EvaluatePostOpTool(item, userQuery),
                "DiagGuide" => _toolAdvisor.EvaluateDiagItem(item, userQuery),
                "DiagTest" => _toolAdvisor.EvaluateDiagItem(item, userQuery),
                "LibraryTool" => _toolAdvisor.EvaluateLibraryTool(item, userQuery),
                "TempLocation" => _toolAdvisor.EvaluateTempLocation(item, userQuery),
                "ChuResult" => _toolAdvisor.EvaluateChuResult(item, userQuery),
                "StorageFinding" => _toolAdvisor.EvaluateStorageFinding(item, userQuery),
                "FileItem" => _toolAdvisor.EvaluateFileItem(item, userQuery),
                _ => new AssistantResponseCard
                {
                    Title = item.Title,
                    Verdict = AssistantVerdict.Caution,
                    VerdictLabel = StartupEntryAdvisor.FormatVerdict(AssistantVerdict.Caution),
                    Summary = string.IsNullOrWhiteSpace(item.Subtitle)
                        ? "Selected item from CDE results."
                        : item.Subtitle,
                    Evidence = item.Metadata.Select(kv => $"{kv.Key}: {kv.Value}").ToList()
                }
            };
        }

        private static bool IsItemAnalysisIntent(string query)
        {
            return ItemAnalysisKeywords.Any(k => query.Contains(k, StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsListScanIntent(string query)
        {
            bool hasScopeWord = query.Contains("anything", StringComparison.OrdinalIgnoreCase)
                || query.Contains("any ", StringComparison.OrdinalIgnoreCase)
                || query.Contains("which ", StringComparison.OrdinalIgnoreCase)
                || query.Contains("what can", StringComparison.OrdinalIgnoreCase)
                || query.Contains("list ", StringComparison.OrdinalIgnoreCase);

            if (!hasScopeWord)
                return false;

            return query.Contains("safe", StringComparison.OrdinalIgnoreCase)
                || query.Contains("stop", StringComparison.OrdinalIgnoreCase)
                || query.Contains("end", StringComparison.OrdinalIgnoreCase)
                || query.Contains("kill", StringComparison.OrdinalIgnoreCase)
                || query.Contains("disable", StringComparison.OrdinalIgnoreCase)
                || query.Contains("uninstall", StringComparison.OrdinalIgnoreCase)
                || query.Contains("remove", StringComparison.OrdinalIgnoreCase)
                || query.Contains("bloat", StringComparison.OrdinalIgnoreCase)
                || query.Contains("pup", StringComparison.OrdinalIgnoreCase)
                || query.Contains("unwanted", StringComparison.OrdinalIgnoreCase)
                || query.Contains("junk", StringComparison.OrdinalIgnoreCase)
                || query.Contains("suspicious", StringComparison.OrdinalIgnoreCase)
                || query.Contains("warning", StringComparison.OrdinalIgnoreCase)
                || query.Contains("failing", StringComparison.OrdinalIgnoreCase)
                || query.Contains("concern", StringComparison.OrdinalIgnoreCase)
                || query.Contains("issue", StringComparison.OrdinalIgnoreCase)
                || query.Contains("problem", StringComparison.OrdinalIgnoreCase)
                || query.Contains("error", StringComparison.OrdinalIgnoreCase);
        }
    }
}
