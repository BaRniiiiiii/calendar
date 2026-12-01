using DailyPlanner;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

class Program
{
    [DllImport("user32.dll")] static extern nint GetWindow(nint window, uint command);
    static bool Below(nint window, nint other) {
        for (int i = 0; i < 10000 && other != 0; i++, other = GetWindow(other, 2)) if (other == window) return true;
        return false;
    }
    static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static void Check(bool ok, string title) { if (!ok) throw new Exception(title); Console.WriteLine("PASS " + title); }
    static T Field<T>(object obj, string name) => (T)obj.GetType().GetField(name, Private)!.GetValue(obj)!;
    static void Invoke(object obj, string name, params object[] arguments) => obj.GetType().GetMethod(name, Private)!.Invoke(obj, arguments);
    static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }
    static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
    static void VisitDialog(MainWindow owner, string method, Action<Window> inspect, params object[] arguments)
    {
        Exception? failure = null;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => {
            var dialog = Application.Current.Windows.OfType<Window>().Single(x => x != owner && x.Owner == owner);
            try { inspect(dialog); } catch (Exception e) { failure = e; }
            finally { if (dialog.IsVisible) dialog.Close(); }
        }));
        Invoke(owner, method, arguments);
        if (failure != null) throw failure;
    }
    [STAThread]
    static void Main()
    {
        var folder = Path.Combine(Path.GetTempPath(), "DailyPlanner-WPF-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("DAILY_PLANNER_DATA_DIR", folder);
        var database = new PlannerDatabase(folder); var tomorrow = DateTime.Today.AddDays(1);
        database.SetSetting("desktop-widget", "false");
        database.SaveDay(tomorrow, new() { Items = new() {
            new() { Title = string.Join(" ", Enumerable.Repeat("Довга назва задачі з деталями", 12)), Duration = 8, Notes = "searchable-note", Project = "Звітність", Checklist = new() { new() { Title = "Зібрати дані", Done = true }, new() { Title = "Перевірити" } } },
            new() { Title = "Друга коротка задача", Duration = 5, Project = "Команда" },
            new() { Title = "Зустріч 1", Meeting = true, From = "11:00", To = "12:00" },
            new() { Title = "Зустріч 2", Meeting = true, From = "11:30", To = "12:30" },
            new() { Title = "Зустріч 3", Meeting = true, From = "12:00", To = "13:00" }
        } });
        var app = new App(); app.InitializeComponent();
        var window = new MainWindow { Left = -5000, Top = -5000, ShowInTaskbar = false };
        try
        {
            window.Show(); Pump();
            Field<DatePicker>(window, "datePicker").SelectedDate = tomorrow; Pump();
            foreach (double width in new[] { 940d, 1180d, 1600d })
            {
                window.Width = width; Pump(); Invoke(window, "DrawCalendar"); Pump();
                var canvas = Field<Canvas>(window, "timeline");
                var cards = canvas.Children.OfType<Border>().Where(x => x.Child != null).ToList();
                Check(cards.Count == 5, $"{width}: all calendar cards visible");
                foreach (var card in cards)
                {
                    card.Child.Measure(new Size(card.Width - card.Padding.Left - card.Padding.Right - 2, double.PositiveInfinity));
                    Check(card.Child.DesiredSize.Height <= card.Height - card.Padding.Top - card.Padding.Bottom + 1, $"{width}: content fits card");
                }
                for (int i = 0; i < cards.Count; i++) for (int j = i + 1; j < cards.Count; j++)
                {
                    var a = new Rect(Canvas.GetLeft(cards[i]), Canvas.GetTop(cards[i]), cards[i].Width, cards[i].Height);
                    var b = new Rect(Canvas.GetLeft(cards[j]), Canvas.GetTop(cards[j]), cards[j].Width, cards[j].Height);
                    Check(!a.IntersectsWith(b), $"{width}: cards {i}/{j} do not overlap");
                }
            }
            window.Width = 1180; Pump();
            var editors = Field<StackPanel>(window, "editors");
            var search = editors.Children.OfType<TextBox>().Single(); search.Text = "searchable-note"; Pump();
            Check(editors.Children.OfType<StackPanel>().Single(x => x.Name == "TaskRows").Children.Count == 1, "Search matches notes without losing input focus");
            search.Text = "";
            var filter = Descendants<ComboBox>(window).Single(x => x.Name == "ProjectFilter"); filter.SelectedItem = "Команда"; Pump();
            Check(editors.Children.OfType<StackPanel>().Single(x => x.Name == "TaskRows").Children.Count == 1, "Project filter shows matching tasks");
            filter.SelectedItem = "Усі проєкти";
            typeof(MainWindow).GetField("dark", Private)!.SetValue(window, false); Invoke(window, "BuildWindow"); Invoke(window, "DrawCalendar"); Pump();
            typeof(MainWindow).GetField("dark", Private)!.SetValue(window, true); Invoke(window, "BuildWindow"); Invoke(window, "DrawCalendar"); Pump();
            Check(Field<Canvas>(window, "timeline").Children.Count > 0, "Theme rebuild retains calendar");
            Invoke(window, "SetDesktopWidget", true); window.Left = -5000; window.Top = -5000; Pump();
            Check(window.IsDesktopWidget && !window.Topmost && !window.ShowInTaskbar && window.Width == 430, "Widget uses compact layout without topmost/taskbar presence");
            var layer = Field<object>(window, "desktopLayer");
            Check((bool)layer.GetType().GetProperty("IsAttached")!.GetValue(layer)!, "Widget belongs to the desktop window group");
            var probe = new Window { Title = "Widget layering test", Left = -5000, Top = -5000, Width = 200, Height = 100, ShowInTaskbar = false };
            probe.Show(); Pump(); window.Activate(); Pump();
            Check(Below(new System.Windows.Interop.WindowInteropHelper(window).Handle, new System.Windows.Interop.WindowInteropHelper(probe).Handle), "Widget stays below a normal window even when activated");
            probe.Close(); Invoke(window, "SetDesktopWidget", false); Pump();
            Check(!window.IsDesktopWidget && window.ShowInTaskbar && window.Width == 1180, "Full planner mode restores size and taskbar access");
            VisitDialog(window, "ShowWeek", dialog => Check(Descendants<Button>(dialog).Count(x => x.Content?.ToString() == "Відкрити день") == 7, "Week overview has seven day actions"));
            VisitDialog(window, "ShowSavedDays", dialog => Check(Descendants<Button>(dialog).Any(), "Saved days dialog opens with available plans"));
            VisitDialog(window, "ShowHistory", dialog => Check(Descendants<TextBlock>(dialog).Any(x => x.Text.StartsWith("Версії за")), "History dialog opens"));
            VisitDialog(window, "EditItem", dialog => {
                Check(dialog.WindowStyle == WindowStyle.None && Descendants<Expander>(dialog).All(x => !x.IsExpanded), "New task editor uses compact custom chrome and collapsed optional fields");
                var editorCapture = Environment.GetEnvironmentVariable("DAILY_PLANNER_EDITOR_CAPTURE");
                if (!string.IsNullOrEmpty(editorCapture)) {
                    dialog.UpdateLayout(); Pump();
                    var bitmap = new RenderTargetBitmap((int)Math.Ceiling(dialog.ActualWidth), (int)Math.Ceiling(dialog.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(dialog); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap)); using var stream = File.Create(editorCapture); png.Save(stream);
                }
            }, new WorkItem());
            var suggestedTask = new WorkItem();
            VisitDialog(window, "EditItem", dialog => {
                Descendants<TextBox>(dialog).Single(x => x.Name == "ItemTitle").Text = "Терміново підготувати звіт";
                Descendants<Button>(dialog).Single(x => x.Content?.ToString() == "Зберегти").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, suggestedTask);
            Check(suggestedTask.Duration == 40 && suggestedTask.Priority == "Високий", "Saving new editor applies suggestions even without leaving title field");
            var edited = new WorkItem { Title = "Manual task", Duration = 20 };
            VisitDialog(window, "EditItem", dialog => {
                Descendants<Expander>(dialog).Single(x => x.Header?.ToString() == "Проєкт і нотатки").IsExpanded = true;
                var exact = Descendants<CheckBox>(dialog).Single(x => x.Name == "FixedTime"); exact.IsChecked = true; exact.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                dialog.UpdateLayout(); Pump();
                var boxes = Descendants<TextBox>(dialog).Where(x => x.Name.Length > 0).ToDictionary(x => x.Name);
                boxes["ItemDuration"].Text = "7"; boxes["ItemFrom"].Text = "15:00"; boxes["ItemTo"].Text = "15:30"; boxes["ItemNotes"].Text = "Detailed notes"; boxes["ItemProject"].Text = "Новий проєкт";
                Descendants<Button>(dialog).Single(x => x.Content?.ToString() == "Зберегти").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, edited);
            Check(edited.Duration == 30 && edited.Notes == "Detailed notes" && edited.Project == "Новий проєкт", "Explicit interval determines duration and keeps notes/project");
            edited.Checklist.Add(new() { Title = "Step", Done = false });
            VisitDialog(window, "ShowChecklist", dialog => {
                Descendants<CheckBox>(dialog).Single().IsChecked = true;
                Descendants<CheckBox>(dialog).Single().RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            }, edited);
            Check(!edited.Checklist[0].Done, "Canceling checklist edits leaves original progress untouched");
            VisitDialog(window, "EditItem", dialog => {
                dialog.SizeToContent = SizeToContent.Manual; dialog.Height = 440; dialog.UpdateLayout();
                var save = Descendants<Button>(dialog).Single(x => x.Content?.ToString() == "Зберегти");
                var origin = save.TranslatePoint(new Point(), dialog);
                Check(origin.Y >= 0 && origin.Y + save.ActualHeight <= dialog.ActualHeight, "Save remains visible in a short task editor");
            }, edited);
            var plan = Field<DayPlan>(window, "plan"); var moved = plan.Items.First(x => !x.Meeting);
            Invoke(window, "MoveToDay", moved, tomorrow.AddDays(1)); Pump();
            Check(database.LoadDay(tomorrow).Items.Count == 4 && database.LoadDay(tomorrow.AddDays(1)).Items.Single().Notes == "searchable-note", "UI move preserves task and notes across days");
            Check(database.LoadDay(tomorrow.AddDays(1)).Items.Single().Checklist.Count(x => x.Done) == 1, "Task move preserves checklist progress");
            var quick = Descendants<TextBox>(window).Single(x => x.Name == "QuickTitle");
            quick.Text = "Терміново написати колегам";
            Descendants<TextBox>(window).Single(x => x.Name == "QuickDuration").Text = "7";
            Descendants<Button>(window).Single(x => x.Content?.ToString() == "＋ Додати").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(database.LoadDay(tomorrow).Items.Any(x => x.Title == "Терміново написати колегам" && x.Duration == 7 && x.Priority == "Високий"), "Quick capture honors manual duration and estimates priority");
            Check(Descendants<TextBox>(window).Single(x => x.Name == "QuickTitle").Text == "", "Successful quick capture clears draft");
            Descendants<TextBox>(window).Single(x => x.Name == "QuickTitle").Text = "Unsent draft";
            Invoke(window, "BuildWindow"); Pump();
            Check(Descendants<TextBox>(window).Single(x => x.Name == "QuickTitle").Text == "Unsent draft", "Theme/layout rebuild preserves unsent quick draft");
            Field<DatePicker>(window, "datePicker").SelectedDate = DateTime.Today; Pump();
            var todayPlan = Field<DayPlan>(window, "plan"); todayPlan.Items.Add(new() { Title = "Focus integration", Duration = 10 });
            Invoke(window, "Replan", false); Invoke(window, "BuildEditors"); Pump();
            var clockDraft = Descendants<TextBox>(window).Single(x => x.Name == "QuickTitle"); clockDraft.Text = "Draft while clock ticks"; clockDraft.Focus();
            typeof(MainWindow).GetField("lastClockMinute", Private)!.SetValue(window, DateTime.MinValue); Invoke(window, "TickClock"); Pump();
            Check(Field<DateTime>(window, "lastClockMinute") != DateTime.MinValue && clockDraft.Text == "Draft while clock ticks", "Clock refresh works while quick input has focus and preserves draft");
            var focusTask = todayPlan.Items.Last(); Invoke(window, "StartFocus", focusTask); Pump();
            Check(Field<FocusClock>(window, "focus").ItemId == focusTask.Id, "Focus starts for today's task");
            Invoke(window, "BuildWindow"); Invoke(window, "DrawCalendar"); Pump();
            Check(Field<StackPanel>(window, "focusPanel").Children.Count == 1, "Active focus survives theme/layout rebuild");
            Field<DatePicker>(window, "datePicker").SelectedDate = tomorrow; Pump();
            Check(Field<FocusClock>(window, "focus").ItemId == null && database.LoadDay(DateTime.Today).Items.Last().TrackedSeconds > 0, "Changing day pauses and saves focus time");
            VisitDialog(window, "ReviewCarryover", dialog => {
                var choice = Descendants<CheckBox>(dialog).Single(); choice.IsChecked = true; choice.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                Descendants<Button>(dialog).Single(x => x.Content?.ToString() == "Перенести обрані").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            Check(database.LoadDay(DateTime.Today).Items.Count == 0 && database.LoadDay(tomorrow).Items.Any(x => x.Id == focusTask.Id && x.TrackedSeconds > 0), "Carryover review atomically moves selected task with tracked progress");
            var capture = Environment.GetEnvironmentVariable("DAILY_PLANNER_TEST_CAPTURE");
            if (!string.IsNullOrEmpty(capture))
            {
                window.UpdateLayout(); Pump();
                var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(window); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(capture); png.Save(stream);
            }
            using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Path.Combine(folder, "planner.db") }.ToString()))
            {
                connection.Open(); using var command = connection.CreateCommand();
                command.CommandText = "UPDATE day_plans SET payload='null' WHERE day=$day"; command.Parameters.AddWithValue("$day", DateTime.Today.ToString("yyyy-MM-dd")); command.ExecuteNonQuery();
            }
            var recovery = new MainWindow { Left = -5000, Top = -5000, ShowInTaskbar = false };
            recovery.Show(); Pump();
            Check(!Field<bool>(recovery, "planLoaded") && Descendants<Button>(recovery).Any(x => x.Content?.ToString()?.StartsWith("Відновити цей день") == true), "Damaged day opens a usable recovery screen");
            recovery.Close();
            bool stillDamaged = false; try { database.LoadDay(DateTime.Today); } catch (InvalidDataException) { stillDamaged = true; }
            Check(stillDamaged, "Closing recovery does not overwrite damaged data with a blank plan");
        }
        finally { window.Close(); Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(folder, true); }
        Console.WriteLine("All WPF checks passed.");
    }
}
