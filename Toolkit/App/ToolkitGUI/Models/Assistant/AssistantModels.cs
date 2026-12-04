using System;
using System.Collections.Generic;

namespace ToolkitGUI.Models.Assistant
{
    public enum AssistantVerdict
    {
        None = 0,
        Essential = 1,
        KeepRecommended = 2,
        SafeToDisable = 3,
        Caution = 4,
        Suspicious = 5
    }

    /// <summary>
    /// Normalized representation of a checked or referenced result row from any CDE tool.
    /// </summary>
    public sealed class AssistantContextItem
    {
        public string ToolId { get; set; } = string.Empty;
        public string ItemType { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public Dictionary<string, string> Metadata { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public object? SourceObject { get; set; }
    }

    /// <summary>
    /// Implemented by each CDE tool/workflow ViewModel to expose checked items and context to the Assistant drawer.
    /// </summary>
    public interface IAssistantContextProvider
    {
        string ToolId { get; }
        string ToolDisplayName { get; }
        string? UiSummary => null;
        IReadOnlyList<string> QuickPrompts { get; }
        IReadOnlyList<AssistantContextItem> GetCheckedItems();
        IReadOnlyList<AssistantContextItem> GetAllItems() => Array.Empty<AssistantContextItem>();
        IReadOnlyList<AssistantContextItem> FindItemsByName(string query);
        bool CanClearCheckedItems => false;
        void ClearCheckedItems() { }
        event EventHandler? ContextChanged;
    }

    public sealed class AssistantResponseCard
    {
        public string Title { get; set; } = string.Empty;
        public AssistantVerdict Verdict { get; set; } = AssistantVerdict.None;
        public string VerdictLabel { get; set; } = string.Empty;
        public string Summary { get; set; } = string.Empty;
        public List<string> Evidence { get; set; } = new();
        public string Recommendation { get; set; } = string.Empty;
        public string SourceReference { get; set; } = string.Empty;

        public bool HasVerdict => Verdict != AssistantVerdict.None && !string.IsNullOrWhiteSpace(VerdictLabel);
        public bool HasEvidence => Evidence.Count > 0;
        public bool HasRecommendation => !string.IsNullOrWhiteSpace(Recommendation);
        public bool HasSourceReference => !string.IsNullOrWhiteSpace(SourceReference);

        public static string StripBackticks(string? text)
        {
            return string.IsNullOrEmpty(text) ? string.Empty : text.Replace("`", string.Empty);
        }

        public string BuildWorkOrderCopyText()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(StripBackticks(Title));
            if (HasVerdict)
                sb.Append($" [{VerdictLabel}]");
            sb.AppendLine();

            if (!string.IsNullOrWhiteSpace(Summary))
                sb.AppendLine(StripBackticks(Summary));

            foreach (var ev in Evidence)
            {
                if (!string.IsNullOrWhiteSpace(ev))
                    sb.AppendLine($"• {StripBackticks(ev)}");
            }

            if (HasRecommendation)
                sb.AppendLine($"Recommendation: {StripBackticks(Recommendation)}");

            return sb.ToString().TrimEnd();
        }
    }

    public sealed class AssistantMessage
    {
        public bool IsUser { get; set; }
        public bool IsCloudResponse { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public string Text { get; set; } = string.Empty;
        public string SourceLabel { get; set; } = string.Empty;
        public List<AssistantResponseCard> Cards { get; set; } = new();
        public List<string> SuggestedPrompts { get; set; } = new();

        public bool IsAssistant => !IsUser;
        public bool HasText => !string.IsNullOrWhiteSpace(Text);
        public bool HasCards => Cards.Count > 0;
        public bool HasSuggestedPrompts => SuggestedPrompts.Count > 0;
        public bool HasSourceLabel => !string.IsNullOrWhiteSpace(SourceLabel);
        public bool ShowCloudActions => IsAssistant && IsCloudResponse && HasText && !HasCards;
        public string TimestampDisplay => Timestamp.ToString("HH:mm");
    }
}
