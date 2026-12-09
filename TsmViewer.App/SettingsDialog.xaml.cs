using System;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using TsmViewer.Core;

namespace TsmViewer.App
{
    /// <summary>
    /// Interaction logic for SettingsDialog.xaml
    /// </summary>
    public partial class SettingsDialog : Window
    {
        private readonly Settings _originalSettings;

        public SettingsDialog()
        {
            InitializeComponent();
            _originalSettings = new Settings
            {
                TsmAppDataPath = SettingsManager.CurrentSettings.TsmAppDataPath,
                ItemNamesCsvPath = SettingsManager.CurrentSettings.ItemNamesCsvPath
            };
            DataContext = SettingsManager.CurrentSettings;
        }

        private void BrowseTsmPath_Click(object sender, RoutedEventArgs e)
        {
            var openFileDialog = new OpenFileDialog
            {
                Filter = "TSM AppData files (*.lua)|*.lua|All files (*.*)|*.*",
                Multiselect = false
            };

            if (openFileDialog.ShowDialog() == true)
            {
                TsmPathTextBox.Text = openFileDialog.FileName;
            }
        }

        private void BrowseItemNamesPath_Click(object sender, RoutedEventArgs e)
        {
            var openFileDialog = new OpenFileDialog
            {
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                Multiselect = false
            };

            if (openFileDialog.ShowDialog() == true)
            {
                ItemNamesPathTextBox.Text = openFileDialog.FileName;
            }
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            // Save settings
            SettingsManager.SaveSettings();
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            // Revert to original settings
            SettingsManager.CurrentSettings.TsmAppDataPath = _originalSettings.TsmAppDataPath;
            SettingsManager.CurrentSettings.ItemNamesCsvPath = _originalSettings.ItemNamesCsvPath;
            DialogResult = false;
            Close();
        }
    }
}