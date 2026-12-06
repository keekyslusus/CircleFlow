# Contributing to CircleFlow

## Setup

Development requires Windows and the .NET 9 SDK. Browser features need the [Microsoft Edge WebView2 Evergreen Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/#download); OCR tests need at least one Windows OCR language pack.

Code conventions (composition, one responsibility per class, strings in `Assets/Languages/*.xaml`, colors in `PluginPalette`, icon style) are in [AGENTS.md](./AGENTS.md). They apply to people as well as clanker agents.

## Build and test

```powershell
dotnet build .\CircleFlow.csproj -c Release
dotnet test .\tests\CircleToSearch.Tests --filter "Category!=Slow"
dotnet test .\tests\CircleToSearch.Tests
```

The first test command is the fast set (about 15 seconds) for iterating; the second is the full suite to run before a pull request. Mark a test class `[Trait("Category", "Slow")]` when its tests together take a second or more. Tests marked `Category=Live` and preview tests guarded by `CTS_*` environment variables need external services or an interactive setup; they return without checking anything unless their variable is set, for example `dotnet test .\tests\CircleToSearch.Tests --filter "Category=Live" -e CTS_LIVE=1`.
