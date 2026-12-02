using System.Windows;
using ToolkitGUI.Models.Assistant;

namespace ToolkitGUI.Views {
    public partial class OSRepairView : WorkflowViewBase {
        public OSRepairView() {
            InitializeComponent();
            Loaded += (_, _) => {
                if (DataContext is IAssistantContextProvider provider)
                    AssistantDrawer.BindContext(provider);
            };
        }

        private void AskAssistant_Click(object sender, RoutedEventArgs e) => AssistantDrawer.Toggle();
    }
}
