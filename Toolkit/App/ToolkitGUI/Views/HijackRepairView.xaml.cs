using System.Windows;
using ToolkitGUI.Models.Assistant;
using ToolkitGUI.Services;

namespace ToolkitGUI.Views
{
    public partial class HijackRepairView : WorkflowViewBase
    {
        public HijackRepairView()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                if (DataContext is IAssistantContextProvider provider)
                    AssistantDrawer.BindContext(provider);
            };
        }

        public void ApplyPendingNavigationContext()
        {
            // Reserved for symptom-flow navigation context; ensures cached view receives updates.
            _ = NavigationService.ConsumePendingContext();
        }

        private void AskAssistant_Click(object sender, RoutedEventArgs e) => AssistantDrawer.Toggle();
    }
}
