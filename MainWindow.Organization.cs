using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DailyPlanner;

public partial class MainWindow
{
    string captureTitle = "";
    string captureDuration = "";
    TextBox? captureInput;

    UIElement QuickCapture()
    {
        var panel = new StackPanel { Margin = new(0, 10, 0, 14) };
        panel.Children.Add(Text("Швидко додати", 12));
        var title = new TextBox { Name = "QuickTitle", Text = captureTitle, MinHeight = 34, ToolTip = "Назва задачі · Enter — додати" };
        captureInput = title;
        System.Windows.Automation.AutomationProperties.SetName(title, "Швидко додати задачу");
        title.TextChanged += (_, _) => captureTitle = title.Text;
        panel.Children.Add(title);
        var row = new DockPanel { Margin = new(0, 5, 0, 0) };
        var minutes = new TextBox { Name = "QuickDuration", Text = captureDuration, Width = 72, MinHeight = 32, ToolTip = "Хвилини. Порожньо — оцінити автоматично", VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(minutes, "Тривалість швидкої задачі");
        minutes.TextChanged += (_, _) => captureDuration = minutes.Text;
        void Add()
        {
            if (string.IsNullOrWhiteSpace(title.Text)) { title.Focus(); return; }
            int duration = PlannerEngine.Estimate(title.Text);
            if (!string.IsNullOrWhiteSpace(minutes.Text) && (!int.TryParse(minutes.Text, out duration) || duration <= 0 || duration > 1440))
            { status.Text = "Тривалість має бути від 1 до 1440 хв. Порожнє поле — автоматична оцінка."; minutes.Focus(); return; }
            plan.Items.Add(new WorkItem { Title = title.Text.Trim(), Duration = duration, Priority = PlannerEngine.Priority(title.Text), Project = projectFilter == "Усі проєкти" ? "" : projectFilter });
            captureTitle = ""; captureDuration = ""; search = ""; stateFilter = "Усі стани";
            Replan(); BuildEditors();
            captureInput?.Focus();
        }
        void Enter(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { Add(); e.Handled = true; } }
        title.KeyDown += Enter; minutes.KeyDown += Enter;
        var add = Button("＋ Додати", Add, true); DockPanel.SetDock(add, Dock.Right); row.Children.Add(add);
        DockPanel.SetDock(minutes, Dock.Left); row.Children.Add(minutes);
        var unit = Text("хв", 12); unit.Margin = new(8, 0, 0, 0); row.Children.Add(unit); panel.Children.Add(row);
        return panel;
    }

    StackPanel ChecklistEditor(List<ChecklistItem> items, bool showHeading = true)
    {
        var panel = new StackPanel { Margin = new(0, 10, 0, 10) };
        if (showHeading) panel.Children.Add(Text("Кроки задачі", 15));
        var rows = new StackPanel(); panel.Children.Add(rows);
        void Fill()
        {
            rows.Children.Clear();
            foreach (var item in items.ToList())
            {
                var row = new DockPanel { Margin = new(0, 3, 0, 3) };
                var check = new CheckBox { IsChecked = item.Done, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 8, 0) };
                System.Windows.Automation.AutomationProperties.SetName(check, "Крок виконано");
                check.Click += (_, _) => item.Done = check.IsChecked == true;
                DockPanel.SetDock(check, Dock.Left); row.Children.Add(check);
                var remove = Button("×", () => { items.Remove(item); Fill(); });
                remove.ToolTip = "Прибрати крок"; DockPanel.SetDock(remove, Dock.Right); row.Children.Add(remove);
                var text = new TextBox { Text = item.Title, MinHeight = 32, TextWrapping = TextWrapping.Wrap };
                System.Windows.Automation.AutomationProperties.SetName(text, "Назва кроку");
                text.TextChanged += (_, _) => item.Title = text.Text;
                row.Children.Add(text); rows.Children.Add(row);
            }
        }
        Fill();
        panel.Children.Add(Button("＋ Додати крок", () => {
            items.Add(new()); Fill();
            var last = rows.Children.OfType<DockPanel>().Last().Children.OfType<TextBox>().Single(); last.Focus(); last.BringIntoView();
        }));
        return panel;
    }

