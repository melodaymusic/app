using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using MelodayMusic.Controls;
using MelodayMusic.Core;
using MelodayMusic.Core.Covers;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Plex;
using MelodayMusic.Core.Services;
using MelodayMusic.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace MelodayMusic.Views;

/// <summary>
/// Design a playlist or collection cover: a colour, gradient, photo, artist picture or grid of covers behind it, its name
/// in a choice of type where the house covers put it, and graphics to place, turn and colour. The finished cover goes to Plex, and the design is kept so it can be changed later.
/// </summary>
public static class CoverDesigner
{
    private static string Folder => Path.Combine(AppPaths.Root, "covers");
    private static CoverDesignStore Store => new(Path.Combine(Folder, "designs.json"));

    public static bool Applies(MediaItem item) => item is MusicCollection || (item is Playlist p && !Managed(p));

    // Meloday redraws these covers itself, so a design would be replaced within hours.
    private static bool Managed(Playlist p) =>
        App.Services.GetRequiredService<MelodayService>().IsPlexCopy(p)
        || App.Services.GetRequiredService<KeptOnPlexService>().ManagedPlexKeys.Contains(p.RatingKey);

    public static async Task<bool> ShowAsync(MediaItem item, XamlRoot? root = null)
    {
        var session = App.Services.GetRequiredService<PlexSession>();
        if (session.Client is not { } client) return false;
        var log = App.Services.GetRequiredService<ILogger<LibraryActions>>();
        var resources = Application.Current.Resources;
        var key = $"{client.Server.MachineIdentifier}:{item.RatingKey}";
        var design = Store.Load(key) ?? CoverDesign.For(item.Title, item.RatingKey);
        PlacedGraphic? selected = null;
        var saved = false;
        var artwork = App.Services.GetRequiredService<ArtworkService>();
        var library = new CoverLibrary(client, session, item, log);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);

        var dialog = Dialogs.Create("Design Cover", root);
        Dialogs.Wide(dialog, 1000);
        dialog.PrimaryButtonText = "Use Cover";
        dialog.CloseButtonText = "Cancel";

