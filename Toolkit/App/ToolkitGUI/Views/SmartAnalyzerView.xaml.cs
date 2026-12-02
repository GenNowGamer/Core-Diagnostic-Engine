using System.Windows;
using System.Windows.Controls;
using ToolkitGUI.ViewModels;

namespace ToolkitGUI.Views
{
    public partial class SmartAnalyzerView : UserControl
    {
        private readonly SmartAnalyzerViewModel _vm;

        public SmartAnalyzerView()
        {
            InitializeComponent();
            _vm = new SmartAnalyzerViewModel();
            DataContext = _vm;
            AssistantDrawer.BindContext(_vm);
            Loaded += async (_, _) => await _vm.ScanAsync();
        }

        private void AskAssistant_Click(object sender, RoutedEventArgs e)
        {
            AssistantDrawer.Toggle();
        }

        private void AssistantSelectCheckBox_Click(object sender, RoutedEventArgs e)
        {
            _vm.NotifyAssistantContextChanged();
        }
    }
}
