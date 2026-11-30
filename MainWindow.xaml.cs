using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DailyPlanner;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private readonly PlannerDatabase _database;
    private PlannerEntry? _selectedEntry;
    private string _statusText = "Готово до планування.";

    public ObservableCollection<PlannerEntry> Entries { get; } = new();

    public PlannerEntry? SelectedEntry
    {
        get => _selectedEntry;
        set { _selectedEntry = value; OnPropertyChanged(); }
    }

    public string StatusText
    {
        get => _statusText;
        set { _statusText = value; OnPropertyChanged(); }
    }

    public string EntryCountLabel => $"{Entries.Count} справ(и)";
    public string SelectedDayLabel => $"Розклад на {SelectedDate:dd.MM.yyyy}";
    private DateTime SelectedDate => PlanDatePicker.SelectedDate ?? DateTime.Today;

    public MainWindow()
    {
        _database = new PlannerDatabase();
        InitializeComponent();
        DataContext = this;
        PlanDatePicker.SelectedDate = DateTime.Today;
        Reload();
    }

    private void Reload()
    {
        Entries.Clear();
        foreach (var item in _database.GetEntries(DateOnly.FromDateTime(SelectedDate))) Entries.Add(item);
        SelectedEntry = null;
        OnPropertyChanged(nameof(EntryCountLabel));
        OnPropertyChanged(nameof(SelectedDayLabel));
        StatusText = Entries.Count == 0 ? "На цю дату ще немає справ." : "План збережено локально.";
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var title = TitleTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(title)) { StatusText = "Напиши назву справи."; TitleTextBox.Focus(); return; }
        if (!TimeOnly.TryParse(StartTextBox.Text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) || !TimeOnly.TryParse(EndTextBox.Text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) || end <= start)
        {
            StatusText = "Вкажи час у форматі 09:00–09:30.";
            return;
        }
        var priority = (PriorityComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Середній";
        _database.Add(DateOnly.FromDateTime(SelectedDate), title, start.ToString("HH:mm"), end.ToString("HH:mm"), priority);
        TitleTextBox.Clear();
        Reload();
        StatusText = "Справу додано до плану.";
    }

    private void Complete_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedEntry is null) { StatusText = "Спочатку вибери справу у календарі."; return; }
        _database.Complete(SelectedEntry.Id);
        Reload();
        StatusText = "Справу позначено виконаною.";
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedEntry is null) { StatusText = "Спочатку вибери справу у календарі."; return; }
        _database.Delete(SelectedEntry.Id);
        Reload();
        StatusText = "Справу видалено з цього дня.";
    }

    private void PlanDatePicker_SelectedDateChanged(object sender, SelectionChangedEventArgs e) { if (IsLoaded) Reload(); }
    private void PreviousDay_Click(object sender, RoutedEventArgs e) => PlanDatePicker.SelectedDate = SelectedDate.AddDays(-1);
    private void NextDay_Click(object sender, RoutedEventArgs e) => PlanDatePicker.SelectedDate = SelectedDate.AddDays(1);
    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
