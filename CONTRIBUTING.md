# Building and contributing

## Prerequisites

Use Windows x64 with the .NET 9 SDK and Windows SDK. Visual Studio's desktop C++ tools are needed to bundle the Visual C++ runtime when building an installer. Install Inno Setup 6 to produce the installer.

The projectM runtime DLLs are included in `src/MelodayMusic.App/Native/win-x64`. Rebuilding them also requires CMake; see [tools/projectm/README.md](tools/projectm/README.md).

The sound-analysis models are restored separately. The restore script verifies their pinned hashes and uses Python 3 to prepare the text model when needed. Its Python dependencies go into an isolated environment under `tools/engine/vocabulary/model`.

## Build

Restore the models before the first app build:

```powershell
./tools/engine/download.ps1
dotnet restore MelodayMusic.sln -p:Platform=x64
dotnet build MelodayMusic.sln -c Debug -p:Platform=x64 --no-restore
dotnet run --project src/MelodayMusic.App -p:Platform=x64
```

Local builds have a `-local` version suffix. Run them from their build folder; use a published installer for the everyday installation.

## Tests

```powershell
dotnet test tests/MelodayMusic.Core.Tests/MelodayMusic.Core.Tests.csproj -c Release
```

For app changes, also inspect the affected screens and interactions in a running build. The unit tests cover the core library and do not exercise the WinUI interface.

## Project layout

| Path | Contents |
|---|---|
| `src/MelodayMusic.Core` | Plex client, playback, analysis, radio, playlists, settings and persistence. |
| `src/MelodayMusic.App` | WinUI views, view models, controls, services and bundled assets. |
| `tests/MelodayMusic.Core.Tests` | Core library tests. |
| `tools/engine` | Model restoration and vocabulary generation. |
| `tools/projectm` | Native visualizer bridge and build scripts. |
| `installer` | Self-contained publish, verification, release notes and Inno Setup scripts. |

Build outputs, downloaded models, local settings and development exports are excluded from Git. Genre cover assets belong in `src/MelodayMusic.App/Assets/Genres`, with filenames matching `genres.json`.

## Changes

Keep changes focused and follow the surrounding code style. Comments should explain constraints or decisions that the code does not make clear. Include relevant checks in a pull request and keep credentials, server addresses, listening data and local paths out of examples and logs.

Keep upstream copyright notices and licence files with bundled dependencies. Credits and provenance belong in the notices document, which also supplies the app's notices page.

## Releases

1. Update `Version` in `Directory.Build.props` and add the matching section to `CHANGELOG.md`.
2. Push the reviewed changes to `main` and check the build and tests.
3. Run **Build and release** on `main`, with **Publish a release to everyone** enabled.
4. Verify the installer checksum and install the published package.

The workflow uses the version in the source tree and rejects an existing release tag. The installer and source archive are built from the same commit. A released version is not overwritten; fixes get a new version.
