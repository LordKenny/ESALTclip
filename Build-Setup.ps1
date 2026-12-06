[CmdletBinding()]
param(
    [string]$FFmpegBin,
    [string]$InnoCompiler,
    [string]$CorrespondingSourceArchive,
    [string]$OutputDir = (Join-Path ([Environment]::GetFolderPath('Desktop')) 'ESALT-Setup')
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'ClipForge.csproj'
$iss = Join-Path $root 'Installer\ESALT.iss'
if (-not (Test-Path -LiteralPath $project)) { throw 'ClipForge.csproj introuvable.' }
if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) { throw 'Execute ce script sur Windows.' }

# Find Inno Setup 6/7; explicit path takes precedence.
if (-not $InnoCompiler) {
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { $InnoCompiler = $cmd.Source }
    else {
        $bases = @(${env:ProgramFiles(x86)}, $env:ProgramFiles, (Join-Path $env:LOCALAPPDATA 'Programs')) | Where-Object { $_ }
        foreach ($base in $bases) {
            foreach ($folder in @('Inno Setup 6','Inno Setup 7')) {
                $candidate = Join-Path $base "$folder\ISCC.exe"
                if (Test-Path -LiteralPath $candidate) { $InnoCompiler = $candidate; break }
            }
            if ($InnoCompiler) { break }
        }
    }
}
if (-not $InnoCompiler -or -not (Test-Path -LiteralPath $InnoCompiler -PathType Leaf)) {
    throw 'ISCC.exe introuvable. Installe Inno Setup 6 : winget install --id JRSoftware.InnoSetup -e -s winget'
}

