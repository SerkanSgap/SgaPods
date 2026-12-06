# WinGet Package Manifests (`SerkanSgap.SgaPods`)

These [WinGet 1.6.0](https://learn.microsoft.com/en-us/windows/package-manager/winget/) manifests are ready for submission to [`microsoft/winget-pkgs`](https://github.com/microsoft/winget-pkgs).

## Submitting `v1.2.0` to `microsoft/winget-pkgs`

1. Wait for the GitHub Actions **Release** workflow on tag `v1.2.0` to publish `SgaPods-Setup-win-x64.exe` and `SHA256SUMS.txt` on the [GitHub Releases](https://github.com/SerkanSgap/SgaPods/releases) page.
2. Verify `InstallerSha256` inside `manifests/s/SerkanSgap/SgaPods/1.2.0/SerkanSgap.SgaPods.installer.yaml` matches the `SgaPods-Setup-win-x64.exe` line in that release's `SHA256SUMS.txt` (GitHub CI builds generate a separate installer binary whose SHA-256 differs slightly from local builds).
3. Validate locally and submit via WinGet CLI / `wingetcreate`:

```powershell
winget validate --manifest .\winget\manifests\s\SerkanSgap\SgaPods\1.2.0\
wingetcreate submit .\winget\manifests\s\SerkanSgap\SgaPods\1.2.0\
```

Or fork `microsoft/winget-pkgs`, copy `winget/manifests/s/SerkanSgap/SgaPods/1.2.0/` into `manifests/s/SerkanSgap/SgaPods/1.2.0/`, and open a Pull Request.
