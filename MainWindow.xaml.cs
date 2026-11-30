using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DailyPlanner;

public partial class MainWindow : Window
{
    readonly PlannerDatabase database = new(Environment.GetEnvironmentVariable("DAILY_PLANNER_DATA_DIR"));
    DayPlan plan = new();
    DateTime day = DateTime.Today;
    bool dark = true;
    readonly StackPanel editors = new();
    readonly Canvas timeline = new();
    readonly TextBlock warning = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new(0, 12, 0, 0) };
    readonly TextBlock heading = new() { FontSize = 26, FontWeight = FontWeights.SemiBold };
    readonly TextBlock summary = new() { FontSize = 12, Margin = new(0, 8, 0, 8) };
    readonly TextBlock status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    readonly ScrollViewer calendarScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly DatePicker datePicker = new() { Width = 132, SelectedDate = DateTime.Today };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(15) };
    List<(int time, double y)> axis = new();
    Schedule schedule = new(new(), new(), new());
    Brush Ink => Brush(dark ? "#F7EEE5" : "#302932");
    Brush Muted => Brush(dark ? "#BBB0BA" : "#695F68");
    Brush Panel => Brush(dark ? "#202027" : "#ECE3E9");
    static Brush Brush(string color) => (Brush)new BrushConverter().ConvertFromString(color)!;

    public MainWindow()
    {
        InitializeComponent();
        dark = database.GetSetting("theme") != "light";
        calendarScroll.Content = timeline;
        datePicker.SelectedDateChanged += (_, _) => { if (datePicker.SelectedDate is DateTime next && next.Date != day) { Persist(); day = next.Date; plan = database.LoadDay(day); BuildEditors(); Replan(); } };
        Loaded += (_, _) => { plan = database.LoadDay(day); BuildWindow(); Replan(); };
        calendarScroll.SizeChanged += (_, _) => DrawCalendar();
        timer.Tick += (_, _) => { if (day == DateTime.Today) Replan(); };
        timer.Start();
        Closing += (_, _) => { timer.Stop(); Persist(); };
    }

    TextBlock Text(string value, double size = 14) => new() { Text = value, FontSize = size, Foreground = Ink, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    Button Button(string label, Action action, bool pink = false)
    {
        var b = new Button { Content = label, Style = (Style)FindResource("PillButton"), Background = Brush(pink ? "#E7D6E0" : "#7FA88A"), Foreground = Brush("#29232C"), BorderBrush = Brushes.Transparent, MinHeight = 32, MinWidth = label.Length * 7 + 22, Padding = new(10, 5, 10, 5), Margin = new(3) };
        b.Click += (_, _) => action();
        return b;
    }

    Border Card(UIElement content, Thickness? padding = null) => new() { Background = Panel, BorderBrush = Brush(dark ? "#45404B" : "#C6B6C2"), BorderThickness = new(1), CornerRadius = new(14), Padding = padding ?? new(16), Child = content };
    TextBox Field(string value, Action<string> update, string label)
    {
        var box = new TextBox { Text = value, MinHeight = 34, Background = Brush(dark ? "#292630" : "#FFF9FC"), Foreground = Ink, ToolTip = label, Margin = new(0, 4, 0, 7) };
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        box.LostKeyboardFocus += (_, _) => { update(box.Text.Trim()); Persist(); Replan(); };
        return box;
    }
    StackPanel Labeled(string label, UIElement field)
    {
        var p = new StackPanel { Margin = new(0, 2, 6, 2) }; p.Children.Add(Text(label, 12)); p.Children.Add(field); return p;
    }
    void BuildWindow()
    {
        if (editors.Parent is ScrollViewer previousScroll) previousScroll.Content = null;
        foreach (var reused in new FrameworkElement[] { datePicker, heading, summary, warning, calendarScroll })
            if (reused.Parent is Panel parent) parent.Children.Remove(reused);
        Root.Children.Clear(); Root.RowDefinitions.Clear(); Root.ColumnDefinitions.Clear();
        Shell.Background = Brush(dark ? "#E615151C" : "#E6F5EDF2"); Shell.BorderBrush = Brush(dark ? "#504652" : "#C7BAC4");
        Root.RowDefinitions.Add(new() { Height = GridLength.Auto }); Root.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        var header = new DockPanel { Margin = new(0, 0, 0, 18), LastChildFill = true };
        header.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource is TextBlock) DragMove(); };
        var nav = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, MaxWidth = 550 };
        nav.Children.Add(Button("‹", () => datePicker.SelectedDate = day.AddDays(-1)));
        nav.Children.Add(datePicker); nav.Children.Add(Button("›", () => datePicker.SelectedDate = day.AddDays(1)));
        nav.Children.Add(Button("Сьогодні", () => datePicker.SelectedDate = DateTime.Today, true));
        nav.Children.Add(Button("Завтра", () => datePicker.SelectedDate = DateTime.Today.AddDays(1)));
        nav.Children.Add(Button(dark ? "Світла тема" : "Темна тема", () => { dark = !dark; database.SetSetting("theme", dark ? "dark" : "light"); BuildWindow(); DrawCalendar(); }));
        nav.Children.Add(Button("—", () => WindowState = WindowState.Minimized)); nav.Children.Add(Button("×", Close, true));
        DockPanel.SetDock(nav, Dock.Right); header.Children.Add(nav);
        var titles = new StackPanel(); titles.Children.Add(Text("МІЙ РОБОЧИЙ ДЕНЬ", 11)); heading.Foreground = Ink; titles.Children.Add(heading);
        titles.Children.Add(Text("План зберігається окремо для кожного дня.", 12)); header.Children.Add(titles); Root.Children.Add(header);
        var body = new Grid(); body.ColumnDefinitions.Add(new() { Width = new(370) }); body.ColumnDefinitions.Add(new() { Width = new(18) }); body.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) }); Grid.SetRow(body, 1); Root.Children.Add(body);
        var formScroll = new ScrollViewer { Content = editors, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        body.Children.Add(Card(formScroll));
        var calendar = new Grid(); calendar.RowDefinitions.Add(new() { Height = GridLength.Auto }); calendar.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) }); calendar.RowDefinitions.Add(new() { Height = GridLength.Auto });
        summary.Foreground = Muted; calendar.Children.Add(summary); Grid.SetRow(calendarScroll, 1); calendar.Children.Add(calendarScroll);
        warning.Foreground = Muted; Grid.SetRow(warning, 2); calendar.Children.Add(warning);
        var right = Card(calendar); Grid.SetColumn(right, 2); body.Children.Add(right);
        BuildEditors();
    }

    void BuildEditors()
    {
        editors.Children.Clear(); heading.Text = day == DateTime.Today ? "План на сьогодні" : $"План на {day:dd.MM.yyyy}";
        editors.Children.Add(Text("Параметри дня", 18));
        var hours = new Grid(); hours.ColumnDefinitions.Add(new()); hours.ColumnDefinitions.Add(new());
        var a = Labeled("Початок роботи", Field(plan.Start, x => plan.Start = x, "Початок роботи"));
        var b = Labeled("Завершення роботи", Field(plan.End, x => plan.End = x, "Завершення роботи")); Grid.SetColumn(b, 1); hours.Children.Add(a); hours.Children.Add(b); editors.Children.Add(hours);
        var pauses = new CheckBox { Content = "Короткі паузи після інтенсивних задач", IsChecked = plan.BreakMinutes > 0, Foreground = Ink, Margin = new(0, 8, 0, 12) };
        pauses.Click += (_, _) => { plan.BreakMinutes = pauses.IsChecked == true ? 5 : 0; Persist(); Replan(); }; editors.Children.Add(pauses);
        editors.Children.Add(Text("Наради", 17));
        foreach (var item in plan.Items.Where(x => x.Meeting).ToList()) AddEditor(item);
        editors.Children.Add(Button("＋ Додати нараду", () => NewItem(true)));
        editors.Children.Add(new Border { Height = 15 }); editors.Children.Add(Text("Задачі на цей день", 17));
        foreach (var item in plan.Items.Where(x => !x.Meeting).ToList()) AddEditor(item);
        editors.Children.Add(Button("＋ Додати задачу", () => NewItem(false)));
        editors.Children.Add(Text("Порожній час — автоматичний розподіл. Початок і завершення — фіксований час.", 12));
        editors.Children.Add(Button("Скласти / оновити план", () => { Keyboard.ClearFocus(); Persist(); Replan(); }, true));
        status.Foreground = Muted; editors.Children.Add(status);
    }

    void NewItem(bool meeting)
    {
        plan.Items.Add(new() { Meeting = meeting, Title = meeting ? "Нарада" : "", From = meeting ? "10:00" : "", To = meeting ? "10:30" : "" });
        Persist(); BuildEditors(); Replan();
    }
    void AddEditor(WorkItem item)
    {
        var p = new StackPanel();
        p.Children.Add(Field(item.Title, x => { bool fresh = item.Title.Length == 0; item.Title = x; if (fresh && !item.Meeting) { item.Duration = PlannerEngine.Estimate(x); item.Priority = PlannerEngine.Priority(x); Dispatcher.BeginInvoke(BuildEditors); } }, "Назва справи"));
        if (!item.Meeting)
        {
            p.Children.Add(Labeled("Тривалість, хв", Field(item.Duration.ToString(), x => { if (int.TryParse(x, out int d) && d > 0 && d <= 1440) item.Duration = d; }, "Тривалість")));
            var priorities = new ComboBox { ItemsSource = new[] { "Високий", "Середній", "Низький" }, SelectedItem = item.Priority, MinHeight = 32, Margin = new(0, 2, 0, 8) };
            priorities.SelectionChanged += (_, _) => { item.Priority = priorities.SelectedItem?.ToString() ?? "Середній"; Persist(); Replan(); }; p.Children.Add(Labeled("Пріоритет", priorities));
        }
        var times = new Grid(); times.ColumnDefinitions.Add(new()); times.ColumnDefinitions.Add(new());
        var from = Labeled("Час початку", Field(item.From, x => { item.From = x; item.Pinned = null; }, "Час початку справи"));
        var to = Labeled("Час завершення", Field(item.To, x => { item.To = x; item.Pinned = null; }, "Час завершення справи")); Grid.SetColumn(to, 1); times.Children.Add(from); times.Children.Add(to); p.Children.Add(times);
        var actions = new WrapPanel();
        actions.Children.Add(Button("× Видалити", () => { plan.Items.Remove(item); Persist(); BuildEditors(); Replan(); }, true));
        if (item.Done) actions.Children.Add(Button("↶ Повернути", () => { item.Done = false; Persist(); BuildEditors(); Replan(); }));
        else if (!item.Meeting) actions.Children.Add(Button("↑ Вище", () => { int i = plan.Items.IndexOf(item); if (i > 0) { plan.Items.RemoveAt(i); plan.Items.Insert(i - 1, item); } Persist(); BuildEditors(); Replan(); }));
        p.Children.Add(actions);
        var card = Card(p, new(10)); card.Margin = new(0, 8, 3, 8); card.BorderBrush = Brush(item.Priority == "Високий" ? "#E7D6E0" : "#7FA88A"); card.Opacity = item.Done ? .6 : 1; editors.Children.Add(card);
    }

    void Persist() { database.SaveDay(day, plan); status.Text = "Збережено"; }
    void Replan()
    {
        schedule = PlannerEngine.Build(plan, day, DateTime.Now); Persist(); DrawCalendar();
        warning.Text = string.Join("\n", schedule.Problems);
        if (schedule.Unplaced.Count > 0) warning.Text += "\nЧасу для всіх задач мало: " + string.Join(", ", schedule.Unplaced.Select(x => x.Title)) + ". Перенесіть їх на завтра або зменште тривалість.";
    }

    double Y(int t)
    {
        if (axis.Count < 2) return 0;
        for (int i = 1; i < axis.Count; i++) if (t <= axis[i].time) return axis[i - 1].y + (t - axis[i - 1].time) * (axis[i].y - axis[i - 1].y) / Math.Max(1, axis[i].time - axis[i - 1].time);
        return axis[^1].y;
    }
    int At(double y)
    {
        for (int i = 1; i < axis.Count; i++) if (y <= axis[i].y) return (int)Math.Round((axis[i - 1].time + (y - axis[i - 1].y) * (axis[i].time - axis[i - 1].time) / Math.Max(1, axis[i].y - axis[i - 1].y)) / 5) * 5;
        return axis.Count == 0 ? 540 : axis[^1].time;
    }
    void DrawCalendar()
    {
        timeline.Children.Clear(); int start = PlannerEngine.Minutes(plan.Start) ?? 540, end = PlannerEngine.Minutes(plan.End) ?? 1080;
        if (end <= start) return;
        double width = Math.Max(250, calendarScroll.ActualWidth - 12);
        var points = new SortedSet<int> { start, end }; for (int t = start; t <= end; t += 30) points.Add(t);
        foreach (var b in schedule.Blocks) { points.Add(Math.Clamp(b.Start, start, end)); points.Add(Math.Clamp(b.End, start, end)); }
        axis = points.Select(t => (t, 0d)).ToList();
        for (int i = 1; i < axis.Count; i++)
        {
            var (t, _) = axis[i]; double y = axis[i - 1].y + Math.Max(15, (t - axis[i - 1].time) * 2.5);
            foreach (var block in schedule.Blocks.Where(x => x.End == t && x.Start >= start)) y = Math.Max(y, YKnown(block.Start, i) + 145 + Math.Ceiling(block.Item.Title.Length / Math.Max(10, (width - 90) / 9)) * 22);
            axis[i] = (t, y);
        }
        double YKnown(int t, int count) { for (int j = 0; j < count; j++) if (axis[j].time == t) return axis[j].y; return 0; }
        timeline.Height = axis[^1].y + 45; timeline.Width = width;
        for (int t = start; t <= end; t += 30)
        {
            var label = Text(PlannerEngine.Clock(t), 11); label.Foreground = Muted; Canvas.SetTop(label, Y(t)); timeline.Children.Add(label);
            var line = new Border { Height = 1, Width = width - 52, Background = Brush(dark ? "#39343E" : "#CEBFCB") }; Canvas.SetLeft(line, 50); Canvas.SetTop(line, Y(t) + 4); timeline.Children.Add(line);
        }
        if ((end - start) % 30 != 0) { var last = Text(PlannerEngine.Clock(end), 11); Canvas.SetTop(last, Y(end)); timeline.Children.Add(last); }
        var visible = schedule.Blocks.Where(x => x.End > start && x.Start < end).ToList();
        foreach (var block in visible)
        {
            var item = block.Item; var body = new StackPanel();
            body.Children.Add(Text(item.Title, 14));
            body.Children.Add(Text($"{PlannerEngine.Clock(block.Start)}–{PlannerEngine.Clock(block.End)} · {block.End - block.Start} хв · {(item.Meeting ? "Нарада" : item.Priority)}", 11));
            if (!item.Meeting)
            {
                var buttons = new WrapPanel();
                buttons.Children.Add(Button("✓ Виконано", () => Finish(item, block)));
                buttons.Children.Add(Button("Ще часу", () => { var value = Ask("Додатково хвилин", "10"); if (int.TryParse(value, out int n) && n > 0) { item.Duration += n; item.From = ""; item.To = ""; item.Pinned = null; Persist(); BuildEditors(); Replan(); } }, true));
                body.Children.Add(buttons);
            }
            var overlaps = visible.Where(b => b.Start < block.End && b.End > block.Start).ToList(); int columns = Math.Max(1, overlaps.Count); int column = overlaps.IndexOf(block);
            double cardWidth = (width - 58) / columns - 4;
            var card = Card(body, new(10)); card.Background = Brush(dark ? (item.Meeting ? "#37313E" : item.Priority == "Високий" ? "#42343F" : "#2D3D35") : (item.Meeting ? "#D4C9D4" : item.Priority == "Високий" ? "#E7D6E0" : "#B9CFBE"));
            card.Width = Math.Max(110, cardWidth); card.MinHeight = 90; card.Height = Math.Max(100, Y(Math.Min(end, block.End)) - Y(Math.Max(start, block.Start)) - 6);
            Canvas.SetTop(card, Y(Math.Max(start, block.Start)) + 5); Canvas.SetLeft(card, 54 + column * (cardWidth + 4));
            card.ToolTip = item.Title + "\nПеретягніть для зміни часу. Подвійний клік — редагування.";
            Point origin = new(); bool armed = false;
            card.PreviewMouseLeftButtonDown += (_, e) => {
                DependencyObject? hit = e.OriginalSource as DependencyObject;
                while (hit != null && hit != card) { if (hit is Button) return; hit = VisualTreeHelper.GetParent(hit); }
                origin = e.GetPosition(card);
                if (e.ClickCount == 2) { EditDialog(item); e.Handled = true; return; }
                armed = true; card.CaptureMouse();
            };
            card.PreviewMouseLeftButtonUp += (_, _) => { armed = false; card.ReleaseMouseCapture(); };
            card.MouseMove += (_, e) => { if (armed && e.LeftButton == MouseButtonState.Pressed && (e.GetPosition(card) - origin).Length > 8 && !item.Id.StartsWith("pause-")) { armed = false; card.ReleaseMouseCapture(); timer.Stop(); try { DragDrop.DoDragDrop(card, item.Id, DragDropEffects.Move); } finally { timer.Start(); } } };
            timeline.Children.Add(card);
        }
        timeline.AllowDrop = true; timeline.Drop -= CalendarDrop; timeline.Drop += CalendarDrop;
        summary.Text = $"Календар · {plan.Start}–{plan.End} · {schedule.Blocks.Count(x => !x.Item.Meeting)} задач · виконано {plan.Items.Count(x => x.Done)}";
        // Completed work remains in history, without occupying future free time.
        double bottom = timeline.Height;
        foreach (var done in plan.Items.Where(x => x.Done)) { var t = Text($"✓ {done.Title} · {done.Actual} хв фактично", 12); t.MaxWidth = width - 60; Canvas.SetTop(t, bottom); Canvas.SetLeft(t, 54); timeline.Children.Add(t); bottom += 45; } timeline.Height = bottom;
        if (day == DateTime.Today && DateTime.Now.Hour * 60 + DateTime.Now.Minute >= start && DateTime.Now.Hour * 60 + DateTime.Now.Minute <= end)
        { var now = new Border { Width = width - 50, Height = 2, Background = Brush("#E7D6E0") }; Canvas.SetTop(now, Y(DateTime.Now.Hour * 60 + DateTime.Now.Minute)); Canvas.SetLeft(now, 50); timeline.Children.Add(now); }
    }

    void CalendarDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.UnicodeText) is not string id) return;
        var item = plan.Items.FirstOrDefault(x => x.Id == id); if (item is null || item.Done) return;
        if (item.Meeting) item.Duration = (PlannerEngine.Minutes(item.To) ?? 630) - (PlannerEngine.Minutes(item.From) ?? 600);
        int at = At(e.GetPosition(timeline).Y); int start = PlannerEngine.Minutes(plan.Start) ?? 540, end = PlannerEngine.Minutes(plan.End) ?? 1080;
        int floor = day == DateTime.Today ? Math.Max(start, DateTime.Now.Hour * 60 + DateTime.Now.Minute) : start;
        at = Math.Max(floor, at);
        if (at + item.Duration > end || schedule.Blocks.Any(x => x.Item.Id != item.Id && x.Item.Meeting && at < x.End && at + item.Duration > x.Start)) { status.Text = "Сюди не вміщується: перетин із нарадою або кінець дня."; return; }
        var oldFrom = item.From; var oldTo = item.To; var oldPinned = item.Pinned;
        item.From = ""; item.To = ""; item.Pinned = at;
        if (item.Meeting) { item.From = PlannerEngine.Clock(at); item.To = PlannerEngine.Clock(at + item.Duration); }
        foreach (var other in plan.Items.Where(x => x != item && !x.Meeting && x.Pinned.HasValue && x.Pinned < at + item.Duration && x.Pinned + x.Duration > at)) other.Pinned = null;
        Replan(); BuildEditors(); status.Text = $"«{item.Title}» перенесено на {PlannerEngine.Clock(at)}; інші задачі перераховано.";
    }
    string? Ask(string title, string initial)
    {
        var window = new Window { Owner = this, Title = title, Width = 350, Height = 175, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Panel, Foreground = Ink, ResizeMode = ResizeMode.NoResize };
        var p = new StackPanel { Margin = new(18) }; p.Children.Add(Text(title)); var input = new TextBox { Text = initial, Margin = new(0, 8, 0, 8) }; p.Children.Add(input); var ok = Button("Зберегти", () => window.DialogResult = true); p.Children.Add(ok); window.Content = p; return window.ShowDialog() == true ? input.Text : null;
    }
    void Finish(WorkItem item, TimeBlock block)
    {
        var value = Ask("Фактична тривалість, хв", item.Duration.ToString());
        if (!int.TryParse(value, out int n) || n <= 0) return;
        item.Done = true; item.Actual = n; Persist(); BuildEditors(); Replan();
    }
    void EditDialog(WorkItem item)
    {
        var value = Ask("Назва задачі", item.Title); if (!string.IsNullOrWhiteSpace(value)) { item.Title = value.Trim(); Persist(); BuildEditors(); Replan(); }
    }
}
