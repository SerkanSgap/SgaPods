using System.Net.Http;
using System.Security.Cryptography;
using SgaPods.Core.Services;

namespace SgaPods.Windows.SystemIntegration;

public sealed record UpdateCheckResult(
    bool Succeeded,
    bool UpdateAvailable,
    string LatestVersion,
    string ReleaseUrl,
    string? ErrorMessage = null,
    string? InstallerDownloadUrl = null,
    string? ChecksumsDownloadUrl = null);

public sealed record InstallerDownloadResult(
    bool Succeeded,
    string? LocalInstallerPath,
    string? ErrorMessage = null);

public static class GitHubUpdateChecker
{
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/SerkanSgap/SgaPods/releases/latest";

    private static readonly HttpClient Http = CreateClient(TimeSpan.FromSeconds(8));
    private static readonly HttpClient DownloadHttp = CreateClient(TimeSpan.FromMinutes(5));

    private static HttpClient CreateClient(TimeSpan timeout)
    {
        var client = new HttpClient
        {
            Timeout = timeout
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SgaPods/1.2.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static bool IsNewerVersion(string currentVersion, string latestTag) =>
        ReleaseVersionComparer.IsNewerVersion(currentVersion, latestTag);

    public static async Task<UpdateCheckResult> CheckLatestAsync(
        string currentVersion,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using HttpResponseMessage response = await Http
                .GetAsync(LatestReleaseApiUrl, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(
                    Succeeded: false,
                    UpdateAvailable: false,
                    LatestVersion: string.Empty,
                    ReleaseUrl: string.Empty,
                    ErrorMessage: $"HTTP {(int)response.StatusCode}");
            }

            string json = await response.Content
                .ReadAsStringAsync(cancellationToken)
                .ConfigureAwait(false);

            ParsedReleaseManifest? manifest = ReleaseManifestParser.ParseReleaseJson(json, currentVersion);
            if (manifest is null)
            {
                return new UpdateCheckResult(false, false, string.Empty, string.Empty, "Missing or invalid release manifest.");
            }

            return new UpdateCheckResult(
                Succeeded: true,
                UpdateAvailable: manifest.IsNewer,
                LatestVersion: manifest.Version,
                ReleaseUrl: manifest.ReleaseUrl,
                InstallerDownloadUrl: manifest.InstallerUrl,
                ChecksumsDownloadUrl: manifest.ChecksumsUrl);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, false, string.Empty, string.Empty, ex.Message);
        }
    }

    public static async Task<InstallerDownloadResult> DownloadVerifiedInstallerAsync(
        string installerUrl,
        string? checksumsUrl,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!ReleaseManifestParser.IsAllowedGitHubHttpsUrl(installerUrl))
        {
            return new InstallerDownloadResult(false, null, "Untrusted installer download host.");
        }

        string? expectedHash = null;
        if (!string.IsNullOrWhiteSpace(checksumsUrl))
        {
            if (!ReleaseManifestParser.IsAllowedGitHubHttpsUrl(checksumsUrl))
            {
                return new InstallerDownloadResult(false, null, "Untrusted checksums host.");
            }

            try
            {
                string checksumsText = await Http.GetStringAsync(checksumsUrl, cancellationToken).ConfigureAwait(false);
                if (!ReleaseManifestParser.TryParseExpectedSha256(
                        checksumsText,
                        ReleaseManifestParser.InstallerAssetName,
                        out string parsedHash))
                {
                    return new InstallerDownloadResult(false, null, "Installer SHA-256 entry not found in SHA256SUMS.txt.");
                }

                expectedHash = parsedHash;
            }
            catch (Exception ex)
            {
                return new InstallerDownloadResult(false, null, $"Checksum download failed: {ex.Message}");
            }
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "SgaPods_Update");
        Directory.CreateDirectory(tempDir);
        string destPath = Path.Combine(tempDir, ReleaseManifestParser.InstallerAssetName);
        string partialPath = destPath + ".part";

        try
        {
            using HttpResponseMessage response = await DownloadHttp
                .GetAsync(installerUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return new InstallerDownloadResult(false, null, $"HTTP {(int)response.StatusCode}");
            }

            long? totalBytes = response.Content.Headers.ContentLength;
            await using (Stream remoteStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var localStream = new FileStream(partialPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                byte[] buffer = new byte[81920];
                long downloaded = 0;
                int read;
                while ((read = await remoteStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await localStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    downloaded += read;
                    if (totalBytes is > 0)
                    {
                        progress?.Report(Math.Clamp((double)downloaded / totalBytes.Value, 0.0, 1.0));
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(expectedHash))
            {
                string actualHash;
                await using (FileStream verifyStream = File.OpenRead(partialPath))
                {
                    byte[] digest = await SHA256.HashDataAsync(verifyStream, cancellationToken).ConfigureAwait(false);
                    actualHash = Convert.ToHexString(digest);
                }

                if (!ReleaseManifestParser.IsValidSha256Match(expectedHash, actualHash))
                {
                    TryDeleteFile(partialPath);
                    return new InstallerDownloadResult(false, null, "SHA-256 verification failed.");
                }
            }

            TryDeleteFile(destPath);
            File.Move(partialPath, destPath);
            progress?.Report(1.0);
            return new InstallerDownloadResult(true, destPath);
        }
        catch (Exception ex)
        {
            TryDeleteFile(partialPath);
            return new InstallerDownloadResult(false, null, ex.Message);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }
}
