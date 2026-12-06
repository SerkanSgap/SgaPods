# Contributing to SgaPods

Thank you for considering contributing to **SgaPods**!

## Prerequisites

- Windows 10 (build 19041+) or Windows 11 x64
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

## Development Workflow

1. Fork and clone the repository.
2. Restore, build, and run the hardware-independent unit test suite:
   ```powershell
   dotnet build SgaPods.sln -c Release
   dotnet test SgaPods.sln -c Release
   ```
3. Run the headless UI smoke verification before submitting UI or asset changes:
   ```powershell
   dotnet publish src/SgaPods.App/SgaPods.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish/win-x64
   .\publish\win-x64\SgaPods.exe --smoke-test
   ```

## Guidelines

- Keep `SgaPods.Core` free of Windows/UI dependencies so domain logic remains 100% unit-testable.
- Release any CoreAudio COM wrappers deterministically via `SafeRelease` in `finally` blocks.
- Preserve existing driverless guarantees: do not bundle unsigned drivers, telemetry, or automatic background network requests.
- Write tests in `tests/SgaPods.Core.Tests` for any new protocol parsing, state tracking, or coordinator rules.
