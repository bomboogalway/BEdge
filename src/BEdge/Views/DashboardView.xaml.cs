using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BEdge.Core;
using BEdge.Helpers;
using BEdge.ViewModels;

namespace BEdge.Views
{
    public partial class DashboardView : UserControl
    {
        private readonly AppState _state = AppState.Instance;

        public DashboardView()
        {
            InitializeComponent();
            _state.ScanCompleted += () => Dispatcher.BeginInvoke(new Action(BindScan));
            _state.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(AppState.IsBusy))
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        BtnScan.IsEnabled = !_state.IsBusy;
                        BtnRemove.IsEnabled = !_state.IsBusy;
                        BtnRemoveIe.IsEnabled = !_state.IsBusy;
                        BtnClean.IsEnabled = !_state.IsBusy;
                    }));
            };
        }

        public void PlayEntranceAnimation()
        {
            UiAnimations.SlideFadeIn(ProtectionPulseCard, 12, 0, 220);
            UiAnimations.SetPulse(DashShieldHalo, true, 0.25, 0.72, 1.14, 1300);
            UiAnimations.StaggerReveal(
                new FrameworkElement[] { DashCard1, DashCard2, DashCard3, DashCard4, DashCard5, DashCard6 },
                40, 12, 240);
        }

        private void BindScan()
        {
            var s = _state.Scan;
            if (s == null) return;

            SubtitleText.Text = $"{s.System.Summary} · {s.Processes.Count} Edge process(es), {s.Tasks.Count} task(s), {s.Services.Count} service(s)";

            int healthyGuards = s.ProtectedComponents.Count(c => c.Healthy);
            int totalGuards = s.ProtectedComponents.Count;
            bool wvHealthy = s.WebView2.Status != WebView2Status.RequiresAttention;
            DashProtectScore.Text = (healthyGuards == totalGuards && wvHealthy)
                ? $"{healthyGuards}/{totalGuards} Guards · All Clear"
                : $"{healthyGuards}/{totalGuards} Guards · Review";
            DashProtectScore.SetResourceReference(TextBlock.ForegroundProperty, (healthyGuards == totalGuards && wvHealthy) ? "GoodBrush" : "WarningBrush");
            PulseDotEdge.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, s.AnyBrowserInstalled ? "WarningBrush" : "GoodBrush");
            PulseTextEdge.Text = s.AnyBrowserInstalled ? "Edge Present" : "Edge Clean";
            PulseDotIe.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, s.InternetExplorer?.CanSafelyUninstall == true ? "WarningBrush" : "GoodBrush");
            PulseTextIe.Text = s.InternetExplorer?.CanSafelyUninstall == true ? "IE Enabled" : "IE Clean";
            PulseDotWv.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, wvHealthy ? "GoodBrush" : "CriticalBrush");
            UiAnimations.SetPulse(DashShieldHalo, true, 0.25, 0.72, 1.14, 1300);

            // Card 1: Edge Browser
            var installed = s.InstalledBrowsers.ToList();
            if (installed.Count > 0)
            {
                var main = s.Stable?.FilesPresent == true ? s.Stable : installed[0];
                Card1Title.Text = $"v{main.Version}";
                Card1Detail.Text = $"{installed.Count} channel(s) installed ({string.Join(", ", installed.Select(i => i.DisplayName))}) · {Format.Bytes(s.BrowserBytes)}";
                SetPill(Card1Pill, Card1Badge, installed.Any(i => i.NoRemove) ? "Protected Build" : "Installed", StatusLevel.Warning);
            }
            else if (s.Installations.Any(i => i.IsPartial))
            {
                Card1Title.Text = "Partially Removed";
                Card1Detail.Text = "Browser files are gone, but registration entries remain.";
                SetPill(Card1Pill, Card1Badge, "Partial", StatusLevel.Warning);
            }
            else
            {
                Card1Title.Text = "Not Installed";
                Card1Detail.Text = "No Microsoft Edge browser installation detected.";
                SetPill(Card1Pill, Card1Badge, "Clean", StatusLevel.Good);
            }

            // Card 2: Edge Leftovers
            var fileCount = s.FileItems.Count();
            Card2Title.Text = $"{fileCount} item(s)";
            Card2Detail.Text = fileCount > 0
                ? $"{Format.Bytes(s.LeftoverBytes)} in browser caches, logs, shortcuts, tasks, or residual folders."
                : "No file, shortcut, task, or service leftovers found.";
            SetPill(Card2Pill, Card2Badge, fileCount > 0 ? "Found" : "Clean", fileCount > 0 ? StatusLevel.Warning : StatusLevel.Good);

            // Card 3: WebView2
            Card3Title.Text = s.WebView2.Installed ? $"v{s.WebView2.Version}" : "Not Detected";
            Card3Detail.Text = $"{s.WebView2.StatusText} · {s.WebView2.Dependents.Count} dependent app(s) detected";
            var wvLvl = s.WebView2.Status switch
            {
                WebView2Status.Protected => StatusLevel.Good,
                WebView2Status.Installed => StatusLevel.Good,
                WebView2Status.RequiresAttention => StatusLevel.Critical,
                _ => StatusLevel.Neutral
            };
            SetPill(Card3Pill, Card3Badge, s.WebView2.StatusText, wvLvl);

            // Card 4: Windows Protection
            int healthy = s.ProtectedComponents.Count(c => c.Healthy);
            int total = s.ProtectedComponents.Count;
            Card4Title.Text = $"{healthy} / {total} Healthy";
            Card4Detail.Text = "Shell, Start Menu, Search, Update, Security, Defender, and MSHTML safeguarded.";
            SetPill(Card4Pill, Card4Badge, healthy == total ? "Protected" : "Check", healthy == total ? StatusLevel.Good : StatusLevel.Warning);

            // Card 5: Registry
            var regCount = s.RegistryItems.Count();
            Card5Title.Text = $"{regCount} entry(ies)";
            Card5Detail.Text = regCount > 0
                ? "Obsolete browser-only entries ready for backed-up cleanup."
                : "No obsolete Edge browser registry entries detected.";
            SetPill(Card5Pill, Card5Badge, regCount > 0 ? "Found" : "Clean", regCount > 0 ? StatusLevel.Warning : StatusLevel.Good);

            // Card 6: Recovery
            int opCount = _state.Operations.Count;
            int restorableOps = _state.Operations.Count(o => o.HasRestorable);
            Card6Title.Text = $"{opCount} operation(s)";
            Card6Detail.Text = restorableOps > 0
                ? $"{restorableOps} operation(s) have restorable registry, task, or file backups."
                : "Automatic registry, task, and quarantine backups enabled.";
            SetPill(Card6Pill, Card6Badge, "Ready", StatusLevel.Good);

            // Grid
            InstallationsGrid.ItemsSource = s.Installations;
            InstallationsGrid.Visibility = s.Installations.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            NoInstallText.Visibility = s.Installations.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            // Warnings
            if (s.Warnings.Count > 0)
            {
                WarningsText.Text = string.Join("\n", s.Warnings);
                WarningsPanel.Visibility = Visibility.Visible;
            }
            else WarningsPanel.Visibility = Visibility.Collapsed;
        }

        private static void SetPill(Border pill, TextBlock badge, string text, StatusLevel level)
        {
            badge.Text = text;
            var (bg, border, fg) = level switch
            {
                StatusLevel.Good => ("GoodSurfaceBrush", "GoodBorderBrush", "GoodBrush"),
                StatusLevel.Warning => ("WarningSurfaceBrush", "WarningBorderBrush", "WarningBrush"),
                StatusLevel.Critical => ("CriticalSurfaceBrush", "CriticalBorderBrush", "CriticalBrush"),
                _ => ("NeutralSurfaceBrush", "NeutralBorderBrush", "NeutralBrush")
            };
            pill.SetResourceReference(Border.BackgroundProperty, bg);
            pill.SetResourceReference(Border.BorderBrushProperty, border);
            badge.SetResourceReference(TextBlock.ForegroundProperty, fg);
        }

        private async void Scan_Click(object sender, RoutedEventArgs e) => await _state.RunScanAsync();
        private void Remove_Click(object sender, RoutedEventArgs e) => _state.Navigate(NavPage.Wizard);
        private void RemoveIe_Click(object sender, RoutedEventArgs e) => _state.Navigate(NavPage.InternetExplorer);
        private void Clean_Click(object sender, RoutedEventArgs e) => _state.Navigate(NavPage.Leftovers);
        private void Registry_Click(object sender, MouseButtonEventArgs e) => _state.Navigate(NavPage.Registry);
        private void Protection_Click(object sender, MouseButtonEventArgs e) => _state.Navigate(NavPage.Protection);
        private void Recovery_Click(object sender, RoutedEventArgs e) => _state.Navigate(NavPage.Recovery);
        private void Reports_Click(object sender, RoutedEventArgs e) => _state.Navigate(NavPage.Reports);
    }
}
