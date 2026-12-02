using System.Windows;
using DownloadManager.Core;

namespace DownloadManager.UI;

public partial class LicenseWindow : Window
{
    public LicenseWindow()
    {
        InitializeComponent();
        RefreshState();
    }

    private void RefreshState()
    {
        var state = App.License.Current;
        StateText.Text = state.IsLicensed
            ? $"Licensed to {state.Customer}. {state.Message}"
            : state.IsTrial
                ? $"{state.Message}. Keep a daily streak to unlock bonus trial days."
                : state.Message;

        if (state.IsTrial)
        {
            StreakText.Text = $"🔥 {state.Streak} day";
            RewardText.Text = state.BonusDays > 0
                ? $"{state.BonusDays} bonus day{(state.BonusDays == 1 ? "" : "s")} earned"
                : state.NextRewardStreak is int next
                    ? $"Next reward at a {next}-day streak"
                    : "Build a daily streak to earn bonus days";
        }
        else
        {
            StreakText.Text = "—";
            RewardText.Text = "Streak rewards apply during the trial.";
        }
    }

    private void Activate_Click(object sender, RoutedEventArgs e)
    {
        if (App.License.TryActivate(KeyBox.Text, out var message))
        {
            MessageBox.Show(this, message, "Fetchly", MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
            return;
        }

        MessageBox.Show(this, message, "Invalid license", MessageBoxButton.OK, MessageBoxImage.Warning);
        RefreshState();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
