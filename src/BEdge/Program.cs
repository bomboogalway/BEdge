using System;
using System.Windows;
using BEdge.Cli;
using BEdge.Core;

namespace BEdge
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                if (e.ExceptionObject is Exception ex)
                    LoggingService.Error("Unhandled AppDomain exception", ex);
            };

            if (CliRunner.IsCliInvocation(args))
            {
                return CliRunner.Run(args);
            }

            var app = new App();
            app.InitializeComponent();
            app.DispatcherUnhandledException += (_, e) =>
            {
                LoggingService.Error("Unhandled UI exception", e.Exception);
                MessageBox.Show(
                    "An unexpected error occurred:\n\n" + e.Exception.Message + "\n\nDiagnostic log: " + LoggingService.DailyLogFile,
                    "BEdge – Unexpected Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                e.Handled = true;
            };
            return app.Run();
        }
    }
}
