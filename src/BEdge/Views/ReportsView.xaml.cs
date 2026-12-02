using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using BEdge.Core;
using BEdge.ViewModels;
using Microsoft.Win32;

namespace BEdge.Views
{
    public partial class ReportsView : UserControl
    {
        private readonly AppState _state = AppState.Instance;

        public ReportsView()
        {
            InitializeComponent();
            LogsGrid.ItemsSource = _state.Logs;
            _state.ScanCompleted += () => Dispatcher.BeginInvoke(new Action(RefreshPreview));
            IsVisibleChanged += (_, __) => { if (IsVisible) RefreshPreview(); };
        }

        private void RefreshPreview()
        {
            if (_state.Scan != null)
                PreviewBox.Text = ReportGenerator.GenerateTxt(_state.Scan, _state.LastOperation, _state.LastVerification);
        }

        private void ExportHtml_Click(object sender, RoutedEventArgs e) => Export("html", "HTML Report|*.html");
        private void ExportTxt_Click(object sender, RoutedEventArgs e) => Export("txt", "Text Report|*.txt");
        private void ExportJson_Click(object sender, RoutedEventArgs e) => Export("json", "JSON Report|*.json");

        private void Export(string ext, string filter)
        {
            if (_state.Scan == null)
            {
                MessageBox.Show("Run a system scan first before exporting a report.", "No Scan Data", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dlg = new SaveFileDialog { Filter = filter, FileName = $"BEdge_Report_{DateTime.Now:yyyyMMdd_HHmmss}.{ext}" };
            if (dlg.ShowDialog() == true)
            {
                ReportGenerator.Export(dlg.FileName, ext, _state.Scan, _state.LastOperation, _state.LastVerification);
                MessageBox.Show("Report exported to:\n" + dlg.FileName, "Report Exported", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void OpenReports_Click(object sender, RoutedEventArgs e)
        {
            if (Directory.Exists(KnownPaths.ReportsDir))
                Process.Start(new ProcessStartInfo(KnownPaths.ReportsDir) { UseShellExecute = true });
        }

        private void OpenLogs_Click(object sender, RoutedEventArgs e)
        {
            if (Directory.Exists(KnownPaths.LogsDir))
                Process.Start(new ProcessStartInfo(KnownPaths.LogsDir) { UseShellExecute = true });
        }
    }
}
