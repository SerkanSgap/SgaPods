using System.Net.Http;
using System.Text.Json;
using SgaPods.Core.Services;

namespace SgaPods.Windows.SystemIntegration;

public sealed record UpdateCheckResult(
    bool Succeeded,
    bool UpdateAvailable,
    string LatestVersion,
    string ReleaseUrl,
    string? ErrorMessage = null);

public static class GitHubUpdateChecker
{
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/SerkanSgap/SgaPods/releases/latest";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(6)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SgaPods/1.0.0");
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

            await using Stream stream = await response.Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);

            using JsonDocument doc = await JsonDocument
                .ParseAsync(stream, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            string tag = doc.RootElement.TryGetProperty("tag_name", out JsonElement tagEl)
                ? (tagEl.GetString() ?? string.Empty)
                : string.Empty;

            string htmlUrl = doc.RootElement.TryGetProperty("html_url", out JsonElement urlEl)
                ? (urlEl.GetString() ?? "https://github.com/SerkanSgap/SgaPods/releases/latest")
                : "https://github.com/SerkanSgap/SgaPods/releases/latest";

            if (string.IsNullOrWhiteSpace(tag))
            {
                return new UpdateCheckResult(false, false, string.Empty, string.Empty, "Missing release tag.");
            }

            bool newer = IsNewerVersion(currentVersion, tag);
            return new UpdateCheckResult(
                Succeeded: true,
                UpdateAvailable: newer,
                LatestVersion: ReleaseVersionComparer.NormalizeTag(tag),
                ReleaseUrl: htmlUrl);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, false, string.Empty, string.Empty, ex.Message);
        }
    }
}
