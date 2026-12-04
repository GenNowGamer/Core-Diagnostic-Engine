using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ToolkitGUI.Models.Assistant;
using ToolkitGUI.Services;
using ToolkitGUI.Services.Assistant;

namespace ToolkitGUI.Controls
{
    public partial class AssistantDrawerControl : UserControl
    {
        public static readonly DependencyProperty HasActiveWorkOrderProperty =
            DependencyProperty.Register(
                nameof(HasActiveWorkOrder),
                typeof(bool),
                typeof(AssistantDrawerControl),
                new PropertyMetadata(false));

        public bool HasActiveWorkOrder
        {
            get => (bool)GetValue(HasActiveWorkOrderProperty);
            set => SetValue(HasActiveWorkOrderProperty, value);
        }

        private readonly AssistantEngine _engine = new();
        private readonly ObservableCollection<AssistantMessage> _messages = new();
        private readonly List<string> _queryHistory = new();
        private int _historyIndex = -1;
        private IAssistantContextProvider? _contextProvider;
        private bool _suppressSuggestions;
        private bool _isAsking;

        public event EventHandler? CloseRequested;

        public bool IsOpen => Visibility == Visibility.Visible;

        public AssistantDrawerControl()
        {
            InitializeComponent();
            MessagesList.ItemsSource = _messages;
            AddWelcomeMessage();
            CloudAiConfigService.ConfigChanged += OnCloudAiConfigChanged;
            Unloaded += (_, _) => CloudAiConfigService.ConfigChanged -= OnCloudAiConfigChanged;
        }

        private void OnCloudAiConfigChanged(object? sender, EventArgs e)
        {
            _engine.ClearCloudAiFailure();
            Dispatcher.InvokeAsync(RefreshSearchModeIndicator);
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
            RefreshWorkOrderState();
        }

