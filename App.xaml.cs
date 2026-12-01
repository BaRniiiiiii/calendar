namespace DailyPlanner;

public partial class App : System.Windows.Application
{
    SingleInstance? instance;
    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        var identity = Environment.GetEnvironmentVariable("DAILY_PLANNER_DATA_DIR") ?? AppContext.BaseDirectory;
        instance = new SingleInstance(identity);
        if (!instance.IsPrimary)
        {
            if (!instance.ActivateExisting()) System.Windows.MessageBox.Show("Планувальник уже відкритий. Знайдіть його на панелі завдань.", "Daily Planner");
            Shutdown(); return;
        }
        _ = instance.ListenAsync(() => Dispatcher.BeginInvoke(new Action(() => {
            if (MainWindow == null) return;
            if (MainWindow.WindowState == System.Windows.WindowState.Minimized) MainWindow.WindowState = System.Windows.WindowState.Normal;
            var target = Windows.OfType<System.Windows.Window>().LastOrDefault(x => x.Owner == MainWindow && x.IsVisible) ?? MainWindow;
            target.Activate();
        })));
        DispatcherUnhandledException += (_, error) => {
            var folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DailyPlanner", "Diagnostics");
            try { System.IO.Directory.CreateDirectory(folder); System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "last-error.txt"), DateTimeOffset.Now + "\n" + error.Exception); } catch { }
            System.Windows.MessageBox.Show("Не вдалося завершити дію.\n" + error.Exception.Message + "\n\nЗапис помилки збережено локально. Перевірте план перед продовженням.", "Daily Planner", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            error.Handled = true;
        };
        base.OnStartup(e);
    }
    protected override void OnExit(System.Windows.ExitEventArgs e)
    {
        instance?.Dispose(); base.OnExit(e);
    }
}
