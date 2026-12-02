using System.Windows;
using ToolkitGUI.Models.Assistant;
using ToolkitGUI.Services;
using ToolkitGUI.ViewModels;

namespace ToolkitGUI.Views
{
    public partial class SystemHealthView : WorkflowViewBase
    {
        public SystemHealthView()
        {
            InitializeComponent();
            Loaded += OnLoaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (DataContext is IAssistantContextProvider provider)
                AssistantDrawer.BindContext(provider);

            ApplyPendingNavigationContext();
        }

        public void ApplyPendingNavigationContext()
        {
            var context = NavigationService.ConsumePendingContext();
            if (DataContext is SystemHealthViewModel vm)
                vm.ApplyNavigationContext(context);
        }

        private void AskAssistant_Click(object sender, RoutedEventArgs e) => AssistantDrawer.Toggle();
    }
}
