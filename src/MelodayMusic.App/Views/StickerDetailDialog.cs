using MelodayMusic.Controls;
using MelodayMusic.Core.Models;
using MelodayMusic.Services;
using MelodayMusic.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MelodayMusic.Views;

// A sticker up close: when you earned it and what you did, or what it takes and how close you've come, and the songs,
// albums or artists that earned it.
internal static class StickerDetailDialog
{
    private const double StickerSize = 220;
    private const int Columns = 4;

    public static async Task ShowAsync(StickerDetails details)
    {
        var resources = Application.Current.Resources;
        var dialog = Dialogs.Create(details.Info.Name);
        dialog.Resources["ContentDialogMaxWidth"] = 720.0;
        dialog.CloseButtonText = "Done";

        var root = new StackPanel { Spacing = 10, Width = 600 };
        var sticker = new Image
        {
            Source = new BitmapImage(new Uri(StickerTile.ImageFor(details.Info.Id, details.Earned))) { DecodePixelWidth = (int)StickerSize, DecodePixelType = DecodePixelType.Logical },
            Width = StickerSize, Height = StickerSize, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(sticker, $"{details.Info.Name} sticker");
        root.Children.Add(sticker);

        TextBlock Text(string text, string style, bool centre = true) => new()
        {
            Text = text, Style = (Style)resources[style], TextWrapping = TextWrapping.WrapWholeWords,
            HorizontalAlignment = centre ? HorizontalAlignment.Center : HorizontalAlignment.Left,
            TextAlignment = centre ? TextAlignment.Center : TextAlignment.Left,
        };

        var record = details.Record;
        if (record?.Unlock is { } unlock)
        {
            root.Children.Add(Text($"Earned {unlock.When}", "MelodayBodyStrongText"));
            root.Children.Add(Text(unlock.Description, "MelodayBodyText"));
            root.Children.Add(Text(details.Info.HowToEarn, "MelodaySecondaryText"));
        }
        else
        {
            root.Children.Add(Text("Not earned yet", "MelodayBodyStrongText"));
            root.Children.Add(Text(details.Info.HowToEarn, "MelodayBodyText"));
            if (record?.Progress is { } progress)
            {
                var bar = new StackPanel { Spacing = 4, Margin = new Thickness(120, 6, 120, 0) };
                if (progress.Fraction is { } fraction) bar.Children.Add(new ProgressBar { Minimum = 0, Maximum = 1, Value = fraction });
                bar.Children.Add(Text(progress.Text, "MelodaySecondaryText"));
                root.Children.Add(bar);
            }
        }

        var player = App.Services.GetRequiredService<PlayerService>();
        var actions = App.Services.GetRequiredService<LibraryActions>();
        var hasEvidence = details.Tracks.Count + details.Albums.Count + details.Artists.Count > 0;
        if (hasEvidence)
        {
            var heading = Text(details.Heading, "MelodayHeadlineText", centre: false);
            heading.Margin = new Thickness(0, 14, 0, 2);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetHeadingLevel(heading, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
            root.Children.Add(heading);
        }

        if (details.Tracks.Count > 0)
        {
            var list = new StackPanel { Spacing = 2 };
            for (var i = 0; i < details.Tracks.Count; i++)
            {
                var track = details.Tracks[i];
                var index = i;
                var row = new Grid { ColumnSpacing = 12 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.Children.Add(new ArtworkImage { Width = 44, Height = 44, DecodeSize = 88, SourcePath = track.DisplayThumb });
                var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                words.Children.Add(new TextBlock { Text = track.Title, Style = (Style)resources["MelodayBodyStrongText"], TextTrimming = TextTrimming.CharacterEllipsis });
                words.Children.Add(new TextBlock { Text = track.Subtitle, Style = (Style)resources["MelodaySecondaryText"], TextTrimming = TextTrimming.CharacterEllipsis });
                Grid.SetColumn(words, 1);
                row.Children.Add(words);
                var button = new Button
                {
                    Content = row, Style = (Style)resources["MelodayTileButtonStyle"], Padding = new Thickness(8, 6, 8, 6),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, $"Play {track.Title}, {track.DisplayArtist}");
                button.Click += (_, _) =>
                {
                    dialog.Hide();
                    _ = player.PlayTracksAsync(details.Tracks, index);
                };
                list.Children.Add(button);
            }
            root.Children.Add(new ScrollViewer { Content = list, MaxHeight = 330, Padding = new Thickness(0, 0, 12, 0) });
            dialog.PrimaryButtonText = "Play These Songs";
            dialog.PrimaryButtonClick += (_, _) => _ = player.PlayTracksAsync(details.Tracks, 0);
        }
        else if (details.Albums.Count > 0 || details.Artists.Count > 0)
        {
            var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 600.0 / Columns, ItemHeight = 196 };
            IEnumerable<(MediaItem Item, string Title, string Note, string? Art, bool Round)> tiles =
                details.Albums.Select(a => ((MediaItem)a, a.Title, a.ArtistTitle ?? string.Empty, a.Thumb, false))
                    .Concat(details.Artists.Select(a => ((MediaItem)a.Artist, a.Artist.Title, a.Note, a.Artist.Thumb, true)));
            foreach (var tile in tiles)
            {
                var stack = new StackPanel { Spacing = 4 };
                stack.Children.Add(new ArtworkImage
                {
                    Width = 124, Height = 124, DecodeSize = 248, SourcePath = tile.Art, HorizontalAlignment = HorizontalAlignment.Center,
                    ArtworkCornerRadius = new CornerRadius(tile.Round ? 62 : 8),
                    PlaceholderIcon = tile.Round ? "User" : "Disc3",
                });
                stack.Children.Add(new TextBlock { Text = tile.Title, Style = (Style)resources["MelodayBodyStrongText"], TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center });
                stack.Children.Add(new TextBlock { Text = tile.Note, Style = (Style)resources["MelodaySecondaryText"], TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center });
                var button = new Button { Content = stack, Style = (Style)resources["MelodayTileButtonStyle"], Padding = new Thickness(6), Margin = new Thickness(2) };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, $"Open {tile.Title}");
                var target = tile.Item;
                button.Click += (_, _) =>
                {
                    dialog.Hide();
                    actions.Open(target);
                };
                grid.Children.Add(button);
            }
            root.Children.Add(new ScrollViewer { Content = grid, MaxHeight = 400, Padding = new Thickness(0, 0, 12, 0) });
        }

        dialog.Content = root;
        dialog.Opened += (_, _) => StickerPop.Play(sticker, TimeSpan.FromMilliseconds(60), from: 0.5, peak: 1.1, milliseconds: 520);
        await dialog.ShowAsync();
    }
}
