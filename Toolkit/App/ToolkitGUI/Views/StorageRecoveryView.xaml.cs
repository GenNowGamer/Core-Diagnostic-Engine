using System.Windows;
using System.Windows.Controls;
using ToolkitGUI.ViewModels;

namespace ToolkitGUI.Views
{
    public partial class StorageRecoveryView : UserControl
    {
        private readonly StorageRecoveryViewModel _vm;

        public StorageRecoveryView()
        {
            InitializeComponent();
            _vm = new StorageRecoveryViewModel();
            DataContext = _vm;
            AssistantDrawer.BindContext(_vm);
        }

        private void AskAssistant_Click(object sender, RoutedEventArgs e) => AssistantDrawer.Toggle();
    }
}
