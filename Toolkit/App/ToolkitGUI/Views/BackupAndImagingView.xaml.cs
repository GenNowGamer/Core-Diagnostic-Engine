using System.Windows;
using ToolkitGUI.Models.Assistant;

namespace ToolkitGUI.Views {
    public partial class BackupAndImagingView : WorkflowViewBase {
        public BackupAndImagingView() {
            InitializeComponent();
            Loaded += (_, _) => {
                if (DataContext is IAssistantContextProvider provider)
                    AssistantDrawer.BindContext(provider);
            };
        }

        private void AskAssistant_Click(object sender, RoutedEventArgs e) => AssistantDrawer.Toggle();
    }
}
