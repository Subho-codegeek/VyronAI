using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;

namespace Vyron.AI.Models;

public sealed class ModelDownloadException(string message, Exception? inner = null, bool isTransient = false) : Exception(message, inner)
{
    public bool IsTransient { get; } = isTransient;
}

/// <summary>
/// Resumable HTTPS downloader. Resumes partial files with HTTP Range requests, retries transient
/// failures with exponential backoff, enforces the expected size and reports speed and ETA.
/// The caller verifies the SHA-256 checksum before the file is ever used.
/// </summary>
public sealed class ModelDownloader : IModelDownloader, IDisposable
{
    private const int MaxAttempts = 6;
    private const int ERROR_DISK_FULL = unchecked((int)0x80070070);
    private const int ERROR_HANDLE_DISK_FULL = unchecked((int)0x80070027);
    private static readonly TimeSpan ReadIdleTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(250);

    private readonly HttpClient _http;
    private readonly ILogger<ModelDownloader> _logger;
    private readonly bool _ownsClient;

    public ModelDownloader(ILogger<ModelDownloader> logger) : this(CreateClient(), logger, ownsClient: true) { }

    internal ModelDownloader(HttpClient http, ILogger<ModelDownloader> logger, bool ownsClient = false)
    {
        _http = http;
        _logger = logger;
        _ownsClient = ownsClient;
    }

    internal Func<int, TimeSpan> RetryDelay { get; set; } = attempt => TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, attempt)));

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(30),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        };
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Vyron", "1.0"));
        return client;
    }

    public async Task DownloadAsync(ModelDescriptor descriptor, string partialFilePath, IReadOnlyList<string> trustedHosts,
        IProgress<ModelDownloadProgress>? progress, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(descriptor.DownloadUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new ModelDownloadException("The model download URL must use HTTPS.");
        }
        if (!trustedHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
        {
            throw new ModelDownloadException($"The download host {uri.Host} is not trusted by the model manifest.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(partialFilePath)!);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await DownloadOnceAsync(descriptor, uri, partialFilePath, progress, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (IsTransient(ex, cancellationToken) && attempt < MaxAttempts)
            {
                var delay = RetryDelay(attempt);
                _logger.LogWarning(ex, "Model download interrupted (attempt {Attempt}/{Max}); retrying in {Delay}s", attempt, MaxAttempts, delay.TotalSeconds);
                var existing = File.Exists(partialFilePath) ? new FileInfo(partialFilePath).Length : 0;
                progress?.Report(new ModelDownloadProgress(descriptor.Id, ModelDownloadStage.Downloading, existing, descriptor.SizeBytes, 0, null,
                    $"Connection interrupted. Retrying ({attempt}/{MaxAttempts - 1})..."));
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException ex) when (ex.HResult is ERROR_DISK_FULL or ERROR_HANDLE_DISK_FULL)
            {
                throw new ModelDownloadException("There is not enough free disk space to finish downloading the model.", ex);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException && !cancellationToken.IsCancellationRequested)
            {
                throw new ModelDownloadException("The model could not be downloaded. Check your internet connection and try again. " + ex.Message, ex, isTransient: true);
            }
        }
    }

    private async Task DownloadOnceAsync(ModelDescriptor descriptor, Uri uri, string partialPath, IProgress<ModelDownloadProgress>? progress, CancellationToken cancellationToken)
    {
        var existing = File.Exists(partialPath) ? new FileInfo(partialPath).Length : 0;
        if (existing > descriptor.SizeBytes)
        {
            File.Delete(partialPath);
            existing = 0;
        }
        if (existing == descriptor.SizeBytes)
        {
            return;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (existing > 0)
        {
            request.Headers.Range = new RangeHeaderValue(existing, null);
        }

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (response.RequestMessage?.RequestUri is { } finalUri && finalUri.Scheme != Uri.UriSchemeHttps)
        {
            throw new ModelDownloadException("The download was redirected to an insecure (non-HTTPS) location and was stopped.");
        }

        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            // The partial file is unusable (e.g. the remote file changed); start over.
            File.Delete(partialPath);
            throw new HttpRequestException("The server rejected the resume request; restarting the download.");
        }

        if ((int)response.StatusCode is 401 or 403 or 404 or 410)
        {
            throw new ModelDownloadException($"The model is not available at the configured location (HTTP {(int)response.StatusCode}). Check the model manifest.");
        }

        response.EnsureSuccessStatusCode();

        var append = false;
        if (existing > 0 && response.StatusCode == HttpStatusCode.PartialContent)
        {
            var range = response.Content.Headers.ContentRange;
            if (range?.From != existing || (range.Length is { } total && total != descriptor.SizeBytes))
            {
                File.Delete(partialPath);
                throw new HttpRequestException("The server returned an unexpected byte range; restarting the download.");
            }
            append = true;
        }
        else
        {
            existing = 0;
        }

        if (response.Content.Headers.ContentLength is { } length && existing + length != descriptor.SizeBytes)
        {
            throw new ModelDownloadException(
                $"The server reported a file size ({existing + length:N0} bytes) that does not match the manifest ({descriptor.SizeBytes:N0} bytes). The download was stopped.");
        }

        await using var file = new FileStream(partialPath, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous);
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            var received = existing;
            var stopwatch = Stopwatch.StartNew();
            var lastReport = TimeSpan.Zero;
            var windowStartBytes = received;
            var windowStart = TimeSpan.Zero;
            double speed = 0;

            while (true)
            {
                idle.CancelAfter(ReadIdleTimeout);
                int read;
                try
                {
                    read = await body.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new TimeoutException("No data was received for 60 seconds.");
                }

                if (read == 0)
                {
                    break;
                }

                received += read;
                if (received > descriptor.SizeBytes)
                {
                    throw new ModelDownloadException("The server sent more data than expected. The download was stopped.");
                }
                await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);

                var elapsed = stopwatch.Elapsed;
                if (elapsed - lastReport >= ProgressInterval)
                {
                    var windowSeconds = (elapsed - windowStart).TotalSeconds;
                    if (windowSeconds >= 1)
                    {
                        var instant = (received - windowStartBytes) / windowSeconds;
                        speed = speed <= 0 ? instant : (speed * 0.7) + (instant * 0.3);
                        windowStartBytes = received;
                        windowStart = elapsed;
                    }
                    lastReport = elapsed;
                    TimeSpan? eta = speed > 1 ? TimeSpan.FromSeconds((descriptor.SizeBytes - received) / speed) : null;
                    progress?.Report(new ModelDownloadProgress(descriptor.Id, ModelDownloadStage.Downloading, received, descriptor.SizeBytes, speed, eta));
                }
            }

            await file.FlushAsync(cancellationToken).ConfigureAwait(false);
            if (received != descriptor.SizeBytes)
            {
                throw new IOException($"The download ended early ({received:N0} of {descriptor.SizeBytes:N0} bytes).");
            }
            progress?.Report(new ModelDownloadProgress(descriptor.Id, ModelDownloadStage.Downloading, received, descriptor.SizeBytes, speed, TimeSpan.Zero));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static bool IsTransient(Exception ex, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        return ex switch
        {
            ModelDownloadException m => m.IsTransient,
            HttpRequestException h => h.StatusCode is null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
                or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout or HttpStatusCode.InternalServerError,
            TimeoutException => true,
            IOException io => io.HResult is not (ERROR_DISK_FULL or ERROR_HANDLE_DISK_FULL),
            _ => false,
        };
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _http.Dispose();
        }
    }
}
