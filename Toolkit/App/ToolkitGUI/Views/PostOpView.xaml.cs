using System.Windows;
using ToolkitGUI.Models.Assistant;

namespace ToolkitGUI.Views
{
    public partial class PostOpView : WorkflowViewBase
    {
        public PostOpView()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                if (DataContext is IAssistantContextProvider provider)
                    AssistantDrawer.BindContext(provider);
            };
        }

        private void AskAssistant_Click(object sender, RoutedEventArgs e) => AssistantDrawer.Toggle();
    }
}
