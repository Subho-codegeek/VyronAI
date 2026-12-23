using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Vyron.Desktop.Views;

namespace Vyron.Desktop.Services;

public sealed class NavigationService
{
    private static readonly Dictionary<string, Type> Pages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["dashboard"] = typeof(DashboardPage),
        ["scan"] = typeof(ScanPage),
        ["processes"] = typeof(ProcessesPage),
        ["startup"] = typeof(StartupPage),
        ["services"] = typeof(ServicesPage),
        ["assistant"] = typeof(AssistantPage),
        ["history"] = typeof(HistoryPage),
        ["models"] = typeof(ModelManagerPage),
        ["settings"] = typeof(SettingsPage),
    };

    private Frame? _content;
    private Frame? _onboarding;
    private NavigationView? _nav;

    public void Attach(Frame content, Frame onboarding, NavigationView nav)
    {
        _content = content;
        _onboarding = onboarding;
        _nav = nav;
    }

    public void NavigateTo(string key, object? parameter = null)
    {
        if (Pages.TryGetValue(key, out var page))
        {
            NavigateTo(page, parameter);
            SyncSelection(key);
        }
    }

    public void NavigateTo(Type pageType, object? parameter = null)
    {
        if (_content is null)
        {
            return;
        }
        if (_content.CurrentSourcePageType == pageType && parameter is null)
        {
            return;
        }
        _content.Navigate(pageType, parameter, new EntranceNavigationTransitionInfo());
    }

    public void ShowOnboarding()
    {
        _onboarding?.Navigate(typeof(OnboardingPage));
    }

    private void SyncSelection(string key)
    {
        if (_nav is null)
        {
            return;
        }
        if (key.Equals("settings", StringComparison.OrdinalIgnoreCase))
        {
            if (_nav.SettingsItem is NavigationViewItem settings && !ReferenceEquals(_nav.SelectedItem, settings))
            {
                _nav.SelectedItem = settings;
            }
            return;
        }
        var item = _nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => key.Equals(i.Tag as string, StringComparison.OrdinalIgnoreCase));
        if (item is not null && !ReferenceEquals(_nav.SelectedItem, item))
        {
            _nav.SelectedItem = item;
        }
    }
}
