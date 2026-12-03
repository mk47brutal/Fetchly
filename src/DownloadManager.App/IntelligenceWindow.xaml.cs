using System;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using DownloadManager.Core;

namespace DownloadManager.UI;

public partial class IntelligenceWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    public IntelligenceWindow()
    {
        InitializeComponent();
        Refresh();
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    private void Refresh()
    {
        var items = App.Manager.Items.ToList();
        var active = items.Where(i => i.Status == DownloadStatus.Downloading).ToList();
        var queued = items.Count(i => i.Status == DownloadStatus.Queued);
        var speed = active.Sum(i => Math.Max(0, i.BytesPerSecond));
        var ranged = active.Count(i => i.AcceptsRanges);
        var health = active.Count == 0 ? "Ready" : ranged == active.Count ? "Excellent" : ranged > 0 ? "Mixed" : "Limited";

        ActiveText.Text = active.Count.ToString();
        SpeedText.Text = FormatSpeed(speed);
        QueuedText.Text = queued.ToString();
        HealthText.Text = health;

        InsightText.Text = active.Count == 0
            ? "Vexrin is ready. Add a URL or drop a file link to start."
            : ranged == active.Count
                ? "Multi-connection transfers are available for every active download."
                : "Some active servers limit range requests; Vexrin is using the compatible transfer mode.";

        DetailsText.Text = $"Active: {active.Count}    Queued: {queued}    Failed: {items.Count(i => i.Status == DownloadStatus.Failed)}    Range-capable: {ranged}    Total history: {items.Count}";
    }

    private static string FormatSpeed(double bytesPerSecond)
    {
        if (bytesPerSecond < 1024) return $"{bytesPerSecond} B/s";
        if (bytesPerSecond < 1024 * 1024) return $"{bytesPerSecond / 1024d:0.0} KB/s";
        return $"{bytesPerSecond / 1024d / 1024d:0.0} MB/s";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}