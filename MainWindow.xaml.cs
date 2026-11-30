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
    readonly Dictionary<string, SolidColorBrush> glassBrushes = new();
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
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/App.ico"));
        dark = database.GetSetting("theme") != "light";
        if (double.TryParse(database.GetSetting("transparency"), NumberStyles.Float, CultureInfo.InvariantCulture, out double savedTransparency)) transparency = Math.Clamp(savedTransparency, 0, 95);
        calendarScroll.Content = timeline;
        datePicker.SelectedDateChanged += (_, _) => { if (datePicker.SelectedDate is DateTime next && next.Date != day) { Persist(); day = next.Date; plan = database.LoadDay(day); BuildEditors(); Replan(); } };
        Loaded += (_, _) => { plan = database.LoadDay(day); BuildWindow(); Replan(); };
        calendarScroll.SizeChanged += (_, _) => DrawCalendar();
        timer.Tick += (_, _) => { if (day == DateTime.Today) Replan(); };
        timer.Start();
        Closing += (_, _) => { timer.Stop(); Persist(); };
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
        nav.Children.Add(Button(dark ? "Світла тема" : "Темна тема", () => { dark = !dark; database.SetSetting("theme", dark ? "dark" : "light"); BuildWindow(); DrawCalendar(); }));
        Button? appearance = null;
        appearance = Button("☰ Вигляд", () => ShowAppearanceMenu(appearance!));
        appearance.ToolTip = "Меню вигляду та прозорості";
        nav.Children.Add(appearance);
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
        editors.Children.Add(Text("Ваші справи", 22));
        var hours = new Grid(); hours.ColumnDefinitions.Add(new()); hours.ColumnDefinitions.Add(new());
        var a = Labeled("Початок роботи", Field(plan.Start, x => plan.Start = x, "Початок роботи"));
        var b = Labeled("Завершення роботи", Field(plan.End, x => plan.End = x, "Завершення роботи")); Grid.SetColumn(b, 1); hours.Children.Add(a); hours.Children.Add(b); editors.Children.Add(hours);
        var pauses = new CheckBox { Content = "Паузи 5 хв", IsChecked = plan.BreakMinutes > 0, Foreground = Ink, Margin = new(0, 8, 0, 12) };
        pauses.Click += (_, _) => { plan.BreakMinutes = pauses.IsChecked == true ? 5 : 0; Persist(); Replan(); }; editors.Children.Add(pauses);
        editors.Children.Add(Text("Наради", 17));
        foreach (var item in plan.Items.Where(x => x.Meeting).ToList()) AddEditor(item);
        editors.Children.Add(Button("＋ Додати нараду", () => NewItem(true)));
        editors.Children.Add(new Border { Height = 22 }); editors.Children.Add(Text("Задачі на сьогодні", 19));
        foreach (var item in plan.Items.Where(x => !x.Meeting).ToList()) AddEditor(item);
        editors.Children.Add(Button("＋ Додати задачу", () => NewItem(false)));
        editors.Children.Add(Button("Оновити розклад", () => { Keyboard.ClearFocus(); Persist(); Replan(); }, true));
        status.Foreground = Muted; editors.Children.Add(status);
    }

    void NewItem(bool meeting)
    {
        var item = new WorkItem { Meeting = meeting, Title = meeting ? "Нарада" : "", From = meeting ? "10:00" : "", To = meeting ? "10:30" : "" };
        if (EditItem(item)) { plan.Items.Add(item); Persist(); BuildEditors(); Replan(); }
    }
    void AddEditor(WorkItem item)
    {
        var row = new Grid { Margin = new(0, 0, 0, 0) };
        row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var label = new StackPanel(); label.Children.Add(Text(item.Meeting ? $"{item.From} — {item.To}" : item.Title));
        if (!item.Meeting) label.Children.Add(Text(item.Done ? $"✓ Виконано · {item.Actual} хв" : $"{item.Duration} хв · {item.Priority}", 11));
        row.Children.Add(label);
        var edit = Button("✎", () => { if (EditItem(item)) { Persist(); BuildEditors(); Replan(); } });
        Grid.SetColumn(edit, 1); row.Children.Add(edit);
        var delete = Button(item.Done ? "↶" : "×", () => { if (item.Done) item.Done = false; else plan.Items.Remove(item); Persist(); BuildEditors(); Replan(); }, true);
        Grid.SetColumn(delete, 2); row.Children.Add(delete);
        var compact = Card(row, new(10, 8, 6, 8)); compact.Margin = new(0, 7, 0, 0); compact.BorderBrush = Brush(item.Priority == "Високий" ? "#99E7D6E0" : "#997FA88A");
        compact.Background = Glass(item.Priority == "Високий" ? "#38E7D6E0" : "#347FA88A"); editors.Children.Add(compact);
    }

    bool EditItem(WorkItem item)
    {
        var window = new Window { Owner = this, Title = item.Meeting ? "Нарада" : "Редагування задачі", Width = 440, Height = 480, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brush(dark ? "#25272B" : "#F7EEF4"), Foreground = Ink, ResizeMode = ResizeMode.NoResize };
        var p = new StackPanel();
        var title = new TextBox { Text = item.Title, MinHeight = 38 };
        var duration = new TextBox { Text = item.Duration.ToString(), MinHeight = 38 };
        var priorities = new ComboBox { ItemsSource = new[] { "Високий", "Середній", "Низький" }, SelectedItem = item.Priority, MinHeight = 36 };
        var fromBox = new TextBox { Text = item.From, MinHeight = 38 };
        var toBox = new TextBox { Text = item.To, MinHeight = 38 };
        p.Children.Add(Labeled("Назва", title));
        title.LostKeyboardFocus += (_, _) => { if (item.Title.Length == 0 && !item.Meeting) { duration.Text = PlannerEngine.Estimate(title.Text).ToString(); priorities.SelectedItem = PlannerEngine.Priority(title.Text); } };
        if (!item.Meeting)
        {
            p.Children.Add(Labeled("Тривалість, хв", duration)); p.Children.Add(Labeled("Пріоритет", priorities));
        }
        var times = new Grid(); times.ColumnDefinitions.Add(new()); times.ColumnDefinitions.Add(new());
        var from = Labeled("Час початку", fromBox); var to = Labeled("Час завершення", toBox); Grid.SetColumn(to, 1); times.Children.Add(from); times.Children.Add(to); p.Children.Add(times);
        fromBox.ToolTip = "Залиште порожнім для автоматичного розміщення";
        toBox.ToolTip = fromBox.ToolTip;
        var error = Text("", 12); p.Children.Add(error);
        p.Children.Add(Button("Зберегти", () => {
            int d = item.Duration;
            if (string.IsNullOrWhiteSpace(title.Text) || (!item.Meeting && (!int.TryParse(duration.Text, out d) || d <= 0))) { error.Text = "Вкажіть назву й додатну тривалість."; return; }
            if ((fromBox.Text.Length > 0 || toBox.Text.Length > 0 || item.Meeting) && (PlannerEngine.Minutes(fromBox.Text) is not int a || PlannerEngine.Minutes(toBox.Text) is not int b || b <= a)) { error.Text = "Вкажіть коректні початок і завершення (09:00)."; return; }
            item.Title = title.Text.Trim(); item.Duration = d; item.Priority = priorities.SelectedItem?.ToString() ?? "Середній"; item.From = fromBox.Text.Trim(); item.To = toBox.Text.Trim(); item.Pinned = null; window.DialogResult = true;
        }, true));
        p.Margin = new(22); window.Content = p;
        return window.ShowDialog() == true;
    }

    void Persist() { database.SaveDay(day, plan); status.Text = ""; }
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
            foreach (var block in schedule.Blocks.Where(x => x.End == t && x.Start >= start)) y = Math.Max(y, YKnown(block.Start, i) + 82 + Math.Ceiling(block.Item.Title.Length / Math.Max(10, (width - 310) / 9)) * 22);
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
            var item = block.Item; var body = new StackPanel(); var row = new DockPanel();
            body.Children.Add(Text(item.Title, 17));
            body.Children.Add(Text($"{PlannerEngine.Clock(block.Start)}–{PlannerEngine.Clock(block.End)} · {block.End - block.Start} хв · {(item.Meeting ? "Нарада" : item.Priority)}", 12));
            if (!item.Meeting)
            {
                var buttons = new WrapPanel();
                buttons.Children.Add(Button("✓ Виконано", () => Finish(item, block)));
                buttons.Children.Add(Button("Ще часу", () => { var value = Ask("Додатково хвилин", "10"); if (int.TryParse(value, out int n) && n > 0) { item.Duration += n; item.From = ""; item.To = ""; item.Pinned = null; Persist(); BuildEditors(); Replan(); } }, true));
                if (width > 530) { DockPanel.SetDock(buttons, Dock.Right); buttons.VerticalAlignment = VerticalAlignment.Center; buttons.Margin = new(12, 0, 0, 0); row.Children.Add(buttons); }
                else body.Children.Add(buttons);
            }
            var overlaps = visible.Where(b => b.Start < block.End && b.End > block.Start).ToList(); int columns = Math.Max(1, overlaps.Count); int column = overlaps.IndexOf(block);
            double cardWidth = (width - 58) / columns - 4;
            row.Children.Add(body);
            var card = Card(row, new(12)); card.Background = Glass(dark ? (item.Meeting ? "#3823292D" : item.Priority == "Високий" ? "#55E7D6E0" : "#487FA88A") : (item.Meeting ? "#48FFFFFF" : item.Priority == "Високий" ? "#65E7D6E0" : "#657FA88A"));
            card.BorderBrush = Brush(item.Priority == "Високий" ? "#A0E7D6E0" : "#907FA88A");
            card.Width = Math.Max(110, cardWidth); card.MinHeight = 80; card.Height = Math.Max(80, Y(Math.Min(end, block.End)) - Y(Math.Max(start, block.Start)) - 6);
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
        if (EditItem(item)) { Persist(); BuildEditors(); Replan(); }
    }
}
