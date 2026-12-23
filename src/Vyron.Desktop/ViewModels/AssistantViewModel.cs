using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using Vyron.Desktop.Services;

namespace Vyron.Desktop.ViewModels;

public sealed partial class ChatMessageViewModel(ChatRole role, string text) : ObservableObject
{
    public ChatRole Role { get; } = role;
    public bool IsUser => Role == ChatRole.User;
    public bool IsAssistant => Role == ChatRole.Assistant;
    public string Author => IsUser ? Loc.Get("Assistant_AuthorYou") : "Vyron";
    public DateTimeOffset Timestamp { get; } = DateTimeOffset.Now;
    public string TimeText => Timestamp.LocalDateTime.ToString("t");

    [ObservableProperty]
    public partial string Text { get; set; } = text;

    [ObservableProperty]
    public partial bool IsStreaming { get; set; }
}

public sealed partial class AssistantViewModel : PageViewModel
{
    private static readonly TimeSpan UiUpdateInterval = TimeSpan.FromMilliseconds(60);
    private readonly IAssistantService _assistant;
    private readonly ILocalInferenceEngine _engine;
    private readonly UiDispatcher _dispatcher;
    private readonly NavigationService _navigation;
    private readonly ILogger<AssistantViewModel> _logger;
    private CancellationTokenSource? _cts;

    public AssistantViewModel(IAssistantService assistant, ILocalInferenceEngine engine, UiDispatcher dispatcher, NavigationService navigation, ILogger<AssistantViewModel> logger)
    {
        _assistant = assistant;
        _engine = engine;
        _dispatcher = dispatcher;
        _navigation = navigation;
        _logger = logger;
        _engine.StateChanged += (_, _) => _dispatcher.Post(UpdateEngineStatus);
    }

    public ObservableCollection<ChatMessageViewModel> Messages { get; } = [];

    public IReadOnlyList<string> Suggestions { get; } =
    [
        Loc.Get("Assistant_Suggestion_Ram"),
        Loc.Get("Assistant_Suggestion_UnnecessaryApps"),
        Loc.Get("Assistant_Suggestion_Cpu"),
        Loc.Get("Assistant_Suggestion_Optimize"),
        Loc.Get("Assistant_Suggestion_Slower"),
    ];

    [ObservableProperty] public partial string InputText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsGenerating { get; set; }
    [ObservableProperty] public partial bool IsAiAvailable { get; set; }
    [ObservableProperty] public partial string EngineStatus { get; set; } = string.Empty;

    public event EventHandler? MessageAdded;

    public override async Task OnNavigatedToAsync(object? parameter)
    {
        IsAiAvailable = await _assistant.IsAiAvailableAsync(CancellationToken.None);
        UpdateEngineStatus();
        if (Messages.Count == 0)
        {
            Messages.Add(new ChatMessageViewModel(ChatRole.Assistant, IsAiAvailable
                ? Loc.Get("Assistant_GreetingAi")
                : Loc.Get("Assistant_GreetingRuleBased")));
        }
    }

    [RelayCommand]
    private Task SendAsync() => AskAsync(InputText);

    [RelayCommand]
    private Task AskSuggestionAsync(string question) => AskAsync(question);

    [RelayCommand]
    private void Stop() => _cts?.Cancel();

    [RelayCommand]
    private void Clear()
    {
        if (IsGenerating)
        {
            return;
        }
        Messages.Clear();
        _ = OnNavigatedToAsync(null);
    }

    [RelayCommand]
    private void OpenModelManager() => _navigation.NavigateTo("models");

    private async Task AskAsync(string question)
    {
        question = question?.Trim() ?? string.Empty;
        if (question.Length == 0 || IsGenerating)
        {
            return;
        }

        var history = Messages
            .Skip(1)
            .Where(m => !m.IsStreaming)
            .Select(m => new ChatMessage(m.Role, m.Text))
            .ToList();

        InputText = string.Empty;
        Messages.Add(new ChatMessageViewModel(ChatRole.User, question));
        var answer = new ChatMessageViewModel(ChatRole.Assistant, string.Empty) { IsStreaming = true };
        Messages.Add(answer);
        MessageAdded?.Invoke(this, EventArgs.Empty);

        IsGenerating = true;
        _cts = new CancellationTokenSource();
        var buffer = new StringBuilder();
        var lastFlush = DateTime.UtcNow;
        try
        {
            await Task.Run(async () =>
            {
                await foreach (var piece in _assistant.AskAsync(question, history, _cts.Token))
                {
                    lock (buffer)
                    {
                        buffer.Append(piece);
                    }
                    if (DateTime.UtcNow - lastFlush >= UiUpdateInterval)
                    {
                        lastFlush = DateTime.UtcNow;
                        Flush(answer, buffer);
                    }
                }
            });
        }
        catch (OperationCanceledException)
        {
            lock (buffer)
            {
                buffer.Append(buffer.Length == 0 ? Loc.Get("Assistant_Stopped") : " …" + Loc.Get("Assistant_Stopped"));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Assistant request failed");
            lock (buffer)
            {
                buffer.Append("\n\n" + Loc.Format("Assistant_AnswerFailed", ex.Message));
            }
        }
        finally
        {
            await _dispatcher.RunAsync(() =>
            {
                lock (buffer)
                {
                    answer.Text = buffer.Length == 0 ? Loc.Get("Assistant_NoAnswer") : Clean(buffer.ToString()).Trim();
                }
                answer.IsStreaming = false;
                IsGenerating = false;
                MessageAdded?.Invoke(this, EventArgs.Empty);
            });
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void Flush(ChatMessageViewModel answer, StringBuilder buffer)
    {
        string text;
        lock (buffer)
        {
            text = Clean(buffer.ToString());
        }
        _dispatcher.Post(() =>
        {
            answer.Text = text;
            MessageAdded?.Invoke(this, EventArgs.Empty);
        });
    }

    // Chat bubbles show plain text, so Markdown bold markers from the model would appear literally.
    private static string Clean(string text) => text.Replace("**", string.Empty, StringComparison.Ordinal);

    private void UpdateEngineStatus() => EngineStatus = _engine.State switch
    {
        InferenceEngineState.Loading => Loc.Get("Assistant_EngineLoading"),
        InferenceEngineState.Busy => Loc.Get("Assistant_EngineGenerating"),
        InferenceEngineState.Ready => Loc.Format("Assistant_EngineLoaded", _engine.LoadedModelId),
        InferenceEngineState.Error => Loc.Format("Assistant_EngineError", _engine.LastError),
        _ => IsAiAvailable ? Loc.Get("Assistant_EngineIdle") : Loc.Get("Assistant_EngineRuleBased"),
    };
}
