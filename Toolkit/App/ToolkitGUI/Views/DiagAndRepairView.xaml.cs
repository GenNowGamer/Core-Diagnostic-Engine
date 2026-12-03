using System.Windows;
using ToolkitGUI.Models.Assistant;
using ToolkitGUI.ViewModels;

namespace ToolkitGUI.Views
{
    public partial class DiagAndRepairView : WorkflowViewBase
    {
        public DiagAndRepairView()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                ApplyPendingNavigationContext();
                if (DataContext is IAssistantContextProvider provider)
                    AssistantDrawer.BindContext(provider);
            };
        }

        private void AskAssistant_Click(object sender, RoutedEventArgs e) => AssistantDrawer.Toggle();

        public void ApplyPendingNavigationContext()
        {
            if (DataContext is not DiagAndRepairViewModel vm)
                return;

            var context = Services.NavigationService.ConsumePendingContext();
            if (!string.IsNullOrWhiteSpace(context))
                vm.ApplyNavigationContext(context);
        }
    }
}
