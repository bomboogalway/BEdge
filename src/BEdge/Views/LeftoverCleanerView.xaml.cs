using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using BEdge.Core;
using BEdge.ViewModels;

namespace BEdge.Views
{
    public partial class LeftoverCleanerView : UserControl
    {
        private readonly AppState _state = AppState.Instance;
        private List<LeftoverItem> _all = new List<LeftoverItem>();

        public LeftoverCleanerView()
        {
            InitializeComponent();
            _state.ScanCompleted += () => Dispatcher.BeginInvoke(new Action(LoadFromScan));
        }

        private void LoadFromScan()
        {
            if (_state.Scan == null) return;
            _all = _state.Scan.FileItems.ToList();
            foreach (var item in _all)
            {
                item.PropertyChanged += (_, __) => UpdateSummary();
            }
            ApplyModeSelection();
            ApplyFilter();
        }

        private void ApplyModeSelection()
        {
            if (RadSafe.IsChecked == true)
            {
                AdvancedWarning.Visibility = Visibility.Collapsed;
                foreach (var i in _all) i.IsSelected = i.Risk == RiskLevel.Safe;
            }
            else if (RadAdvanced.IsChecked == true)
            {
                AdvancedWarning.Visibility = Visibility.Visible;
                foreach (var i in _all) i.IsSelected = i.Category != CleanupCategory.UserData;
            }
            else
            {
                AdvancedWarning.Visibility = Visibility.Visible;
            }
            UpdateSummary();
        }

        private void ApplyFilter()
        {
            var q = (SearchBox.Text ?? "").Trim();
            var filtered = string.IsNullOrEmpty(q)
                ? _all
                : _all.Where(i =>
                    (i.DisplayTarget ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (i.Description ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (i.CategoryText ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            LeftoversGrid.ItemsSource = filtered;
            UpdateSummary();
        }

        private void UpdateSummary()
        {
            var sel = _all.Where(i => i.IsSelected).ToList();
            SelectionSummary.Text = $"{sel.Count} of {_all.Count} item(s) selected · {Format.Bytes(sel.Sum(i => i.SizeBytes))}";
        }

        private void Mode_Changed(object sender, RoutedEventArgs e)
        {
            if (IsLoaded) ApplyModeSelection();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            if (LeftoversGrid.ItemsSource is IEnumerable<LeftoverItem> shown)
                foreach (var i in shown) i.IsSelected = true;
            UpdateSummary();
        }

        private void ClearAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var i in _all) i.IsSelected = false;
            UpdateSummary();
        }

        private async void Rescan_Click(object sender, RoutedEventArgs e) => await _state.RunScanAsync();

        private async void Clean_Click(object sender, RoutedEventArgs e)
        {
            if (_state.IsBusy) return;
            var selected = _all.Where(i => i.IsSelected).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("Select at least one leftover item to clean.", "Nothing Selected", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            bool needsAdmin = selected.Any(l =>
                l.Kind == LeftoverKind.Service || l.Kind == LeftoverKind.ScheduledTask ||
                l.Path.StartsWith("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase) ||
                KnownPaths.IsUnder(l.Path, KnownPaths.ProgramFilesX86));

            if (needsAdmin && !Elevation.IsAdministrator())
            {
                if (MessageBox.Show("One or more selected items require administrator privileges. Restart BEdge as Administrator?", "Elevation Required", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    if (Elevation.RelaunchElevated()) Application.Current.Shutdown();
                }
                return;
            }

            if (MessageBox.Show($"Proceed with cleaning {selected.Count} selected leftover item(s) ({Format.Bytes(selected.Sum(i => i.SizeBytes))})?\n\nRegistry values, tasks, and small/quarantined files are backed up automatically.", "Confirm Cleanup", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            var ct = _state.BeginWork("Cleaning selected leftovers…");
            try
            {
                var op = BackupManager.CreateOperation("Leftover Cleanup", _state.Scan?.System);
                await LeftoverScanner.CleanAsync(selected, op, new Progress<ProgressInfo>(_state.ReportProgress), ct);
                BackupManager.CompleteOperation(op);
                _state.LastOperation = op;
                _state.EndWork($"Cleanup finished ({op.Summary})");
                await _state.RunScanAsync();
                MessageBox.Show($"Cleanup completed.\n{op.Summary}\nSpace reclaimed: {Format.Bytes(op.BytesFreed)}", "Cleanup Complete", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                _state.EndWork("Cleanup failed: " + ex.Message);
                MessageBox.Show("Cleanup error: " + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
