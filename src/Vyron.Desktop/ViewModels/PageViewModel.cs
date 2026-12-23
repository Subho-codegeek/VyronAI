using CommunityToolkit.Mvvm.ComponentModel;

namespace Vyron.Desktop.ViewModels;

public abstract partial class PageViewModel : ObservableObject
{
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    public virtual Task OnNavigatedToAsync(object? parameter) => Task.CompletedTask;

    public virtual void OnNavigatedFrom()
    {
    }
}
