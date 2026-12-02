using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using DownloadManager.Core;

namespace DownloadManager.UI;

public partial class SchedulerWindow : Window
{
    private readonly CheckBox[] _dayBoxes;   // indexed by (int)DayOfWeek, Sunday = 0

    public SchedulerWindow()
    {
        InitializeComponent();
        _dayBoxes = [DaySun, DayMon, DayTue, DayWed, DayThu, DayFri, DaySat];
        RefreshQueues(QueueInfo.MainName);
    }

    private QueueInfo? Selected => QueueBox.SelectedItem as QueueInfo;

    private void RefreshQueues(string select)
    {
        QueueBox.ItemsSource = null;
        QueueBox.ItemsSource = App.Manager.Queues;
        QueueBox.DisplayMemberPath = nameof(QueueInfo.Name);
        QueueBox.SelectedItem = App.Manager.Queues.FirstOrDefault(q =>
            string.Equals(q.Name, select, StringComparison.OrdinalIgnoreCase)) ?? App.Manager.Queues.FirstOrDefault();
    }

    private void QueueBox_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Selected is not { } q) return;
        MaxBox.Text = q.MaxConcurrent.ToString(CultureInfo.InvariantCulture);
        ScheduleCheck.IsChecked = q.ScheduleEnabled;
        StartBox.Text = q.StartTime.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        StopBox.Text = q.StopTime.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        for (var i = 0; i < 7; i++) _dayBoxes[i].IsChecked = q.RunsOn((DayOfWeek)i);
        StateText.Text = q.IsRunning ? "State: running" : "State: paused";
        ErrorText.Text = "";
    }

    private async void NewQueue_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var queue = await App.Manager.CreateQueueAsync(NewQueueBox.Text);
            NewQueueBox.Clear();
            RefreshQueues(queue.Name);
        }
        catch (Exception ex) { ErrorText.Text = ex.Message; }
    }

    private async void DeleteQueue_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } q) return;
        var answer = MessageBox.Show(this, $"Delete queue \"{q.Name}\"? Its downloads move to the Main queue.",
            "Delete queue", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;
        try
        {
            await App.Manager.DeleteQueueAsync(q.Name);
            RefreshQueues(QueueInfo.MainName);
        }
        catch (Exception ex) { ErrorText.Text = ex.Message; }
    }

    private async void StartQueue_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } q) return;
        try { await App.Manager.StartQueueAsync(q.Name); StateText.Text = "State: running"; }
        catch (Exception ex) { ErrorText.Text = ex.Message; }
    }

    private async void StopQueue_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } q) return;
        try { await App.Manager.StopQueueAsync(q.Name); StateText.Text = "State: paused"; }
        catch (Exception ex) { ErrorText.Text = ex.Message; }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } q) return;

        if (!int.TryParse(MaxBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var max) || max is < 1 or > 10)
        { ErrorText.Text = "Simultaneous downloads must be a whole number from 1 to 10."; return; }
        if (!TimeSpan.TryParseExact(StartBox.Text.Trim(), @"h\:mm", CultureInfo.InvariantCulture, out var start) &&
            !TimeSpan.TryParseExact(StartBox.Text.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out start))
        { ErrorText.Text = "Start time must look like 02:30."; return; }
        if (!TimeSpan.TryParseExact(StopBox.Text.Trim(), @"h\:mm", CultureInfo.InvariantCulture, out var stop) &&
            !TimeSpan.TryParseExact(StopBox.Text.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out stop))
        { ErrorText.Text = "Stop time must look like 06:00."; return; }

        var days = 0;
        for (var i = 0; i < 7; i++) if (_dayBoxes[i].IsChecked == true) days |= 1 << i;
        if (ScheduleCheck.IsChecked == true && days == 0)
        { ErrorText.Text = "Pick at least one day."; return; }
        if (ScheduleCheck.IsChecked == true && start == stop)
        { ErrorText.Text = "Start and stop times must differ."; return; }

        try
        {
            q.MaxConcurrent = max;
            q.ScheduleEnabled = ScheduleCheck.IsChecked == true;
            q.StartTime = start;
            q.StopTime = stop;
            q.Days = days;
            await App.Manager.UpdateQueueAsync(q);
            ErrorText.Text = "";
            StateText.Text = "Saved. " + (q.IsRunning ? "State: running" : "State: paused");
        }
        catch (Exception ex) { ErrorText.Text = ex.Message; }
    }
}
