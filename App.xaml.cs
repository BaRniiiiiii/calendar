namespace DailyPlanner;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, error) => {
            var folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DailyPlanner", "Diagnostics");
            try { System.IO.Directory.CreateDirectory(folder); System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "last-error.txt"), DateTimeOffset.Now + "\n" + error.Exception); } catch { }
            System.Windows.MessageBox.Show("Не вдалося завершити дію.\n" + error.Exception.Message + "\n\nЗапис помилки збережено локально. Перевірте план перед продовженням.", "Daily Planner", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            error.Handled = true;
        };
        base.OnStartup(e);
    }
}
