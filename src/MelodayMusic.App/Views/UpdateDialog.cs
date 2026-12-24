using System.ComponentModel;
using MelodayMusic.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace MelodayMusic.Views;

/// <summary>What's in the new version, with its download and install. The download carries on when this is closed.</summary>
public static class UpdateDialog
{
    public static async Task ShowAsync()
    {
        var updates = App.Services.GetRequiredService<UpdateService>();
        if (!updates.HasUpdate || updates.Release is not { } release) return;

        var dialog = Dialogs.Create($"Meloday Music {release.Version}");
        var status = Dialogs.Note(string.Empty);
        AutomationProperties.SetLiveSetting(status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        var progress = new ProgressBar { Minimum = 0, Maximum = 100 };
        AutomationProperties.SetName(progress, "Download");
        dialog.Content = new StackPanel
        {
            Width = Dialogs.ContentWidth(480),
            Spacing = UiScale.Size(16),
            Children =
            {
                new ScrollViewer
                {
                    Content = Dialogs.Text(release.Notes.Length > 0 ? release.Notes : "This version has fixes and improvements."),
                    MaxHeight = Dialogs.ContentHeight(340),
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                },
                progress,
                status,
            },
        };

        void Show()
        {
            var ready = updates.Stage == UpdateStage.Ready;
            dialog.PrimaryButtonText = ready ? "Install and Reopen" : "Download";
            dialog.IsPrimaryButtonEnabled = !updates.IsDownloading;
            dialog.CloseButtonText = updates.IsDownloading ? "Hide" : "Later";
            progress.Visibility = updates.IsDownloading ? Visibility.Visible : Visibility.Collapsed;
            progress.Value = updates.Percent;
            status.Text = ready ? "Meloday closes to install it, then opens again. It takes about a minute."
                : updates.IsDownloading ? $"{updates.Percent}%"
                : updates.Problem ?? $"{Helpers.Format.Bytes(release.Size)} to download.";
        }
        void OnChanged(object? sender, PropertyChangedEventArgs e) => Show();
        Show();

        dialog.PrimaryButtonClick += (sender, e) =>
        {
            if (updates.Stage == UpdateStage.Ready) return;
            e.Cancel = true;
            _ = updates.DownloadAsync();
        };
        updates.PropertyChanged += OnChanged;
        try
        {
            // The window can't close under an open dialog, so the install waits for this one to go.
            if (await dialog.ShowAsync() == ContentDialogResult.Primary) await updates.InstallAsync();
        }
        finally { updates.PropertyChanged -= OnChanged; }
    }
}
