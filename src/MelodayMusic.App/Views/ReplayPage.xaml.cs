using MelodayMusic.Services;
using MelodayMusic.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MelodayMusic.Views;

/// <summary>Every month with any listening, newest first, as covers. Each opens as a page of its own, so Back returns here.</summary>
public sealed partial class ReplayPage : Page
{
    public ReplayPage()
    {
        var services = App.Services;
        ViewModel = new ReplayViewModel(services.GetRequiredService<ListeningService>().Log, services.GetRequiredService<Core.Services.PlexSession>(),
            services.GetRequiredService<ArtworkService>(), services.GetRequiredService<ILogger<ReplayViewModel>>());
        InitializeComponent();
    }

    public ReplayViewModel ViewModel { get; }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _ = ViewModel.LoadAsync();
    }

    private void OnMonthClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ReplayMonth month)
            App.Services.GetRequiredService<NavigationService>().Navigate(typeof(ReplayMonthPage), new DateOnly(month.Year, month.Month, 1));
    }
}
