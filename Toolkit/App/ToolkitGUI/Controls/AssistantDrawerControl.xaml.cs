using System;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ToolkitGUI.Models.Assistant;
using ToolkitGUI.Services.Assistant;

namespace ToolkitGUI.Controls
{
    public partial class AssistantDrawerControl : UserControl
    {
        private readonly AssistantEngine _engine = new();
        private readonly ObservableCollection<AssistantMessage> _messages = new();
        private IAssistantContextProvider? _contextProvider;
        private bool _suppressSuggestions;

        public event EventHandler? CloseRequested;

        public bool IsOpen => Visibility == Visibility.Visible;

        public AssistantDrawerControl()
        {
            InitializeComponent();
            MessagesList.ItemsSource = _messages;
            AddWelcomeMessage();
        }

        public void BindContext(IAssistantContextProvider provider)
        {
            if (_contextProvider != null)
            {
                _contextProvider.ContextChanged -= OnProviderContextChanged;
                if (!string.Equals(_contextProvider.ToolId, provider.ToolId, StringComparison.OrdinalIgnoreCase))
                    _engine.ResetSession();
            }

            _contextProvider = provider;
            _contextProvider.ContextChanged += OnProviderContextChanged;

            ToolScopeText.Text = $"Scoped to {provider.ToolDisplayName}";
            QuickPromptsList.ItemsSource = provider.QuickPrompts;
            RefreshContextBadge();
        }

        public void Toggle()
        {
            Visibility = IsOpen ? Visibility.Collapsed : Visibility.Visible;
            if (IsOpen)
            {
                RefreshContextBadge();
                QueryInputBox.Focus();
            }
        }

        public void RefreshContextBadge()
        {
            var count = _contextProvider?.GetCheckedItems().Count ?? 0;
            ContextBadgeText.Text = count > 0
                ? $"Attached: {count} checked {(count == 1 ? "item" : "items")}"
                : "No items checked — general help mode";
        }

        private void OnProviderContextChanged(object? sender, EventArgs e)
        {
            Dispatcher.Invoke(RefreshContextBadge);
        }

        private void AddWelcomeMessage()
        {
            _messages.Add(new AssistantMessage
            {
                IsUser = false,
                Text = "Ask any question about CDE tools/workflows, or check result rows to analyze whether they are safe to disable or delete."
            });
        }

        private void SubmitQuery(string query)
        {
            var trimmed = (query ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
                return;

            _suppressSuggestions = true;
            QueryInputBox.Text = string.Empty;
            SuggestionsList.Visibility = Visibility.Collapsed;
            _suppressSuggestions = false;

            _messages.Add(new AssistantMessage
            {
                IsUser = true,
                Text = trimmed
            });

            var response = _engine.Ask(trimmed, _contextProvider);
            _messages.Add(response);
            ChatScrollViewer.ScrollToEnd();
        }

        private void Send_Click(object sender, RoutedEventArgs e)
        {
            SubmitQuery(QueryInputBox.Text);
        }

        private void PromptChip_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as Button)?.Content is string prompt)
                SubmitQuery(prompt);
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            _engine.ResetSession();
            _messages.Clear();
            AddWelcomeMessage();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Visibility = Visibility.Collapsed;
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        private async void CopyCard_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not AssistantResponseCard card)
                return;

            try
            {
                Clipboard.SetText(card.BuildWorkOrderCopyText());
                btn.Content = "Copied ✓";
                await System.Threading.Tasks.Task.Delay(1200);
                btn.Content = "Copy";
            }
            catch
            {
                // Ignore clipboard lock errors from other processes
            }
        }

        private void QueryInputBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                SubmitQuery(QueryInputBox.Text);
            }
        }

        private void QueryInputBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressSuggestions)
                return;

            var suggestions = _engine.GetSuggestions(QueryInputBox.Text, _contextProvider);
            if (suggestions.Count > 0)
            {
                SuggestionsList.ItemsSource = suggestions;
                SuggestionsList.Visibility = Visibility.Visible;
            }
            else
            {
                SuggestionsList.Visibility = Visibility.Collapsed;
            }
        }

        private void SuggestionsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SuggestionsList.SelectedItem is string chosen)
            {
                SuggestionsList.SelectedItem = null;
                SubmitQuery(chosen);
            }
        }
    }
}
