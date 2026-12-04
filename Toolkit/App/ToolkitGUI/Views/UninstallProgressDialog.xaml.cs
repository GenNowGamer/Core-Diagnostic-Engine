using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using ToolkitGUI.Services;

namespace ToolkitGUI.Views
{
    public sealed class UninstallProgressStep : INotifyPropertyChanged
    {
        private string _statusGlyph = "○";
        private Brush _statusBrush;
        private string _detail = string.Empty;

        public UninstallProgressStep(string title, Brush pendingBrush)
        {
            Title = title;
            _statusBrush = pendingBrush;
        }

        public string Title { get; }

        public string StatusGlyph
        {
            get => _statusGlyph;
            set { _statusGlyph = value; OnPropertyChanged(); }
        }

        public Brush StatusBrush
        {
            get => _statusBrush;
            set { _statusBrush = value; OnPropertyChanged(); }
        }

        public string Detail
        {
            get => _detail;
            set
            {
                _detail = value ?? string.Empty;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DetailVisibility));
            }
        }

        public Visibility DetailVisibility =>
            string.IsNullOrWhiteSpace(_detail) ? Visibility.Collapsed : Visibility.Visible;

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public partial class UninstallProgressDialog : Window
    {
        private static readonly Brush DoneBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#22C55E"));
        private static readonly Brush WarningBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F59E0B"));
        private static readonly Brush ErrorBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#EF4444"));

        private readonly Func<UninstallProgressDialog, Task> _work;
        private bool _isRunning = true;
        private bool _started;

        public ObservableCollection<UninstallProgressStep> Steps { get; } = new();

        public UninstallProgressDialog(
            string programName,
            string methodHint,
            IEnumerable<string> stepTitles,
            Func<UninstallProgressDialog, Task> work)
        {
            InitializeComponent();
            WindowSizingHelper.EnableAdaptiveDialog(this);

            _work = work ?? throw new ArgumentNullException(nameof(work));

            HeaderTitleText.Text = $"Uninstalling {programName}";
            HeaderSubtitleText.Text = $"Method: {methodHint}";

            var pendingBrush = ResolveThemeBrush("TextSecondaryBrush", Brushes.Gray);
            foreach (var title in stepTitles)
            {
                Steps.Add(new UninstallProgressStep(title, pendingBrush));
            }

            StepsItemsControl.ItemsSource = Steps;
            Loaded += UninstallProgressDialog_Loaded;
            Closing += UninstallProgressDialog_Closing;
        }

        private async void UninstallProgressDialog_Loaded(object sender, RoutedEventArgs e)
        {
            if (_started) return;
            _started = true;

            try
            {
                await _work(this);
                if (_isRunning)
                {
                    MarkFinished("Uninstall workflow completed.");
                }
            }
            catch (Exception ex)
            {
                MarkFinished($"Uninstall workflow encountered an unexpected error: {ex.Message}", isError: true);
            }
        }

        private void UninstallProgressDialog_Closing(object? sender, CancelEventArgs e)
        {
            if (_isRunning)
            {
                e.Cancel = true;
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            if (!_isRunning)
            {
                DialogResult = true;
                Close();
            }
        }

        public void SetStepRunning(int index, string? detail = null)
        {
            Dispatcher.Invoke(() =>
            {
                if (!IsValidIndex(index)) return;
                var step = Steps[index];
                step.StatusGlyph = "⟳";
                step.StatusBrush = ResolveThemeBrush("AccentBlueBrush", Brushes.DodgerBlue);
                if (detail != null) step.Detail = detail;
            });
        }

        public void SetStepCompleted(int index, string? detail = null)
        {
            Dispatcher.Invoke(() =>
            {
                if (!IsValidIndex(index)) return;
                var step = Steps[index];
                step.StatusGlyph = "✓";
                step.StatusBrush = DoneBrush;
                if (detail != null) step.Detail = detail;
            });
        }

        public void SetStepWarning(int index, string? detail = null)
        {
            Dispatcher.Invoke(() =>
            {
                if (!IsValidIndex(index)) return;
                var step = Steps[index];
                step.StatusGlyph = "⚠";
                step.StatusBrush = WarningBrush;
                if (detail != null) step.Detail = detail;
            });
        }

        public void SetStepFailed(int index, string? detail = null)
        {
            Dispatcher.Invoke(() =>
            {
                if (!IsValidIndex(index)) return;
                var step = Steps[index];
                step.StatusGlyph = "✕";
                step.StatusBrush = ErrorBrush;
                if (detail != null) step.Detail = detail;
            });
        }

        public void SetStepSkipped(int index, string? detail = null)
        {
            Dispatcher.Invoke(() =>
            {
                if (!IsValidIndex(index)) return;
                var step = Steps[index];
                step.StatusGlyph = "–";
                step.StatusBrush = ResolveThemeBrush("TextSecondaryBrush", Brushes.Gray);
                if (detail != null) step.Detail = detail;
            });
        }

        public void MarkFinished(string summaryText, bool isError = false)
        {
            Dispatcher.Invoke(() =>
            {
                _isRunning = false;
                ActivityProgressBar.Visibility = Visibility.Collapsed;
                SummaryTextBlock.Text = summaryText;
                SummaryTextBlock.Foreground = isError
                    ? ErrorBrush
                    : ResolveThemeBrush("TextPrimaryBrush", Brushes.White);
                SummaryBorder.Visibility = Visibility.Visible;
                CloseButton.IsEnabled = true;
                CloseButton.Focus();
            });
        }

        private bool IsValidIndex(int index) => index >= 0 && index < Steps.Count;

        private Brush ResolveThemeBrush(string key, Brush fallback)
        {
            if (TryFindResource(key) is Brush b) return b;
            return fallback;
        }
    }
}
