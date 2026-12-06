using SgaPods.Core.Services;
using Xunit;

namespace SgaPods.Core.Tests;

public sealed class ReleaseManifestParserTests
{
    [Fact]
    public void ParseReleaseJson_ExtractsVersionInstallerAndChecksumsUrls()
    {
        const string json = """
        {
          "tag_name": "v1.2.0",
          "html_url": "https://github.com/SerkanSgap/SgaPods/releases/tag/v1.2.0",
          "assets": [
            {
              "name": "SgaPods-Portable-win-x64.exe",
              "browser_download_url": "https://github.com/SerkanSgap/SgaPods/releases/download/v1.2.0/SgaPods-Portable-win-x64.exe"
            },
            {
              "name": "SgaPods-Setup-win-x64.exe",
              "browser_download_url": "https://github.com/SerkanSgap/SgaPods/releases/download/v1.2.0/SgaPods-Setup-win-x64.exe"
            },
            {
              "name": "SHA256SUMS.txt",
              "browser_download_url": "https://objects.githubusercontent.com/github-production-release-asset/123/SHA256SUMS.txt"
            }
          ]
        }
        """;

        ParsedReleaseManifest? manifest = ReleaseManifestParser.ParseReleaseJson(json, "1.1.0");

        Assert.NotNull(manifest);
        Assert.Equal("1.2.0", manifest!.Version);
        Assert.True(manifest.IsNewer);
        Assert.Equal("https://github.com/SerkanSgap/SgaPods/releases/download/v1.2.0/SgaPods-Setup-win-x64.exe", manifest.InstallerUrl);
        Assert.Equal("https://objects.githubusercontent.com/github-production-release-asset/123/SHA256SUMS.txt", manifest.ChecksumsUrl);
    }

    [Fact]
    public void ParseReleaseJson_RejectsNonGitHubAssetUrls()
    {
        const string json = """
        {
          "tag_name": "v1.3.0",
          "html_url": "https://evil.example.com/release",
          "assets": [
            {
              "name": "SgaPods-Setup-win-x64.exe",
              "browser_download_url": "http://github.com/SerkanSgap/SgaPods/releases/download/v1.3.0/SgaPods-Setup-win-x64.exe"
            },
            {
              "name": "SHA256SUMS.txt",
              "browser_download_url": "https://evil.example.com/SHA256SUMS.txt"
            }
          ]
        }
        """;

        ParsedReleaseManifest? manifest = ReleaseManifestParser.ParseReleaseJson(json, "1.2.0");

        Assert.NotNull(manifest);
        Assert.Equal("https://github.com/SerkanSgap/SgaPods/releases/latest", manifest!.ReleaseUrl);
        Assert.Null(manifest.InstallerUrl);
        Assert.Null(manifest.ChecksumsUrl);
    }

    [Fact]
    public void TryParseExpectedSha256_ParsesStandardAndAsteriskFormats()
    {
        const string hashA = "a1b2c3d4e5f60718293a4b5c6d7e8f901234567890abcdef1234567890abcdef";
        const string hashB = "00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff";
        string checksums = $"{hashA}  SgaPods-Portable-win-x64.exe\r\n{hashB} *dist/SgaPods-Setup-win-x64.exe\n";

        bool found = ReleaseManifestParser.TryParseExpectedSha256(checksums, "SgaPods-Setup-win-x64.exe", out string expected);

        Assert.True(found);
        Assert.Equal(hashB.ToUpperInvariant(), expected);
        Assert.True(ReleaseManifestParser.IsValidSha256Match(expected, hashB));
        Assert.False(ReleaseManifestParser.IsValidSha256Match(expected, hashA));
    }
}
