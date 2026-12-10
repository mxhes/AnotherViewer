using System.Windows;
using AnotherViewer.Core.Updates;

namespace AnotherViewer.App
{
    public enum InstallChoice { Install, RunThisCopy, StartInstalled }

    /// <summary>Asks whether an unzipped release should install itself (or update / start the installed copy).</summary>
    public partial class InstallDialog : Window
    {
        private readonly InstallPromptKind _kind;

        public InstallDialog(InstallPromptKind kind, AppVersion running, AppVersion? installed, string targetRoot)
        {
            _kind = kind;
            InitializeComponent();
            ThemeManager.Attach(this);
            switch (kind)
            {
                case InstallPromptKind.AlreadyInstalled:
                    TitleText.Text = $"AnotherViewer v{running} is already installed.";
                    DetailText.Text = $"Installed version: v{installed} in {targetRoot}.";
                    OptionsPanel.Visibility = Visibility.Collapsed;
                    PrimaryButton.Content = "Start installed version";
                    SecondaryButton.Content = "Run this copy";
                    break;
                case InstallPromptKind.UpdateInstalled:
                    TitleText.Text = installed is { } old
                        ? $"Update the installed AnotherViewer (v{old} → v{running})?"
                        : $"Update the installed AnotherViewer (→ v{running})?";
                    DetailText.Text = $"It will be replaced in {targetRoot}. Your settings and history are kept. Shortcuts or the collector you leave unticked stay as they are.";
                    PrimaryButton.Content = "Install";
                    SecondaryButton.Content = "Run without installing";
                    break;
                default:
                    TitleText.Text = "Install AnotherViewer?";
                    DetailText.Text = $"AnotherViewer v{running} will be installed to {targetRoot}. No administrator rights are needed.";
                    PrimaryButton.Content = "Install";
                    SecondaryButton.Content = "Run without installing";
                    break;
            }
        }

        public InstallChoice Choice { get; private set; } = InstallChoice.RunThisCopy;
        public bool DontAskAgain => DismissBox.IsChecked == true;
        public InstallOptions Options => new(StartMenuBox.IsChecked == true, DesktopBox.IsChecked == true, CollectorBox.IsChecked == true);

        private void Primary_Click(object sender, RoutedEventArgs e)
        {
            Choice = _kind == InstallPromptKind.AlreadyInstalled ? InstallChoice.StartInstalled : InstallChoice.Install;
            DialogResult = true;
        }

        private void Secondary_Click(object sender, RoutedEventArgs e)
        {
            Choice = InstallChoice.RunThisCopy;
            DialogResult = false;
        }
    }
}
