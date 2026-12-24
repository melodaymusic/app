using System.Text;
using MelodayMusic.Controls;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Playlists;
using MelodayMusic.Core.Plex;
using MelodayMusic.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace MelodayMusic.Views;

/// <summary>Sends a playlist to someone as a file or text, and rebuilds one they sent from the songs in this library.</summary>
public static class PlaylistShareDialogs
{
    private const string PlaylistKind = "playlist", SheetKind = "sheet", ListKind = "list";
    private const long LargestFile = 10 * 1024 * 1024;

    private static readonly ChipTab[] Kinds = [new(PlaylistKind, "Playlist"), new(SheetKind, "Spreadsheet"), new(ListKind, "Song List")];
    private static string _kind = PlaylistKind;

    private static LibraryActions Actions => App.Services.GetRequiredService<LibraryActions>();
    private static ILogger Log => App.Services.GetRequiredService<ILogger<LibraryActions>>();

    private const string SpotifyTip = "From Spotify? Save the playlist as a CSV with Soundiiz or Exportify, then choose that file here.";

    private static string Songs(int count) => count == 1 ? "1 song" : $"{count:N0} songs";

    public static async Task ShareAsync(MediaItem item, string? title = null)
    {
        var name = title ?? item.Title;
        IReadOnlyList<Track> songs = [];
        var dialog = Dialogs.Create($"Share “{name}”");
        dialog.PrimaryButtonText = "Save File";
        dialog.SecondaryButtonText = "Copy";
        dialog.CloseButtonText = "Done";
        dialog.IsPrimaryButtonEnabled = dialog.IsSecondaryButtonEnabled = false;

        var kind = new ChipTabs { ItemsSource = Kinds, SelectedItem = Kinds.First(k => k.Key == _kind), AutomationLabel = "Share as" };
        var about = Dialogs.Text(string.Empty);
        var status = Live("Getting the songs…");
        void Describe()
        {
            _kind = ((ChipTab)kind.SelectedItem!).Key;
            about.Text = _kind switch
            {
                SheetKind => "A CSV file. Converters like Soundiiz and TuneMyMusic can read it, to move the playlist to a streaming service.",
                ListKind => "Plain text with one song per line, for a chat or a post. Meloday can import it too.",
                _ => "An M3U8 file. Anyone with Meloday can import it, and Meloday finds the songs in their own library.",
            };
        }
        Describe();
        kind.RegisterPropertyChangedCallback(ChipTabs.SelectedItemProperty, (_, _) => Describe());
        dialog.Content = new StackPanel
        {
            Width = Dialogs.ContentWidth(440),
            Spacing = UiScale.Size(16),
            Children = { kind, about, Dialogs.Note("Only names and lengths are shared, never your music files or where they're kept."), status },
        };

        (string Text, string Type, string Label) Written() => _kind switch
        {
            SheetKind => (PlaylistFile.ToCsv(songs), ".csv", "Spreadsheet"),
            ListKind => (PlaylistFile.ToText(name, songs), ".txt", "Text file"),
            _ => (PlaylistFile.ToM3u(name, songs), ".m3u8", "Playlist"),
        };
        dialog.PrimaryButtonClick += async (_, e) =>
        {
            e.Cancel = true;
            var (text, type, label) = Written();
            try
            {
                // Excel only reads accents in a CSV that starts with a byte order mark.
                if (await PickSaveAsync(name, type, label) is not { } path) return;
                await File.WriteAllTextAsync(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: type == ".csv"));
                status.Text = $"Saved as {Path.GetFileName(path)}.";
            }
            catch (Exception ex)
            {
                Log.LogWarning(ex, "Saving a shared playlist failed");
                status.Text = "Couldn't save the file. Try another folder.";
            }
        };
        dialog.SecondaryButtonClick += (_, e) =>
        {
            e.Cancel = true;
            try
            {
                var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
                package.SetText(Written().Text);
                Clipboard.SetContent(package);
                Clipboard.Flush();
                status.Text = "Copied. Paste it anywhere.";
            }
            catch (Exception ex)
            {
                Log.LogWarning(ex, "Copying a shared playlist failed");
                status.Text = "Couldn't copy the playlist. Try again.";
            }
        };

