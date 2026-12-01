using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace DailyPlanner;

public partial class MainWindow
{
    bool EditItem(WorkItem item)
    {
        var window = new Window {
            Owner = this, Title = item.Meeting ? "Нарада" : "Редагування задачі",
            Width = 520, MinWidth = 460, MinHeight = 360, MaxHeight = Math.Max(460, SystemParameters.WorkArea.Height - 60),
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Foreground = Ink,
            FontFamily = FontFamily, FontSize = 14, Language = Language
        };
        var fields = new Style(typeof(TextBox), (Style)FindResource(typeof(TextBox)));
        fields.Setters.Add(new Setter(Control.BackgroundProperty, Brush(dark ? "#29332F" : "#F6F7F3")));
        fields.Setters.Add(new Setter(Control.BorderBrushProperty, Brush(dark ? "#46594E" : "#B7C5B9")));
        fields.Setters.Add(new Setter(Control.ForegroundProperty, Ink));
        fields.Setters.Add(new Setter(TextBox.CaretBrushProperty, Brush(dark ? "#E7D6E0" : "#52785D")));
        fields.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 4, 12, 4)));
        window.Resources.Add(typeof(TextBox), fields);
        TextBlock Caption(string value, double size = 12) { var text = Text(value, size); text.Effect = null; return text; }
        StackPanel Label(string value, UIElement field) {
            var section = new StackPanel { Margin = new(0, 0, 0, 12) };
            var label = Caption(value); label.Foreground = Muted; label.Margin = new(0, 0, 0, 6);
            section.Children.Add(label); section.Children.Add(field); return section;
        }
        TextBox Input(string name, string value) => new() { Name = name, Text = value, MinHeight = 40 };
        var layout = new Grid(); layout.RowDefinitions.Add(new() { Height = GridLength.Auto }); layout.RowDefinitions.Add(new()); layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var header = new DockPanel { Margin = new(24, 18, 20, 10), LastChildFill = true, Background = Brushes.Transparent };
        var close = Button("×", () => window.DialogResult = false); close.ToolTip = "Закрити без збереження";
        close.Width = 34; close.MinWidth = 34; close.Height = 34; close.Padding = new(0);
        close.Background = Brush(dark ? "#303C35" : "#E5ECE3"); close.Foreground = Ink;
        DockPanel.SetDock(close, Dock.Right); header.Children.Add(close);
        var heading = Caption(item.Meeting ? "Нарада" : item.Title.Length == 0 ? "Нова задача" : "Редагувати задачу", 22);
        heading.FontWeight = FontWeights.SemiBold; header.Children.Add(heading);
        header.PreviewMouseLeftButtonDown += (_, e) => {
            DependencyObject? source = e.OriginalSource as DependencyObject;
            while (source != null && source != header) {
                if (source is ButtonBase) return;
                source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
            }
            if (e.ButtonState == MouseButtonState.Pressed) { window.DragMove(); e.Handled = true; }
        };
        layout.Children.Add(header);
        var body = new StackPanel { Margin = new(24, 8, 24, 12) };
        var title = Input("ItemTitle", item.Title); title.FontSize = 19; title.MinHeight = 66; title.MaxHeight = 110; title.TextWrapping = TextWrapping.Wrap;
        System.Windows.Automation.AutomationProperties.SetName(title, "Назва задачі");
        var titleBox = new Grid { Margin = new(0, 0, 0, 18) }; titleBox.Children.Add(title);
        var placeholder = Caption("Що потрібно зробити?", 18); placeholder.Foreground = Muted; placeholder.Margin = new(13, 12, 13, 12); placeholder.IsHitTestVisible = false;
        placeholder.Visibility = title.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        title.TextChanged += (_, _) => placeholder.Visibility = title.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        titleBox.Children.Add(placeholder); body.Children.Add(titleBox);
        var duration = Input("ItemDuration", item.Duration.ToString()); duration.FontSize = 16;
        string priority = item.Priority; bool manualPriority = false;
        var priorityButtons = new List<Button>();
        void SelectPriority(string value) {
            priority = value;
            foreach (var button in priorityButtons) {
                bool selected = button.Content?.ToString() == value;
                button.Background = Brush(selected ? value == "Високий" ? "#E7D6E0" : "#7FA88A" : dark ? "#29332F" : "#E8EDE7");
                button.Foreground = selected ? Brush("#253229") : Ink;
                button.BorderBrush = selected ? Brush("#7FA88A") : Brush(dark ? "#46594E" : "#B7C5B9");
                System.Windows.Automation.AutomationProperties.SetItemStatus(button, selected ? "Обраний пріоритет" : "");
            }
        }
        var priorities = new Grid();
        foreach (var value in new[] { "Високий", "Середній", "Низький" }) {
            priorities.ColumnDefinitions.Add(new());
            var button = Button(value, () => { manualPriority = true; SelectPriority(value); });
            button.MinWidth = 0; button.MinHeight = 40; button.Padding = new(4, 6, 4, 6); button.Margin = new(2, 0, 2, 0); button.FontSize = 12;
            Grid.SetColumn(button, priorityButtons.Count); priorities.Children.Add(button); priorityButtons.Add(button);
        }
        SelectPriority(priority);
        if (!item.Meeting) {
            var parameters = new Grid(); parameters.ColumnDefinitions.Add(new() { Width = new(100) }); parameters.ColumnDefinitions.Add(new() { Width = new(16) }); parameters.ColumnDefinitions.Add(new());
            parameters.Children.Add(Label("Тривалість, хв", duration)); var right = Label("Пріоритет", priorities); Grid.SetColumn(right, 2); parameters.Children.Add(right); body.Children.Add(parameters);
        }
        bool suggested = false;
        void Suggest() {
            if (!suggested && item.Title.Length == 0 && !item.Meeting && !string.IsNullOrWhiteSpace(title.Text)) {
                suggested = true;
                if (!duration.IsReadOnly && duration.Text == item.Duration.ToString()) duration.Text = PlannerEngine.Estimate(title.Text).ToString();
                if (!manualPriority) SelectPriority(PlannerEngine.Priority(title.Text));
            }
        }
        title.LostKeyboardFocus += (_, _) => Suggest();
        var from = Input("ItemFrom", item.From); var to = Input("ItemTo", item.To);
        from.ToolTip = "Наприклад, 10:00"; to.ToolTip = "Наприклад, 10:30";
        var timeFields = new Grid(); timeFields.ColumnDefinitions.Add(new()); timeFields.ColumnDefinitions.Add(new() { Width = new(16) }); timeFields.ColumnDefinitions.Add(new());
        timeFields.Children.Add(Label("Початок", from)); var end = Label("Завершення", to); Grid.SetColumn(end, 2); timeFields.Children.Add(end);
        var fixedTime = new CheckBox { Name = "FixedTime", Content = "Обрати точний час", Foreground = Ink, IsChecked = item.Meeting || item.From.Length > 0 || item.To.Length > 0, Margin = new(0, 2, 0, 14) };
        bool changingTimeMode = false;
        void TimeMode() {
            bool exact = item.Meeting || fixedTime.IsChecked == true;
            timeFields.Visibility = exact ? Visibility.Visible : Visibility.Collapsed;
            duration.IsReadOnly = exact; duration.Opacity = exact ? .65 : 1;
        }
        fixedTime.Click += (_, _) => {
            if (fixedTime.IsChecked != true) { changingTimeMode = true; from.Clear(); to.Clear(); changingTimeMode = false; }
            TimeMode();
        };
        void TimesChanged(object sender, TextChangedEventArgs e) {
            if (changingTimeMode) return;
            if (from.Text.Length > 0 || to.Text.Length > 0) fixedTime.IsChecked = true;
            if (PlannerEngine.Minutes(from.Text) is int a && PlannerEngine.Minutes(to.Text) is int b && b > a) duration.Text = (b - a).ToString();
            TimeMode();
        }
        from.TextChanged += TimesChanged; to.TextChanged += TimesChanged;
        if (!item.Meeting) body.Children.Add(fixedTime); body.Children.Add(timeFields); TimeMode();
        var project = Input("ItemProject", item.Project);
        var notes = Input("ItemNotes", item.Notes); notes.AcceptsReturn = true; notes.TextWrapping = TextWrapping.Wrap; notes.MinHeight = 90; notes.MaxHeight = 160; notes.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        var details = new StackPanel { Margin = new(12, 12, 12, 0) }; details.Children.Add(Label("Проєкт", project)); details.Children.Add(Label("Нотатки", notes));
        Expander Section(string label, UIElement content, bool expanded) => new() { Header = label, Content = content, IsExpanded = expanded, Style = (Style)FindResource("EditorSection"), Margin = new(0, 6, 0, 6), Foreground = Ink, Background = Brush(dark ? "#202D26" : "#EDF2EB"), BorderBrush = Brush(dark ? "#3D5143" : "#BDCCBF") };
        body.Children.Add(Section("Проєкт і нотатки", details, item.Project.Length > 0 || item.Notes.Length > 0));
        var checklist = item.Checklist.Select(x => new ChecklistItem { Title = x.Title, Done = x.Done }).ToList();
        if (!item.Meeting) { var steps = ChecklistEditor(checklist, false); steps.Margin = new(12, 8, 12, 12); body.Children.Add(Section("Кроки задачі", steps, checklist.Count > 0)); }
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; Grid.SetRow(scroll, 1); layout.Children.Add(scroll);
        var error = Caption(""); error.Foreground = Brush(dark ? "#E7D6E0" : "#8D425B"); error.Visibility = Visibility.Collapsed; error.Margin = new(0, 0, 0, 10);
        void Fail(string value) { error.Text = value; error.Visibility = Visibility.Visible; }
        void Save() {
            Suggest();
            int minutes = item.Duration;
            if (string.IsNullOrWhiteSpace(title.Text)) { Fail("Додайте назву задачі."); title.Focus(); return; }
            bool exact = item.Meeting || fixedTime.IsChecked == true;
            if (exact) {
                if (PlannerEngine.Minutes(from.Text) is not int a || PlannerEngine.Minutes(to.Text) is not int b || b <= a) { Fail("Вкажіть початок і завершення, наприклад 10:00–10:30."); return; }
                minutes = b - a;
            } else if (!int.TryParse(duration.Text, out minutes) || minutes <= 0 || minutes > 1440) { Fail("Тривалість має бути від 1 до 1440 хв."); duration.Focus(); return; }
            item.Title = title.Text.Trim(); item.Duration = minutes; item.Priority = priority; item.Project = project.Text.Trim(); item.Notes = notes.Text.Trim();
            item.From = exact ? from.Text.Trim() : ""; item.To = exact ? to.Text.Trim() : ""; item.Pinned = null;
            item.Checklist = checklist.Where(x => !string.IsNullOrWhiteSpace(x.Title)).ToList(); window.DialogResult = true;
        }
        var footer = new StackPanel { Margin = new(24, 12, 24, 22) }; footer.Children.Add(error);
        var actions = new Grid(); actions.ColumnDefinitions.Add(new()); actions.ColumnDefinitions.Add(new() { Width = new(12) }); actions.ColumnDefinitions.Add(new());
        var cancel = Button("Скасувати", () => window.DialogResult = false); cancel.IsCancel = true; cancel.Background = Brush(dark ? "#303C35" : "#E5ECE3"); cancel.Foreground = Ink; cancel.Margin = new(0); actions.Children.Add(cancel);
        var save = Button("Зберегти", Save, true); save.IsDefault = true; save.Margin = new(0); save.ToolTip = "Ctrl+Enter"; Grid.SetColumn(save, 2); actions.Children.Add(save);
        footer.Children.Add(actions); Grid.SetRow(footer, 2); layout.Children.Add(footer);
        window.Content = new Border { CornerRadius = new(18), Background = Brush(dark ? "#F21D2721" : "#F5F3F6EF"), BorderBrush = Brush(dark ? "#668EB09A" : "#B5CBB7"), BorderThickness = new(1), Child = layout };
        window.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { Save(); e.Handled = true; } };
        window.Loaded += (_, _) => { title.Focus(); title.CaretIndex = title.Text.Length; };
        editing = true; try { return window.ShowDialog() == true; } finally { editing = false; }
    }
}
