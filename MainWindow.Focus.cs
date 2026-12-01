using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DailyPlanner;

public partial class MainWindow
{
    readonly FocusClock focus = new();
    readonly DispatcherTimer focusPulse = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly StackPanel focusPanel = new() { Margin = new(0, 0, 0, 14) };
    readonly TextBlock focusTime = new() { FontSize = 22, FontWeight = FontWeights.SemiBold };
    int focusTicks;

    void InitializeFocus()
    {
        focusPulse.Tick += (_, _) => {
            RefreshFocusTime();
            if (++focusTicks % 15 == 0) CheckpointFocus();
        };
    }

    void StartFocus(WorkItem item)
    {
        if (item.Done || item.Meeting || day != DateTime.Today)
        { status.Text = "Таймер доступний для активних задач сьогодні."; return; }
        if (focus.ItemId == item.Id) { StopFocus(); return; }
        StopFocus(); focus.Start(item.Id); focusTicks = 0; focusPulse.Start();
        BuildFocusPanel(); DrawCalendar();
    }

    void CheckpointFocus()
    {
        if (focus.ItemId == null) return;
        var item = plan.Items.FirstOrDefault(x => x.Id == focus.ItemId);
        if (item == null) { focus.Stop(); focusPulse.Stop(); BuildFocusPanel(); return; }
        item.TrackedSeconds += focus.Checkpoint().TotalSeconds;
        // Clock checkpoints update storage without filling undo history every 15 seconds.
        try { database.SaveDay(day, plan, recordHistory: false); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        { status.Text = "Не збережено відлік часу: " + e.Message; }
    }

    void StopFocus()
    {
        if (focus.ItemId == null) return;
        var item = plan.Items.FirstOrDefault(x => x.Id == focus.ItemId);
        if (item != null) item.TrackedSeconds += focus.Stop().TotalSeconds; else focus.Stop();
        focusPulse.Stop(); Persist(); BuildFocusPanel(); DrawCalendar();
    }

    void BuildFocusPanel()
    {
        if (focusTime.Parent is Panel previous) previous.Children.Remove(focusTime);
        focusPanel.Children.Clear();
        widgetFocus.Visibility = Visibility.Collapsed;
        var item = plan.Items.FirstOrDefault(x => x.Id == focus.ItemId);
        if (item == null) return;
        var body = new StackPanel(); body.Children.Add(Text("Зараз у роботі", 12)); body.Children.Add(Text(item.Title, 16));
        focusTime.Foreground = Ink; body.Children.Add(focusTime);
        var buttons = new WrapPanel(); buttons.Children.Add(Button("Ⅱ Пауза", StopFocus));
        buttons.Children.Add(Button("✓ Завершити", () => {
            var block = schedule.Blocks.FirstOrDefault(x => x.Item.Id == item.Id) ?? new TimeBlock(item, 0, item.Duration);
            Finish(item, block);
        }, true)); body.Children.Add(buttons); focusPanel.Children.Add(Card(body, new(12))); RefreshFocusTime();
    }

    void RefreshFocusTime()
    {
        var item = plan.Items.FirstOrDefault(x => x.Id == focus.ItemId);
        if (item == null) return;
        var elapsed = TimeSpan.FromSeconds(item.TrackedSeconds) + focus.Elapsed;
        focusTime.Text = $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        widgetFocus.Text = $"▶ {focusTime.Text} · {item.Title}"; widgetFocus.Visibility = Visibility.Visible;
    }
}
