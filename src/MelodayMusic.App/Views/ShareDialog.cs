using MelodayMusic.Controls;
using MelodayMusic.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;

namespace MelodayMusic.Views;

/// <summary>Turns a period's listening into a picture: pick a style, a shape and a colour, then save or copy it.</summary>
public static class ShareDialog
{
    private static readonly ChipTab[] Shapes = [new(nameof(ShareShape.Story), "Story"), new(nameof(ShareShape.Square), "Square")];

    // The last picks, so a second card starts where the first one left off.
    private static ShareStyle _style;
    private static ShareShape _shape;

    public static async Task ShowAsync(ShareStats stats, uint? photo, XamlRoot? root = null)
    {
        var log = App.Services.GetRequiredService<ILogger<LibraryActions>>();
        var resources = Application.Current.Resources;
        var styles = stats.Styles.Select(s => new ChipTab(s.ToString(), s.ToString())).ToArray();
        if (styles.Length == 0) return;
        var colours = ShareColours.For(photo);

        var dialog = Dialogs.Create("Share Your Listening", root);
        Dialogs.Wide(dialog, 940);
        dialog.PrimaryButtonText = "Save Image";
        dialog.SecondaryButtonText = "Copy Image";
        dialog.CloseButtonText = "Done";

        var style = new ChipTabs { ItemsSource = styles, SelectedItem = styles.FirstOrDefault(s => s.Key == _style.ToString()) ?? styles[0], AutomationLabel = "Style" };
        var shape = new ChipTabs { ItemsSource = Shapes, SelectedItem = Shapes[(int)_shape], AutomationLabel = "Shape" };
        ShareStyle PickedStyle() => Enum.Parse<ShareStyle>(((ChipTab)style.SelectedItem!).Key);
        ShareShape PickedShape() => Enum.Parse<ShareShape>(((ChipTab)shape.SelectedItem!).Key);

        // The five styles keep their full width and the preview takes what's left, above them when that's too little.
        var tall = Dialogs.ContentHeight(520);
        var spare = Dialogs.ContentWidth(940) - 48 - UiScale.Size(40 + 456);
        var beside = spare >= UiScale.Size(200);
        if (!beside) tall = Math.Min(tall, UiScale.Size(264));
        var wide = Math.Min(tall, beside ? Math.Min(spare, UiScale.Size(360)) : UiScale.Size(360));
        var picture = new Image { Stretch = Stretch.Fill };
        var card = new Border
        {
            CornerRadius = (CornerRadius)resources["MelodayRadiusThumb"],
            Background = (Brush)resources["MelodayPlaceholderBrush"],
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = picture,
        };
        var status = Dialogs.Note(string.Empty);
        AutomationProperties.SetLiveSetting(status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);

        var version = 0;
        async Task Preview()
        {
            var mine = ++version;
            status.Text = string.Empty;
            (_style, _shape) = (PickedStyle(), PickedShape());
            var size = ShareCard.SizeOf(_shape);
            var fit = Math.Min(wide / size.Width, tall / size.Height);
            try
            {
                var (drawn, look, tone) = (_style, _shape, colours);
                var scale = Math.Min(1, fit * (dialog.XamlRoot?.RasterizationScale ?? 1));
                var png = await Task.Run(() => ShareCard.RenderAsync(stats, drawn, look, tone, scale));
                if (mine != version) return;
                var image = new BitmapImage();
                using (var stream = await StreamOf(png)) await image.SetSourceAsync(stream);
                if (mine != version) return;
                (card.Width, card.Height) = (size.Width * fit, size.Height * fit);
                picture.Source = image;
                AutomationProperties.SetName(picture, $"{drawn} card for {stats.Period}");
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Drawing a share card failed");
                if (mine == version) status.Text = "Couldn't draw this one. Try another style.";
            }
        }

        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = UiScale.Size(4) };
        foreach (var c in ShareColours.All)
        {
            var swatch = new RadioButton
            {
                Style = (Style)resources["MelodaySwatchStyle"],
                Background = new SolidColorBrush(Paint(c.Ground)),
                Foreground = new SolidColorBrush(Paint(c.Day)),
                GroupName = "ShareColour",
                IsChecked = c == colours,
            };
            AutomationProperties.SetName(swatch, c.Name);
            ToolTipService.SetToolTip(swatch, c.Name);
            swatch.Checked += (_, _) => { colours = c; _ = Preview(); };
            swatches.Children.Add(swatch);
        }
        style.RegisterPropertyChangedCallback(ChipTabs.SelectedItemProperty, (_, _) => _ = Preview());
        shape.RegisterPropertyChangedCallback(ChipTabs.SelectedItemProperty, (_, _) => _ = Preview());

