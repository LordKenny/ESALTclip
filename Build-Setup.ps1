[CmdletBinding()]
param(
    [string]$StageDir,
    [string]$InnoCompiler,
    [string]$OutputDir = (Join-Path ([Environment]::GetFolderPath('Desktop')) 'ESALT-Setup')
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'ClipForge.csproj'
$version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Version projet invalide.' }
if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) { throw 'Windows requis.' }
if (-not $InnoCompiler) {
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { $InnoCompiler = $cmd.Source }
    else {
        $bases = @([Environment]::GetEnvironmentVariable('ProgramFiles(x86)'), $env:ProgramFiles, (Join-Path $env:LOCALAPPDATA 'Programs')) | Where-Object { $_ }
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
    throw 'ISCC.exe introuvable. Installer Inno Setup 6 ou indiquer -InnoCompiler.'
}
$stage = Join-Path ([IO.Path]::GetTempPath()) ('ESALT-Setup-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $stage
try {
    if ($StageDir) {
        $source = (Resolve-Path -LiteralPath $StageDir).Path
        Copy-Item -Path (Join-Path $source '*') -Destination $stage -Recurse -Force
    } else {
        & dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:PublishTrimmed=false -o $stage
        if ($LASTEXITCODE -ne 0) { throw 'Echec de dotnet publish.' }
    }
    if (-not (Test-Path -LiteralPath (Join-Path $stage 'ESALTClip.exe'))) { throw 'Executable absent.' }
    $actual = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $stage 'ESALTClip.dll')).Version.ToString(3)
    if ($actual -cne $version) { throw "Version assembly inattendue : $actual" }
    $version | Set-Content -LiteralPath (Join-Path $stage 'ESALTClip.portable') -Encoding ascii
    'ESALT installed v1' | Set-Content -LiteralPath (Join-Path $stage 'ESALTClip.installed') -Encoding ascii
    $null = New-Item -ItemType Directory -Path $OutputDir -Force
    $OutputDir = (Resolve-Path -LiteralPath $OutputDir).Path
    & $InnoCompiler "/DStageDir=$stage" "/DAppVersion=$version" "/O$OutputDir" (Join-Path $root 'Installer\ESALT.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Echec de la compilation Inno Setup.' }
    $setup = Join-Path $OutputDir 'ESALTClip-Setup-win-x64.exe'
    if (-not (Test-Path -LiteralPath $setup -PathType Leaf)) { throw 'Setup.exe non produit.' }
    $hash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  ESALTClip-Setup-win-x64.exe" | Set-Content -LiteralPath "$setup.sha256" -Encoding ASCII
    Write-Host "[OK] $setup"
    Write-Host 'FFmpeg non inclus. Installateur non signe.'
} finally {
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
}