# Prefer the installed, known Gyan shared build rather than downloading a new build.
if (-not $FFmpegBin) {
    $packages = Join-Path $env:LOCALAPPDATA 'Microsoft\WinGet\Packages'
    if (Test-Path -LiteralPath $packages) {
        $ff = Get-ChildItem -LiteralPath $packages -Directory -Filter 'Gyan.FFmpeg.Shared*' | ForEach-Object {
            Get-ChildItem -LiteralPath $_.FullName -Filter 'ffmpeg.exe' -File -Recurse -ErrorAction SilentlyContinue
        } | Where-Object { Test-Path -LiteralPath (Join-Path $_.DirectoryName 'ffprobe.exe') } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if ($ff) { $FFmpegBin = $ff.DirectoryName }
    }
    if (-not $FFmpegBin) {
        $cmd = Get-Command ffmpeg.exe -ErrorAction SilentlyContinue
        if ($cmd) {
            $candidate = Split-Path -Parent $cmd.Source
            if (Test-Path -LiteralPath (Join-Path $candidate 'ffprobe.exe')) { $FFmpegBin = $candidate }
        }
    }
}
if (-not $FFmpegBin) { throw 'FFmpeg introuvable. Indique -FFmpegBin avec le dossier bin du build FFmpeg complet.' }
$FFmpegBin = (Resolve-Path -LiteralPath $FFmpegBin).Path
$ffmpeg = Join-Path $FFmpegBin 'ffmpeg.exe'
$ffprobe = Join-Path $FFmpegBin 'ffprobe.exe'
foreach ($file in @($ffmpeg,$ffprobe)) { if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Fichier manquant : $file" } }
$version = & $ffmpeg -version
if ($LASTEXITCODE -ne 0) { throw 'FFmpeg ne demarre pas.' }
Write-Host ($version | Select-Object -First 1) -ForegroundColor Cyan
$filters = & $ffmpeg -hide_banner -filters | Out-String
if ($LASTEXITCODE -ne 0 -or $filters -notmatch '\bgfxcapture\b' -or $filters -notmatch '\bddagrab\b') { throw 'Ce build FFmpeg ne fournit pas gfxcapture et ddagrab.' }
$null = & $ffprobe -version
if ($LASTEXITCODE -ne 0) { throw 'FFprobe ne demarre pas.' }

# Preserve the third-party notices shipped with the actual binary distribution.
$distribution = Split-Path -Parent $FFmpegBin
$noticeFiles = @(Get-ChildItem -LiteralPath $distribution -File | Where-Object { $_.Name -match '^(LICENSE|COPYING|NOTICE|README|CREDITS)(\.|$|[-_])' })
if (-not ($noticeFiles | Where-Object { $_.Name -match '^(LICENSE|COPYING)' })) { throw 'Licence FFmpeg absente du dossier parent de bin. Utilise la distribution Gyan complete, non deplacee.' }
if ($CorrespondingSourceArchive) {
    $CorrespondingSourceArchive = (Resolve-Path -LiteralPath $CorrespondingSourceArchive).Path
    if (-not (Test-Path -LiteralPath $CorrespondingSourceArchive -PathType Leaf)) { throw 'Archive des sources invalide.' }
}

$stage = Join-Path ([IO.Path]::GetTempPath()) ('ESALT-Setup-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $stage
try {
    Write-Host 'Publication Windows x64 autonome...' -ForegroundColor Cyan
    & dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:PublishTrimmed=false -o $stage
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath (Join-Path $stage 'ESALTClip.exe'))) { throw 'Echec de dotnet publish.' }
    $toolDir = Join-Path $stage 'ffmpeg'
    $null = New-Item -ItemType Directory -Path $toolDir
    Copy-Item -LiteralPath $ffmpeg,$ffprobe -Destination $toolDir
    Get-ChildItem -LiteralPath $FFmpegBin -File -Filter '*.dll' | Copy-Item -Destination $toolDir
    $licenses = Join-Path $stage 'ThirdParty\FFmpeg'
    $null = New-Item -ItemType Directory -Path $licenses -Force
    $noticeFiles | Copy-Item -Destination $licenses
    $version | Set-Content -LiteralPath (Join-Path $licenses 'build-version.txt') -Encoding UTF8
    Get-FileHash -LiteralPath $ffmpeg,$ffprobe -Algorithm SHA256 | Format-List | Out-String | Set-Content -LiteralPath (Join-Path $licenses 'sha256.txt') -Encoding UTF8
    Copy-Item -LiteralPath (Join-Path $root 'Installer\FFmpeg-distribution.txt') -Destination $licenses
    if ($CorrespondingSourceArchive) { Copy-Item -LiteralPath $CorrespondingSourceArchive -Destination $licenses }
    # Smoke-test the copied binaries, including all DLLs, before compiling the installer.
    $null = & (Join-Path $toolDir 'ffmpeg.exe') -version
    if ($LASTEXITCODE -ne 0) { throw 'FFmpeg copie ne demarre pas.' }
    $null = & (Join-Path $toolDir 'ffprobe.exe') -version
    if ($LASTEXITCODE -ne 0) { throw 'FFprobe copie ne demarre pas.' }
    $null = New-Item -ItemType Directory -Path $OutputDir -Force
    $OutputDir = (Resolve-Path -LiteralPath $OutputDir).Path
    Write-Host 'Compilation du setup...' -ForegroundColor Cyan
    & $InnoCompiler "/DStageDir=$stage" "/O$OutputDir" $iss
    if ($LASTEXITCODE -ne 0) { throw 'Echec de la compilation Inno Setup.' }
    $setup = Join-Path $OutputDir 'ESALT-Clip-Setup-0.3.7-x64.exe'
    if (-not (Test-Path -LiteralPath $setup -PathType Leaf)) { throw 'Setup.exe non produit.' }
    $hash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash
    "$hash  $(Split-Path -Leaf $setup)" | Set-Content -LiteralPath "$setup.sha256" -Encoding ASCII
    Write-Host "`n[OK] $setup" -ForegroundColor Green
    if (-not $CorrespondingSourceArchive) { Write-Warning 'Avant redistribution, fournir le code source correspondant aux binaires FFmpeg GPL et respecter les notices tierces (voir Installer\FFmpeg-distribution.txt).' }
    Write-Host 'Installateur non signe : une alerte SmartScreen est possible.'
}
finally {
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue }
}
