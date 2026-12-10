using System;
using System.Collections.Generic;
using System.Windows;

namespace AnotherViewer.App
{
    public partial class UninstallDialog : Window
    {
        private readonly Func<bool, IReadOnlyList<string>> _targets;

        public UninstallDialog(Func<bool, IReadOnlyList<string>> targets)
        {
            _targets = targets;
            InitializeComponent();
            ThemeManager.Attach(this);
            DataBox_Changed(this, new RoutedEventArgs());
        }

        public bool IncludeData => DataBox.IsChecked == true;

        private void DataBox_Changed(object sender, RoutedEventArgs e)
        {
            if (TargetsText == null) return;
            TargetsText.Text = string.Join(Environment.NewLine, _targets(IncludeData));
        }

        private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    }
}
