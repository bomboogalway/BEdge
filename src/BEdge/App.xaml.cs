using System.Windows;
using BEdge.Core;

namespace BEdge
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            AppSettings.Current.Theme = "Dark";
        }
    }
}
