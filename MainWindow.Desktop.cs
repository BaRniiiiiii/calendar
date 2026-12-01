using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Data;
using Forms = System.Windows.Forms;

namespace DailyPlanner;

public partial class MainWindow
{
    bool desktopWidget;
    DesktopLayer? desktopLayer;
    Forms.NotifyIcon? tray;
    System.Drawing.Icon? trayImage;
    Forms.ToolStripMenuItem? trayDesktop;
    readonly DispatcherTimer desktopPulse = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly DispatcherTimer widgetPositionSave = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly TextBlock widgetFocus = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new(0, 6, 0, 6), Visibility = Visibility.Collapsed };
    Rect normalBounds;
    bool changingWidgetBounds;

    public bool IsDesktopWidget => desktopWidget;

    void InitializeDesktopWidget()
    {
        desktopWidget = database.GetSetting("desktop-widget") != "false";
        if (desktopWidget) { Topmost = false; ShowActivated = false; }
        SourceInitialized += (_, _) => {
            desktopLayer = new DesktopLayer(this);
            using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/DailyPlanner;component/Assets/App.ico")).Stream;
            trayImage = new System.Drawing.Icon(stream);
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Відкрити як вікно", null, (_, _) => Dispatcher.Invoke(() => SetDesktopWidget(false)));
            trayDesktop = new Forms.ToolStripMenuItem("Віджет на робочому столі") { CheckOnClick = false };
            trayDesktop.Click += (_, _) => Dispatcher.Invoke(() => SetDesktopWidget(!desktopWidget)); menu.Items.Add(trayDesktop);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Закрити планувальник", null, (_, _) => Dispatcher.Invoke(Close));
            tray = new Forms.NotifyIcon { Icon = trayImage, Text = "Daily Planner", ContextMenuStrip = menu, Visible = true };
            tray.DoubleClick += (_, _) => Dispatcher.Invoke(() => SetDesktopWidget(false));
            ApplyDesktopMode();
            if (desktopWidget) ConfigureWidgetBounds(true);
        };
        ContentRendered += (_, _) => { if (desktopWidget) { desktopLayer?.Lower(); ScrollWidgetNow(); } };
        desktopPulse.Tick += (_, _) => {
            if (desktopWidget && desktopLayer?.IsAttached == false) ApplyDesktopMode();
        };
        desktopPulse.Start();
        widgetPositionSave.Tick += (_, _) => { widgetPositionSave.Stop(); PersistWidgetBounds(); };
        LocationChanged += (_, _) => SaveWidgetBounds();
        SizeChanged += (_, _) => SaveWidgetBounds();
        Closing += (_, _) => PersistWidgetBounds();
        Closed += (_, _) => { desktopPulse.Stop(); widgetPositionSave.Stop(); desktopLayer?.Dispose(); tray?.Dispose(); trayImage?.Dispose(); };
    }

    void ApplyDesktopMode()
    {
        if (desktopLayer == null) return;
        try {
            desktopLayer.Apply(desktopWidget);
            if (trayDesktop != null) trayDesktop.Checked = desktopWidget;
            if (tray != null) tray.Text = desktopWidget ? "Daily Planner · віджет робочого столу" : "Daily Planner";
        } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) {
            desktopWidget = false; desktopLayer.Apply(false);
            status.Text = "Режим віджета недоступний: " + e.Message;
        }
    }

    void SetDesktopWidget(bool enabled)
    {
        if (enabled == desktopWidget) { if (!enabled) { if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Show(); Activate(); } return; }
        if (desktopWidget) PersistWidgetBounds();
        desktopWidget = enabled;
        if (enabled && WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        ApplyDesktopMode();
        ConfigureWidgetBounds(desktopWidget);
        BuildWindow(); DrawCalendar();
        database.SetSetting("desktop-widget", desktopWidget ? "true" : "false");
        database.SetSetting("topmost", "false");
        if (!desktopWidget) { if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Show(); Activate(); }
        else { Dispatcher.BeginInvoke(ScrollWidgetNow, DispatcherPriority.Loaded); }
    }

    void ConfigureWidgetBounds(bool widget)
    {
        changingWidgetBounds = true;
        try {
            var area = SystemParameters.WorkArea;
            if (widget) {
                normalBounds = new Rect(double.IsFinite(Left) ? Left : area.Left + 40, double.IsFinite(Top) ? Top : area.Top + 40, Width, Height);
                MinWidth = 360; MinHeight = 420; MaxWidth = double.PositiveInfinity; MaxHeight = double.PositiveInfinity;
                Width = Math.Min(430, area.Width); Height = Math.Min(640, area.Height - 32);
                double Read(string name, double fallback) => double.TryParse(database.GetSetting(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : fallback;
                Left = Read("widget-left", area.Right - Width - 20); Top = Read("widget-top", area.Top + 20);
                var virtualScreen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
                if (!virtualScreen.IntersectsWith(new Rect(Left, Top, Width, Height))) { Left = area.Right - Width - 20; Top = area.Top + 20; }
                Shell.Padding = new(12);
            } else {
                MinWidth = 940; MinHeight = 600; Shell.Padding = new(20);
                if (!normalBounds.IsEmpty && normalBounds.Width >= 940) { Left = normalBounds.Left; Top = normalBounds.Top; Width = normalBounds.Width; Height = normalBounds.Height; }
                else { Width = 1180; Height = 800; Left = area.Left + 40; Top = area.Top + 40; }
            }
        } finally { changingWidgetBounds = false; }
    }

    void SaveWidgetBounds()
    {
        if (!desktopWidget || changingWidgetBounds || !IsLoaded) return;
        widgetPositionSave.Stop(); widgetPositionSave.Start();
    }

    void PersistWidgetBounds()
    {
        if (!desktopWidget || changingWidgetBounds || !IsLoaded || !double.IsFinite(Left) || !double.IsFinite(Top)) return;
        database.SetSetting("widget-left", Left.ToString(CultureInfo.InvariantCulture));
        database.SetSetting("widget-top", Top.ToString(CultureInfo.InvariantCulture));
    }

    void ScrollWidgetNow()
    {
        if (!desktopWidget) return;
        calendarScroll.ScrollToVerticalOffset(day == DateTime.Today ? Math.Max(0, Y(DateTime.Now.Hour * 60 + DateTime.Now.Minute) - 24) : 0);
    }

    void BuildWidgetWindow()
    {
        Root.RowDefinitions.Add(new() { Height = GridLength.Auto }); Root.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        var header = new StackPanel();
        var nav = new DockPanel { Background = System.Windows.Media.Brushes.Transparent, LastChildFill = true };
        var full = Button("↗", () => SetDesktopWidget(false), true); full.ToolTip = "Відкрити повне вікно";
        Button? tools = null; tools = Button("⋯", () => ShowToolsMenu(tools!)); tools.ToolTip = "Меню віджета";
        DockPanel.SetDock(tools, Dock.Right); nav.Children.Add(tools); DockPanel.SetDock(full, Dock.Right); nav.Children.Add(full);
        var previous = Button("‹", () => datePicker.SelectedDate = day.AddDays(-1)); DockPanel.SetDock(previous, Dock.Left); nav.Children.Add(previous);
        var next = Button("›", () => datePicker.SelectedDate = day.AddDays(1)); DockPanel.SetDock(next, Dock.Right); nav.Children.Add(next);
        datePicker.Width = 126; datePicker.HorizontalAlignment = HorizontalAlignment.Center; nav.Children.Add(datePicker); header.Children.Add(nav);
        var actions = new WrapPanel { Margin = new(0, 6, 0, 0) };
        actions.Children.Add(Button("＋ Задача", () => NewItem(false))); actions.Children.Add(Button("＋ Нарада", () => NewItem(true)));
        actions.Children.Add(Button("Зараз", () => { datePicker.SelectedDate = DateTime.Today; ScrollWidgetNow(); }));
        Button? appearance = null; appearance = Button("☰", () => ShowAppearanceMenu(appearance!)); appearance.ToolTip = "Прозорість"; actions.Children.Add(appearance);
        header.Children.Add(actions);
        var drag = Card(header, new(8)); drag.PreviewMouseLeftButtonDown += (_, e) => {
            DependencyObject? hit = e.OriginalSource as DependencyObject;
            while (hit != null && hit != drag) { if (hit is System.Windows.Controls.Primitives.ButtonBase or TextBox or DatePicker) return; hit = hit is Visual ? VisualTreeHelper.GetParent(hit) : LogicalTreeHelper.GetParent(hit); }
            if (e.ButtonState == MouseButtonState.Pressed) { DragMove(); e.Handled = true; }
        }; Root.Children.Add(drag);
        var calendar = new Grid(); calendar.RowDefinitions.Add(new() { Height = GridLength.Auto }); calendar.RowDefinitions.Add(new() { Height = GridLength.Auto }); calendar.RowDefinitions.Add(new()); calendar.RowDefinitions.Add(new() { Height = GridLength.Auto });
        summary.Foreground = Ink; summary.FontSize = 12; calendar.Children.Add(summary);
        widgetFocus.Foreground = Ink; Grid.SetRow(widgetFocus, 1); calendar.Children.Add(widgetFocus);
        Grid.SetRow(calendarScroll, 2); calendar.Children.Add(calendarScroll);
        var foot = new StackPanel(); warning.Foreground = Muted; warning.FontSize = 11; warning.MaxHeight = 72; warning.ClipToBounds = true; foot.Children.Add(warning);
        var widgetStatus = Text("", 11); widgetStatus.SetBinding(TextBlock.TextProperty, new Binding(nameof(TextBlock.Text)) { Source = status }); foot.Children.Add(widgetStatus);
        Grid.SetRow(foot, 3); calendar.Children.Add(foot);
        var card = Card(calendar, new(10)); card.Margin = new(0, 10, 0, 0); Grid.SetRow(card, 1); Root.Children.Add(card);
    }
}