        // The cover, which also takes clicks and drags for the graphics on it.
        var beside = Dialogs.ContentWidth(1000) >= UiScale.Size(900);
        var side = beside ? Math.Min(UiScale.Size(400), Dialogs.ContentHeight(520)) : Math.Min(UiScale.Size(320), Dialogs.ContentWidth(1000) - 48);
        var picture = new Image { Stretch = Stretch.Fill, Width = side, Height = side };
        var canvas = new Border
        {
            Width = side,
            Height = side,
            CornerRadius = (CornerRadius)resources["MelodayRadiusArtwork"],
            Background = (Brush)resources["MelodayPlaceholderBrush"],
            Child = picture,
            IsTabStop = true,
            UseSystemFocusVisuals = true,
            VerticalAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetName(canvas, "Cover preview");
        AutomationProperties.SetHelpText(canvas, "Click a graphic to choose it. Drag it, or use the arrow keys, to move it. Delete removes it.");
        var hint = Dialogs.Note("Drag graphics to move them. Arrow keys nudge the chosen one.");
        hint.MaxWidth = side;
        var status = Dialogs.Note(string.Empty);
        AutomationProperties.SetLiveSetting(status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        var stage = new StackPanel { Spacing = UiScale.Size(12), Children = { canvas, hint, status } };

        // One drawing at a time; changes made meanwhile are drawn as one when it finishes.
        var drawing = false;
        var again = false;
        async void Draw()
        {
            if (drawing) { again = true; return; }
            drawing = true;
            try
            {
                do
                {
                    again = false;
                    var snapshot = design.Copy();
                    var focus = selected is null ? null : snapshot.Graphics.ElementAtOrDefault(design.Graphics.IndexOf(selected));
                    var scale = Math.Min(1, side * (dialog.XamlRoot?.RasterizationScale ?? 1) / DesignedCover.Side);
                    Dictionary<string, string> known;
                    lock (files) known = new(files);
                    var png = await Task.Run(() => DesignedCover.RenderAsync(snapshot, known, scale, focus));
                    var image = new BitmapImage();
                    using (var stream = await StreamOf(png)) await image.SetSourceAsync(stream);
                    picture.Source = image;
                }
                while (again);
                status.Text = string.Empty;
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Drawing a designed cover failed");
                status.Text = "Couldn't draw the cover. Try another change.";
            }
            finally { drawing = false; }
        }

        StackPanel Choice(string label, params UIElement[] controls)
        {
            var panel = new StackPanel { Spacing = UiScale.Size(8) };
            panel.Children.Add(new TextBlock { Text = label, Style = (Style)resources["MelodayBodyStrongText"] });
            foreach (var c in controls) panel.Children.Add(c);
            return panel;
        }

        ChipTabs Chips<T>(string label, T value, Action<T> picked, params (T Value, string Text)[] options) where T : struct, Enum
        {
            var tabs = options.Select(o => new ChipTab(o.Value.ToString(), o.Text)).ToArray();
            var chips = new ChipTabs { ItemsSource = tabs, SelectedItem = tabs.First(t => t.Key == value.ToString()), AutomationLabel = label };
            chips.RegisterPropertyChangedCallback(ChipTabs.SelectedItemProperty, (_, _) =>
            {
                if (chips.SelectedItem is ChipTab tab) picked(Enum.Parse<T>(tab.Key));
            });
            return chips;
        }

        Slider Slide(string label, double min, double max, double value, Action<double> moved, Func<double, string> say)
        {
            var slider = new Slider { Minimum = min, Maximum = max, Value = value, StepFrequency = 1, MaxWidth = UiScale.Size(360), HorizontalAlignment = HorizontalAlignment.Left };
            slider.Width = UiScale.Size(360);
            AutomationProperties.SetName(slider, label);
            slider.ThumbToolTipValueConverter = new Say(say);
            slider.ValueChanged += (_, e) => moved(e.NewValue);
            return slider;
        }

        ToggleSwitch Switch(string label, bool on, Action<bool> toggled)
        {
            var toggle = new ToggleSwitch { Header = label, IsOn = on, OnContent = "On", OffContent = "Off", HorizontalAlignment = HorizontalAlignment.Left };
            toggle.Toggled += (_, _) => toggled(toggle.IsOn);
            return toggle;
        }

        // ── Background ──
        // Grid state: the pictures picked to go first, and the order the rest fill in (Shuffle changes it).
        var picked = new List<string>(design.Backdrop == CoverBackdrop.Grid ? design.Tiles.Distinct() : []);
        var poolOrder = new List<string>();
        var searchVersion = 0;
        var typing = 0;
        var colourSwatches = new Swatches("CoverBackground", auto: false, design.Colour, c => { design.Colour = c; Draw(); });
        var gradientEnd = CoverGradientEnd.From;
        var gradientSwatches = new Swatches("CoverGradient", auto: false, design.Colour, c =>
        {
            if (gradientEnd == CoverGradientEnd.From) design.Colour = c; else design.GradientTo = c;
            Draw();
        });
        var ends = Chips("Gradient colour", gradientEnd, end =>
        {
            gradientEnd = end;
            gradientSwatches.Select(end == CoverGradientEnd.From ? design.Colour : design.GradientTo);
        }, (CoverGradientEnd.From, "First Colour"), (CoverGradientEnd.To, "Second Colour"));
        var direction = Chips("Gradient direction", design.Gradient, g => { design.Gradient = g; Draw(); },
            (CoverGradient.Down, "Down"), (CoverGradient.Diagonal, "Diagonal"), (CoverGradient.Across, "Across"), (CoverGradient.Glow, "Glow"));
        var choosePhoto = Dialogs.SecondaryButton(string.Empty);
        choosePhoto.Content = new IconLabel { Icon = "ImagePlus", Text = "Choose Photo…" };
        var photoNote = Dialogs.Note(design.Photo is null ? "Pick a photo from your PC. It stays on this PC; only the finished cover goes to Plex." : "Using your photo.");
        var shade = Slide("Darken picture", 0, 80, design.PhotoShade * 100, v => { design.PhotoShade = v / 100; Draw(); }, v => $"{v:0}%");
        var shadePanel = Choice("Darken", shade);
        var colourPanel = Choice("Colour", colourSwatches.View);
        var gradientPanel = new StackPanel { Spacing = UiScale.Size(20), Children = { Choice("Colours", ends, gradientSwatches.View), Choice("Direction", direction) } };
        var photoPanel = Choice("Photo", choosePhoto, photoNote);

        // Artist pictures: the artists in this playlist or collection first, or any artist found by name.
        var artistKind = ArtistPicture.Photo;
        var artistSearch = new TextBox { PlaceholderText = "Find another artist", MaxWidth = UiScale.Size(360), HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(artistSearch, "Find another artist");
        var artistNote = Dialogs.Note("Finding the artists in here…");
        var artistTiles = new ItemsRepeater { Layout = new UniformGridLayout { MinColumnSpacing = 8, MinRowSpacing = 8, ItemsStretch = UniformGridLayoutItemsStretch.None } };
        var artistKinds = Chips("Artist picture", artistKind, k => { artistKind = k; _ = ShowArtistsAsync(); },
            (ArtistPicture.Photo, "Photos"), (ArtistPicture.Backdrop, "Backdrops"));
        var artistPanel = new StackPanel { Spacing = UiScale.Size(16), Children = { artistKinds, artistSearch, artistNote, artistTiles } };

        // Grids: album covers or artist photos from the playlist, the picked ones first.
        var shuffle = Dialogs.SecondaryButton(string.Empty);
        shuffle.Content = new IconLabel { Icon = "Shuffle", Text = "Shuffle" };
        var gridNote = Dialogs.Note("Finding what's in here…");
        var gridTiles = new ItemsRepeater { Layout = new UniformGridLayout { MinColumnSpacing = 8, MinRowSpacing = 8, ItemsStretch = UniformGridLayoutItemsStretch.None } };
        var gridKinds = Chips("Grid of", design.GridKind, k => { design.GridKind = k; picked.Clear(); _ = ShowGridAsync(); },
            (CoverGridKind.Albums, "Albums"), (CoverGridKind.Artists, "Artists"));
        var gridSizes = new[] { new ChipTab("2", "2 × 2"), new ChipTab("3", "3 × 3"), new ChipTab("4", "4 × 4") };
        var gridSize = new ChipTabs { ItemsSource = gridSizes, SelectedItem = gridSizes[Math.Clamp(design.GridSize, CoverDesign.MinGrid, CoverDesign.MaxGrid) - 2], AutomationLabel = "Grid size" };
        gridSize.RegisterPropertyChangedCallback(ChipTabs.SelectedItemProperty, (_, _) =>
        {
            if (gridSize.SelectedItem is ChipTab t) { design.GridSize = int.Parse(t.Key, System.Globalization.CultureInfo.InvariantCulture); _ = ShowGridAsync(); }
        });
        var gridPanel = new StackPanel { Spacing = UiScale.Size(16), Children = { gridKinds, Choice("Size", gridSize), shuffle, gridNote, gridTiles } };

        void ShowBackdrop()
        {
            colourPanel.Visibility = design.Backdrop == CoverBackdrop.Colour ? Visibility.Visible : Visibility.Collapsed;
            gradientPanel.Visibility = design.Backdrop == CoverBackdrop.Gradient ? Visibility.Visible : Visibility.Collapsed;
            photoPanel.Visibility = design.Backdrop == CoverBackdrop.Photo ? Visibility.Visible : Visibility.Collapsed;
            artistPanel.Visibility = design.Backdrop == CoverBackdrop.Artist ? Visibility.Visible : Visibility.Collapsed;
            gridPanel.Visibility = design.Backdrop == CoverBackdrop.Grid ? Visibility.Visible : Visibility.Collapsed;
            shadePanel.Visibility = design.HasPicture ? Visibility.Visible : Visibility.Collapsed;
        }
        var backdrop = Chips("Background", design.Backdrop, b =>
        {
            design.Backdrop = b;
            colourSwatches.Select(design.Colour);
            gradientSwatches.Select(gradientEnd == CoverGradientEnd.From ? design.Colour : design.GradientTo);
            ShowBackdrop();
            if (b == CoverBackdrop.Photo && design.Photo is null) _ = PickPhotoAsync();
            else if (b == CoverBackdrop.Artist) _ = ShowArtistsAsync(pickFirst: design.Artwork is null);
            else if (b == CoverBackdrop.Grid) _ = ShowGridAsync();
            else Draw();
        }, (CoverBackdrop.Colour, "Colour"), (CoverBackdrop.Gradient, "Gradient"), (CoverBackdrop.Photo, "Photo"), (CoverBackdrop.Artist, "Artist"), (CoverBackdrop.Grid, "Grid"));
        async Task PickPhotoAsync()
        {
            try
            {
                if (await Dialogs.PickImageAsync() is not { } bytes) return;
                var hash = Convert.ToHexString(SHA256.HashData(bytes))[..24];
                var path = Path.Combine(Folder, "photos", hash + ".img");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (!File.Exists(path)) await File.WriteAllBytesAsync(path, bytes);
                design.Photo = path;
                design.Backdrop = CoverBackdrop.Photo;
                photoNote.Text = "Using your photo.";
                Draw();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
            {
                photoNote.Text = "That photo couldn't be opened. Try another.";
            }
        }
        choosePhoto.Click += (_, _) => _ = PickPhotoAsync();

        // The Plex pictures on this PC, by their Plex path, for the renderer.
        async Task<bool> FetchAsync(IEnumerable<string> paths)
        {
            var all = true;
            await Task.WhenAll(paths.Distinct().Where(p => !files.ContainsKey(p)).Select(async p =>
            {
                try
                {
                    if (await artwork.GetLocalPathAsync(p, 1000) is { } local) lock (files) files[p] = local;
                    else all = false;
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException) { all = false; }
            }));
            return all;
        }

        UIElement Tile(string name, string? thumb, bool round, bool chosen, Action click)
        {
            var image = new Image { Stretch = Stretch.UniformToFill };
            var tileSide = UiScale.Size(76);
            var art = new Border
            {
                Width = tileSide,
                Height = tileSide,
                CornerRadius = round ? new CornerRadius(tileSide / 2) : (CornerRadius)resources["MelodayRadiusThumb"],
                Background = (Brush)resources["MelodaySubtleFillBrush"],
                Child = image,
            };
            if (thumb is not null) _ = LoadAsync();
            async Task LoadAsync()
            {
                if (await artwork.GetLocalPathAsync(thumb, 200) is { } local) image.Source = new BitmapImage(new Uri(local)) { DecodePixelWidth = (int)(tileSide * 2) };
            }
            var caption = new TextBlock
            {
                Text = name,
                Style = (Style)resources["MelodaySecondaryText"],
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = tileSide,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            var button = new Button
            {
                Style = (Style)resources["MelodayTileButtonStyle"],
                Content = new StackPanel { Spacing = 4, Children = { art, caption } },
                Background = chosen ? (Brush)resources["MelodayChipSelectedBrush"] : new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            };
            AutomationProperties.SetName(button, chosen ? $"{name}, chosen" : name);
            button.Click += (_, _) => click();
            return button;
        }

        async Task ShowArtistsAsync(bool pickFirst = false)
        {
            var mine = ++searchVersion;
            var query = artistSearch.Text.Trim();
            IReadOnlyList<CoverArtist> artists;
            if (query.Length > 0)
            {
                artistNote.Text = "Searching…";
                artists = await library.SearchArtistsAsync(query);
                if (mine != searchVersion) return;
                artistNote.Text = artists.Count == 0 ? $"No artist called “{query}” in your library." : string.Empty;
            }
            else
            {
                artists = await library.ArtistsAsync();
                if (mine != searchVersion) return;
                artistNote.Text = artists.Count == 0 ? "No artist pictures in here. Search for an artist instead." : string.Empty;
            }
            if (artistKind == ArtistPicture.Backdrop)
            {
                artists = await library.WithBackdropsAsync(artists);
                if (mine != searchVersion) return;
                if (artists.All(a => a.Backdrop is null)) artistNote.Text = "None of these artists has a backdrop in Plex. Try Photos.";
            }
            var shown = artists.Where(a => (artistKind == ArtistPicture.Photo ? a.Photo : a.Backdrop) is not null).ToList();
            artistTiles.ItemsSource = shown.Select(a =>
            {
                var path = artistKind == ArtistPicture.Photo ? a.Photo! : a.Backdrop!;
                return Tile(a.Name, path, round: artistKind == ArtistPicture.Photo, chosen: design.Artwork == path, () => _ = UseArtistAsync(a.Name, path));
            }).ToList();
            if (pickFirst && shown.Count > 0) await UseArtistAsync(shown[0].Name, artistKind == ArtistPicture.Photo ? shown[0].Photo! : shown[0].Backdrop!);
        }
        async Task UseArtistAsync(string name, string path)
        {
            artistNote.Text = $"Getting {name}…";
            if (!await FetchAsync([path])) { artistNote.Text = $"Couldn't get that picture of {name}. Try another."; return; }
            design.Artwork = path;
            design.ArtworkName = name;
            design.Backdrop = CoverBackdrop.Artist;
            artistNote.Text = string.Empty;
            Draw();
            await ShowArtistsAsync();
        }
        artistSearch.TextChanged += async (_, _) =>
        {
            var mine = ++typing;
            await Task.Delay(350);
            if (mine == typing) await ShowArtistsAsync();
        };

        async Task ShowGridAsync()
        {
            var pool = design.GridKind == CoverGridKind.Albums
                ? (await library.AlbumsAsync()).Select(a => (a.Name, Path: a.Photo!)).ToList()
                : (await library.ArtistsAsync()).Where(a => a.Photo is not null).Select(a => (a.Name, Path: a.Photo!)).ToList();
            if (pool.Count == 0)
            {
                gridNote.Text = design.GridKind == CoverGridKind.Albums ? "No album covers in here." : "No artist photos in here.";
                gridTiles.ItemsSource = null;
                return;
            }
            var paths = pool.Select(p => p.Path).ToList();
            if (!poolOrder.ToHashSet().SetEquals(paths)) poolOrder = paths;
            picked.RemoveAll(p => !paths.Contains(p));
            design.Tiles = CoverDesign.FillGrid(picked, poolOrder, design.GridCells);
            gridNote.Text = $"Pick up to {design.GridCells} to put them first. The rest fill in from the {(design.GridKind == CoverGridKind.Albums ? "albums" : "artists")} in here.";
            gridTiles.ItemsSource = poolOrder.Select(p =>
            {
                var name = pool.First(x => x.Path == p).Name;
                var at = picked.IndexOf(p);
                return Tile(at >= 0 ? $"{at + 1}. {name}" : name, p, round: design.GridKind == CoverGridKind.Artists, chosen: at >= 0, () =>
                {
                    if (!picked.Remove(p))
                    {
                        picked.Add(p);
                        if (picked.Count > design.GridCells) picked.RemoveAt(0);
                    }
                    _ = ShowGridAsync();
                });
            }).ToList();
            if (await FetchAsync(design.Tiles) is false) gridNote.Text = "Some pictures couldn't be fetched from Plex.";
            design.Backdrop = CoverBackdrop.Grid;
            Draw();
        }
        shuffle.Click += (_, _) =>
        {
            picked.Clear();
            poolOrder = poolOrder.OrderBy(_ => Random.Shared.Next()).ToList();
            _ = ShowGridAsync();
        };
        ShowBackdrop();
        var backgroundPage = new StackPanel { Spacing = UiScale.Size(24), Children = { backdrop, colourPanel, gradientPanel, photoPanel, artistPanel, gridPanel, shadePanel } };

        // ── Words ──
        var title = new TextBox { Header = "Name", Text = design.Title, MaxLength = 80 };
        title.TextChanged += (_, _) => { design.Title = title.Text; Draw(); };
        var label = new TextBox { Header = "Label", PlaceholderText = "Optional, top right, like Meloday or Essentials", Text = design.Label, MaxLength = 40 };
        label.TextChanged += (_, _) => { design.Label = label.Text; Draw(); };
        var font = Chips("Typeface", design.Font, f => { design.Font = f; Draw(); },
            (CoverFont.Sans, "Sans"), (CoverFont.Serif, "Serif"), (CoverFont.Display, "Display"), (CoverFont.Mono, "Mono"), (CoverFont.Hand, "Handwritten"));
        var bold = Switch("Bold", design.Bold, on => { design.Bold = on; Draw(); });
        var size = Slide("Text size", CoverDesign.MinTextScale * 100, CoverDesign.MaxTextScale * 100, design.TextScale * 100,
            v => { design.SetTextScale(v / 100); Draw(); }, v => $"{v:0}%");
        var place = Chips("Text position", design.Place, p => { design.Place = p; Draw(); },
            (CoverTextPlace.Bottom, "Bottom"), (CoverTextPlace.Middle, "Middle"), (CoverTextPlace.Top, "Top"));
        var ink = new Swatches("CoverInk", auto: true, design.TextColour, c => { design.TextColour = c; Draw(); });
        var mark = Switch("Meloday mark", design.Mark, on => { design.Mark = on; Draw(); });
        var barInk = new Swatches("CoverBars", auto: true, design.BarColour, c => { design.BarColour = c; Draw(); }, autoName: "Automatic: from the background, as on Meloday's own covers");
        var barPanel = Choice("Bar colour", barInk.View);
        barPanel.Visibility = design.Bars ? Visibility.Visible : Visibility.Collapsed;
        var bars = Switch("Edge bars", design.Bars, on =>
        {
            design.Bars = on;
            barPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            Draw();
        });
        var wordsPage = new StackPanel
        {
            Spacing = UiScale.Size(24),
            Children = { title, label, Choice("Typeface", font, bold), Choice("Size", size), Choice("Position", place), Choice("Text colour", ink.View), mark, bars, barPanel },
        };

        // ── Graphics ──
        // Set while the controls are filled in for a newly chosen graphic, so filling them in isn't taken as a change.
        var syncing = false;
        var count = Dialogs.Note(string.Empty);
        var tiles = new ItemsRepeater
        {
            Layout = new UniformGridLayout { MinColumnSpacing = 6, MinRowSpacing = 6, ItemsStretch = UniformGridLayoutItemsStretch.None },
        };
        var groups = CoverGraphics.Groups.Select(g => new ChipTab(g, g)).ToArray();
        var group = new ChipTabs { ItemsSource = groups, SelectedItem = groups[0], AutomationLabel = "Graphic kinds" };
        var dark = ((App.MainWindow?.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default) == ElementTheme.Dark;

        var graphicSize = Slide("Graphic size", PlacedGraphic.MinSize * 100, PlacedGraphic.MaxSize * 100, 30, v =>
        {
            if (selected is null || syncing) return;
            selected.Size = v / 100;
            Draw();
        }, v => $"{v:0}%");
        var turn = Slide("Graphic turn", -180, 180, 0, v =>
        {
            if (selected is null || syncing) return;
            selected.Rotation = v;
            Draw();
        }, v => $"{v:0}°");
        var filled = Switch("Filled", false, on =>
        {
            if (selected is null || syncing) return;
            selected.Filled = on;
            Draw();
        });
        var graphicInk = new Swatches("CoverGraphic", auto: false, 0xFFFFFF, c =>
        {
            if (selected is null || syncing) return;
            selected.Colour = c;
            Draw();
        });
        var front = Dialogs.SecondaryButton(string.Empty);
        front.Content = new IconLabel { Icon = "Layers", Text = "Bring to Front" };
        var remove = Dialogs.SecondaryButton(string.Empty);
        remove.Content = new IconLabel { Icon = "Trash2", Text = "Remove" };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = UiScale.Size(8), Children = { front, remove } };
        var chosenPanel = new StackPanel
        {
            Spacing = UiScale.Size(20),
            Children = { Choice("Size", graphicSize), Choice("Turn", turn), filled, Choice("Colour", graphicInk.View), actions },
        };
        var chosenHeader = new TextBlock { Style = (Style)resources["MelodayBodyStrongText"] };
        var chosenBox = new StackPanel { Spacing = UiScale.Size(16), Children = { chosenHeader, chosenPanel } };
        var graphicsPage = new StackPanel
        {
            Spacing = UiScale.Size(16),
            Children = { group, tiles, count, chosenBox },
        };

        void Choose(PlacedGraphic? graphic)
        {
            selected = graphic;
            syncing = true;
            try
            {
                count.Text = design.Graphics.Count == 0 ? "Pick a graphic to add it to the cover."
                    : $"{design.Graphics.Count} of {CoverDesign.MaxGraphics} graphics. Click one on the cover to change it.";
                chosenBox.Visibility = graphic is null ? Visibility.Collapsed : Visibility.Visible;
                if (graphic is null) return;
                chosenHeader.Text = CoverGraphics.Find(graphic.Key)?.Name ?? "Graphic";
                graphicSize.Value = graphic.Size * 100;
                turn.Value = graphic.Rotation;
                filled.IsOn = graphic.Filled;
                graphicInk.Select(graphic.Colour);
            }
            finally { syncing = false; }
        }
        front.Click += (_, _) =>
        {
            if (selected is null) return;
            design.BringToFront(selected);
            Draw();
        };
        void RemoveSelected()
        {
            if (selected is null) return;
            design.Graphics.Remove(selected);
            Choose(null);
            Draw();
        }
        remove.Click += (_, _) => RemoveSelected();
        Choose(null);

        async void ShowTiles()
        {
            var kind = (group.SelectedItem as ChipTab)?.Key ?? groups[0].Key;
            var buttons = new List<UIElement>();
            foreach (var graphic in CoverGraphics.All.Where(g => g.Group == kind))
            {
                var source = new SvgImageSource { RasterizePixelWidth = 64, RasterizePixelHeight = 64 };
                var button = new Button
                {
                    Style = (Style)resources["MelodayTileButtonStyle"],
                    Width = UiScale.Size(48),
                    Height = UiScale.Size(48),
                    Padding = new Thickness(UiScale.Size(10)),
                    Content = new Image { Source = source, Stretch = Stretch.Uniform },
                };
                AutomationProperties.SetName(button, $"Add {graphic.Name}");
                ToolTipService.SetToolTip(button, graphic.Name);
                button.Click += (_, _) =>
                {
                    if (design.Add(graphic) is not { } placed)
                    {
                        status.Text = $"A cover can hold {CoverDesign.MaxGraphics} graphics. Remove one to add another.";
                        return;
                    }
                    Choose(placed);
                    Draw();
                };
                buttons.Add(button);
                using var stream = await StreamOf(System.Text.Encoding.UTF8.GetBytes(CoverGraphics.Svg(graphic, dark ? 0xF2F2F2u : 0x1C1B20u, filled: false)));
                await source.SetSourceAsync(stream);
            }
            tiles.ItemsSource = buttons;
        }
        group.RegisterPropertyChangedCallback(ChipTabs.SelectedItemProperty, (_, _) => ShowTiles());

        // ── Pages ──
        var pages = new (ChipTab Tab, FrameworkElement Page)[]
        {
            (new ChipTab("background", "Background", "Palette"), backgroundPage),
            (new ChipTab("words", "Words", "Pencil"), wordsPage),
            (new ChipTab("graphics", "Graphics", "Sparkles"), graphicsPage),
        };
        var sections = new ChipTabs { ItemsSource = pages.Select(p => p.Tab).ToList(), SelectedItem = pages[0].Tab, AutomationLabel = "Cover parts" };
        void ShowPage()
        {
            foreach (var (tab, page) in pages) page.Visibility = Equals(sections.SelectedItem, tab) ? Visibility.Visible : Visibility.Collapsed;
        }
        sections.RegisterPropertyChangedCallback(ChipTabs.SelectedItemProperty, (_, _) => ShowPage());
        ShowPage();
        var body = new Grid();
        foreach (var (_, page) in pages) body.Children.Add(page);
        var controls = new ScrollViewer
        {
            Content = new StackPanel { Spacing = UiScale.Size(24), Padding = new Thickness(0, 0, UiScale.Size(16), UiScale.Size(8)), Children = { sections, body } },
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            // A fixed size, so the dialog doesn't change shape as the tabs and choices change.
            Width = beside ? UiScale.Size(540) : double.NaN,
            Height = beside ? side + UiScale.Size(64) : double.NaN,
        };

        // ── Moving graphics on the cover ──
        (double X, double Y)? grab = null;
        (double X, double Y) Point(PointerRoutedEventArgs e)
        {
            var p = e.GetCurrentPoint(canvas).Position;
            return (p.X / canvas.ActualWidth, p.Y / canvas.ActualHeight);
        }
        canvas.PointerPressed += (_, e) =>
        {
            canvas.Focus(FocusState.Pointer);
            var (x, y) = Point(e);
            var hit = design.At(x, y);
            Choose(hit);
            if (hit is not null)
            {
                sections.SelectedItem = pages[2].Tab;
                grab = (x - hit.X, y - hit.Y);
                canvas.CapturePointer(e.Pointer);
            }
            Draw();
            e.Handled = true;
        };
        canvas.PointerMoved += (_, e) =>
        {
            if (grab is not { } offset || selected is null) return;
            var (x, y) = Point(e);
            selected.MoveTo(x - offset.X, y - offset.Y);
            Draw();
        };
        void Let(object _, PointerRoutedEventArgs e)
        {
            grab = null;
            canvas.ReleasePointerCapture(e.Pointer);
        }
        canvas.PointerReleased += Let;
        canvas.PointerCaptureLost += (_, _) => grab = null;
        canvas.KeyDown += (_, e) =>
        {
            if (selected is null) return;
            var step = 0.01;
            switch (e.Key)
            {
                case Windows.System.VirtualKey.Left: selected.MoveTo(selected.X - step, selected.Y); break;
                case Windows.System.VirtualKey.Right: selected.MoveTo(selected.X + step, selected.Y); break;
                case Windows.System.VirtualKey.Up: selected.MoveTo(selected.X, selected.Y - step); break;
                case Windows.System.VirtualKey.Down: selected.MoveTo(selected.X, selected.Y + step); break;
                case Windows.System.VirtualKey.Delete or Windows.System.VirtualKey.Back: RemoveSelected(); e.Handled = true; return;
                case Windows.System.VirtualKey.Escape when selected is not null: Choose(null); Draw(); e.Handled = true; return;
                default: return;
            }
            e.Handled = true;
            Draw();
        };

        var layout = new Grid { ColumnSpacing = UiScale.Size(40), RowSpacing = UiScale.Size(24) };
        if (beside)
        {
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(controls, 1);
        }
        else
        {
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(controls, 1);
            stage.HorizontalAlignment = HorizontalAlignment.Center;
        }
        layout.Children.Add(stage);
        layout.Children.Add(controls);
        dialog.Content = beside ? layout : new ScrollViewer { Content = layout, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        dialog.PrimaryButtonClick += async (_, e) =>
        {
            saved = await Dialogs.SaveAsync(e, async () =>
            {
                status.Text = "Sending the cover to Plex…";
                Dictionary<string, string> known;
                lock (files) known = new(files);
                var png = await Task.Run(() => DesignedCover.RenderAsync(design.Copy(), known));
                if (item is Playlist) await client.SetPlaylistCoverAsync(item.RatingKey, png);
                else await client.UploadArtworkAsync(item.RatingKey, ArtworkKind.Poster, png);
                Remember(key, design);
                return true;
            });
            if (!saved) status.Text = "Plex didn't take the cover. Check your connection and try again.";
        };

        Draw();
        ShowTiles();
        // A saved Artist or Grid design needs its pictures fetched again; they live in the artwork cache, which can be trimmed.
        if (design.Backdrop == CoverBackdrop.Artist && design.Artwork is { } chosenArt) _ = Task.Run(async () =>
        {
            await FetchAsync([chosenArt]);
            dialog.DispatcherQueue.TryEnqueue(() => { Draw(); _ = ShowArtistsAsync(); });
        });
        else if (design.Backdrop == CoverBackdrop.Grid) _ = ShowGridAsync();
        await dialog.ShowAsync();
        if (!saved) return false;
        await App.Services.GetRequiredService<LibraryActions>().NotifyItemChangedAsync(item);
        App.Services.GetRequiredService<NotificationService>().ShowSuccess("Cover updated", $"{item.Title} has its new cover in Plex.");
        return true;
    }

    // Keeps the design, and lets go of photos no saved design uses any more.
    private static void Remember(string key, CoverDesign design)
    {
        try
        {
            var store = Store;
            store.Save(key, design);
            var used = store.Photos();
            var photos = Path.Combine(Folder, "photos");
            if (!Directory.Exists(photos)) return;
            foreach (var file in Directory.EnumerateFiles(photos))
                if (!used.Contains(file)) { try { File.Delete(file); } catch (IOException) { } }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            App.Services.GetRequiredService<ILogger<LibraryActions>>().LogWarning(ex, "The cover design couldn't be kept");
        }
    }

    private static async Task<InMemoryRandomAccessStream> StreamOf(byte[] bytes)
    {
        var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(bytes.AsBuffer());
        stream.Seek(0);
        return stream;
    }

    private enum CoverGradientEnd { From, To }

    private enum ArtistPicture { Photo, Backdrop }

    /// <summary>The cover palette as swatches: neutrals on top, then each palette colour as a column of light, middle and dark.</summary>
    private sealed class Swatches
    {
        private readonly Dictionary<uint, RadioButton> _buttons = [];
        private readonly RadioButton? _auto;
        private bool _syncing;

        public FrameworkElement View { get; }

        public Swatches(string group, bool auto, uint? chosen, Action<uint?> picked, string autoName = "Automatic: black or white, whichever reads best")
        {
            var resources = Application.Current.Resources;
            var size = UiScale.Size(30);
            RadioButton Swatch(string name, Brush fill)
            {
                // The style's centre dot is for two-colour swatches; these are one colour, so the dot matches the fill.
                var swatch = new RadioButton { Style = (Style)resources["MelodaySwatchStyle"], Background = fill, Foreground = fill, GroupName = group, Width = size, Height = size };
                AutomationProperties.SetName(swatch, name);
                ToolTipService.SetToolTip(swatch, name);
                return swatch;
            }
            var neutrals = new StackPanel { Orientation = Orientation.Horizontal, Spacing = UiScale.Size(4) };
            if (auto)
            {
                var split = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
                split.GradientStops.Add(new GradientStop { Color = Microsoft.UI.Colors.White, Offset = 0.5 });
                split.GradientStops.Add(new GradientStop { Color = Microsoft.UI.Colors.Black, Offset = 0.5 });
                _auto = Swatch(autoName, split);
                _auto.Checked += (_, _) => { if (!_syncing) picked(null); };
                neutrals.Children.Add(_auto);
            }
            foreach (var (name, colour) in CoverSwatches.Neutrals) neutrals.Children.Add(Add(name, colour));

            var families = Core.Artwork.MelodayPalette.Families;
            var columns = (families.Count + 1) / 2;
            var grid = new Grid { ColumnSpacing = UiScale.Size(4), RowSpacing = UiScale.Size(4) };
            for (var c = 0; c < columns; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (var r = 0; r < 7; r++) grid.RowDefinitions.Add(new RowDefinition { Height = r == 3 ? new GridLength(UiScale.Size(6)) : GridLength.Auto });
            for (var i = 0; i < families.Count; i++)
            {
                var f = families[i];
                var top = i < columns ? 0 : 4;
                var shades = new[] { ($"{f.Name}, light", f.Lighter), (f.Name, f.Original), ($"{f.Name}, dark", f.Darker) };
                for (var s = 0; s < 3; s++)
                {
                    var swatch = Add(shades[s].Item1, shades[s].Item2);
                    Grid.SetColumn(swatch, i % columns);
                    Grid.SetRow(swatch, top + s);
                    grid.Children.Add(swatch);
                }
            }
            View = new StackPanel { Spacing = UiScale.Size(10), Children = { neutrals, grid } };
            Select(chosen);

            RadioButton Add(string name, uint colour)
            {
                var swatch = Swatch(name, new SolidColorBrush(Windows.UI.Color.FromArgb(255, (byte)(colour >> 16), (byte)(colour >> 8), (byte)colour)));
                swatch.Checked += (_, _) => { if (!_syncing) picked(colour); };
                _buttons.TryAdd(colour, swatch);
                return swatch;
            }
        }

        public Swatches(string group, bool auto, uint chosen, Action<uint> picked) : this(group, auto, (uint?)chosen, c => picked(c ?? 0xFFFFFF)) { }

        public void Select(uint? colour)
        {
            _syncing = true;
            try
            {
                foreach (var b in _buttons.Values) b.IsChecked = false;
                if (_auto is not null) _auto.IsChecked = colour is null;
                if (colour is { } c && _buttons.TryGetValue(c, out var button)) button.IsChecked = true;
            }
            finally { _syncing = false; }
        }
    }

    private sealed partial class Say(Func<double, string> say) : Microsoft.UI.Xaml.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language) => say(value is double d ? d : 0);
        public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
    }
}
