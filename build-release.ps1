<#
.SYNOPSIS
    Baut die Release-ZIP des Schleifchenturnier Managers und zählt danach die Versionsnummer hoch.

.DESCRIPTION
    1. Liest die Version aus TbeTournamentManager.Wpf.csproj (<Version>, z. B. 0.9.0).
    2. Veröffentlicht die eigenständige win-x64-Version (Profil FolderProfile).
    3. Ersetzt die Datenbank durch die leere Datenbank aus Git (nie die lokale mit echten Spielerdaten)
       und lässt die .pdb weg.
    4. Packt alles nach releases\Schleifchenturnier-Manager-<Version>-win-x64.zip.
    5. Erhöht die Version im csproj für die nächste Veröffentlichung (Standard: letzte Stelle +1).

.PARAMETER Next
    Wie für die nächste Veröffentlichung hochgezählt wird: Patch (0.9.0 -> 0.9.1, Standard),
    Minor (0.9.0 -> 0.10.0), Major (0.9.0 -> 1.0.0) oder None (Version bleibt).

.PARAMETER Tag
    Legt zusätzlich den Git-Tag v<Version> auf den aktuellen Commit (wird nicht gepusht).

.EXAMPLE
    .\build-release.ps1
    .\build-release.ps1 -Next Major -Tag
#>
param(
    [ValidateSet('Patch', 'Minor', 'Major', 'None')]
    [string]$Next = 'Patch',
    [switch]$Tag
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root       = $PSScriptRoot
$project    = Join-Path $root 'TbeTournamentManager.Wpf\TbeTournamentManager.Wpf.csproj'
$dbInGit    = 'TbeTournamentManager.Wpf/Data/tournament.db'
$releaseDir = Join-Path $root 'releases'

function Read-Project {
    # Encoding (inkl. BOM) und Zeilenenden bleiben beim Zurückschreiben erhalten
    return [System.IO.File]::ReadAllText($project)
}

function Write-Project([string]$text) {
    [System.IO.File]::WriteAllText($project, $text, (New-Object System.Text.UTF8Encoding($true)))
}

# ---------------------------------------------------------------- Version lesen

$csproj = Read-Project
$match = [regex]::Match($csproj, '<Version>(\d+)\.(\d+)\.(\d+)</Version>')
if (-not $match.Success) {
    throw "Keine <Version>x.y.z</Version> in $project gefunden."
}
$major = [int]$match.Groups[1].Value
$minor = [int]$match.Groups[2].Value
$patch = [int]$match.Groups[3].Value
$version = "$major.$minor.$patch"

Write-Host "Schleifchenturnier Manager $version" -ForegroundColor Cyan

# Hinweis, wenn noch Änderungen offen sind – die ZIP soll zu einem Commit passen
Push-Location $root
try {
    $dirty = git status --porcelain --untracked-files=no
    if ($dirty) {
        Write-Warning "Es gibt nicht committete Änderungen; die ZIP enthält sie trotzdem:`n$($dirty -join "`n")"
    }
}
finally {
    Pop-Location
}

# ---------------------------------------------------------------- Veröffentlichen

$name    = "Schleifchenturnier-Manager-$version-win-x64"
$staging = Join-Path ([System.IO.Path]::GetTempPath()) ("tbe-release-" + [guid]::NewGuid().ToString('N'))
$appDir  = Join-Path $staging $name
New-Item -ItemType Directory -Force $appDir | Out-Null

try {
    Write-Host "Veröffentliche ..." -ForegroundColor Cyan
    & dotnet publish $project -p:PublishProfile=FolderProfile "-p:PublishDir=$appDir\" "-p:Version=$version" -nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish ist fehlgeschlagen (Exit-Code $LASTEXITCODE)." }

    # leere Datenbank aus Git statt der lokalen Arbeitsdatenbank (cmd-Umleitung bleibt binär sauber)
    $db = Join-Path $appDir 'Data\tournament.db'
    New-Item -ItemType Directory -Force (Split-Path $db) | Out-Null
    Push-Location $root
    try {
        & cmd /c "git show HEAD:$dbInGit > `"$db`""
        if ($LASTEXITCODE -ne 0) { throw "Leere Datenbank konnte nicht aus Git gelesen werden." }
    }
    finally {
        Pop-Location
    }

    Get-ChildItem $appDir -Filter *.pdb | Remove-Item -Force

    foreach ($required in 'TbeTournamentManager.Wpf.exe', 'Data\tournament.db', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.txt') {
        if (-not (Test-Path (Join-Path $appDir $required))) { throw "Im Ergebnis fehlt $required." }
    }

    # ---------------------------------------------------------------- ZIP packen

    New-Item -ItemType Directory -Force $releaseDir | Out-Null
    $zip = Join-Path $releaseDir "$name.zip"
    if (Test-Path $zip) { Remove-Item $zip -Force }
    Compress-Archive -Path $appDir -DestinationPath $zip -CompressionLevel Optimal
    $sizeMb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
    Write-Host "ZIP erstellt: $zip ($sizeMb MB)" -ForegroundColor Green
}
finally {
    if (Test-Path $staging) { Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue }
}

# ---------------------------------------------------------------- Git-Tag (optional)

if ($Tag) {
    Push-Location $root
    try {
        & git tag "v$version"
        if ($LASTEXITCODE -ne 0) { throw "Git-Tag v$version konnte nicht angelegt werden." }
        Write-Host "Git-Tag v$version angelegt (pushen mit: git push origin v$version)" -ForegroundColor Green
    }
    finally {
        Pop-Location
    }
}

# ---------------------------------------------------------------- Version hochzählen

switch ($Next) {
    'Major' { $major++; $minor = 0; $patch = 0 }
    'Minor' { $minor++; $patch = 0 }
    'Patch' { $patch++ }
}
$nextVersion = "$major.$minor.$patch"

if ($nextVersion -ne $version) {
    Write-Project ($csproj.Remove($match.Index, $match.Length).Insert($match.Index, "<Version>$nextVersion</Version>"))
    Write-Host "Nächste Version: $nextVersion (in TbeTournamentManager.Wpf.csproj eingetragen – bitte committen)" -ForegroundColor Yellow
}