    void ShowChecklist(WorkItem item)
    {
        var copy = item.Checklist.Select(x => new ChecklistItem { Title = x.Title, Done = x.Done }).ToList();
        var window = Dialog("Кроки задачі", 470, 520);
        var panel = new StackPanel { Margin = new(20) };
        panel.Children.Add(Text(item.Title, 18)); panel.Children.Add(ChecklistEditor(copy));
        var layout = new Grid(); layout.RowDefinitions.Add(new()); layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.Children.Add(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var save = Button("Зберегти", () => window.DialogResult = true, true); save.Margin = new(20, 4, 20, 16); Grid.SetRow(save, 1); layout.Children.Add(save);
        window.Content = layout;
        editing = true;
        try {
            if (window.ShowDialog() == true) { item.Checklist = copy.Where(x => !string.IsNullOrWhiteSpace(x.Title)).ToList(); Replan(true); BuildEditors(); }
        } finally { editing = false; }
    }

    void ReviewCarryover()
    {
        if (!Persist()) return;
        var entries = database.GetPlannedDays().Where(date => date < day).SelectMany(date => database.LoadDay(date).Items.Where(x => !x.Done && !x.Meeting).Select(item => (date, item))).ToList();
        var selected = new HashSet<(DateTime date, string id)>();
        var window = Dialog("Незавершені справи", 620, 620);
        var layout = new Grid(); layout.RowDefinitions.Add(new() { Height = GridLength.Auto }); layout.RowDefinitions.Add(new()); layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var header = new StackPanel { Margin = new(20, 18, 20, 12) };
        header.Children.Add(Text($"Повернути до плану на {day:dd.MM}", 20));
        var count = Text("Оберіть справи для перенесення", 12); header.Children.Add(count); layout.Children.Add(header);
        var rows = new StackPanel { Margin = new(20, 0, 20, 0) };
        foreach (var entry in entries)
        {
            var content = new StackPanel(); content.Children.Add(Text(entry.item.Title, 14));
            content.Children.Add(Text($"{entry.date:dd.MM.yyyy} · {entry.item.Duration} хв · {entry.item.Project}", 11));
            var choice = new CheckBox { Content = content, Margin = new(0, 6, 0, 8), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            choice.Click += (_, _) => {
                if (choice.IsChecked == true) selected.Add((entry.date, entry.item.Id)); else selected.Remove((entry.date, entry.item.Id));
                count.Text = $"Обрано {selected.Count} · {entries.Where(x => selected.Contains((x.date, x.item.Id))).Sum(x => x.item.Duration)} хв";
            }; rows.Children.Add(choice);
        }
        if (entries.Count == 0) rows.Children.Add(Text("Незавершених задач із попередніх днів немає.", 15));
        var scroll = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; Grid.SetRow(scroll, 1); layout.Children.Add(scroll);
        var move = Button("Перенести обрані", () => {
            if (selected.Count == 0) return;
            var changed = selected.Select(x => x.date).Distinct().ToDictionary(date => date, database.LoadDay);
            var destination = System.Text.Json.JsonSerializer.Deserialize<DayPlan>(System.Text.Json.JsonSerializer.Serialize(plan))!;
            foreach (var (date, id) in selected)
            {
                var item = changed[date].Items.FirstOrDefault(x => x.Id == id);
                if (item == null) continue;
                changed[date].Items.Remove(item); item.From = ""; item.To = ""; item.Pinned = null;
                if (destination.Items.Any(x => x.Id == item.Id)) item.Id = Guid.NewGuid().ToString();
                destination.Items.Add(item);
            }
            changed[day] = destination; database.ImportDays(changed); plan = destination;
            search = ""; projectFilter = "Усі проєкти"; stateFilter = "Усі стани";
            BuildEditors(); Replan(); window.Close(); status.Text = $"Перенесено справ: {selected.Count}.";
        }, true);
        move.Margin = new(20, 12, 20, 18); Grid.SetRow(move, 2); layout.Children.Add(move); window.Content = layout;
        editing = true; try { window.ShowDialog(); } finally { editing = false; }
    }
}
