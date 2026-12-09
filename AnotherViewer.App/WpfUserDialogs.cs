using AnotherViewer.Core;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.App
{
    /// <summary>WPF implementation of the dialogs the view models ask for.</summary>
    public sealed class WpfUserDialogs : IUserDialogs
    {
        private readonly SettingsManager _settings;

        public WpfUserDialogs(SettingsManager settings) { _settings = settings; }

        private static Window? Owner => Application.Current?.MainWindow;

        public void Info(string message, string title) =>
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

        public void Warning(string message, string title) =>
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

        public void Error(string message, string title) =>
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);

        public bool Confirm(string message, string title) =>
            MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

        public string? PickOpenFile(string filter)
        {
            var dialog = new OpenFileDialog { Filter = filter };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        public string? PickSaveFile(string filter, string defaultFileName)
        {
            var dialog = new SaveFileDialog { Filter = filter, DefaultExt = ".csv", FileName = defaultFileName };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        public string? ChooseFile(IReadOnlyList<string> candidates)
        {
            var list = new ListBox { ItemsSource = candidates, SelectedIndex = 0, Margin = new Thickness(10) };
            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Right };
            var panel = new DockPanel();
            DockPanel.SetDock(ok, Dock.Bottom);
            panel.Children.Add(ok);
            panel.Children.Add(list);

            var dialog = new Window
            {
                Title = "Select TSM data file",
                Width = 720,
                Height = 260,
                Content = panel,
                WindowStartupLocation = WindowStartupLocation.CenterScreen
            };
            ok.Click += (_, _) => dialog.DialogResult = true;
            list.MouseDoubleClick += (_, _) => dialog.DialogResult = true;

            ThemeManager.Attach(dialog);
            return dialog.ShowDialog() == true ? list.SelectedItem as string : null;
        }

        public string? PromptText(string prompt, string title, string initial)
        {
            var label = new TextBlock { Text = prompt, Margin = new Thickness(12, 12, 12, 4) };
            var box = new TextBox { Text = initial, Margin = new Thickness(12, 0, 12, 8) };
            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 0, 12, 12) };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            var panel = new StackPanel();
            panel.Children.Add(label);
            panel.Children.Add(box);
            panel.Children.Add(buttons);

            var dialog = new Window
            {
                Title = title,
                Width = 360,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                Content = panel,
                Owner = Owner,
                WindowStartupLocation = Owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
            };
            ok.Click += (_, _) => dialog.DialogResult = true;
            dialog.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };

            ThemeManager.Attach(dialog);
            return dialog.ShowDialog() == true ? box.Text : null;
        }

        public bool ShowSettings()
        {
            var dialog = new SettingsDialog(_settings) { Owner = Owner };
            return dialog.ShowDialog() == true;
        }
    }
}
