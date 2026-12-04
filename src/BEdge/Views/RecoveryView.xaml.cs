using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BEdge.Core;
using BEdge.ViewModels;

namespace BEdge.Views
{
    public partial class RecoveryView : UserControl
    {
        private readonly AppState _state = AppState.Instance;
        private OperationRecord _selected;

        public RecoveryView()
        {
            InitializeComponent();
            Loaded += (_, __) => Refresh();
        }

        public void Refresh()
        {
            _state.RefreshOperations();
            OpsList.ItemsSource = _state.Operations;
            if (_state.Operations.Count > 0 && OpsList.SelectedItem == null)
                OpsList.SelectedIndex = 0;
            else if (_state.Operations.Count == 0)
            {
                _selected = null;
                SelectedOpTitle.Text = "No recorded operations yet";
                SelectedOpMeta.Text = "Backups and operation logs will appear here automatically after you remove Edge or clean leftovers.";
                ActionsGrid.ItemsSource = null;
                InstructionsBox.Text = RecoveryManager.GetRecoveryInstructions(null);
                BtnRestoreReg.IsEnabled = false;
                BtnRestoreAll.IsEnabled = false;
            }
        }

        private void OpsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _selected = OpsList.SelectedItem as OperationRecord;
            if (_selected == null) return;
            SelectedOpTitle.Text = _selected.Title;
            SelectedOpMeta.Text = $"{_selected.Summary} · {_selected.WindowsVersion} · Reclaimed: {Format.Bytes(_selected.BytesFreed)}";
            ActionsGrid.ItemsSource = _selected.Actions;
            InstructionsBox.Text = RecoveryManager.GetRecoveryInstructions(_selected);
            BtnRestoreReg.IsEnabled = _selected.HasRestorable;
            BtnRestoreAll.IsEnabled = _selected.HasRestorable;
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) => Refresh();

        private async void RestoreReg_Click(object sender, RoutedEventArgs e) => await RunRestoreAsync(registryOnly: true);
        private async void RestoreAll_Click(object sender, RoutedEventArgs e) => await RunRestoreAsync(registryOnly: false);

        private async Task RunRestoreAsync(bool registryOnly)
        {
            if (_selected == null || _state.IsBusy) return;
            if (!Elevation.IsAdministrator())
            {
                if (MessageBox.Show("Restoring machine-wide registry keys, services, or tasks requires administrator privileges. Restart BEdge as Administrator?", "Elevation Required", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    if (Elevation.RelaunchElevated()) Application.Current.Shutdown();
                }
                return;
            }

            var targetOp = _selected;
            BtnRestoreReg.IsEnabled = false;
            BtnRestoreAll.IsEnabled = false;
            _state.BeginWork(registryOnly ? "Restoring backed-up registry entries…" : "Restoring backed-up items…");
            try
            {
                var rec = await Task.Run(() => RecoveryManager.RestoreOperation(targetOp, registryOnly));
                _state.EndWork($"Recovery finished ({rec.Summary})");
                Refresh();
                await _state.RunScanAsync();
                MessageBox.Show($"Recovery finished: {rec.Summary}", "Recovery Complete", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                _state.EndWork("Recovery failed: " + ex.Message);
                Refresh();
                MessageBox.Show("Recovery error: " + ex.Message, "Recovery Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OpenLog_Click(object sender, RoutedEventArgs e)
        {
            if (_selected?.LogFile != null && File.Exists(_selected.LogFile))
                Process.Start(new ProcessStartInfo(_selected.LogFile) { UseShellExecute = true });
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            var dir = _selected?.Directory ?? KnownPaths.OperationsDir;
            if (Directory.Exists(dir))
                Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
        }
    }
}
