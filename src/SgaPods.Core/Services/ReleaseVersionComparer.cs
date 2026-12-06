using System.Diagnostics.CodeAnalysis;

namespace SgaPods.Core.Services;

public static class ReleaseVersionComparer
{
    public static bool IsNewerVersion(string currentVersion, string latestTag)
    {
        if (!TryParseTag(currentVersion, out Version? current, out bool currentPre) ||
            !TryParseTag(latestTag, out Version? latest, out bool latestPre))
        {
            return false;
        }

        int cmp = latest.CompareTo(current);
        if (cmp != 0)
        {
            return cmp > 0;
        }

        // Stable release is newer than a pre-release of the same version number
        return currentPre && !latestPre;
    }

    public static string NormalizeTag(string rawTag) =>
        rawTag.Trim().TrimStart('v', 'V');

    private static bool TryParseTag(string raw, [NotNullWhen(true)] out Version? version, out bool isPrerelease)
    {
        version = null;
        isPrerelease = false;

        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string normalized = NormalizeTag(raw);
        int buildMetaIdx = normalized.IndexOf('+');
        if (buildMetaIdx >= 0)
        {
            normalized = normalized[..buildMetaIdx];
        }

        int preIdx = normalized.IndexOf('-');
        if (preIdx >= 0)
        {
            isPrerelease = true;
            normalized = normalized[..preIdx];
        }

        if (!Version.TryParse(normalized, out Version? parsed))
        {
            return false;
        }

        version = new Version(
            parsed.Major,
            parsed.Minor < 0 ? 0 : parsed.Minor,
            parsed.Build < 0 ? 0 : parsed.Build,
            parsed.Revision < 0 ? 0 : parsed.Revision);
        return true;
    }
}
