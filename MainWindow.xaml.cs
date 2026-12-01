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
    double transparency = 65;
    string search = "";
    string projectFilter = "Усі проєкти";
    string stateFilter = "Усі стани";
    DateTime lastClockMinute = DateTime.MinValue;
    bool editing;
    bool planLoaded;
    readonly Dictionary<string, SolidColorBrush> glassBrushes = new();
    readonly StackPanel editors = new();
    readonly StackPanel overflowItems = new();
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
    Brush Panel => Glass(dark ? "#201C2522" : "#28FFFFFF");
    static Brush Brush(string color) => (Brush)new BrushConverter().ConvertFromString(color)!;

    SolidColorBrush Glass(string color)
    {
        if (!glassBrushes.TryGetValue(color, out var brush))
        {
            brush = new SolidColorBrush();
            glassBrushes[color] = brush;
        }
        var tint = (Color)ColorConverter.ConvertFromString(color);
        tint.A = (byte)Math.Clamp(Math.Round(tint.A * (100 - transparency) / 35), 0, 255);
        brush.Color = tint;
        return brush;
    }

    void ShowAppearanceMenu(Button anchor)
    {
        var menu = new ContextMenu { Background = Brush(dark ? "#27282D" : "#F5EDF2"), Foreground = Ink, PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var content = new StackPanel { Width = 245, Margin = new(12) };
        content.Children.Add(Text("Прозорість фону", 16));
        var value = Text($"{transparency:0}%", 13); value.Margin = new(0, 8, 0, 4); content.Children.Add(value);
        var slider = new Slider { Minimum = 0, Maximum = 95, Value = transparency, TickFrequency = 1, IsSnapToTickEnabled = true, SmallChange = 1, LargeChange = 5, Margin = new(0, 6, 0, 12) };
        System.Windows.Automation.AutomationProperties.SetName(slider, "Прозорість фону");
        slider.ValueChanged += (_, e) => {
            transparency = e.NewValue; value.Text = $"{transparency:0}%";
            foreach (var key in glassBrushes.Keys.ToArray()) Glass(key);
            database.SetSetting("transparency", transparency.ToString(CultureInfo.InvariantCulture));
        };
        content.Children.Add(slider);
        var reset = Button("Повернути 65%", () => slider.Value = 65); content.Children.Add(reset);
        menu.Items.Add(new MenuItem { Header = content, StaysOpenOnClick = true });
        menu.IsOpen = true;
    }

    public MainWindow()
    {
        InitializeComponent();
        InitializeFocus();
        PreviewKeyDown += PlannerKeyDown;
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/DailyPlanner;component/Assets/App.ico"));
        dark = database.GetSetting("theme") != "light";
        Topmost = database.GetSetting("topmost") == "true";
        captureTitle = database.GetSetting("capture-title") ?? "";
        captureDuration = database.GetSetting("capture-duration") ?? "";
        if (double.TryParse(database.GetSetting("transparency"), NumberStyles.Float, CultureInfo.InvariantCulture, out double savedTransparency)) transparency = Math.Clamp(savedTransparency, 0, 95);
        calendarScroll.Content = timeline;
        datePicker.SelectedDateChanged += (_, _) => { if (datePicker.SelectedDate is DateTime next && next.Date != day) { StopFocus(); if (!Persist()) { datePicker.SelectedDate = day; return; } var nextPlan = database.LoadDay(next); day = next.Date; plan = nextPlan; BuildEditors(); Replan(true); } };
        Loaded += (_, _) => LoadPlanner();
        calendarScroll.SizeChanged += (_, _) => DrawCalendar();
        timer.Tick += (_, _) => TickClock();
        timer.Start();
        Closing += (_, e) => { StopFocus(); if (!Persist()) { e.Cancel = true; MessageBox.Show(this, "Зміни не збережені. Перевірте доступ до диска й спробуйте ще раз.", "Не вдалося зберегти", MessageBoxButton.OK, MessageBoxImage.Warning); return; } database.SetSetting("capture-title", captureTitle); database.SetSetting("capture-duration", captureDuration); timer.Stop(); focusPulse.Stop(); };
    }

    void TickClock()
    {
        var now = DateTime.Now;
        var minute = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);
        if (planLoaded && day == now.Date && minute != lastClockMinute && !editing && Mouse.LeftButton != MouseButtonState.Pressed)
        { lastClockMinute = minute; Replan(true); }
    }

    TextBlock Text(string value, double size = 14) => new() { Text = value, FontSize = size, Foreground = Ink, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Effect = dark ? new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = .7 } : null };
    Button Button(string label, Action action, bool pink = false)
    {
        var b = new Button { Content = label, Style = (Style)FindResource("PillButton"), Background = Brush(pink ? "#E7D6E0" : "#7FA88A"), Foreground = Brush("#29232C"), BorderBrush = Brushes.Transparent, MinHeight = 32, MinWidth = label.Length * 7 + 22, Padding = new(10, 5, 10, 5), Margin = new(3) };
        b.Click += (_, _) => action();
        return b;
    }

    Border Card(UIElement content, Thickness? padding = null) => new() { Background = Panel, BorderBrush = new LinearGradientBrush(new GradientStopCollection { new(Colors.Transparent, 0.0), new((Color)ColorConverter.ConvertFromString(dark ? "#99FFFFFF" : "#66827880"), .17), new((Color)ColorConverter.ConvertFromString("#287FA88A"), .7), new((Color)ColorConverter.ConvertFromString("#65E7D6E0"), 1) }, new Point(0, 0), new Point(1, 1)), BorderThickness = new(1), CornerRadius = new(14), Padding = padding ?? new(16), Child = content };
    TextBox Field(string value, Action<string> update, string label)
    {
        var box = new TextBox { Text = value, MinHeight = 34, Background = Glass(dark ? "#28252D29" : "#55FFF9FC"), Foreground = Ink, ToolTip = label, Margin = new(0, 4, 0, 7) };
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
        Shell.Background = Glass(dark ? "#10151B18" : "#10FFFFFF"); Shell.BorderBrush = Brushes.Transparent;
        datePicker.Foreground = Ink; datePicker.Background = Glass(dark ? "#4823292D" : "#55FFFFFF");
        Root.RowDefinitions.Add(new() { Height = GridLength.Auto }); Root.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        var header = new DockPanel { LastChildFill = true };
        var headerRows = new StackPanel();
        headerRows.Children.Add(header);
        header.Background = Brushes.Transparent;
        var titleBar = Card(headerRows, new(14));
        titleBar.PreviewMouseLeftButtonDown += (_, e) => {
            DependencyObject? source = e.OriginalSource as DependencyObject;
            while (source != null && source != titleBar)
            {
                if (source is System.Windows.Controls.Primitives.ButtonBase or TextBox or ComboBox or DatePicker) return;
                source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
            }
            if (e.ClickCount == 2) ToggleMaximize();
            else if (e.ButtonState == MouseButtonState.Pressed)
            {
                if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
                DragMove();
            }
            e.Handled = true;
        };
        var nav = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 14, 0, 0) };
        nav.Children.Add(Button("‹", () => datePicker.SelectedDate = day.AddDays(-1)));
        nav.Children.Add(datePicker); nav.Children.Add(Button("›", () => datePicker.SelectedDate = day.AddDays(1)));
        nav.Children.Add(Button("Сьогодні", () => datePicker.SelectedDate = DateTime.Today, true));
        nav.Children.Add(Button("Завтра", () => datePicker.SelectedDate = DateTime.Today.AddDays(1)));
        nav.Children.Add(Button("Зараз", () => { datePicker.SelectedDate = DateTime.Today; calendarScroll.ScrollToVerticalOffset(Math.Max(0, Y(DateTime.Now.Hour * 60 + DateTime.Now.Minute) - 30)); }));
        nav.Children.Add(Button(dark ? "Світла тема" : "Темна тема", () => { dark = !dark; database.SetSetting("theme", dark ? "dark" : "light"); BuildWindow(); DrawCalendar(); }));
        Button? appearance = null;
        appearance = Button("☰ Вигляд", () => ShowAppearanceMenu(appearance!));
        appearance.ToolTip = "Меню вигляду та прозорості";
        nav.Children.Add(appearance);
        Button? tools = null;
        tools = Button("⋯", () => ShowToolsMenu(tools!)); tools.ToolTip = "Історія, резервна копія та збережені дні"; nav.Children.Add(tools);
        var minimize = Button("—", () => WindowState = WindowState.Minimized); minimize.ToolTip = "Згорнути";
        var maximize = Button("□", ToggleMaximize); maximize.ToolTip = "Розгорнути / відновити";
        var close = Button("×", Close, true); close.ToolTip = "Закрити";
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        foreach (var control in new[] { minimize, maximize, close })
        {
            control.Width = 40; control.Height = 34; control.MinWidth = 40;
            control.Background = Brush(control == close ? "#E7D6E0" : "#353B3B");
            control.Foreground = control == close ? Brush("#302932") : Brushes.White;
            control.Padding = new(0); controls.Children.Add(control);
        }
        DockPanel.SetDock(controls, Dock.Right); header.Children.Add(controls);
        headerRows.Children.Add(nav);
        header.Children.Add(new Border { Background = Brushes.Transparent, MinHeight = 34, MinWidth = 180 });
        Root.Children.Add(titleBar);
        var body = new Grid { Margin = new(0, 18, 0, 0) }; body.ColumnDefinitions.Add(new() { Width = new(350) }); body.ColumnDefinitions.Add(new() { Width = new(14) }); body.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) }); Grid.SetRow(body, 1); Root.Children.Add(body);
        var formScroll = new ScrollViewer { Content = editors, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        body.Children.Add(Card(formScroll));
        var calendar = new Grid(); calendar.RowDefinitions.Add(new() { Height = GridLength.Auto }); calendar.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) }); calendar.RowDefinitions.Add(new() { Height = GridLength.Auto });
        summary.Foreground = Ink; summary.FontSize = 18; calendar.Children.Add(summary); Grid.SetRow(calendarScroll, 1); calendar.Children.Add(calendarScroll);
        warning.Foreground = Muted; Grid.SetRow(warning, 2); calendar.Children.Add(warning);
        var right = Card(calendar); Grid.SetColumn(right, 2); body.Children.Add(right);
        BuildEditors();
    }

    void ToggleMaximize()
    {
        if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
        else { MaxHeight = SystemParameters.WorkArea.Height; MaxWidth = SystemParameters.WorkArea.Width; WindowState = WindowState.Maximized; }
    }

    void BuildEditors()
    {
        editors.Children.Clear(); heading.Text = day == DateTime.Today ? "План на сьогодні" : $"План на {day:dd.MM.yyyy}";
        BuildFocusPanel(); editors.Children.Add(focusPanel);
        editors.Children.Add(Text("Ваші справи", 22));
        var hours = new Grid(); hours.ColumnDefinitions.Add(new()); hours.ColumnDefinitions.Add(new());
        var a = Labeled("Початок роботи", Field(plan.Start, x => plan.Start = x, "Початок роботи"));
        var b = Labeled("Завершення роботи", Field(plan.End, x => plan.End = x, "Завершення роботи")); Grid.SetColumn(b, 1); hours.Children.Add(a); hours.Children.Add(b); editors.Children.Add(hours);
        var pauses = new CheckBox { Content = "Паузи 5 хв", IsChecked = plan.BreakMinutes > 0, Foreground = Ink, Margin = new(0, 8, 0, 12) };
        pauses.Click += (_, _) => { plan.BreakMinutes = pauses.IsChecked == true ? 5 : 0; Persist(); Replan(); }; editors.Children.Add(pauses);
        editors.Children.Add(Text("Наради", 17));
        foreach (var item in plan.Items.Where(x => x.Meeting).ToList()) AddEditor(item);
        editors.Children.Add(Button("＋ Додати нараду", () => NewItem(true)));
        editors.Children.Add(new Border { Height = 22 }); editors.Children.Add(Text(day == DateTime.Today ? "Задачі на сьогодні" : $"Задачі на {day:dd.MM}", 19));
        editors.Children.Add(QuickCapture());
        var find = new TextBox { Name = "TaskSearch", Text = search, MinHeight = 32, Margin = new(0, 8, 0, 4), ToolTip = "Пошук у назвах і нотатках · Ctrl+F" };
        System.Windows.Automation.AutomationProperties.SetName(find, "Пошук задач");
        editors.Children.Add(Text("Пошук", 12)); editors.Children.Add(find);
        var filters = new Grid(); filters.ColumnDefinitions.Add(new()); filters.ColumnDefinitions.Add(new());
        var projects = new[] { "Усі проєкти" }.Concat(plan.Items.Select(x => x.Project).Where(x => x.Length > 0).Distinct().OrderBy(x => x)).ToList();
        if (!projects.Contains(projectFilter)) projectFilter = "Усі проєкти";
        var projectBox = new ComboBox { Name = "ProjectFilter", ItemsSource = projects, SelectedItem = projectFilter, MinHeight = 32, Margin = new(0, 0, 4, 4), ToolTip = "Фільтр за проєктом" };
        var stateBox = new ComboBox { Name = "StateFilter", ItemsSource = new[] { "Усі стани", "Активні", "Виконані" }, SelectedItem = stateFilter, MinHeight = 32, Margin = new(4, 0, 0, 4) };
        Grid.SetColumn(stateBox, 1); filters.Children.Add(projectBox); filters.Children.Add(stateBox); editors.Children.Add(filters);
        var taskRows = new StackPanel { Name = "TaskRows" }; editors.Children.Add(taskRows);
        void FillTasks() {
            taskRows.Children.Clear();
            var matches = plan.Items.Where(x => !x.Meeting && (projectFilter == "Усі проєкти" || x.Project == projectFilter) && (stateFilter == "Усі стани" || (stateFilter == "Виконані" ? x.Done : !x.Done)) && (x.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase) || x.Notes.Contains(search, StringComparison.CurrentCultureIgnoreCase) || x.Project.Contains(search, StringComparison.CurrentCultureIgnoreCase))).OrderBy(x => x.Done).ToList();
            foreach (var item in matches) AddEditor(item, taskRows);
            if (matches.Count == 0 && plan.Items.Any(x => !x.Meeting)) taskRows.Children.Add(Text("За цими фільтрами задач немає.", 12));
        }
        projectBox.SelectionChanged += (_, _) => { projectFilter = projectBox.SelectedItem?.ToString() ?? "Усі проєкти"; FillTasks(); };
        stateBox.SelectionChanged += (_, _) => { stateFilter = stateBox.SelectedItem?.ToString() ?? "Усі стани"; FillTasks(); };
        find.TextChanged += (_, _) => { search = find.Text; FillTasks(); }; FillTasks();
        editors.Children.Add(Button("＋ Додати задачу", () => NewItem(false)));
        editors.Children.Add(Button("Оновити розклад", () => { Keyboard.ClearFocus(); Persist(); Replan(); }, true));
        editors.Children.Add(overflowItems); UpdateOverflow();
        status.Foreground = Muted; editors.Children.Add(status);
    }

    void NewItem(bool meeting)
    {
        var item = new WorkItem { Meeting = meeting, Title = meeting ? "Нарада" : "", From = meeting ? "10:00" : "", To = meeting ? "10:30" : "" };
        if (EditItem(item)) { plan.Items.Add(item); search = ""; projectFilter = "Усі проєкти"; stateFilter = "Усі стани"; Persist(); BuildEditors(); Replan(); }
    }
    void AddEditor(WorkItem item, Panel? target = null)
    {
        var row = new Grid { Margin = new(0, 0, 0, 0) };
        row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var label = new StackPanel(); label.Children.Add(Text(item.Title));
        if (item.Meeting) label.Children.Add(Text($"{item.From} — {item.To}", 11));
        if (!item.Meeting) label.Children.Add(Text(item.Done ? $"✓ Виконано · {item.Actual} хв" : $"{item.Duration} хв · {item.Priority}", 11));
        if (item.Project.Length > 0) label.Children.Add(Text(item.Project, 11));
        if (item.Checklist.Count > 0) label.Children.Add(Text($"Кроки {item.Checklist.Count(x => x.Done)}/{item.Checklist.Count}", 11));
        if (!item.Done && item.TrackedSeconds >= 1) label.Children.Add(Text($"Відпрацьовано {Math.Ceiling(item.TrackedSeconds / 60)} хв", 11));
        row.Children.Add(label);
        var edit = Button("✎", () => { if (EditItem(item)) { Persist(); BuildEditors(); Replan(); } });
        Grid.SetColumn(edit, 1); row.Children.Add(edit);
        var delete = Button(item.Done ? "↶" : "×", () => { if (focus.ItemId == item.Id) StopFocus(); if (item.Done) { item.Done = false; item.CompletedAt = null; } else plan.Items.Remove(item); Persist(); BuildEditors(); Replan(); }, true);
        Grid.SetColumn(delete, 2); row.Children.Add(delete);
        var compact = Card(row, new(10, 8, 6, 8)); compact.Margin = new(0, 7, 0, 0); compact.BorderBrush = Brush(item.Priority == "Високий" ? "#99E7D6E0" : "#997FA88A");
        compact.Background = Glass(item.Priority == "Високий" ? "#38E7D6E0" : "#347FA88A"); (target ?? editors).Children.Add(compact);
        compact.ContextMenu = ItemMenu(item);
        compact.ToolTip = string.IsNullOrWhiteSpace(item.Notes) ? item.Title : item.Title + "\n" + item.Notes;
    }

    bool EditItem(WorkItem item)
    {
        var window = new Window { Owner = this, Title = item.Meeting ? "Нарада" : "Редагування задачі", Width = 460, Height = 620, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brush(dark ? "#25272B" : "#F7EEF4"), Foreground = Ink, MinHeight = 420, MinWidth = 400 };
        var p = new StackPanel();
        var title = new TextBox { Name = "ItemTitle", Text = item.Title, MinHeight = 38 };
        var duration = new TextBox { Name = "ItemDuration", Text = item.Duration.ToString(), MinHeight = 38 };
        var priorities = new ComboBox { ItemsSource = new[] { "Високий", "Середній", "Низький" }, SelectedItem = item.Priority, MinHeight = 36 };
        var fromBox = new TextBox { Name = "ItemFrom", Text = item.From, MinHeight = 38 };
        var toBox = new TextBox { Name = "ItemTo", Text = item.To, MinHeight = 38 };
        p.Children.Add(Labeled("Назва", title));
        bool suggested = false;
        title.LostKeyboardFocus += (_, _) => {
            if (!suggested && item.Title.Length == 0 && !item.Meeting && !string.IsNullOrWhiteSpace(title.Text)) {
                suggested = true;
                if (duration.Text == item.Duration.ToString()) duration.Text = PlannerEngine.Estimate(title.Text).ToString();
                if (priorities.SelectedItem?.ToString() == item.Priority) priorities.SelectedItem = PlannerEngine.Priority(title.Text);
            }
        };
        if (!item.Meeting)
        {
            p.Children.Add(Labeled("Тривалість, хв", duration)); p.Children.Add(Labeled("Пріоритет", priorities));
        }
        var times = new Grid(); times.ColumnDefinitions.Add(new()); times.ColumnDefinitions.Add(new());
        var from = Labeled("Час початку", fromBox); var to = Labeled("Час завершення", toBox); Grid.SetColumn(to, 1); times.Children.Add(from); times.Children.Add(to); p.Children.Add(times);
        fromBox.ToolTip = "Залиште порожнім для автоматичного розміщення";
        toBox.ToolTip = fromBox.ToolTip;
        var project = new TextBox { Name = "ItemProject", Text = item.Project, MinHeight = 34 };
        p.Children.Add(Labeled("Проєкт", project));
        var notes = new TextBox { Name = "ItemNotes", Text = item.Notes, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 72, MaxHeight = 180, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        p.Children.Add(Labeled("Нотатки", notes));
        var checklist = System.Text.Json.JsonSerializer.Deserialize<List<ChecklistItem>>(System.Text.Json.JsonSerializer.Serialize(item.Checklist))!;
        var checklistEditor = ChecklistEditor(checklist);
        if (!item.Meeting) p.Children.Add(checklistEditor);
        var error = Text("", 12);
        var actions = new StackPanel { Margin = new(22, 6, 22, 18) }; actions.Children.Add(error);
        actions.Children.Add(Button("Зберегти", () => {
            int d = item.Duration;
            if (string.IsNullOrWhiteSpace(title.Text) || (!item.Meeting && (!int.TryParse(duration.Text, out d) || d <= 0 || d > 1440))) { error.Text = "Вкажіть назву й тривалість від 1 до 1440 хв."; return; }
            if ((fromBox.Text.Length > 0 || toBox.Text.Length > 0 || item.Meeting) && (PlannerEngine.Minutes(fromBox.Text) is not int a || PlannerEngine.Minutes(toBox.Text) is not int b || b <= a)) { error.Text = "Вкажіть коректні початок і завершення (09:00)."; return; }
            if (PlannerEngine.Minutes(fromBox.Text) is int fromMinute && PlannerEngine.Minutes(toBox.Text) is int toMinute) d = toMinute - fromMinute;
            item.Title = title.Text.Trim(); item.Notes = notes.Text.Trim(); item.Project = project.Text.Trim(); item.Checklist = checklist.Where(x => !string.IsNullOrWhiteSpace(x.Title)).ToList(); item.Duration = d; item.Priority = priorities.SelectedItem?.ToString() ?? "Середній"; item.From = fromBox.Text.Trim(); item.To = toBox.Text.Trim(); item.Pinned = null; window.DialogResult = true;
        }, true));
        var dialogLayout = new Grid(); dialogLayout.RowDefinitions.Add(new()); dialogLayout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        p.Margin = new(22, 18, 22, 8); dialogLayout.Children.Add(new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Grid.SetRow(actions, 1); dialogLayout.Children.Add(actions); window.Content = dialogLayout;
        editing = true;
        try { return window.ShowDialog() == true; } finally { editing = false; }
    }

    bool Persist()
    {
        if (!planLoaded) return true;
        try { database.SaveDay(day, plan); status.Text = ""; return true; }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        { status.Text = "Не збережено: " + e.Message; return false; }
    }
    void Replan(bool keepReservations = false)
    {
        schedule = PlannerEngine.Build(plan, day, DateTime.Now, keepReservations);
        plan.Reservations = schedule.Blocks.Where(x => !x.Item.Meeting).Select(x => new TimeReservation(x.Item.Id, x.Start, x.End)).ToList();
        Persist(); DrawCalendar();
        var budget = PlannerEngine.Budget(plan, schedule, day, DateTime.Now);
        warning.Text = string.Join("\n", schedule.Problems.Take(3));
        if (schedule.Problems.Count > 3) warning.Text += $"\nЩе повідомлень: {schedule.Problems.Count - 3}. Перевірте задані інтервали.";
        if (schedule.Unplaced.Count > 0) warning.Text += $"\nНе розміщено: {schedule.Unplaced.Count}. Вільно {budget.FreeMinutes} хв; найбільший проміжок — {budget.LongestGap} хв. Список і перенесення — ліворуч.";
        else if (plan.Items.Any(x => !x.Done)) warning.Text += $"\nВільно {budget.FreeMinutes} хв · найбільший проміжок {budget.LongestGap} хв";
        warning.Text = warning.Text.Trim();
        UpdateOverflow();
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
        var visible = schedule.Blocks.Where(x => x.End > start && x.Start < end).ToList();
        var cards = CalendarLayout.Arrange(visible).Select(lane => {
            var card = CreateCalendarCard(lane.Block, (width - 58) / lane.Columns - 6);
            card.Measure(new Size(card.Width, double.PositiveInfinity));
            return (lane, card, requiredHeight: Math.Max(80, card.DesiredSize.Height));
        }).ToList();
        var points = new SortedSet<int> { start, end }; for (int t = start; t <= end; t += 30) points.Add(t);
        foreach (var b in schedule.Blocks) { points.Add(Math.Clamp(b.Start, start, end)); points.Add(Math.Clamp(b.End, start, end)); }
        axis = points.Select(t => (t, 0d)).ToList();
        for (int i = 1; i < axis.Count; i++)
        {
            var (t, _) = axis[i]; double y = axis[i - 1].y + Math.Max(15, (t - axis[i - 1].time) * 2.5);
            foreach (var entry in cards.Where(x => Math.Min(end, x.lane.Block.End) == t))
                y = Math.Max(y, YKnown(Math.Max(start, entry.lane.Block.Start), i) + entry.requiredHeight + 12);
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
        foreach (var entry in cards)
        {
            var block = entry.lane.Block; var item = block.Item; var card = entry.card;
            card.Height = Y(Math.Min(end, block.End)) - Y(Math.Max(start, block.Start)) - 12;
            Canvas.SetTop(card, Y(Math.Max(start, block.Start)) + 6);
            Canvas.SetLeft(card, 54 + entry.lane.Column * ((width - 58) / entry.lane.Columns));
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
        foreach (var done in plan.Items.Where(x => x.Done)) { var t = Text($"✓ {done.Title} · {done.Actual} хв фактично", 12); t.Width = width - 60; t.Measure(new Size(t.Width, double.PositiveInfinity)); Canvas.SetTop(t, bottom); Canvas.SetLeft(t, 54); timeline.Children.Add(t); bottom += t.DesiredSize.Height + 16; } timeline.Height = bottom;
        if (day == DateTime.Today && DateTime.Now.Hour * 60 + DateTime.Now.Minute >= start && DateTime.Now.Hour * 60 + DateTime.Now.Minute <= end)
        { var now = new Border { Width = width - 50, Height = 2, Background = Brush("#E7D6E0") }; Canvas.SetTop(now, Y(DateTime.Now.Hour * 60 + DateTime.Now.Minute)); Canvas.SetLeft(now, 50); timeline.Children.Add(now); }
    }

    Border CreateCalendarCard(TimeBlock block, double width)
    {
        var item = block.Item;
        var body = new StackPanel();
        body.Children.Add(Text(item.Title, 16));
        if (item.Project.Length > 0) body.Children.Add(Text(item.Project, 11));
        if (item.Checklist.Count > 0) body.Children.Add(Text($"Кроки {item.Checklist.Count(x => x.Done)}/{item.Checklist.Count}", 11));
        body.Children.Add(Text($"{PlannerEngine.Clock(block.Start)}–{PlannerEngine.Clock(block.End)} · {block.End - block.Start} хв · {(item.Meeting ? "Нарада" : item.Priority)}", 12));
        if (!item.Meeting)
        {
            var buttons = new WrapPanel { Margin = new(0, 6, 0, 0) };
            if (day == DateTime.Today) buttons.Children.Add(Button(focus.ItemId == item.Id ? "Ⅱ Пауза" : "▶ Почати", () => StartFocus(item)));
            buttons.Children.Add(Button("✓ Виконано", () => Finish(item, block)));
            buttons.Children.Add(Button("Ще часу", () => {
                var value = Ask("Додатково хвилин", "10");
                if (int.TryParse(value, out int n) && n > 0 && n <= 1440) { item.Duration += n; item.From = ""; item.To = ""; item.Pinned = null; Persist(); BuildEditors(); Replan(); }
            }, true)); body.Children.Add(buttons);
        }
        var card = Card(body, new(12)); card.Width = Math.Max(55, width);
        card.Background = Glass(dark ? (item.Meeting ? "#3823292D" : item.Priority == "Високий" ? "#55E7D6E0" : item.Priority == "Низький" ? "#303F5548" : "#487FA88A") : (item.Meeting ? "#48FFFFFF" : item.Priority == "Високий" ? "#65E7D6E0" : "#657FA88A"));
        card.BorderBrush = Brush(item.Priority == "Високий" ? "#A0E7D6E0" : "#907FA88A");
        if (!item.Id.StartsWith("pause-")) card.ContextMenu = ItemMenu(item);
        return card;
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
        var candidate = System.Text.Json.JsonSerializer.Deserialize<DayPlan>(System.Text.Json.JsonSerializer.Serialize(plan))!;
        var moved = candidate.Items.Single(x => x.Id == id);
        moved.From = ""; moved.To = ""; moved.Pinned = at;
        if (moved.Meeting) { moved.From = PlannerEngine.Clock(at); moved.To = PlannerEngine.Clock(at + moved.Duration); }
        foreach (var other in candidate.Items.Where(x => x.Id != id && !x.Meeting && x.Pinned.HasValue && x.Pinned < at + moved.Duration && x.Pinned + x.Duration > at)) other.Pinned = null;
        var preview = PlannerEngine.Build(candidate, day, DateTime.Now);
        if (!preview.Blocks.Any(x => x.Item.Id == id && x.Start == at) || (moved.Meeting && preview.Unplaced.Any(x => x.From.Length > 0 && !schedule.Unplaced.Any(y => y.Id == x.Id))))
        { status.Text = "Цей час зайнятий справою з фіксованим інтервалом. Зміни не застосовано."; return; }
        plan = candidate;
        Replan(); BuildEditors(); status.Text = $"«{moved.Title}» → {PlannerEngine.Clock(at)}. Інші задачі перераховано.";
    }
    string? Ask(string title, string initial)
    {
        var window = new Window { Owner = this, Title = title, Width = 350, Height = 175, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Panel, Foreground = Ink, ResizeMode = ResizeMode.NoResize };
        var p = new StackPanel { Margin = new(18) }; p.Children.Add(Text(title)); var input = new TextBox { Text = initial, Margin = new(0, 8, 0, 8) }; p.Children.Add(input); var ok = Button("Зберегти", () => window.DialogResult = true); p.Children.Add(ok); window.Content = p; return window.ShowDialog() == true ? input.Text : null;
    }
    void Finish(WorkItem item, TimeBlock block)
    {
        double tracked = item.TrackedSeconds + (focus.ItemId == item.Id ? focus.Elapsed.TotalSeconds : 0);
        var value = Ask("Фактична тривалість, хв", (tracked > 0 ? Math.Max(1, (int)Math.Ceiling(tracked / 60)) : item.Duration).ToString());
        if (!int.TryParse(value, out int n) || n <= 0 || n > 1440) return;
        if (focus.ItemId == item.Id) StopFocus();
        item.Done = true; item.Actual = n; item.CompletedAt = DateTimeOffset.Now; Persist(); BuildEditors(); Replan();
    }
    void EditDialog(WorkItem item)
    {
        if (EditItem(item)) { Persist(); BuildEditors(); Replan(); }
    }
}
