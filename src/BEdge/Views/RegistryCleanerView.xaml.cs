using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using BEdge.Core;
using BEdge.ViewModels;

namespace BEdge.Views
{
    public partial class RegistryCleanerView : UserControl
    {
        private readonly AppState _state = AppState.Instance;
        private List<LeftoverItem> _items = new List<LeftoverItem>();

        public RegistryCleanerView()
        {
            InitializeComponent();
            _state.ScanCompleted += () => Dispatcher.BeginInvoke(new Action(LoadFromScan));
        }

        private void LoadFromScan()
        {
            if (_state.Scan == null) return;
            _items = _state.Scan.RegistryItems.ToList();
            foreach (var i in _items)
            {
                i.IsSelected = i.Risk == RiskLevel.Safe;
                i.PropertyChanged += (_, __) => UpdateSummary();
            }
            RegistryGrid.ItemsSource = _items;
            UpdateSummary();
        }

        private void UpdateSummary()
        {
            RegSummary.Text = $"{_items.Count(i => i.IsSelected)} of {_items.Count} registry entry(ies) selected";
        }

        private void SelectSafe_Click(object sender, RoutedEventArgs e)
        {
            foreach (var i in _items) i.IsSelected = i.Risk == RiskLevel.Safe;
            UpdateSummary();
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var i in _items) i.IsSelected = true;
            UpdateSummary();
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            foreach (var i in _items) i.IsSelected = false;
            UpdateSummary();
        }

        private void Recovery_Click(object sender, RoutedEventArgs e) => _state.Navigate(NavPage.Recovery);

        private async void Clean_Click(object sender, RoutedEventArgs e)
        {
            if (_state.IsBusy) return;
            var selected = _items.Where(i => i.IsSelected).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("Select at least one registry entry to clean.", "Nothing Selected", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (selected.Any(i => i.Path.StartsWith("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase) || i.Path.StartsWith("HKEY_USERS", StringComparison.OrdinalIgnoreCase)) && !Elevation.IsAdministrator())
            {
                if (MessageBox.Show("Selected HKLM/HKU registry keys require administrator privileges. Restart BEdge as Administrator?", "Elevation Required", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    if (Elevation.RelaunchElevated()) Application.Current.Shutdown();
                }
                return;
            }

            if (MessageBox.Show($"Backup and delete {selected.Count} registry entry(ies)?\n\nAll entries can be restored later from the Recovery Center.", "Confirm Registry Cleanup", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            var ct = _state.BeginWork("Backing up and cleaning obsolete Edge registry entries…");
            try
            {
                var op = BackupManager.CreateOperation("Registry Cleanup", _state.Scan?.System);
                await LeftoverScanner.CleanAsync(selected, op, new Progress<ProgressInfo>(_state.ReportProgress), ct);
                BackupManager.CompleteOperation(op);
                _state.LastOperation = op;
                _state.EndWork($"Registry cleanup finished ({op.Summary})");
                await _state.RunScanAsync();
                MessageBox.Show($"Registry cleanup finished.\n{op.Summary}\nBackups saved in: {op.Directory}", "Registry Cleanup Complete", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                _state.EndWork("Registry cleanup failed: " + ex.Message);
                MessageBox.Show("Error: " + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
