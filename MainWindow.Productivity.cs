using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Microsoft.Win32;

namespace DailyPlanner;

public partial class MainWindow
{
    void PlannerKeyDown(object sender, KeyEventArgs e)
    {
        if (editing) return;
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N) { NewItem(false); e.Handled = true; }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.M) { NewItem(true); e.Handled = true; }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.N) { captureInput?.Focus(); captureInput?.BringIntoView(); e.Handled = true; }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
        {
            var box = editors.Children.OfType<TextBox>().FirstOrDefault(x => x.Name == "TaskSearch");
            box?.Focus(); box?.SelectAll(); box?.BringIntoView(); e.Handled = true;
        }
        else if ((Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S) || e.Key == Key.F5)
        { Keyboard.ClearFocus(); Replan(); e.Handled = true; }
    }
    void UpdateOverflow()
    {
        overflowItems.Children.Clear();
        if (schedule.Unplaced.Count == 0) return;
        overflowItems.Children.Add(Text("Не розміщено", 17));
        foreach (var item in schedule.Unplaced)
        {
            var row = new StackPanel { Margin = new(0, 8, 0, 4) };
            row.Children.Add(Text($"{item.Title} · {item.Duration} хв", 13));
            var actions = new WrapPanel();
            actions.Children.Add(Button("Редагувати", () => EditDialog(item)));
            actions.Children.Add(Button("На завтра", () => MoveToDay(item, day.AddDays(1)), true));
            row.Children.Add(actions); overflowItems.Children.Add(Card(row, new(8)));
        }
    }
    ContextMenu Menu() => new() { Background = Brush(dark ? "#27282D" : "#F5EDF2"), Foreground = Ink };

    static void MenuAction(ContextMenu menu, string title, Action action)
    {
        var entry = new MenuItem { Header = title };
        entry.Click += (_, _) => action(); menu.Items.Add(entry);
    }

    ContextMenu ItemMenu(WorkItem item)
    {
        var menu = Menu();
        MenuAction(menu, "Редагувати", () => EditDialog(item));
        if (!item.Done && !item.Meeting && day == DateTime.Today) MenuAction(menu, focus.ItemId == item.Id ? "Поставити таймер на паузу" : "Почати роботу", () => StartFocus(item));
        if (!item.Meeting) MenuAction(menu, $"Кроки задачі ({item.Checklist.Count(x => x.Done)}/{item.Checklist.Count})…", () => ShowChecklist(item));
        if (!item.Done)
        {
            MenuAction(menu, "Перенести на завтра", () => MoveToDay(item, day.AddDays(1)));
            MenuAction(menu, "Перенести на інший день…", () => {
                if (ChooseDay("Перенести задачу", day.AddDays(1)) is DateTime target) MoveToDay(item, target);
            });
            if (!item.Meeting && (item.Pinned.HasValue || item.From.Length > 0))
                MenuAction(menu, "Автоматично обрати час", () => { item.Pinned = null; item.From = ""; item.To = ""; Replan(); BuildEditors(); });
        }
        MenuAction(menu, "Створити копію…", () => {
            var copy = JsonSerializer.Deserialize<WorkItem>(JsonSerializer.Serialize(item))!;
            copy.Id = Guid.NewGuid().ToString(); copy.Done = false; copy.Actual = 0; copy.TrackedSeconds = 0; copy.CompletedAt = null; copy.Pinned = null;
            foreach (var step in copy.Checklist) step.Done = false;
            if (EditItem(copy)) { plan.Items.Add(copy); Replan(); BuildEditors(); }
        });
        return menu;
    }

    void MoveToDay(WorkItem item, DateTime targetDay)
    {
        targetDay = targetDay.Date;
        if (targetDay == day.Date) return;
        if (focus.ItemId == item.Id) StopFocus();
        var destination = database.LoadDay(targetDay);
        var moved = JsonSerializer.Deserialize<WorkItem>(JsonSerializer.Serialize(item))!;
        moved.Pinned = null;
        if (!moved.Meeting) { moved.From = ""; moved.To = ""; }
        if (destination.Items.Any(x => x.Id == moved.Id)) moved.Id = Guid.NewGuid().ToString();
        destination.Items.Add(moved);
        var source = JsonSerializer.Deserialize<DayPlan>(JsonSerializer.Serialize(plan))!;
        source.Items.RemoveAll(x => x.Id == item.Id);
        database.SaveDays(day, source, targetDay, destination);
        plan = source; BuildEditors(); Replan();
        status.Text = $"«{item.Title}» → {targetDay:dd.MM.yyyy}";
    }

    DateTime? ChooseDay(string title, DateTime initial)
    {
        var window = Dialog(title, 330, 210);
        var picker = new DatePicker { SelectedDate = initial, Margin = new(0, 10, 0, 14) };
        var panel = new StackPanel { Margin = new(20) };
        panel.Children.Add(Text(title, 17)); panel.Children.Add(picker);
        panel.Children.Add(Button("Обрати", () => { if (picker.SelectedDate.HasValue) window.DialogResult = true; }, true));
        window.Content = panel;
        return window.ShowDialog() == true ? picker.SelectedDate?.Date : null;
    }

    Window Dialog(string title, double width, double height) => new() {
        Owner = this, Title = title, Width = width, Height = height,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        Background = Brush(dark ? "#25272B" : "#F7EEF4"), Foreground = Ink,
        Language = System.Windows.Markup.XmlLanguage.GetLanguage("uk-UA"),
        MinWidth = Math.Min(width, 340), MinHeight = Math.Min(height, 200)
    };

    void ShowToolsMenu(Button anchor)
    {
        var menu = Menu(); menu.PlacementTarget = anchor;
        MenuAction(menu, "Збережені дні…", ShowSavedDays);
        MenuAction(menu, "Огляд тижня…", ShowWeek);
        MenuAction(menu, "Незавершені з попередніх днів…", ReviewCarryover);
        MenuAction(menu, "Історія змін цього дня…", ShowHistory);
        MenuAction(menu, "Перенести невміщені на завтра", () => {
            // Each move is one atomic transaction; existing destination tasks are retained.
            foreach (var item in schedule.Unplaced.Where(x => !x.Meeting).ToList()) MoveToDay(item, day.AddDays(1));
        });
        menu.Items.Add(new Separator());
        var widget = new MenuItem { Header = "Віджет на робочому столі", IsCheckable = true, IsChecked = desktopWidget };
        widget.Click += (_, _) => SetDesktopWidget(widget.IsChecked); menu.Items.Add(widget);
        var topmost = new MenuItem { Header = "Поверх інших вікон", IsCheckable = true, IsChecked = Topmost, IsEnabled = !desktopWidget };
        topmost.Click += (_, _) => { Topmost = topmost.IsChecked; database.SetSetting("topmost", Topmost ? "true" : "false"); }; menu.Items.Add(topmost);
        MenuAction(menu, "Використовувати ці робочі години для нових днів", () => {
            if (PlannerEngine.Minutes(plan.Start) is not int start || PlannerEngine.Minutes(plan.End) is not int end || end <= start) { status.Text = "Спочатку вкажіть коректні робочі години."; return; }
            database.SetSetting("default-start", plan.Start); database.SetSetting("default-end", plan.End); database.SetSetting("default-breaks", plan.BreakMinutes.ToString());
            status.Text = "Робочі години збережено для нових днів.";
        });
        MenuAction(menu, "Копіювати план на інший день…", CopyDay);
        menu.Items.Add(new Separator());
        MenuAction(menu, "Зберегти резервну копію…", () => {
            var dialog = new SaveFileDialog { Title = "Резервна копія всіх днів", Filter = "База планувальника (*.db)|*.db", FileName = $"DailyPlanner-{DateTime.Now:yyyy-MM-dd-HHmm}.db" };
            if (dialog.ShowDialog(this) == true && Persist()) { database.Backup(dialog.FileName); status.Text = "Резервну копію всіх днів збережено."; }
        });
        MenuAction(menu, "Експорт цього дня…", ExportDay);
        MenuAction(menu, "Відновити дні з резервної копії…", RestoreBackup);
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Daily Planner · 1.3", IsEnabled = false });
        menu.IsOpen = true;
    }

    void CopyDay()
    {
        if (ChooseDay("Копіювати план", day.AddDays(1)) is not DateTime target || target == day) return;
        var destination = database.LoadDay(target);
        int count = plan.Items.Count(x => !x.Done);
        if (count == 0) { status.Text = "Немає відкритих справ для копіювання."; return; }
        if (MessageBox.Show(this, $"Додати {count} справ на {target:dd.MM.yyyy}? Поточні справи цього дня залишаться.", "Копіювання плану", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        foreach (var item in plan.Items.Where(x => !x.Done))
        {
            var copy = JsonSerializer.Deserialize<WorkItem>(JsonSerializer.Serialize(item))!;
            copy.Id = Guid.NewGuid().ToString(); copy.Pinned = null; copy.Actual = 0; copy.TrackedSeconds = 0; copy.CompletedAt = null;
            foreach (var step in copy.Checklist) step.Done = false;
            destination.Items.Add(copy);
        }
        database.SaveDay(target, destination); status.Text = $"Скопійовано {count} справ на {target:dd.MM.yyyy}.";
    }

    void ShowWeek()
    {
        var window = Dialog("Огляд тижня", 760, 700);
        var panel = new StackPanel { Margin = new(18) };
        var monday = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
        var grid = new UniformGrid { Columns = 2 };
        panel.Children.Add(Text($"{monday:dd.MM} — {monday.AddDays(6):dd.MM.yyyy}", 22));
        int total = 0, completed = 0, actual = 0;
        for (int i = 0; i < 7; i++)
        {
            var date = monday.AddDays(i); var saved = date == day ? plan : database.LoadDay(date);
            total += saved.Items.Count(x => !x.Meeting); completed += saved.Items.Count(x => !x.Meeting && x.Done); actual += saved.Items.Where(x => !x.Meeting && x.Done).Sum(x => x.Actual);
            var content = new StackPanel();
            content.Children.Add(Text(date.ToString("dddd, dd.MM", System.Globalization.CultureInfo.GetCultureInfo("uk-UA")), 16));
            content.Children.Add(Text($"{saved.Start}–{saved.End} · відкрито {saved.Items.Count(x => !x.Done)} · виконано {saved.Items.Count(x => x.Done)}", 12));
            foreach (var item in saved.Items.Where(x => !x.Done).Take(3)) content.Children.Add(Text("• " + item.Title, 12));
            if (saved.Items.Count(x => !x.Done) > 3) content.Children.Add(Text($"Ще {saved.Items.Count(x => !x.Done) - 3}…", 12));
            content.Children.Add(Button("Відкрити день", () => { datePicker.SelectedDate = date; window.Close(); }, date == DateTime.Today));
            var card = Card(content); card.Margin = new(4); grid.Children.Add(card);
        }
        panel.Children.Add(Text($"Завершено {completed}/{total} задач · {actual} хв фактичної роботи", 13));
        panel.Children.Add(grid);
        window.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        editing = true; try { window.ShowDialog(); } finally { editing = false; }
    }

    void RestoreBackup()
    {
        var dialog = new OpenFileDialog { Title = "Оберіть резервну копію", Filter = "База планувальника (*.db)|*.db", InitialDirectory = Path.Combine(database.DataDirectory, "Backups") };
        if (dialog.ShowDialog(this) != true) return;
        var restored = PlannerDatabase.ReadBackup(dialog.FileName);
        if (restored.Count == 0) { status.Text = "У копії немає збережених днів."; return; }
        if (MessageBox.Show(this, $"Відновити {restored.Count} днів? Плани за відповідні дати будуть замінені. Інші дні залишаться. Поточні версії можна буде повернути через історію змін.", "Відновлення з копії", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        if (!Persist()) return;
        StopFocus(); database.ImportDays(restored); plan = database.LoadDay(day); BuildEditors(); Replan();
        status.Text = $"Відновлено днів: {restored.Count}.";
    }

    void ExportDay()
    {
        var dialog = new SaveFileDialog { Title = "Зберегти план дня", Filter = "Текстовий план (*.txt)|*.txt", FileName = $"План-{day:yyyy-MM-dd}.txt" };
        if (dialog.ShowDialog(this) != true) return;
        var lines = new List<string> { $"План на {day:dd.MM.yyyy}", $"Робочий день: {plan.Start}–{plan.End}", "" };
        foreach (var block in schedule.Blocks)
        {
            lines.Add($"{PlannerEngine.Clock(block.Start)}–{PlannerEngine.Clock(block.End)} | {block.Item.Title} | {block.End - block.Start} хв | {(block.Item.Meeting ? "Нарада" : block.Item.Priority)}");
            if (!string.IsNullOrWhiteSpace(block.Item.Notes)) lines.Add("  " + block.Item.Notes);
        }
        if (schedule.Unplaced.Count > 0) { lines.Add("\nНе вмістилися:"); lines.AddRange(schedule.Unplaced.Select(x => $"• {x.Title} ({x.Duration} хв)")); }
        if (plan.Items.Any(x => x.Done)) { lines.Add("\nВиконано:"); lines.AddRange(plan.Items.Where(x => x.Done).Select(x => $"✓ {x.Title} ({x.Actual} хв)")); }
        File.WriteAllLines(dialog.FileName, lines); status.Text = "План експортовано.";
    }

    void ShowSavedDays()
    {
        var window = Dialog("Збережені дні", 500, 540);
        var panel = new StackPanel { Margin = new(16) };
        foreach (var savedDay in database.GetPlannedDays())
        {
            var saved = database.LoadDay(savedDay);
            if (saved.Items.Count == 0) continue;
            panel.Children.Add(Button($"{savedDay:dd.MM.yyyy} · {saved.Items.Count(x => !x.Done)} відкрито · {saved.Items.Count(x => x.Done)} виконано", () => { datePicker.SelectedDate = savedDay; window.Close(); }));
        }
        if (panel.Children.Count == 0) panel.Children.Add(Text("Ще немає збережених задач."));
        window.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        window.ShowDialog();
    }

    void ShowHistory()
    {
        var window = Dialog("Історія змін", 560, 570);
        var panel = new StackPanel { Margin = new(16) };
        panel.Children.Add(Text($"Версії за {day:dd.MM.yyyy}", 20));
        panel.Children.Add(Text("Поточний план також залишиться в історії після відновлення.", 12));
        foreach (var version in database.GetVersions(day))
        {
            var row = new StackPanel { Margin = new(0, 12, 0, 0) };
            row.Children.Add(Text($"{version.SavedAt.LocalDateTime:dd.MM HH:mm:ss} · {version.Plan.Items.Count} справ", 15));
            row.Children.Add(Text(string.Join(" · ", version.Plan.Items.Take(3).Select(x => x.Title)), 12));
            row.Children.Add(Button("Відновити цю версію", () => {
                if (MessageBox.Show(window, "Замінити поточний план обраною версією? Поточна версія залишиться в історії.", "Відновлення плану", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                StopFocus(); plan = version.Plan; Persist(); BuildEditors(); Replan(); window.Close();
            }, true)); panel.Children.Add(Card(row));
        }
        if (panel.Children.Count == 2) panel.Children.Add(Text("Попередніх версій ще немає.", 14));
        window.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        window.ShowDialog();
    }
}
