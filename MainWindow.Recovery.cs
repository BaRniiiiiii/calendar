using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace DailyPlanner;

public partial class MainWindow
{
    void LoadPlanner()
    {
        try
        {
            plan = database.LoadDay(day); planLoaded = true; BuildWindow(); Replan(true);
            try { database.EnsureDailyBackup(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SqliteException) { status.Text = "Не вдалося створити резервну копію: " + e.Message; }
        }
        catch (Exception e) when (e is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or SqliteException)
        { planLoaded = false; ShowRecovery(e.Message); }
    }

    void ShowRecovery(string reason)
    {
        Root.Children.Clear(); Root.RowDefinitions.Clear(); Root.ColumnDefinitions.Clear();
        Shell.Background = Brush(dark ? "#E825272B" : "#F0F7EEF4");
        var content = new StackPanel { MaxWidth = 580, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(Text("Не вдалося відкрити план", 25));
        content.Children.Add(Text($"{day:dd.MM.yyyy} · {reason}", 14));
        content.Children.Add(Text("Поточні записи залишаються в базі. Порожній план замість них не зберігатиметься.", 13));
        var error = Text("", 12);
        content.Children.Add(Button("Відновити цей день із резервної копії…", () => {
            var dialog = new OpenFileDialog { Title = "Відновити план", Filter = "База планувальника (*.db)|*.db", InitialDirectory = Path.Combine(database.DataDirectory, "Backups") };
            if (dialog.ShowDialog(this) != true) return;
            try {
                var backup = PlannerDatabase.ReadBackup(dialog.FileName);
                if (!backup.TryGetValue(day, out var recovered)) { error.Text = "У цій копії немає обраного дня. Оберіть іншу копію."; return; }
                database.SaveDay(day, recovered); LoadPlanner();
            } catch (Exception e) when (e is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or SqliteException) { error.Text = "Не вдалося відновити: " + e.Message; }
        }, true));
        content.Children.Add(Button("Відкрити інший день…", () => {
            if (ChooseDay("Обрати день", day.AddDays(1)) is not DateTime selected) return;
            day = selected; datePicker.SelectedDate = selected; LoadPlanner();
        }));
        content.Children.Add(Button("Спробувати ще раз", LoadPlanner));
        content.Children.Add(error);
        content.Children.Add(Button("Закрити", Close));
        Root.Children.Add(content);
    }
}
