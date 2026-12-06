using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace SgaPods.Core.Services;

public sealed record ParsedReleaseManifest(
    string Version,
    string ReleaseUrl,
    string? InstallerUrl,
    string? ChecksumsUrl,
    bool IsNewer);

public static class ReleaseManifestParser
{
    public const string InstallerAssetName = "SgaPods-Setup-win-x64.exe";
    public const string ChecksumsAssetName = "SHA256SUMS.txt";
    private const string DefaultReleaseUrl = "https://github.com/SerkanSgap/SgaPods/releases/latest";

    private static readonly HashSet<string> AllowedAssetHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com"
    };

    public static ParsedReleaseManifest? ParseReleaseJson(string json, string currentVersion)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out JsonElement tagEl)
                ? (tagEl.GetString() ?? string.Empty)
                : string.Empty;

            if (string.IsNullOrWhiteSpace(tag))
            {
                return null;
            }

            string htmlUrl = root.TryGetProperty("html_url", out JsonElement urlEl)
                ? (urlEl.GetString() ?? DefaultReleaseUrl)
                : DefaultReleaseUrl;

            if (!IsAllowedGitHubHttpsUrl(htmlUrl))
            {
                htmlUrl = DefaultReleaseUrl;
            }

            string? installerUrl = null;
            string? checksumsUrl = null;

            if (root.TryGetProperty("assets", out JsonElement assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement asset in assetsEl.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out JsonElement nameEl)
                        ? (nameEl.GetString() ?? string.Empty)
                        : string.Empty;
                    string dlUrl = asset.TryGetProperty("browser_download_url", out JsonElement dlEl)
                        ? (dlEl.GetString() ?? string.Empty)
                        : string.Empty;

                    if (!IsAllowedGitHubHttpsUrl(dlUrl))
                    {
                        continue;
                    }

                    if (string.Equals(name, InstallerAssetName, StringComparison.OrdinalIgnoreCase))
                    {
                        installerUrl = dlUrl;
                    }
                    else if (string.Equals(name, ChecksumsAssetName, StringComparison.OrdinalIgnoreCase))
                    {
                        checksumsUrl = dlUrl;
                    }
                }
            }

            bool isNewer = ReleaseVersionComparer.IsNewerVersion(currentVersion, tag);
            return new ParsedReleaseManifest(
                Version: ReleaseVersionComparer.NormalizeTag(tag),
                ReleaseUrl: htmlUrl,
                InstallerUrl: installerUrl,
                ChecksumsUrl: checksumsUrl,
                IsNewer: isNewer);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static bool IsAllowedGitHubHttpsUrl([NotNullWhen(true)] string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl) ||
            !Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        return string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
               AllowedAssetHosts.Contains(uri.Host);
    }

    public static bool TryParseExpectedSha256(
        string? checksumsContent,
        string fileName,
        out string expectedHex)
    {
        expectedHex = string.Empty;
        if (string.IsNullOrWhiteSpace(checksumsContent) || string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        string[] lines = checksumsContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.Length < 66)
            {
                continue;
            }

            string candidateHash = line[..64];
            if (!IsHex64(candidateHash))
            {
                continue;
            }

            string remainder = line[64..].TrimStart(' ', '\t', '*');
            string nameOnly = Path.GetFileName(remainder.Trim());
            if (string.Equals(nameOnly, fileName, StringComparison.OrdinalIgnoreCase))
            {
                expectedHex = candidateHash.ToUpperInvariant();
                return true;
            }
        }

        return false;
    }

    public static bool IsValidSha256Match(string expectedHex, string actualHex)
    {
        return IsHex64(expectedHex) &&
               IsHex64(actualHex) &&
               string.Equals(expectedHex, actualHex, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsHex64(string value)
    {
        if (value.Length != 64)
        {
            return false;
        }

        foreach (char ch in value)
        {
            if (!char.IsAsciiHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }
}
