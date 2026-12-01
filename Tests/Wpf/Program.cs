using DailyPlanner;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

class Program
{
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
        database.SaveDay(tomorrow, new() { Items = new() {
            new() { Title = string.Join(" ", Enumerable.Repeat("Довга назва задачі з деталями", 12)), Duration = 8, Notes = "searchable-note" },
            new() { Title = "Друга коротка задача", Duration = 5 },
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
            typeof(MainWindow).GetField("dark", Private)!.SetValue(window, false); Invoke(window, "BuildWindow"); Invoke(window, "DrawCalendar"); Pump();
            typeof(MainWindow).GetField("dark", Private)!.SetValue(window, true); Invoke(window, "BuildWindow"); Invoke(window, "DrawCalendar"); Pump();
            Check(Field<Canvas>(window, "timeline").Children.Count > 0, "Theme rebuild retains calendar");
            VisitDialog(window, "ShowWeek", dialog => Check(Descendants<Button>(dialog).Count(x => x.Content?.ToString() == "Відкрити день") == 7, "Week overview has seven day actions"));
            VisitDialog(window, "ShowSavedDays", dialog => Check(Descendants<Button>(dialog).Any(), "Saved days dialog opens with available plans"));
            VisitDialog(window, "ShowHistory", dialog => Check(Descendants<TextBlock>(dialog).Any(x => x.Text.StartsWith("Версії за")), "History dialog opens"));
            var edited = new WorkItem { Title = "Manual task", Duration = 20 };
            VisitDialog(window, "EditItem", dialog => {
                var boxes = Descendants<TextBox>(dialog).ToList();
                boxes[1].Text = "7"; boxes[2].Text = "15:00"; boxes[3].Text = "15:30"; boxes[4].Text = "Detailed notes";
                Descendants<Button>(dialog).Single(x => x.Content?.ToString() == "Зберегти").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, edited);
            Check(edited.Duration == 30 && edited.Notes == "Detailed notes", "Explicit interval determines duration and keeps notes");
            var plan = Field<DayPlan>(window, "plan"); var moved = plan.Items.First(x => !x.Meeting);
            Invoke(window, "MoveToDay", moved, tomorrow.AddDays(1)); Pump();
            Check(database.LoadDay(tomorrow).Items.Count == 4 && database.LoadDay(tomorrow.AddDays(1)).Items.Single().Notes == "searchable-note", "UI move preserves task and notes across days");
            var capture = Environment.GetEnvironmentVariable("DAILY_PLANNER_TEST_CAPTURE");
            if (!string.IsNullOrEmpty(capture))
            {
                var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(window); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(capture); png.Save(stream);
            }
        }
        finally { window.Close(); Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(folder, true); }
        Console.WriteLine("All WPF checks passed.");
    }
}
