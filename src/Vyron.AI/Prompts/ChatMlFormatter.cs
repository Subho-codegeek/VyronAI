using System.Text;
using Vyron.Core.Models;

namespace Vyron.AI.Prompts;

/// <summary>
/// Formats prompts in Qwen3's ChatML layout. The assistant turn is pre-filled with an empty think block,
/// which is how Qwen3's own template disables "thinking" mode for fast, direct answers.
/// </summary>
public static class ChatMlFormatter
{
    public const string EndOfTurn = "<|im_end|>";

    public static string Format(InferenceRequest request)
    {
        var sb = new StringBuilder();
        sb.Append("<|im_start|>system\n").Append(request.SystemPrompt.Trim()).Append(EndOfTurn).Append('\n');
        foreach (var message in request.Messages)
        {
            if (message.Role == ChatRole.System)
            {
                continue;
            }
            var role = message.Role == ChatRole.User ? "user" : "assistant";
            var content = message.Role == ChatRole.User
                ? PromptLibrary.Sanitize(message.Content, 4000) ?? string.Empty
                : StripThinking(message.Content);
            sb.Append("<|im_start|>").Append(role).Append('\n').Append(content).Append(EndOfTurn).Append('\n');
        }
        sb.Append("<|im_start|>assistant\n<think>\n\n</think>\n\n");
        return sb.ToString();
    }

    public static string StripThinking(string text)
    {
        var start = text.IndexOf("<think>", StringComparison.Ordinal);
        while (start >= 0)
        {
            var end = text.IndexOf("</think>", start, StringComparison.Ordinal);
            text = end < 0 ? text[..start] : text[..start] + text[(end + "</think>".Length)..];
            start = text.IndexOf("<think>", StringComparison.Ordinal);
        }
        return text.Replace(EndOfTurn, string.Empty, StringComparison.Ordinal).Trim();
    }
}
