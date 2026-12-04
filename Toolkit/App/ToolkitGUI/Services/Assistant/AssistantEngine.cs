using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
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

        private static readonly Regex FollowUpPronounRegex = new(
            @"\b(it|this|that|them|these|those|why)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Lazy<KnowledgeBaseService> SharedKb = new(() => new KnowledgeBaseService());
        private static readonly Lazy<StartupEntryAdvisor> SharedStartupAdvisor = new(() => new StartupEntryAdvisor());
        private static readonly Lazy<ToolItemAdvisor> SharedToolAdvisor = new(() => new ToolItemAdvisor());
        private static readonly Lazy<ErrorCodeAdvisor> SharedErrorCodeAdvisor = new(() => new ErrorCodeAdvisor());
        private static readonly Lazy<SymptomRunbookAdvisor> SharedRunbookAdvisor = new(() => new SymptomRunbookAdvisor());

        private readonly KnowledgeBaseService _kb;
        private readonly StartupEntryAdvisor _startupAdvisor;
        private readonly ToolItemAdvisor _toolAdvisor;
        private readonly ErrorCodeAdvisor _errorCodeAdvisor;
        private readonly SymptomRunbookAdvisor _runbookAdvisor;

        private readonly List<(string Role, string Text)> _conversationHistory = new();
        private List<AssistantContextItem> _lastEvaluatedItems = new();
        private string? _lastNamedSubject;
        private string? _lastToolId;

        public AssistantEngine(
            KnowledgeBaseService? kb = null,
            StartupEntryAdvisor? startupAdvisor = null,
            ToolItemAdvisor? toolAdvisor = null,
            ErrorCodeAdvisor? errorCodeAdvisor = null,
            SymptomRunbookAdvisor? runbookAdvisor = null)
        {
            _kb = kb ?? SharedKb.Value;
            _startupAdvisor = startupAdvisor ?? SharedStartupAdvisor.Value;
            _toolAdvisor = toolAdvisor ?? SharedToolAdvisor.Value;
            _errorCodeAdvisor = errorCodeAdvisor ?? SharedErrorCodeAdvisor.Value;
            _runbookAdvisor = runbookAdvisor ?? SharedRunbookAdvisor.Value;
        }

        public void ResetSession()
        {
            _conversationHistory.Clear();
            _lastEvaluatedItems.Clear();
            _lastNamedSubject = null;
            _lastToolId = null;
            ClearCloudAiFailure();
        }

        public bool IsSemanticSearchActive => _kb.IsSemanticSearchActive;
        public bool IsCloudAiActive => CloudAiConfigService.Load().IsConfigured;
        public bool LastCloudAiFailed { get; private set; }
        public string? LastCloudAiError { get; private set; }

        public void ClearCloudAiFailure()
        {
            LastCloudAiFailed = false;
            LastCloudAiError = null;
        }

        public async Task<AssistantMessage> AskAsync(
            string userQuery,
            IAssistantContextProvider? provider,
            CancellationToken ct = default)
        {
            var config = CloudAiConfigService.Load();
            if (!config.IsConfigured || string.IsNullOrWhiteSpace(userQuery))
                return await Task.Run(() => Ask(userQuery, provider), ct).ConfigureAwait(false);

            var query = userQuery.Trim();
            if (provider != null && _lastToolId != null
                && !string.Equals(_lastToolId, provider.ToolId, StringComparison.OrdinalIgnoreCase))
            {
                ResetSession();
            }
            _lastToolId = provider?.ToolId;

            var cdeContext = await Task.Run(() => BuildCloudContext(query, provider), ct).ConfigureAwait(false);
            var scrubbedQuery = CloudAiPiiScrubber.Scrub(query);
            var scrubbedContext = CloudAiPiiScrubber.Scrub(cdeContext);

            var cloudResp = await GeminiCloudClient.GenerateAsync(
                config,
                scrubbedQuery,
                scrubbedContext,
                _conversationHistory,
                ct).ConfigureAwait(false);

            if (cloudResp.Success)
            {
                ClearCloudAiFailure();
                var cleanText = AssistantResponseCard.StripBackticks(cloudResp.Text);
                _conversationHistory.Add(("user", scrubbedQuery));
                _conversationHistory.Add(("model", cleanText));
                while (_conversationHistory.Count > 10)
                    _conversationHistory.RemoveAt(0);

                return new AssistantMessage
                {
                    IsUser = false,
                    IsCloudResponse = true,
                    Text = cleanText,
                    SourceLabel = $"Cloud AI • {config.Model}"
                };
            }

            LastCloudAiFailed = true;
            LastCloudAiError = cloudResp.ErrorMessage;
            var fallback = await Task.Run(() => Ask(userQuery, provider), ct).ConfigureAwait(false);
            fallback.Text = string.IsNullOrWhiteSpace(fallback.Text)
                ? "[Offline fallback — Cloud AI unavailable]"
                : $"[Offline fallback — Cloud AI unavailable]\n{fallback.Text}";
            return fallback;
        }

        private string BuildCloudContext(string query, IAssistantContextProvider? provider)
        {
            var sb = new StringBuilder();
            if (provider != null)
            {
                sb.AppendLine($"Active CDE Tool: {provider.ToolDisplayName} ({provider.ToolId})");
                if (!string.IsNullOrWhiteSpace(provider.UiSummary))
                    sb.AppendLine($"Active View UI: {provider.UiSummary}");
            }

            var checkedItems = provider?.GetCheckedItems() ?? Array.Empty<AssistantContextItem>();
            if (checkedItems.Count > 0)
            {
                sb.AppendLine($"Checked Items ({checkedItems.Count} total, showing up to 8):");
                foreach (var item in checkedItems.Take(8))
                    AppendCloudContextItem(sb, item, query);
            }
            else if (provider != null)
            {
                var allItems = provider.GetAllItems();
                var namedMatches = provider.FindItemsByName(query);
                var selectedItems = new List<AssistantContextItem>();
                var flaggedItems = new List<AssistantContextItem>();

                foreach (var item in allItems)
                {
                    if (item.Metadata.TryGetValue("Selected", out var sel)
                        && string.Equals(sel, "Yes", StringComparison.OrdinalIgnoreCase))
                    {
                        selectedItems.Add(item);
                    }

                    if (IsFlaggedContextItem(item, query))
                        flaggedItems.Add(item);
                }

                if (allItems.Count > 0)
                    sb.AppendLine($"Active View Summary: {allItems.Count} total items, {flaggedItems.Count} flagged.");

                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var ordered = new List<AssistantContextItem>();

                foreach (var item in namedMatches.Take(4))
                {
                    if (seen.Add(item.Title))
                        ordered.Add(item);
                }
                foreach (var item in selectedItems)
                {
                    if (ordered.Count >= 10) break;
                    if (seen.Add(item.Title))
                        ordered.Add(item);
                }
                foreach (var item in flaggedItems)
                {
                    if (ordered.Count >= 10) break;
                    if (seen.Add(item.Title))
                        ordered.Add(item);
                }

                if (ordered.Count > 0)
                {
                    sb.AppendLine("Active View Findings (relevant / selected / flagged):");
                    foreach (var item in ordered)
                        AppendCloudContextItem(sb, item, query);
                }
            }

            if (provider == null
                || string.Equals(provider.ToolId, "Dashboard", StringComparison.OrdinalIgnoreCase)
                || IsCrossToolSummaryIntent(query))
            {
                var crossTool = SessionWorkflowSummaryStore.BuildCompactSummary(1500);
                if (!string.IsNullOrWhiteSpace(crossTool))
                {
                    sb.AppendLine("Session Workflow Results (Cross-Tool Summary):");
                    sb.AppendLine(crossTool);
                }
            }

            var kbCards = _kb.Search(query, provider?.ToolId, maxResults: 3);
            if (kbCards.Count > 0)
            {
                sb.AppendLine("Relevant CDE Documentation:");
                foreach (var kb in kbCards)
                    sb.AppendLine($"- {kb.Title}: {kb.Summary}");
            }

            return sb.ToString().Trim();
        }

        private void AppendCloudContextItem(StringBuilder sb, AssistantContextItem item, string query)
        {
            var card = EvaluateContextItem(item, query);
            item.Metadata.TryGetValue("Status", out var status);
            item.Metadata.TryGetValue("Detail", out var detail);
            item.Metadata.TryGetValue("Selected", out var selected);

            var statusTag = !string.IsNullOrWhiteSpace(status) ? $" [{status}]" : string.Empty;
            var selTag = string.Equals(selected, "Yes", StringComparison.OrdinalIgnoreCase) ? " (Currently Viewing)" : string.Empty;

            if (card != null)
            {
                if (card.HasVerdict)
                    sb.AppendLine($"- {card.Title}{selTag} — Internal Advisor Verdict: {card.VerdictLabel} — {card.Summary}");
                else
                    sb.AppendLine($"- {card.Title}{statusTag}{selTag}: {card.Summary}");
            }
            else
            {
                sb.AppendLine($"- {item.Title}{statusTag}{selTag}: {item.Subtitle}");
            }

            if (!string.IsNullOrWhiteSpace(detail))
            {
                var clipped = detail.Length > 600 ? detail[..600] + "..." : detail;
                sb.AppendLine($"  Details: {clipped.Replace("\r\n", " | ").Replace("\n", " | ")}");
            }
        }

        private bool IsFlaggedContextItem(AssistantContextItem item, string query)
        {
            foreach (var key in new[] { "Status", "Risk", "Severity" })
            {
                if (item.Metadata.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val))
                {
                    if (val.Contains("Warn", StringComparison.OrdinalIgnoreCase)
                        || val.Contains("Fail", StringComparison.OrdinalIgnoreCase)
                        || val.Contains("Error", StringComparison.OrdinalIgnoreCase)
                        || val.Contains("Suspicious", StringComparison.OrdinalIgnoreCase)
                        || val.Contains("Caution", StringComparison.OrdinalIgnoreCase)
                        || val.Contains("Critical", StringComparison.OrdinalIgnoreCase)
                        || val.Contains("High", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            var card = EvaluateContextItem(item, query);
            return card != null && (card.Verdict == AssistantVerdict.Suspicious || card.Verdict == AssistantVerdict.Caution);
        }

        private static bool IsCrossToolSummaryIntent(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return false;

            return query.Contains("summarize", StringComparison.OrdinalIgnoreCase)
                || query.Contains("summary", StringComparison.OrdinalIgnoreCase)
                || query.Contains("everything", StringComparison.OrdinalIgnoreCase)
                || query.Contains("overall", StringComparison.OrdinalIgnoreCase)
                || query.Contains("fix first", StringComparison.OrdinalIgnoreCase)
                || query.Contains("priority", StringComparison.OrdinalIgnoreCase)
                || query.Contains("other tool", StringComparison.OrdinalIgnoreCase)
                || query.Contains("all scan", StringComparison.OrdinalIgnoreCase)
                || query.Contains("all test", StringComparison.OrdinalIgnoreCase)
                || query.Contains("found on this pc", StringComparison.OrdinalIgnoreCase)
                || query.Contains("health check", StringComparison.OrdinalIgnoreCase)
                || query.Contains("diag", StringComparison.OrdinalIgnoreCase)
                || query.Contains("smart", StringComparison.OrdinalIgnoreCase)
                || query.Contains("chu", StringComparison.OrdinalIgnoreCase)
                || query.Contains("cst", StringComparison.OrdinalIgnoreCase)
                || query.Contains("malware", StringComparison.OrdinalIgnoreCase)
                || query.Contains("storage", StringComparison.OrdinalIgnoreCase)
                || query.Contains("boot", StringComparison.OrdinalIgnoreCase);
        }

        public AssistantMessage Ask(string userQuery, IAssistantContextProvider? provider)
        {
            var message = AskCore(userQuery, provider);
            PopulateContextualFollowUps(message, userQuery, provider);
            SanitizeMessage(message);
            return message;
        }

        private void PopulateContextualFollowUps(AssistantMessage message, string userQuery, IAssistantContextProvider? provider)
        {
            if (message.Cards.Count == 0 || message.SuggestedPrompts.Count > 0)
                return;

            var trimmedQuery = (userQuery ?? string.Empty).Trim();
            var candidates = new List<string>();
            bool hasSessionMemory = _lastEvaluatedItems.Count > 0 || !string.IsNullOrWhiteSpace(_lastNamedSubject);

            if (hasSessionMemory && (message.Text.StartsWith("Analyzed ", StringComparison.OrdinalIgnoreCase)
                || message.Text.StartsWith("Found ", StringComparison.OrdinalIgnoreCase)
                || message.Text.StartsWith("Matched known", StringComparison.OrdinalIgnoreCase)
                || message.Text.StartsWith("Following up on ", StringComparison.OrdinalIgnoreCase)))
            {
                candidates.Add("Will it break anything?");
                candidates.Add("How do I undo this?");
            }
            else if (message.Text.StartsWith("Decoded", StringComparison.OrdinalIgnoreCase)
                     || message.Text.StartsWith("Recommended CDE troubleshooting workflow", StringComparison.OrdinalIgnoreCase))
            {
                if (provider != null)
                {
                    foreach (var prompt in provider.QuickPrompts.Take(2))
                        candidates.Add(prompt);
                }
            }

            foreach (var candidate in candidates)
            {
                if (!string.Equals(candidate, trimmedQuery, StringComparison.OrdinalIgnoreCase)
                    && !message.SuggestedPrompts.Contains(candidate, StringComparer.OrdinalIgnoreCase))
                {
                    message.SuggestedPrompts.Add(candidate);
                    if (message.SuggestedPrompts.Count >= 3)
                        break;
                }
            }
        }

        private static void SanitizeMessage(AssistantMessage message)
        {
            message.Text = AssistantResponseCard.StripBackticks(message.Text);
            foreach (var card in message.Cards)
            {
                card.Title = AssistantResponseCard.StripBackticks(card.Title);
                card.Summary = AssistantResponseCard.StripBackticks(card.Summary);
                card.Recommendation = AssistantResponseCard.StripBackticks(card.Recommendation);
                for (int i = 0; i < card.Evidence.Count; i++)
                    card.Evidence[i] = AssistantResponseCard.StripBackticks(card.Evidence[i]);
            }
        }

        private AssistantMessage AskCore(string userQuery, IAssistantContextProvider? provider)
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

            if (provider != null && _lastToolId != null
                && !string.Equals(_lastToolId, provider.ToolId, StringComparison.OrdinalIgnoreCase))
            {
                ResetSession();
            }

            var checkedItems = provider?.GetCheckedItems() ?? Array.Empty<AssistantContextItem>();

            // 1. If items are checked and the user is asking about them (or asking for safety/explanation),
            //    evaluate every checked item directly (capped and prioritized for large selections).
            if (checkedItems.Count > 0
                && IsItemAnalysisIntent(query)
                && !IsGeneralFeatureQuestionWithCheckedItems(query))
            {
                var evaluated = checkedItems
                    .Select(item => (Item: item, Card: EvaluateContextItem(item, query)))
                    .Where(x => x.Card != null)
                    .Select(x => (x.Item, Card: x.Card!))
                    .ToList();

                if (evaluated.Count > 0)
                {
                    _lastEvaluatedItems = checkedItems.ToList();
                    _lastNamedSubject = null;
                    _lastToolId = provider?.ToolId;

                    if (evaluated.Count > 10)
                    {
                        int suspiciousCount = 0;
                        int cautionCount = 0;
                        int bloatCount = 0;
                        int safeCount = 0;
                        var ranked = new List<(AssistantResponseCard Card, int Priority)>(evaluated.Count);

                        foreach (var (item, card) in evaluated)
                        {
                            bool isBloat = _toolAdvisor.IsBloatwareProgram(item);
                            if (card.Verdict == AssistantVerdict.Suspicious) suspiciousCount++;
                            else if (card.Verdict == AssistantVerdict.Caution) cautionCount++;
                            else if (card.Verdict == AssistantVerdict.SafeToDisable) safeCount++;
                            if (isBloat) bloatCount++;

                            ranked.Add((card, ComputeTriagePriority(item, card, isBloat)));
                        }

                        var topCards = ranked
                            .OrderByDescending(r => r.Priority)
                            .Take(8)
                            .Select(r => r.Card)
                            .ToList();

                        var breakdown = BuildTriageBreakdown(suspiciousCount, cautionCount, bloatCount, safeCount);
                        var suffix = string.IsNullOrEmpty(breakdown) ? string.Empty : $" ({breakdown})";

                        return new AssistantMessage
                        {
                            IsUser = false,
                            Text = $"Analyzed {evaluated.Count} checked items from {provider?.ToolDisplayName ?? "this tool"}{suffix} — showing top {topCards.Count} highest-priority items:",
                            Cards = topCards
                        };
                    }

                    var cards = evaluated.Select(x => x.Card).ToList();
                    return new AssistantMessage
                    {
                        IsUser = false,
                        Text = $"Analyzed {cards.Count} checked {(cards.Count == 1 ? "item" : "items")} from {provider?.ToolDisplayName ?? "this tool"}:",
                        Cards = cards
                    };
                }
            }

            // 1b. Decode BSOD stop codes, Windows/DISM hex errors, Event IDs, and tool exit codes
            var errorCards = _errorCodeAdvisor.EvaluateQuery(query);
            if (errorCards.Count > 0)
            {
                return new AssistantMessage
                {
                    IsUser = false,
                    Text = errorCards.Count == 1
                        ? "Decoded error/event code:"
                        : $"Decoded {errorCards.Count} error/event codes:",
                    Cards = errorCards.ToList()
                };
            }

            // 2. If user typed or pasted a specific entry name (e.g. "Is OneDrive safe to disable?"),
            //    check live items in the current tool first, then the curated startup/service rules.
            //    In live client-data views (FileManager, ProcessAnalyzer, StartupManager, UninstallManager),
            //    skip live substring matching for general how-to/conceptual questions (unless it's a
            //    curated QuickPrompt) so short item names don't hijack Knowledge Base questions.
            bool isQuickPrompt = provider != null
                && provider.QuickPrompts.Any(p => string.Equals(p, query, StringComparison.OrdinalIgnoreCase));
            if (provider != null
                && (isQuickPrompt
                    || !(LiveDataToolIds.Contains(provider.ToolId) && IsGeneralKnowledgeQuestion(query))))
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
                        _lastEvaluatedItems = matchedLive.Take(3).ToList();
                        _lastNamedSubject = null;
                        _lastToolId = provider.ToolId;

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
                _lastEvaluatedItems.Clear();
                _lastNamedSubject = query.Trim();
                _lastToolId = provider?.ToolId;

                return new AssistantMessage
                {
                    IsUser = false,
                    Text = "Matched known startup/service entry:",
                    Cards = new List<AssistantResponseCard> { byNameCard }
                };
            }

            // 2c. Session follow-up memory (e.g. "Will it break anything?" / "How do I undo that?")
            if (checkedItems.Count == 0 && IsFollowUpQuery(query))
            {
                bool undoIntent = IsUndoQuestion(query);

                if (_lastEvaluatedItems.Count > 0)
                {
                    var followUpCards = _lastEvaluatedItems
                        .Select(item => EvaluateContextItem(item, query))
                        .Where(c => c != null)
                        .Cast<AssistantResponseCard>()
                        .ToList();

                    if (followUpCards.Count > 0)
                    {
                        if (undoIntent)
                        {
                            foreach (var card in followUpCards)
                                AppendUndoGuidance(card);
                        }

                        var subjectLabel = _lastEvaluatedItems.Count == 1
                            ? _lastEvaluatedItems[0].Title
                            : $"{_lastEvaluatedItems.Count} previous items";

                        return new AssistantMessage
                        {
                            IsUser = false,
                            Text = $"Following up on {subjectLabel}:",
                            Cards = followUpCards
                        };
                    }
                }
                else if (!string.IsNullOrWhiteSpace(_lastNamedSubject))
                {
                    var followUpCard = _startupAdvisor.EvaluateByName(_lastNamedSubject, query);
                    if (followUpCard != null)
                    {
                        if (undoIntent)
                            AppendUndoGuidance(followUpCard);

                        return new AssistantMessage
                        {
                            IsUser = false,
                            Text = $"Following up on {_lastNamedSubject}:",
                            Cards = new List<AssistantResponseCard> { followUpCard }
                        };
                    }
                }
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
                    var matchingCandidates = new List<(AssistantResponseCard Card, int Priority)>();
                    int suspiciousCount = 0;
                    int cautionCount = 0;
                    int bloatCount = 0;
                    int safeCount = 0;

                    foreach (var item in allItems)
                    {
                        if (item.Title.StartsWith("ToolkitGUI", StringComparison.OrdinalIgnoreCase))
                            continue;

                        bool isBloat = _toolAdvisor.IsBloatwareProgram(item);
                        bool alreadyDisabled = IsAlreadyDisabled(item);
                        var card = EvaluateContextItem(item, query);
                        if (card == null)
                            continue;

                        var dedupKey = item.Metadata.TryGetValue("Name", out var metaName) && !string.IsNullOrWhiteSpace(metaName)
                            ? metaName
                            : card.Title;
                        if (!seenTitles.Add(dedupKey))
                            continue;

                        if (card.Verdict == AssistantVerdict.Suspicious) suspiciousCount++;
                        else if (card.Verdict == AssistantVerdict.Caution) cautionCount++;
                        else if (!alreadyDisabled && card.Verdict == AssistantVerdict.SafeToDisable) safeCount++;

                        if (isBloat) bloatCount++;

                        bool matches = lookingForBloat
                            ? isBloat
                            : (lookingForRisk
                                ? (card.Verdict == AssistantVerdict.Suspicious || card.Verdict == AssistantVerdict.Caution)
                                : (!alreadyDisabled && card.Verdict == AssistantVerdict.SafeToDisable));

                        if (!matches)
                            continue;

                        int priority = ComputeTriagePriority(item, card, isBloat);
                        matchingCandidates.Add((card, priority));
                    }

                    var breakdown = BuildTriageBreakdown(suspiciousCount, cautionCount, bloatCount, safeCount);

                    if (matchingCandidates.Count > 0)
                    {
                        var topCards = matchingCandidates
                            .OrderByDescending(c => c.Priority)
                            .Take(6)
                            .Select(c => c.Card)
                            .ToList();

                        var label = lookingForBloat
                            ? "known bloatware/PUP"
                            : (lookingForRisk ? "flagged/caution" : "safe-to-stop/disable");
                        var summarySuffix = string.IsNullOrEmpty(breakdown) ? string.Empty : $" ({breakdown})";

                        return new AssistantMessage
                        {
                            IsUser = false,
                            Text = $"Scanned {allItems.Count} items in {provider.ToolDisplayName}{summarySuffix} — showing top {topCards.Count} {label} candidates (check specific rows for targeted analysis):",
                            Cards = topCards
                        };
                    }

                    var emptySuffix = string.IsNullOrEmpty(breakdown) ? string.Empty : $" ({breakdown})";
                    return new AssistantMessage
                    {
                        IsUser = false,
                        Text = lookingForBloat
                            ? $"Scanned {allItems.Count} items in {provider.ToolDisplayName}{emptySuffix} — no known bloatware or PUPs were detected."
                            : (lookingForRisk
                                ? $"Scanned {allItems.Count} items in {provider.ToolDisplayName}{emptySuffix} — no suspicious or warning items were flagged."
                                : $"Scanned {allItems.Count} items in {provider.ToolDisplayName}{emptySuffix} — no obvious safe-to-stop/disable candidates stood out. Check specific rows to analyze them individually.")
                    };
                }
            }

            // 3b. Symptom-to-Workflow runbooks (e.g. "PC boots to black screen", "Drive showing RAW")
            var runbookCard = _runbookAdvisor.EvaluateQuery(query);
            if (runbookCard != null)
            {
                return new AssistantMessage
                {
                    IsUser = false,
                    Text = "Recommended CDE troubleshooting workflow:",
                    Cards = new List<AssistantResponseCard> { runbookCard }
                };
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

        private static readonly HashSet<string> LiveDataToolIds = new(StringComparer.OrdinalIgnoreCase)
        {
            "FileManager",
            "ProcessAnalyzer",
            "StartupManager",
            "UninstallManager"
        };

        private static readonly Regex ItemActionVerbRegex = new(
            @"\b(disable|delete|remove|terminate|kill|end|stop|uninstall)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex CheckedItemRefRegex = new(
            @"\b(checked|selected|this|these|them|it|safe|delete|disable|terminate|remove)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static bool IsGeneralFeatureQuestionWithCheckedItems(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return false;

            bool startsAsWhatIs = query.StartsWith("what is ", StringComparison.OrdinalIgnoreCase)
                || query.StartsWith("what does ", StringComparison.OrdinalIgnoreCase)
                || query.StartsWith("explain ", StringComparison.OrdinalIgnoreCase);

            return startsAsWhatIs && !CheckedItemRefRegex.IsMatch(query);
        }

        private static bool IsGeneralKnowledgeQuestion(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return false;

            bool startsAsGeneral = query.StartsWith("how do i ", StringComparison.OrdinalIgnoreCase)
                || query.StartsWith("how to ", StringComparison.OrdinalIgnoreCase)
                || query.StartsWith("how does ", StringComparison.OrdinalIgnoreCase)
                || query.StartsWith("which ", StringComparison.OrdinalIgnoreCase);

            return startsAsGeneral && !ItemActionVerbRegex.IsMatch(query);
        }

        private static bool IsAlreadyDisabled(AssistantContextItem item)
        {
            if (item.SourceObject is StartupEntry entry)
                return !entry.IsEnabled;

            if (item.SourceObject is ServiceEntry svc)
                return string.Equals(svc.StartupType, "Disabled", StringComparison.OrdinalIgnoreCase);

            return false;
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

        private static int ComputeTriagePriority(AssistantContextItem item, AssistantResponseCard card, bool isBloat)
        {
            int score = card.Verdict switch
            {
                AssistantVerdict.Suspicious => 500,
                AssistantVerdict.Caution => 300,
                AssistantVerdict.SafeToDisable => 100,
                _ => 0
            };

            if (isBloat)
                score += 120;

            if (item.Metadata.TryGetValue("RiskBand", out var riskBand))
            {
                if (riskBand.Equals("Warning", StringComparison.OrdinalIgnoreCase))
                    score += 80;
                else if (riskBand.Equals("Caution", StringComparison.OrdinalIgnoreCase))
                    score += 40;
            }

            if (item.Metadata.TryGetValue("Signed", out var signed)
                && (signed.Equals("No", StringComparison.OrdinalIgnoreCase)
                    || signed.Equals("Unsigned", StringComparison.OrdinalIgnoreCase)))
            {
                score += 60;
            }

            var path = item.Metadata.TryGetValue("Path", out var metaPath) && !string.IsNullOrWhiteSpace(metaPath)
                ? metaPath
                : item.Subtitle;
            if (!string.IsNullOrWhiteSpace(path))
            {
                var pathLower = path.ToLowerInvariant();
                if (pathLower.Contains(@"\appdata\")
                    || pathLower.Contains(@"\temp\")
                    || pathLower.Contains(@"\programdata\")
                    || pathLower.Contains(@"\users\public\"))
                {
                    score += 50;
                }
            }

            if (item.Metadata.TryGetValue("Cpu", out var cpuText) && TryParsePercentage(cpuText, out var cpu) && cpu >= 10.0)
                score += 40;

            if (item.Metadata.TryGetValue("Memory", out var memText) && TryParseMemoryMb(memText, out var memMb) && memMb >= 500.0)
                score += 30;

            if (item.Metadata.TryGetValue("InStartup", out var inStartup)
                && (inStartup.Equals("Yes", StringComparison.OrdinalIgnoreCase)
                    || inStartup.Equals("True", StringComparison.OrdinalIgnoreCase)))
            {
                score += 20;
            }

            return score;
        }

        private static string BuildTriageBreakdown(int suspiciousCount, int cautionCount, int bloatCount, int safeCount)
        {
            var parts = new List<string>(4);
            if (suspiciousCount > 0) parts.Add($"{suspiciousCount} suspicious");
            if (cautionCount > 0) parts.Add($"{cautionCount} caution");
            if (bloatCount > 0) parts.Add($"{bloatCount} bloatware");
            if (safeCount > 0) parts.Add($"{safeCount} safe-to-disable");
            return string.Join(", ", parts);
        }

        private static bool TryParsePercentage(string? text, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            var cleaned = text.Replace("%", string.Empty, StringComparison.Ordinal).Trim();
            return double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryParseMemoryMb(string? text, out double megabytes)
        {
            megabytes = 0;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            var trimmed = text.Trim();
            double multiplier = 1.0;
            if (trimmed.EndsWith("GB", StringComparison.OrdinalIgnoreCase))
            {
                multiplier = 1024.0;
                trimmed = trimmed.Substring(0, trimmed.Length - 2).Trim();
            }
            else if (trimmed.EndsWith("MB", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed.Substring(0, trimmed.Length - 2).Trim();
            }

            if (!double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                return false;

            megabytes = parsed * multiplier;
            return true;
        }

        private static readonly Regex CoreFollowUpPronounRegex = new(
            @"\b(it|this|that|them|these|those)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static bool IsFollowUpQuery(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return false;

            int wordCount = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
            if (wordCount > 12)
                return false;

            if (CoreFollowUpPronounRegex.IsMatch(query))
                return true;

            if (FollowUpPronounRegex.IsMatch(query) && wordCount <= 5)
                return true;

            return query.Contains("what happens", StringComparison.OrdinalIgnoreCase)
                || query.Contains("stop working", StringComparison.OrdinalIgnoreCase)
                || query.Contains("still work", StringComparison.OrdinalIgnoreCase)
                || query.Contains("will break", StringComparison.OrdinalIgnoreCase)
                || query.Contains("undo", StringComparison.OrdinalIgnoreCase)
                || query.Contains("re-enable", StringComparison.OrdinalIgnoreCase)
                || query.Contains("reenable", StringComparison.OrdinalIgnoreCase)
                || query.Contains("revert", StringComparison.OrdinalIgnoreCase)
                || query.Contains("keep it off", StringComparison.OrdinalIgnoreCase)
                || query.Contains("more detail", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsUndoQuestion(string query)
        {
            return query.Contains("undo", StringComparison.OrdinalIgnoreCase)
                || query.Contains("re-enable", StringComparison.OrdinalIgnoreCase)
                || query.Contains("reenable", StringComparison.OrdinalIgnoreCase)
                || query.Contains("restore", StringComparison.OrdinalIgnoreCase)
                || query.Contains("revert", StringComparison.OrdinalIgnoreCase);
        }

        private static void AppendUndoGuidance(AssistantResponseCard card)
        {
            const string undoNote = "To undo later: re-enable the entry in Startup Manager (or restore its backup/service startup type).";
            if (string.IsNullOrWhiteSpace(card.Recommendation))
            {
                card.Recommendation = undoNote;
            }
            else if (!card.Recommendation.Contains("undo", StringComparison.OrdinalIgnoreCase)
                     && !card.Recommendation.Contains("re-enable", StringComparison.OrdinalIgnoreCase))
            {
                card.Recommendation = $"{card.Recommendation.TrimEnd()} {undoNote}";
            }
        }
    }
}
