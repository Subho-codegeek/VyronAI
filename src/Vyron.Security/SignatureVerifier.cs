using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;
using Vyron.Core.Abstractions;
using Vyron.Core.Models;
using static Vyron.Security.Native.WinTrustNative;

namespace Vyron.Security;

/// <summary>
/// Offline Authenticode verification (embedded signatures, then Windows catalog signatures).
/// Revocation checks and network retrieval are disabled so verification never contacts the internet.
/// Results are cached per file path, size and last-write time.
/// </summary>
public sealed unsafe class SignatureVerifier : ISignatureVerifier
{
    private readonly ConcurrentDictionary<(string Path, long Size, long Ticks), SignatureInfo> _cache = new();
    private readonly ILogger<SignatureVerifier> _logger;

    public SignatureVerifier(ILogger<SignatureVerifier> logger) => _logger = logger;

    public SignatureInfo Verify(string filePath)
    {
        FileInfo info;
        try
        {
            info = new FileInfo(filePath);
            if (!info.Exists)
            {
                return SignatureInfo.Unavailable;
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or ArgumentException or NotSupportedException)
        {
            return SignatureInfo.Unavailable;
        }

        var key = (info.FullName.ToUpperInvariant(), info.Length, info.LastWriteTimeUtc.Ticks);
        if (_cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        SignatureInfo result;
        try
        {
            result = VerifyUncached(info.FullName);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Signature verification failed for {Path}", filePath);
            result = SignatureInfo.Unavailable;
        }

        if (_cache.Count > 4000)
        {
            _cache.Clear();
        }
        _cache[key] = result;
        return result;
    }

    private static SignatureInfo VerifyUncached(string path)
    {
        var embedded = VerifyEmbedded(path, out var signer);
        if (embedded == 0)
        {
            return new SignatureInfo(SignatureState.Valid, signer, false);
        }

        if (embedded is TRUST_E_NOSIGNATURE or TRUST_E_SUBJECT_FORM_UNKNOWN or TRUST_E_PROVIDER_UNKNOWN)
        {
            var catalog = VerifyCatalog(path, "SHA256") ?? VerifyCatalog(path, null);
            return catalog ?? new SignatureInfo(SignatureState.NotSigned, null, false);
        }

        return new SignatureInfo(SignatureState.Invalid, null, false);
    }

    private static int VerifyEmbedded(string path, out string? signer)
    {
        signer = null;
        fixed (char* pPath = path)
        {
            var fileInfo = new WINTRUST_FILE_INFO
            {
                cbStruct = (uint)sizeof(WINTRUST_FILE_INFO),
                pcwszFilePath = pPath,
            };
            var data = CreateTrustData(WTD_CHOICE_FILE, &fileInfo);
            var action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
            var result = WinVerifyTrust(-1, &action, &data);
            try
            {
                if (result == 0)
                {
                    signer = GetSigner(data.hWVTStateData);
                }
            }
            finally
            {
                data.dwStateAction = WTD_STATEACTION_CLOSE;
                WinVerifyTrust(-1, &action, &data);
            }
            return result;
        }
    }

    private static SignatureInfo? VerifyCatalog(string path, string? hashAlgorithm)
    {
        if (!CryptCATAdminAcquireContext2(out var catAdmin, null, hashAlgorithm, 0, 0))
        {
            return null;
        }

        try
        {
            using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            uint hashSize = 0;
            CryptCATAdminCalcHashFromFileHandle2(catAdmin, file, ref hashSize, null, 0);
            if (hashSize == 0 || hashSize > 128)
            {
                return null;
            }

            var hash = stackalloc byte[(int)hashSize];
            if (!CryptCATAdminCalcHashFromFileHandle2(catAdmin, file, ref hashSize, hash, 0))
            {
                return null;
            }

            var catInfo = CryptCATAdminEnumCatalogFromHash(catAdmin, hash, hashSize, 0, null);
            if (catInfo == 0)
            {
                return null;
            }

            try
            {
                var catalog = new CATALOG_INFO { cbStruct = (uint)sizeof(CATALOG_INFO) };
                if (!CryptCATCatalogInfoFromContext(catInfo, &catalog, 0))
                {
                    return null;
                }

                var memberTag = Convert.ToHexString(new ReadOnlySpan<byte>(hash, (int)hashSize));
                var catalogPath = new string(catalog.wszCatalogFile);
                fixed (char* pCatalog = catalogPath)
                fixed (char* pTag = memberTag)
                fixed (char* pPath = path)
                {
                    var info = new WINTRUST_CATALOG_INFO
                    {
                        cbStruct = (uint)sizeof(WINTRUST_CATALOG_INFO),
                        pcwszCatalogFilePath = pCatalog,
                        pcwszMemberTag = pTag,
                        pcwszMemberFilePath = pPath,
                        hMemberFile = file.DangerousGetHandle(),
                        pbCalculatedFileHash = hash,
                        cbCalculatedFileHash = hashSize,
                        hCatAdmin = catAdmin,
                    };
                    var data = CreateTrustData(WTD_CHOICE_CATALOG, &info);
                    var action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
                    var result = WinVerifyTrust(-1, &action, &data);
                    string? signer = null;
                    try
                    {
                        if (result == 0)
                        {
                            signer = GetSigner(data.hWVTStateData);
                        }
                    }
                    finally
                    {
                        data.dwStateAction = WTD_STATEACTION_CLOSE;
                        WinVerifyTrust(-1, &action, &data);
                    }

                    return result == 0
                        ? new SignatureInfo(SignatureState.Valid, signer, true)
                        : new SignatureInfo(SignatureState.Invalid, null, true);
                }
            }
            finally
            {
                CryptCATAdminReleaseCatalogContext(catAdmin, catInfo, 0);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            CryptCATAdminReleaseContext(catAdmin, 0);
        }
    }

    private static WINTRUST_DATA CreateTrustData(uint unionChoice, void* union) => new()
    {
        cbStruct = (uint)sizeof(WINTRUST_DATA),
        dwUIChoice = WTD_UI_NONE,
        fdwRevocationChecks = WTD_REVOKE_NONE,
        dwUnionChoice = unionChoice,
        pUnion = union,
        dwStateAction = WTD_STATEACTION_VERIFY,
        dwProvFlags = WTD_REVOCATION_CHECK_NONE | WTD_CACHE_ONLY_URL_RETRIEVAL | WTD_DISABLE_MD2_MD4,
    };

    private static string? GetSigner(nint stateData)
    {
        if (stateData == 0)
        {
            return null;
        }
        var provData = WTHelperProvDataFromStateData(stateData);
        if (provData == 0)
        {
            return null;
        }
        var signer = WTHelperGetProvSignerFromChain(provData, 0, false, 0);
        if (signer is null || signer->csCertChain == 0 || signer->pasCertChain is null)
        {
            return null;
        }
        var cert = signer->pasCertChain[0].pCert;
        if (cert == 0)
        {
            return null;
        }

        var buffer = stackalloc char[256];
        var length = CertGetNameString(cert, CERT_NAME_SIMPLE_DISPLAY_TYPE, 0, null, buffer, 256);
        return length > 1 ? new string(buffer, 0, (int)length - 1) : null;
    }
}
