using System.Windows;
using ToolkitGUI.Models.Assistant;
using ToolkitGUI.ViewModels;

namespace ToolkitGUI.Views
{
    public partial class TempFileCleanerView : WorkflowViewBase
    {
        private readonly TempFileCleanerViewModel _vm;

        public TempFileCleanerView()
        {
            InitializeComponent();
            _vm = new TempFileCleanerViewModel();
            DataContext = _vm;
            AssistantDrawer.BindContext(_vm);
        }

        private void AskAssistant_Click(object sender, RoutedEventArgs e) => AssistantDrawer.Toggle();
    }
}
