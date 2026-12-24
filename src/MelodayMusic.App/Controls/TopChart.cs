using MelodayMusic.Core.Models;
using MelodayMusic.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MelodayMusic.Controls;

/// <summary>One line of a <see cref="TopChart"/>. Note is a further line only number one has room for.</summary>
public sealed record TopChartEntry(int Rank, MediaItem Item, string Title, string Artist, string Plays, string Note = "", int? Movement = null, bool IsNew = false);

/// <summary>
/// A short ranked list of the listener's own artists, songs or albums: number one large, the rest as rows under it, with an arrow
/// on the ones that moved since the last period.
/// </summary>
public sealed partial class TopChart : UserControl
{
    private const double RankWidth = 20;
    private readonly SectionHeader _header = new();
    private readonly StackPanel _rows = new() { Margin = new Thickness(-8, 0, -8, 0) };

    public TopChart()
    {
        IsTabStop = false;
        Content = new StackPanel { Spacing = UiScale.Size(12), Children = { _header, _rows } };
    }

    public string Title
    {
        get => _header.Title;
        set => _header.Title = value;
    }

    // Songs play from the picked one down the chart; everything else opens its page.
    public event EventHandler<TopChartEntry>? EntryInvoked;

    public static readonly DependencyProperty EntriesProperty = DependencyProperty.Register(
        nameof(Entries), typeof(IReadOnlyList<TopChartEntry>), typeof(TopChart), new PropertyMetadata(null, (d, _) => ((TopChart)d).Build()));

    public IReadOnlyList<TopChartEntry>? Entries
    {
        get => (IReadOnlyList<TopChartEntry>?)GetValue(EntriesProperty);
        set => SetValue(EntriesProperty, value);
    }

    public static readonly DependencyProperty LimitProperty = DependencyProperty.Register(
        nameof(Limit), typeof(int), typeof(TopChart), new PropertyMetadata(5, (d, _) => ((TopChart)d).Build()));

    public int Limit
    {
        get => (int)GetValue(LimitProperty);
        set => SetValue(LimitProperty, value);
    }

    private void Build()
    {
        _rows.Children.Clear();
        foreach (var entry in (Entries ?? []).Take(Limit)) _rows.Children.Add(Row(entry));
    }

    private FrameworkElement Row(TopChartEntry entry)
    {
        var resources = Application.Current.Resources;
        var first = entry.Rank == 1;
        var art = UiScale.Size(first ? 112 : 48);

        var layout = new Grid { ColumnSpacing = UiScale.Size(first ? 16 : 12) };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var picture = new ArtworkImage
        {
            Width = art, Height = art, DecodeSize = (int)art * 2,
            SourcePath = entry.Item is Track t ? t.DisplayThumb : entry.Item.Thumb,
            PlaceholderIcon = entry.Item switch { Artist => "MicVocal", Album => "Disc3", _ => "Music" },
            ArtworkCornerRadius = entry.Item is Artist ? new CornerRadius(art / 2) : (CornerRadius)resources[first ? "MelodayRadiusArtwork" : "MelodayRadiusThumb"],
        };
        var lead = new StackPanel { Orientation = Orientation.Horizontal, Spacing = UiScale.Size(8) };
        lead.Children.Add(new TextBlock
        {
            Text = entry.Rank.ToString(System.Globalization.CultureInfo.CurrentCulture), Width = UiScale.Size(RankWidth),
            Style = (Style)resources["MelodayBodyStrongText"], VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.None,
        });
        lead.Children.Add(picture);
        layout.Children.Add(lead);

        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = entry.Title, Style = (Style)resources[first ? "MelodayHeadlineText" : "MelodayBodyStrongText"],
            TextWrapping = first ? TextWrapping.WrapWholeWords : TextWrapping.NoWrap, MaxLines = first ? 2 : 1,
        });
        TextBlock Quiet(string line) => new() { Text = line, Style = (Style)resources["MelodaySecondaryText"], MaxLines = 1 };
        if (first)
        {
            foreach (var line in new[] { entry.Artist, entry.Plays, entry.Note })
                if (line.Length > 0) text.Children.Add(Quiet(line));
        }
        else if (entry.Artist.Length == 0) text.Children.Add(Quiet(entry.Plays));
        else
        {
            // A long artist name is cut short before the play count is.
            var line = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var plays = Quiet($" · {entry.Plays}");
            Grid.SetColumn(plays, 1);
            line.Children.Add(Quiet(entry.Artist));
            line.Children.Add(plays);
            text.Children.Add(line);
        }
        Grid.SetColumn(text, 1);
        layout.Children.Add(text);

        if (entry.Movement is { } moved and not 0)
        {
            var arrow = new LucideIcon
            {
                Icon = moved > 0 ? "ArrowUp" : "ArrowDown", Width = UiScale.Size(14), Height = UiScale.Size(14),
                Foreground = (Brush)resources["MelodayTextSecondaryBrush"], VerticalAlignment = VerticalAlignment.Center,
            };
            var host = new Border { Child = arrow, Padding = new Thickness(UiScale.Size(4)), VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
            ToolTipService.SetToolTip(host, Moved(entry));
            Grid.SetColumn(host, 2);
            layout.Children.Add(host);
        }

        var button = new Button
        {
            Style = (Style)resources["MelodayTileButtonStyle"],
            Padding = new Thickness(8, UiScale.Size(8), 8, UiScale.Size(8)),
            CornerRadius = (CornerRadius)resources["MelodayRadiusRow"],
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = layout,
        };
        var name = string.Join(", ", new[] { $"{entry.Rank}. {entry.Title}", entry.Artist, entry.Plays, first ? entry.Note : "", Moved(entry) }.Where(s => s.Length > 0));
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => EntryInvoked?.Invoke(this, entry);
        button.ContextRequested += (sender, args) =>
        {
            args.Handled = true;
            if (args.TryGetPosition(sender, out var p)) MediaMenu.Show(button, entry.Item, at: p);
            else MediaMenu.Show(button, entry.Item);
        };
        return button;
    }

    private static string Moved(TopChartEntry entry)
    {
        if (entry.IsNew) return "New to the chart";
        if (entry.Movement is not { } moved) return "";
        var name = ChartColumnView.MovementName(moved);
        return char.ToUpperInvariant(name[0]) + name[1..];
    }
}
