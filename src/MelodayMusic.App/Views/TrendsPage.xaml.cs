using MelodayMusic.Controls;
using MelodayMusic.Core.Trends;
using MelodayMusic.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MelodayMusic.Views;

public sealed partial class TrendsPage : Page
{
    private static readonly IReadOnlyList<ChipTab> Periods =
    [
        new(nameof(TrendPeriod.Week), "This Week"),
        new(nameof(TrendPeriod.Month), "This Month"),
        new(nameof(TrendPeriod.Year), "This Year"),
        new(nameof(TrendPeriod.AllTime), "All Time"),
    ];

    public TrendsPage()
    {
        InitializeComponent();
        PeriodTabs.ItemsSource = Periods;
        PeriodTabs.SelectedItem = Periods[1];
        PeriodTabs.RegisterPropertyChangedCallback(ChipTabs.SelectedItemProperty, (_, _) => ShowPeriod());
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ShowPeriod();
    }

    private void ShowPeriod()
    {
        if (PeriodTabs.SelectedItem is ChipTab tab) Report.Show(Enum.Parse<TrendPeriod>(tab.Key));
    }

    private async void OnShareClick(object sender, RoutedEventArgs e) => await Report.ShareAsync();

    private void OnReplayClick(object sender, RoutedEventArgs e) => App.Services.GetRequiredService<NavigationService>().Navigate(typeof(ReplayPage));
}
