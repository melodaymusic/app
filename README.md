# Meloday Music

A Windows desktop player for the music in your [Plex](https://www.plex.tv) library, built with C#, .NET 9 and WinUI 3. Plex Pass is not required.

## Download

Download the Windows x64 installer from the [latest release](https://github.com/melodaymusic/app/releases/latest), run it, then open Meloday Music and choose **Sign In with Plex**. Your Plex Media Server needs a music library.

The installer works for your Windows account without administrator rights. Updates keep your settings, listening history and queue. When a newer release is available, open **Settings > About > View Update**.

The installer is unsigned, so Windows may display a publisher warning. Each release includes a SHA-256 checksum that you can compare with the downloaded file:

```powershell
Get-FileHash .\MelodayMusic-Setup-1.0.0-x64.exe -Algorithm SHA256
```

## Features

- Browse, search and play your Plex library, with folders, playlists, pins and a mini player.
- Meloday and Made for You playlists adapt to your listening, with weekly Genre Essentials, Your Scenes and optional birthday playlists.
- Radio from songs, artists, albums, genres, moods and decades, plus scheduled live stations and a Pulse Guide.
- Local sound analysis for description search, mixes and radio, with optional Plex sonic analysis.
- Gapless playback, crossfades and AutoMix.
- Synced lyrics, lyric timing tools and visualizers.
- Listening trends, Monthly Replay and exportable share cards.
- Import and export playlists, design covers and keep generated playlists on Plex.
- Optional Last.fm, ListenBrainz, MusicBrainz, fanart.tv and OpenAI integrations. Accounts and keys are supplied by the listener.

## Requirements

- Windows 10 version 2004 (build 19041) or later, x64.
- A Plex account and access to a Plex Media Server music library.

## Build and inspect the source

See [CONTRIBUTING.md](CONTRIBUTING.md) for prerequisites, build commands, tests and the project layout. Releases also include a source archive containing the tracked project files.

To build the installer with the version in `Directory.Build.props`:

```powershell
./installer/build.ps1
```

The output is written to `artifacts/final/`. Public installers are built and tested by [GitHub Actions](.github/workflows/ci.yml), then published through a manual release run.

## Privacy

Credentials are encrypted for your Windows account. Settings, listening data and caches stay under `%LOCALAPPDATA%\MelodayMusic`. Plex receives library and playback requests; optional services receive the data described beside their settings. Update checks request the latest version from GitHub.

See [SECURITY.md](SECURITY.md) to report a security issue. For other problems or suggestions, [open an issue](https://github.com/melodaymusic/app/issues).

## Notices and licence

[Notices and licences](src/MelodayMusic.App/Assets/THIRD-PARTY-NOTICES.txt) are available in **Settings > About > Notices and licences**.

Meloday Music is licensed under [GPL-3.0](LICENSE). It is an independent project and is not affiliated with or endorsed by Plex, Inc.
