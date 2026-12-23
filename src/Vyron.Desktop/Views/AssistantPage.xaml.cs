using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Vyron.Desktop.ViewModels;
using Windows.System;

namespace Vyron.Desktop.Views;

public sealed partial class AssistantPage : Page
{
    public AssistantPage()
    {
        ViewModel = App.Services.GetRequiredService<AssistantViewModel>();
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required;
        ViewModel.MessageAdded += (_, _) => ScrollToEnd();
    }

    public AssistantViewModel ViewModel { get; }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.OnNavigatedToAsync(e.Parameter);
        InputBox.Focus(FocusState.Programmatic);
    }

    private void OnInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && ViewModel.SendCommand.CanExecute(null))
        {
            e.Handled = true;
            ViewModel.SendCommand.Execute(null);
        }
    }

    private void OnSuggestionClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string question })
        {
            ViewModel.AskSuggestionCommand.Execute(question);
        }
    }

    private void ScrollToEnd() =>
        DispatcherQueue.TryEnqueue(() => ChatScroller.ChangeView(null, ChatScroller.ScrollableHeight, null, disableAnimation: true));
}
