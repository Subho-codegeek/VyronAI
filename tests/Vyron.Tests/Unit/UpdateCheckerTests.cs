using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Vyron.Infrastructure.Updates;
using Vyron.Tests.TestSupport;

namespace Vyron.Tests.Unit;

public sealed class UpdateCheckerTests
{
    private static UpdateChecker Checker(HttpStatusCode status, string body, ScriptedHandler? capture = null)
    {
        var handler = capture ?? new ScriptedHandler((_, _) => new HttpResponseMessage(status) { Content = new StringContent(body) });
        return new UpdateChecker(new HttpClient(handler), NullLogger<UpdateChecker>.Instance);
    }

    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.4", "1.4.0")]
    [InlineData("v2.0.0-beta.1", "2.0.0")]
    public void Parses_release_tags(string tag, string expected)
    {
        Assert.True(UpdateChecker.TryParseVersion(tag, out var version));
        Assert.Equal(Version.Parse(expected), version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("latest")]
    public void Rejects_tags_that_are_not_versions(string? tag) => Assert.False(UpdateChecker.TryParseVersion(tag, out _));

    [Fact]
    public async Task Reports_a_newer_release_and_always_points_to_the_fixed_release_page()
    {
        var handler = new ScriptedHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"tag_name":"v1.1.0","html_url":"https://evil.example/download"}"""),
        });
        using var checker = Checker(HttpStatusCode.OK, string.Empty, handler);

        var result = await checker.CheckAsync(new Version(1, 0, 0, 0), TestContext.Current.CancellationToken);

        Assert.True(result.IsNewer);
        Assert.Equal(new Version(1, 1, 0), result.LatestVersion);
        Assert.Equal(UpdateChecker.ReleasesUrl, result.ReleasePageUrl);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("https", request.RequestUri!.Scheme);
        Assert.Equal("api.github.com", request.RequestUri.Host);
        Assert.NotEmpty(request.Headers.UserAgent);
    }

    [Fact]
    public async Task Same_or_older_release_is_not_an_update()
    {
        using var same = Checker(HttpStatusCode.OK, """{"tag_name":"v1.0.0"}""");
        Assert.False((await same.CheckAsync(new Version(1, 0, 0, 0), TestContext.Current.CancellationToken)).IsNewer);

        using var older = Checker(HttpStatusCode.OK, """{"tag_name":"v0.9.5"}""");
        Assert.False((await older.CheckAsync(new Version(1, 0, 0), TestContext.Current.CancellationToken)).IsNewer);
    }

    [Fact]
    public async Task Missing_release_or_bad_tag_fails_instead_of_guessing()
    {
        using var notFound = Checker(HttpStatusCode.NotFound, "{}");
        await Assert.ThrowsAsync<HttpRequestException>(() => notFound.CheckAsync(new Version(1, 0, 0), TestContext.Current.CancellationToken));

        using var badTag = Checker(HttpStatusCode.OK, """{"tag_name":"nightly"}""");
        await Assert.ThrowsAsync<InvalidDataException>(() => badTag.CheckAsync(new Version(1, 0, 0), TestContext.Current.CancellationToken));
    }
}
