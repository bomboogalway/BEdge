using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using BEdge.Core;
using BEdge.Helpers;

namespace BEdge.Views
{
    public partial class AboutView : UserControl
    {
        public AboutView()
        {
            InitializeComponent();
            var arch = Environment.Is64BitProcess ? "64-bit (x64)" : "32-bit (x86)";
            var mode = KnownPaths.IsPortable ? "Portable Mode" : "Installed Mode";
            AboutVersionBadge.Text = $"v{BackupManager.AppVersion}";
            AboutArchBadge.Text = arch;
            AboutModeBadge.Text = mode;
            FooterVersionText.Text = $"BEdge v{BackupManager.AppVersion}";
        }

        public void PlayEntranceAnimation()
        {
            UiAnimations.PopScale(AboutHeroLogoImg, 0.92, 260);
            UiAnimations.SetPulse(AboutLogoHalo, true, 0.18, 0.45, 1.04, 1600);
            UiAnimations.StaggerReveal(
                new FrameworkElement[]
                {
                    AboutHeroCard,
                    AboutStudioCard,
                    AboutSafe1, AboutSafe2, AboutSafe3, AboutSafe4,
                    AboutDisclaimerCard, AboutFooterCard
                },
                38, 12, 230);
        }

        private void OpenWebsite_Click(object sender, RoutedEventArgs e)
        {
            UiAnimations.PopScale(sender as FrameworkElement, 0.96, 160);
            OpenExternal("https://bomboogalway.com");
        }

        private void OpenLink_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is string url)
            {
                UiAnimations.PopScale(fe, 0.97, 160);
                OpenExternal(url);
            }
        }

        private static void OpenExternal(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            {
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                catch { }
            }
        }
    }
}
