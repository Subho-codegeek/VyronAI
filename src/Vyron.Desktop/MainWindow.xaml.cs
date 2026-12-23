using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Vyron.Desktop.Services;
using Vyron.Desktop.ViewModels;
using Vyron.Desktop.Views;
using Windows.Graphics;

namespace Vyron.Desktop;

public sealed partial class MainWindow : Window
{
    private readonly NavigationService _navigation;

    public MainWindow(ShellViewModel viewModel, NavigationService navigation, NotificationService notifications)
    {
        ViewModel = viewModel;
        _navigation = navigation;
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        if (MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop();
        }

        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Vyron.ico"));
        AppWindow.Resize(new SizeInt32(1360, 880));
        if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = 980;
            presenter.PreferredMinimumHeight = 640;
        }

        navigation.Attach(ContentFrame, OnboardingFrame, NavView);
        notifications.Attach(GlobalInfoBar);
    }

    public ShellViewModel ViewModel { get; }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            _navigation.NavigateTo(typeof(SettingsPage));
            return;
        }
        if (args.SelectedItem is NavigationViewItem { Tag: string tag } && tag != "emergency")
        {
            _navigation.NavigateTo(tag);
        }
    }

    private async void OnNavigationItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer is NavigationViewItem { Tag: "emergency" })
        {
            await ViewModel.EmergencyStopCommand.ExecuteAsync(null);
        }
    }
}
