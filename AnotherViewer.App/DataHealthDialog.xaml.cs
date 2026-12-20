using System.Windows;

namespace AnotherViewer.App
{
    /// <summary>Shows <see cref="AnotherViewer.Core.ViewModels.DataHealthViewModel"/>: history size, gaps, thinning and a database backup.</summary>
    public partial class DataHealthDialog : Window
    {
        public DataHealthDialog()
        {
            InitializeComponent();
            ThemeManager.Attach(this);
        }
    }
}