        StackPanel Choice(string label, FrameworkElement control) => new()
        {
            Spacing = UiScale.Size(8),
            Children = { new TextBlock { Text = label, Style = (Style)resources["MelodayBodyStrongText"] }, control },
        };
        var choices = new StackPanel
        {
            Spacing = UiScale.Size(24),
            VerticalAlignment = VerticalAlignment.Center,
            Children = { Choice("Style", style), Choice("Shape", shape), Choice("Colour", swatches), status },
        };
        var stage = new Grid { Width = wide, Height = tall, HorizontalAlignment = HorizontalAlignment.Center, Children = { card } };

        var layout = new Grid { ColumnSpacing = UiScale.Size(40), RowSpacing = UiScale.Size(24) };
        if (beside)
        {
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(choices, 1);
        }
        else
        {
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(choices, 1);
        }
        layout.Children.Add(stage);
        layout.Children.Add(choices);
        dialog.Content = new ScrollViewer { Content = layout, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        // Both leave the dialog open, so one visit can make several cards.
        async Task Make(ContentDialogButtonClickEventArgs args, string failed, Func<byte[], Task<string?>> use)
        {
            args.Cancel = true;
            dialog.IsPrimaryButtonEnabled = dialog.IsSecondaryButtonEnabled = false;
            try
            {
                var (drawn, look, tone) = (PickedStyle(), PickedShape(), colours);
                if (await use(await Task.Run(() => ShareCard.RenderAsync(stats, drawn, look, tone))) is { } done) status.Text = done;
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Exporting a share card failed");
                status.Text = failed;
            }
            finally { dialog.IsPrimaryButtonEnabled = dialog.IsSecondaryButtonEnabled = true; }
        }
        dialog.PrimaryButtonClick += async (_, args) => await Make(args, "Couldn't save the image. Try another folder.", png => SaveAsync(png, $"Meloday {stats.Period} {PickedStyle()}"));
        dialog.SecondaryButtonClick += async (_, args) => await Make(args, "Couldn't copy the image. Try again.", CopyAsync);

        _ = Preview();
        await dialog.ShowAsync();
        version++;
    }

    private static async Task<string?> SaveAsync(byte[] png, string name)
    {
        if (App.MainWindow is not { } window) return null;
        var picker = new Microsoft.Windows.Storage.Pickers.FileSavePicker(window.AppWindow.Id)
        {
            SuggestedStartLocation = Microsoft.Windows.Storage.Pickers.PickerLocationId.PicturesLibrary,
            SuggestedFileName = name,
            DefaultFileExtension = ".png",
        };
        picker.FileTypeChoices.Add("PNG image", [".png"]);
        if (await picker.PickSaveFileAsync() is not { Path: { Length: > 0 } path }) return null;
        await File.WriteAllBytesAsync(path, png);
        // A drive's root has no folder name.
        var folder = Path.GetFileName(Path.GetDirectoryName(path));
        return string.IsNullOrEmpty(folder) ? "Saved." : $"Saved to {folder}.";
    }

    private static async Task<string?> CopyAsync(byte[] png)
    {
        var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
        package.SetBitmap(RandomAccessStreamReference.CreateFromStream(await StreamOf(png)));
        Clipboard.SetContent(package);
        // Keeps the picture on the clipboard after Meloday closes.
        Clipboard.Flush();
        return "Copied. Paste it anywhere.";
    }

    private static async Task<InMemoryRandomAccessStream> StreamOf(byte[] png)
    {
        var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(png);
            await writer.StoreAsync();
            await writer.FlushAsync();
        }
        return stream;
    }

    private static Windows.UI.Color Paint(uint rgb) => Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}
