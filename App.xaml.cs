using System.Configuration;
using System.Data;
using System.Windows;

namespace Spendly
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Create the database, tables, and seed categories before any UI loads.
            DatabaseHelper.InitializeDatabase();
        }
    }

}
