param([Parameter(Mandatory=$true)][string]$Setup)
$ErrorActionPreference = 'Stop'
$Setup = (Resolve-Path -LiteralPath $Setup).Path
$install = Join-Path $env:LOCALAPPDATA 'Programs\ESALT Clip'
$desktop = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'ESALT Clip.lnk'
$startup = Join-Path ([Environment]::GetFolderPath('Startup')) 'ESALT Clip.lnk'
$startmenu = Join-Path ([Environment]::GetFolderPath('Programs')) 'ESALT Clip.lnk'
$portable = Join-Path $env:LOCALAPPDATA 'ESALTClip'
if ((Test-Path $install) -or (Test-Path $portable) -or (Test-Path $desktop) -or (Test-Path $startup) -or (Test-Path $startmenu)) { throw 'Test requires a clean isolated Windows runner.' }
function Require([bool]$ok,[string]$message) {
    if (-not $ok) { throw "FAIL: $message" }
    Write-Host "PASS: $message"
}
function Install([string]$tasks) {
    $p = Start-Process -FilePath $Setup -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /TASKS=$tasks" -PassThru -Wait
    Require ($p.ExitCode -eq 0) 'setup exit code'
}
$null = New-Item -ItemType Directory -Path $portable
'keep' | Set-Content (Join-Path $portable 'sentinel.txt')
Install 'desktopicon,startup'
Require (Test-Path (Join-Path $install 'ESALTClip.exe')) 'installed exe'
Require ((Get-Content (Join-Path $install 'ESALTClip.installed') -Raw).Trim() -eq 'ESALT installed v1') 'installed marker'
Require ((Test-Path $desktop) -and (Test-Path $startup) -and (Test-Path $startmenu)) 'all shortcuts created'
$shell = New-Object -ComObject WScript.Shell
foreach ($link in @($desktop,$startup,$startmenu)) {
    Require ($shell.CreateShortcut($link).TargetPath -eq (Join-Path $install 'ESALTClip.exe')) 'stable shortcut target'
}
Install '""'
Require ((-not (Test-Path $desktop)) -and (-not (Test-Path $startup))) 'optional shortcuts removed on reinstall without tasks'
Install 'desktopicon,startup'
$updates = Join-Path $install 'Updates'
$null = New-Item -ItemType Directory -Path $updates
'fixture' | Set-Content (Join-Path $updates 'fixture.txt')
$uninstall = Join-Path $install 'unins000.exe'
$p = Start-Process -FilePath $uninstall -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru -Wait
Require ($p.ExitCode -eq 0) 'uninstall exit code'
Require ((-not (Test-Path $desktop)) -and (-not (Test-Path $startup)) -and (-not (Test-Path $startmenu))) 'shortcuts removed'
Require ((-not (Test-Path (Join-Path $install 'ESALTClip.exe'))) -and (-not (Test-Path $updates))) 'installed program and dedicated updates removed'
Require ((Get-Content (Join-Path $portable 'sentinel.txt') -Raw).Trim() -eq 'keep') 'portable data untouched'
Remove-Item -LiteralPath $portable -Recurse -Force
