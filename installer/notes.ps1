# Generates notes for the version declared in CHANGELOG.md.
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$Hash,
    [string]$SourceHash = '',
    [Parameter(Mandatory)][string]$Output
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$root = Split-Path -Parent $PSScriptRoot
$notes = [Collections.Generic.List[string]]::new()
$reading = $false
$found = $false
foreach ($line in [IO.File]::ReadAllLines((Join-Path $root 'CHANGELOG.md'))) {
    if ($line -match '^## (.+)$') {
        if ($reading) { break }
        $reading = $Matches[1].Trim() -eq $Version
        $found = $found -or $reading
        continue
    }
    if (-not $reading) { continue }
    if ($line -match '^(New|Changed|Fixed)$') {
        $notes.Add("## $line")
        $notes.Add('')
    } else { $notes.Add($line) }
}
if (-not $found) { throw "CHANGELOG.md has no section for $Version." }
$notes.Add(@"

## Install

Download **MelodayMusic-Setup-$Version-x64.exe** and run it. It installs for your Windows account and preserves settings, listening history and the queue when updating.

Requires Windows 10 version 2004 or later (x64) and a Plex Media Server music library. Plex Pass is not required.

The installer is unsigned, so Windows may display a publisher warning. GitHub builds this package from the source at this release's tag. Compare its checksum before running it:

``````powershell
Get-FileHash .\MelodayMusic-Setup-$Version-x64.exe -Algorithm SHA256
``````

**Installer SHA-256:** ``$Hash``

## Source

**MelodayMusic-Source-$Version.zip** contains the tracked project files from the same commit, including build instructions and licences.
"@)
if ($SourceHash) { $notes.Add("`n**Source SHA-256:** ``$SourceHash``") }
[IO.File]::WriteAllText($Output, (($notes -join "`n").Trim() + "`n").Replace("`r`n", "`n"))
