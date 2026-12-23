using System.Buffers;
using System.Security.Cryptography;
using Vyron.Core.Abstractions;

namespace Vyron.AI.Models;

public sealed class FileHasher : IFileHasher
{
    public async Task<string> ComputeSha256Async(string filePath, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        const int bufferSize = 1024 * 1024;
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(bufferSize);
        try
        {
            var total = stream.Length;
            long processed = 0;
            var lastReport = 0L;
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(0, bufferSize), cancellationToken).ConfigureAwait(false)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                processed += read;
                if (progress is not null && total > 0 && processed - lastReport >= 32 * 1024 * 1024)
                {
                    lastReport = processed;
                    progress.Report((double)processed / total);
                }
            }
            progress?.Report(1);
            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
