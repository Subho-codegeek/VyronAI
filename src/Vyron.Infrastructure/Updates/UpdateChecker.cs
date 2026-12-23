using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Vyron.Infrastructure.Updates;

public sealed record UpdateInfo(Version LatestVersion, bool IsNewer, string ReleasePageUrl);

/// <summary>
/// Looks up the latest GitHub release when the user asks. It never downloads or runs anything: the user
/// is sent to the release page. Only the request itself reaches GitHub; nothing about this PC is sent.
/// </summary>
public sealed class UpdateChecker : IDisposable
{
    public const string RepositoryUrl = "https://github.com/Subho-codegeek/VyronAI";
    public const string ReleasesUrl = RepositoryUrl + "/releases/latest";
    private const string LatestReleaseApi = "https://api.github.com/repos/Subho-codegeek/VyronAI/releases/latest";

    private readonly HttpClient _http;
    private readonly bool _ownsClient;
    private readonly ILogger<UpdateChecker> _logger;

    public UpdateChecker(ILogger<UpdateChecker> logger)
        : this(new HttpClient { Timeout = TimeSpan.FromSeconds(15) }, logger, ownsClient: true)
    {
    }

    internal UpdateChecker(HttpClient http, ILogger<UpdateChecker> logger, bool ownsClient = false)
    {
        _http = http;
        _ownsClient = ownsClient;
        _logger = logger;
    }

    public async Task<UpdateInfo> CheckAsync(Version currentVersion, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApi);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Vyron", currentVersion.ToString(3)));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);

        var tag = json.RootElement.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() : null;
        if (!TryParseVersion(tag, out var latest))
        {
            throw new InvalidDataException($"The latest release has an unexpected version tag '{tag}'.");
        }
        var current = new Version(currentVersion.Major, currentVersion.Minor, Math.Max(0, currentVersion.Build));
        _logger.LogInformation("Update check: current {Current}, latest {Latest}", current, latest);
        // The page URL is fixed rather than taken from the response, so a tampered reply can't redirect the user.
        return new UpdateInfo(latest, latest > current, ReleasesUrl);
    }

    internal static bool TryParseVersion(string? tag, out Version version)
    {
        version = new Version(0, 0, 0);
        var text = tag?.Trim().TrimStart('v', 'V');
        if (string.IsNullOrEmpty(text) || !Version.TryParse(text.Split('-', '+')[0], out var parsed))
        {
            return false;
        }
        version = new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build));
        return true;
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _http.Dispose();
        }
    }
}
