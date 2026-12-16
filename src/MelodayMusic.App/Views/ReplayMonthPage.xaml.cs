using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MelodayMusic.Views;

/// <summary>One month of Monthly Replay. The parameter is the first of the month.</summary>
public sealed partial class ReplayMonthPage : Page
{
    public ReplayMonthPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not DateOnly month) return;
        Header.Title = month.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
        // Picked from the covers it opens at the top; coming back from an artist or album keeps the place.
        if (e.NavigationMode == NavigationMode.New) Report.ScrollToTop();
        Report.Show(month.Year, month.Month);
    }

    private async void OnShareClick(object sender, RoutedEventArgs e) => await Report.ShareAsync();
}