        async Task Load()
        {
            songs = await Actions.ResolveTracksAsync(item);
            status.Text = songs.Count > 0 ? Songs(songs.Count) + " ready to share." : "There are no songs to share.";
            dialog.IsPrimaryButtonEnabled = dialog.IsSecondaryButtonEnabled = songs.Count > 0;
        }
        _ = Load();
        await dialog.ShowAsync();
    }

    public static async Task ImportAsync(string? path = null)
    {
        using var closed = new CancellationTokenSource();
        var dialog = Dialogs.Create("Import a Playlist");
        dialog.PrimaryButtonText = "Find Songs";
        dialog.CloseButtonText = "Cancel";
        dialog.IsPrimaryButtonEnabled = false;

        var problem = Live(string.Empty);
        problem.Visibility = Visibility.Collapsed;
        var choose = Dialogs.SecondaryButton("Choose File…");
        var pasted = new TextBox
        {
            Header = "Or paste a list of songs",
            PlaceholderText = "Artist - Song on each line, or songs copied from a playlist page",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            Height = UiScale.Size(140),
        };
        ScrollViewer.SetVerticalScrollBarVisibility(pasted, ScrollBarVisibility.Auto);
        pasted.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(pasted.Text);
        var start = Page(
            Dialogs.Text("Open a playlist file, or paste songs copied from a playlist page on a streaming service. Meloday finds them in your library."),
            choose, Dialogs.Note("M3U, M3U8, XSPF, CSV, text or an Apple Music export"), pasted, Dialogs.Note(SpotifyTip), problem);

        // An Apple Music library export holds every playlist, so the listener picks one.
        IReadOnlyList<SharedPlaylist> choices = [];
        var picker = new ComboBox { Header = "Playlist", HorizontalAlignment = HorizontalAlignment.Stretch };
        var choosing = Page(Dialogs.Text(string.Empty), picker);

        var name = new TextBox { Header = "Name" };
        var failed = Live(string.Empty);
        failed.Visibility = Visibility.Collapsed;
        var match = new PlaylistMatch([], []);
        var matched = false;
        name.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = match.Found.Count > 0 && name.Text.Trim().Length > 0;

        void Back(string message)
        {
            problem.Text = message;
            problem.Visibility = Visibility.Visible;
            dialog.Content = start;
            dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(pasted.Text);
        }

        async Task Find(SharedPlaylist shared)
        {
            if (shared.LinksFrom is { } service)
            {
                Back(service == "Spotify" ? "Spotify links don't include song names. Save the playlist as a CSV with Soundiiz or Exportify, then choose that file here."
                    : $"Links don't include song names. Open the playlist on {service}, select the songs, then copy and paste them here.");
                return;
            }
            if (shared.Songs.Count == 0)
            {
                Back("There are no songs Meloday can read in that.");
                return;
            }
            dialog.IsPrimaryButtonEnabled = false;
            dialog.Content = Page(
                new ProgressRing { IsActive = true, HorizontalAlignment = HorizontalAlignment.Left },
                Live($"Looking for {Songs(shared.Songs.Count)} in your library…"));
            try
            {
                var matcher = await Actions.LibraryMatcherAsync(closed.Token);
                if (matcher is null)
                {
                    Back("Connect to your Plex server first, then try again.");
                    return;
                }
                match = await Task.Run(() => matcher.Match(shared.Songs));
            }
            catch (OperationCanceledException) when (closed.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is PlexException or HttpRequestException or OperationCanceledException)
            {
                Log.LogWarning("Reading the library for an import failed: {Message}", ex.Message);
                Back("Couldn't read your library. Check your connection and try again.");
                return;
            }
            if (closed.IsCancellationRequested) return;
            Log.LogInformation("Playlist import: {Found} songs matched, {Missing} missing", match.Found.Count, match.Missing.Count);
            matched = true;
            dialog.PrimaryButtonText = match.Found.Count > 0 ? "Create Playlist" : string.Empty;
            if (match.Found.Count == 0) dialog.CloseButtonText = "Done";
            dialog.Content = Result(match, name, failed);
            name.Text = shared.Name is { Length: > 0 } called ? called : "Shared Playlist";
            dialog.IsPrimaryButtonEnabled = match.Found.Count > 0;
        }

        async Task Open(string file)
        {
            try
            {
                if (new FileInfo(file).Length > LargestFile)
                {
                    Back("That file is too big to be a playlist.");
                    return;
                }
                choices = PlaylistFile.ReadAll(file, await File.ReadAllBytesAsync(file));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.LogWarning("Opening a shared playlist failed: {Message}", ex.Message);
                Back("Couldn't open that file.");
                return;
            }
            if (choices.Count == 1)
            {
                await Find(choices[0]);
                return;
            }
            ((TextBlock)choosing.Children[0]).Text = $"This file has {choices.Count:N0} playlists. Pick the one to import.";
            picker.ItemsSource = choices.Select(c => $"{c.Name ?? "Untitled"} · {Songs(c.Songs.Count)}").ToList();
            picker.SelectedIndex = 0;
            dialog.Content = choosing;
            dialog.IsPrimaryButtonEnabled = true;
        }

        choose.Click += async (_, _) =>
        {
            if (await PickOpenAsync() is { } picked) await Open(picked);
        };
        dialog.PrimaryButtonClick += async (_, e) =>
        {
            if (!matched)
            {
                e.Cancel = true;
                await Find(ReferenceEquals(dialog.Content, choosing) ? choices[Math.Max(0, picker.SelectedIndex)] : PlaylistFile.Parse(pasted.Text));
                return;
            }
            Playlist? created = null;
            if (await Dialogs.SaveAsync(e, async () => (created = await Actions.CreatePlaylistAsync(name.Text.Trim(), match.Found)) is not null)) Actions.Open(created!);
            else
            {
                failed.Text = "Couldn't create the playlist. Check your connection and try again.";
                failed.Visibility = Visibility.Visible;
            }
        };
        dialog.Closed += (_, _) => closed.Cancel();
        dialog.Content = start;
        if (path is not null) _ = Open(path);
        await dialog.ShowAsync();
    }

    private static StackPanel Result(PlaylistMatch match, TextBox name, TextBlock failed)
    {
        var (found, total) = (match.Found.Count, match.Found.Count + match.Missing.Count);
        if (found == 0)
            return Page(Dialogs.Text(total == 1 ? "That song isn't in your library." : $"None of the {total:N0} songs are in your library."), failed);
        if (match.Missing.Count == 0)
            return Page(name, Dialogs.Text(total == 1 ? "The song is in your library." : $"All {total:N0} songs are in your library."), FoundPreview(match), failed);

        var resources = Application.Current.Resources;
        var missing = new TextBlock
        {
            Text = string.Join('\n', match.Missing.Select(s => s.Artist is null ? s.Title : $"{s.Artist} - {s.Title}")),
            Style = (Style)resources["MelodaySecondaryText"],
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
        };
        return Page(name, Dialogs.Text($"{found:N0} of {Songs(total)} are in your library."), FoundPreview(match),
            new StackPanel
            {
                Spacing = UiScale.Size(8),
                Children =
                {
                    new TextBlock { Text = "Not in your library", Style = (Style)resources["MelodayBodyStrongText"] },
                    new ScrollViewer { Content = missing, MaxHeight = UiScale.Size(180), VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
                },
            }, failed);
    }

    private static ScrollViewer FoundPreview(PlaylistMatch match) => new()
    {
        MaxHeight = UiScale.Size(180),
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        Content = new TextBlock
        {
            Text = string.Join('\n', match.Found.Select((t, i) => $"{i + 1}. {t.DisplayArtist} - {t.Title}")),
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Style = (Style)Application.Current.Resources["MelodaySecondaryText"],
        },
    };

    private static StackPanel Page(params UIElement[] children)
    {
        var page = new StackPanel { Width = Dialogs.ContentWidth(440), Spacing = UiScale.Size(16) };
        foreach (var child in children) page.Children.Add(child);
        return page;
    }

    private static TextBlock Live(string text)
    {
        var note = Dialogs.Note(text);
        AutomationProperties.SetLiveSetting(note, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        return note;
    }

    private static async Task<string?> PickSaveAsync(string name, string type, string label)
    {
        if (App.MainWindow is not { } window) return null;
        var picker = new Microsoft.Windows.Storage.Pickers.FileSavePicker(window.AppWindow.Id)
        {
            SuggestedStartLocation = Microsoft.Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
            SuggestedFileName = PlaylistFile.FileName(name),
            DefaultFileExtension = type,
        };
        picker.FileTypeChoices.Add(label, [type]);
        return await picker.PickSaveFileAsync() is { Path: { Length: > 0 } path } ? path : null;
    }

    private static async Task<string?> PickOpenAsync()
    {
        if (App.MainWindow is not { } window) return null;
        var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(window.AppWindow.Id)
        {
            SuggestedStartLocation = Microsoft.Windows.Storage.Pickers.PickerLocationId.Downloads,
        };
        foreach (var type in PlaylistFile.Extensions) picker.FileTypeFilter.Add(type);
        return await picker.PickSingleFileAsync() is { Path: { Length: > 0 } path } ? path : null;
    }
}
