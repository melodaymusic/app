using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MelodayMusic.Views;

public sealed partial class NoticesPage : Page
{
    public NoticesPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        try
        {
            var assets = Path.Combine(AppContext.BaseDirectory, "Assets");
            NoticesText.Text = await File.ReadAllTextAsync(Path.Combine(assets, "THIRD-PARTY-NOTICES.txt"));
            var files = Directory.EnumerateFiles(assets, "*.txt", SearchOption.AllDirectories)
                .Where(path => Path.GetFileName(path).Contains("LICENSE", StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(path).Contains("NOTICES", StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(path).Equals("APACHE-2.0.txt", StringComparison.OrdinalIgnoreCase))
                .Where(path => Path.GetFileName(path) != "THIRD-PARTY-NOTICES.txt")
                .OrderBy(path => Path.GetRelativePath(assets, path), StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                var text = new TextBlock
                {
                    Text = await File.ReadAllTextAsync(file),
                    Style = (Style)Application.Current.Resources["MelodayBodyText"],
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                };
                LicenceFiles.Children.Add(new Expander
                {
                    Header = Path.GetRelativePath(assets, file),
                    Content = text,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            App.Services.GetRequiredService<ILogger<NoticesPage>>().LogWarning(ex, "Could not load notices and licences");
            NoticesText.Text = "The notices couldn't be loaded. Open Assets/THIRD-PARTY-NOTICES.txt in the app's installation folder.";
        }
    }
}
