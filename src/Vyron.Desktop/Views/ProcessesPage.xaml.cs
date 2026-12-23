using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Vyron.Desktop.ViewModels;

namespace Vyron.Desktop.Views;

public sealed partial class ProcessesPage : Page
{
    public ProcessesPage()
    {
        ViewModel = App.Services.GetRequiredService<ProcessesViewModel>();
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required;
    }

    public ProcessesViewModel ViewModel { get; }

    private const double MinimumTableWidth = 1000;

    // The table scrolls horizontally on narrow windows; an explicit width keeps star-sized columns aligned across rows.
    private void OnTableScrollerSizeChanged(object sender, Microsoft.UI.Xaml.SizeChangedEventArgs e)
    {
        TableGrid.Width = Math.Max(MinimumTableWidth, e.NewSize.Width);
        TableGrid.Height = e.NewSize.Height;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.OnNavigatedToAsync(e.Parameter);
    }
}
