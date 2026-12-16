# Writes a release's notes: what CHANGELOG.md gained since the previous release, then how to install it and check the download.
# With nothing new in the changelog, the commit messages stand in.
param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$Hash,
    [string]$Previous = "",
    [Parameter(Mandatory)][string]$Output
)
$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$root = Split-Path -Parent $PSScriptRoot

$known = [Collections.Generic.HashSet[string]]::new()
if ($Previous) { git -C $root show "${Previous}:CHANGELOG.md" | ForEach-Object { [void]$known.Add($_.Trim()) } }

$groups = [ordered]@{ New = @(); Changed = @(); Fixed = @() }
$group = "Changed"
foreach ($line in [IO.File]::ReadAllLines((Join-Path $root "CHANGELOG.md"))) {
    $line = $line.Trim()
    if ($groups.Contains($line)) { $group = $line }
    elseif ($line.StartsWith("- ") -and -not $known.Contains($line)) { $groups[$group] += $line }
}

$notes = @()
foreach ($name in $groups.Keys) {
    if ($groups[$name].Count -gt 0) { $notes += "## $name", "", ($groups[$name] -join "`n"), "" }
}
if ($notes.Count -eq 0 -and $Previous) {
    $notes += "## Changed", "", ((git -C $root log "$Previous..HEAD" --no-merges --format="- %s") -join "`n"), ""
}

$notes += @"
## Install

Already have Meloday Music? Open **Settings > About** and choose **View Update**. Versions before 0.100 don't have that button, so download the installer below and run it. Either way it updates in place and keeps your settings, history and queue.

New here? Download **MelodayMusic-Setup-$Version-x64.exe** below and run it. It installs for your Windows account only, so it doesn't ask for administrator rights.

You'll need Windows 10 version 2004 or later (x64) and a Plex Media Server with a music library. Plex Pass isn't required.

## Is it safe?

The installer isn't code-signed yet, so Windows SmartScreen will probably show "Windows protected your PC" with an unknown publisher. Select **More info**, then **Run anyway**. Windows shows that for any unsigned app from a small developer; it doesn't mean anything was found in the file.

GitHub builds the installer from the source in this repository. To check that your download is that exact file, run this in PowerShell from your Downloads folder and compare the result with the hash below:

``````powershell
Get-FileHash .\MelodayMusic-Setup-$Version-x64.exe
``````

**SHA-256:** ``$Hash``
"@
[IO.File]::WriteAllText($Output, ($notes -join "`n").Replace("`r`n", "`n") + "`n")