        public void Toggle()
        {
            Visibility = IsOpen ? Visibility.Collapsed : Visibility.Visible;
            if (IsOpen)
            {
                RefreshContextBadge();
                RefreshSearchModeIndicator();
                RefreshWorkOrderState();
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    QueryInputBox.Focus();
                    Keyboard.Focus(QueryInputBox);
                }));
            }
        }

        private void RefreshWorkOrderState()
        {
            HasActiveWorkOrder = WorkOrderService.GetActiveWorkOrder() != null;
        }

        public void RefreshContextBadge()
        {
            var count = _contextProvider?.GetCheckedItems().Count ?? 0;
            ContextBadgeText.Text = count > 0
                ? $"Attached: {count} checked {(count == 1 ? "item" : "items")}"
                : "No items checked — general help mode";
            ClearCheckedBtn.Visibility = count > 0 && (_contextProvider?.CanClearCheckedItems == true)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private async void RefreshSearchModeIndicator()
        {
            bool cloudActive = _engine.IsCloudAiActive;
            if (cloudActive && _engine.LastCloudAiFailed)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    SearchModeText.Text = "Offline Fallback";
                    SearchModeBadge.ToolTip = $"Cloud AI unavailable ({_engine.LastCloudAiError ?? "offline"}) — using offline engine.";
                    if (TryFindResource("AccentYellowBrush") is Brush brush)
                        SearchModeDot.Fill = brush;
                });
                return;
            }

            if (cloudActive)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    SearchModeText.Text = "Cloud AI (Gemini)";
                    SearchModeBadge.ToolTip = "Cloud AI (Gemini) is enabled. Prompts are read-only, PII-scrubbed, and fall back to offline mode when disconnected.";
                    if (TryFindResource("AccentBlueBrush") is Brush brush)
                        SearchModeDot.Fill = brush;
                });
                return;
            }

            bool semantic = await System.Threading.Tasks.Task.Run(() => _engine.IsSemanticSearchActive);
            await Dispatcher.InvokeAsync(() =>
            {
                SearchModeText.Text = semantic ? "Semantic Search" : "Keyword Mode";
                SearchModeBadge.ToolTip = "Semantic Search uses local ONNX embeddings when available (live Windows); Keyword Mode uses offline BM25 + synonym matching (WinPE / fallback).";
                var brushKey = semantic ? "AccentGreenBrush" : "AccentYellowBrush";
                if (TryFindResource(brushKey) is Brush brush)
                    SearchModeDot.Fill = brush;
            });
        }

        private void ClearChecked_Click(object sender, RoutedEventArgs e)
        {
            _contextProvider?.ClearCheckedItems();
            RefreshContextBadge();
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

        private async void SubmitQuery(string query)
        {
            if (_isAsking)
                return;

            var trimmed = (query ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
                return;

            _suppressSuggestions = true;
            QueryInputBox.Text = string.Empty;
            SuggestionsList.Visibility = Visibility.Collapsed;
            SuggestionsList.SelectedItem = null;
            _suppressSuggestions = false;

            if (_queryHistory.Count == 0 || !string.Equals(_queryHistory[^1], trimmed, StringComparison.OrdinalIgnoreCase))
                _queryHistory.Add(trimmed);
            _historyIndex = -1;

            _messages.Add(new AssistantMessage
            {
                IsUser = true,
                Text = trimmed
            });
            ChatScrollViewer.ScrollToEnd();

            _isAsking = true;
            AskSendButton.IsEnabled = false;
            AskSendButton.Content = "...";
            try
            {
                var response = await _engine.AskAsync(trimmed, _contextProvider);
                _messages.Add(response);
                RefreshSearchModeIndicator();
                RefreshWorkOrderState();
                ChatScrollViewer.ScrollToEnd();
            }
            finally
            {
                _isAsking = false;
                AskSendButton.IsEnabled = true;
                AskSendButton.Content = "Ask";
            }
        }

        private void Send_Click(object sender, RoutedEventArgs e)
        {
            SubmitQuery(QueryInputBox.Text);
        }

        private void PromptChip_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && (btn.Tag as string ?? btn.Content as string) is string prompt)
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

        private async void AddToWorkOrder_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not AssistantResponseCard card)
                return;

            bool added = WorkOrderService.AppendTechnicianNote(card.BuildWorkOrderCopyText());
            if (!added)
                RefreshWorkOrderState();

            btn.Content = added ? "Added ✓" : "No active WO";
            await System.Threading.Tasks.Task.Delay(1200);
            btn.Content = "Add to Work Order";
        }

        private async void CopyCloudMessage_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not AssistantMessage msg || string.IsNullOrWhiteSpace(msg.Text))
                return;

            try
            {
                Clipboard.SetText(msg.Text);
                btn.Content = "Copied ✓";
                await System.Threading.Tasks.Task.Delay(1200);
                btn.Content = "Copy";
            }
            catch
            {
                // Ignore clipboard lock errors
            }
        }

        private async void AddCloudMessageToWorkOrder_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not AssistantMessage msg || string.IsNullOrWhiteSpace(msg.Text))
                return;

            bool added = WorkOrderService.AppendTechnicianNote(msg.Text);
            if (!added)
                RefreshWorkOrderState();

            btn.Content = added ? "Added ✓" : "No active WO";
            await System.Threading.Tasks.Task.Delay(1200);
            btn.Content = "Add to Work Order";
        }

        private void UserControl_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (SuggestionsList.Visibility == Visibility.Visible)
                {
                    SuggestionsList.Visibility = Visibility.Collapsed;
                    SuggestionsList.SelectedItem = null;
                    e.Handled = true;
                    return;
                }

                Close_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
        }

        private void QueryInputBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            bool suggestionsOpen = SuggestionsList.Visibility == Visibility.Visible && SuggestionsList.Items.Count > 0;

            if (e.Key == Key.Down)
            {
                if (suggestionsOpen)
                {
                    int next = SuggestionsList.SelectedIndex + 1;
                    if (next >= SuggestionsList.Items.Count)
                        next = 0;
                    SuggestionsList.SelectedIndex = next;
                    SuggestionsList.ScrollIntoView(SuggestionsList.SelectedItem);
                    e.Handled = true;
                    return;
                }

                if (_historyIndex >= 0)
                {
                    _historyIndex++;
                    _suppressSuggestions = true;
                    if (_historyIndex >= _queryHistory.Count)
                    {
                        _historyIndex = -1;
                        QueryInputBox.Text = string.Empty;
                    }
                    else
                    {
                        QueryInputBox.Text = _queryHistory[_historyIndex];
                        QueryInputBox.CaretIndex = QueryInputBox.Text.Length;
                    }
                    _suppressSuggestions = false;
                    e.Handled = true;
                }
                return;
            }

            if (e.Key == Key.Up)
            {
                if (suggestionsOpen)
                {
                    int prev = SuggestionsList.SelectedIndex <= 0
                        ? SuggestionsList.Items.Count - 1
                        : SuggestionsList.SelectedIndex - 1;
                    SuggestionsList.SelectedIndex = prev;
                    SuggestionsList.ScrollIntoView(SuggestionsList.SelectedItem);
                    e.Handled = true;
                    return;
                }

                if (_queryHistory.Count > 0 && (string.IsNullOrWhiteSpace(QueryInputBox.Text) || _historyIndex >= 0))
                {
                    if (_historyIndex < 0)
                        _historyIndex = _queryHistory.Count - 1;
                    else if (_historyIndex > 0)
                        _historyIndex--;

                    _suppressSuggestions = true;
                    QueryInputBox.Text = _queryHistory[_historyIndex];
                    QueryInputBox.CaretIndex = QueryInputBox.Text.Length;
                    _suppressSuggestions = false;
                    e.Handled = true;
                }
                return;
            }

            if (e.Key == Key.Tab && suggestionsOpen)
            {
                var chosen = SuggestionsList.SelectedItem as string ?? SuggestionsList.Items[0] as string;
                if (!string.IsNullOrWhiteSpace(chosen))
                {
                    e.Handled = true;
                    SubmitQuery(chosen);
                }
                return;
            }

            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (suggestionsOpen && SuggestionsList.SelectedItem is string chosen)
                    SubmitQuery(chosen);
                else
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
                SuggestionsList.SelectedIndex = -1;
                SuggestionsList.Visibility = Visibility.Visible;
            }
            else
            {
                SuggestionsList.Visibility = Visibility.Collapsed;
            }
        }

        private void SuggestionsList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (SuggestionsList.SelectedItem is string chosen)
            {
                SuggestionsList.SelectedItem = null;
                SubmitQuery(chosen);
            }
        }
    }
}
