# Measure ESALT and its child processes, including FFmpeg. Read-only.
param([ValidateRange(5,600)][int]$Seconds = 30)
$root = Get-Process -Name ESALTClip -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $root) { Write-Host 'Lance ESALT Clip avant la mesure.'; return }
$rootId = $root.Id
$cores = [Environment]::ProcessorCount
function Get-Snapshot {
    $all = @(Get-CimInstance Win32_Process -Property ProcessId,ParentProcessId,Name)
    $ids = [System.Collections.Generic.HashSet[int]]::new()
    [void]$ids.Add($rootId)
    do {
        $changed = $false
        foreach ($p in $all) {
            if ($ids.Contains([int]$p.ParentProcessId) -and $ids.Add([int]$p.ProcessId)) { $changed = $true }
        }
    } while ($changed)
    $map = @{}
    foreach ($p in @(Get-Process -Id @($ids) -ErrorAction SilentlyContinue)) {
        try {
            $key = "$($p.Id):$($p.StartTime.Ticks)"
            $map[$key] = [pscustomobject]@{
                CPU = $p.TotalProcessorTime.TotalSeconds
                RAM = $p.WorkingSet64
                Private = $p.PrivateMemorySize64
                IsApp = $p.Id -eq $rootId
            }
        } catch { }
    }
    return $map
}
$clock = [Diagnostics.Stopwatch]::StartNew()
$previous = Get-Snapshot
$last = $clock.Elapsed.TotalSeconds
$samples = @(
    for ($i = 0; $i -lt $Seconds; $i += 2) {
        Start-Sleep -Seconds 2
        if (-not (Get-Process -Id $rootId -ErrorAction SilentlyContinue)) { break }
        $current = Get-Snapshot
        $now = $clock.Elapsed.TotalSeconds
        $delta = [math]::Max(0.001, $now - $last)
        $appCpu = 0.0; $childCpu = 0.0; $appRam = 0.0; $childRam = 0.0; $privateRam = 0.0
        foreach ($key in $current.Keys) {
            $p = $current[$key]
            $cpu = 0.0
            if ($previous.ContainsKey($key)) { $cpu = [math]::Max(0, $p.CPU - $previous[$key].CPU) }
            if ($p.IsApp) { $appCpu += $cpu; $appRam += $p.RAM }
            else { $childCpu += $cpu; $childRam += $p.RAM }
            $privateRam += $p.Private
        }
        [pscustomobject]@{
            App_CPU_pct = [math]::Round(100 * $appCpu / $delta / $cores, 2)
            Child_CPU_pct = [math]::Round(100 * $childCpu / $delta / $cores, 2)
            Total_CPU_pct = [math]::Round(100 * ($appCpu + $childCpu) / $delta / $cores, 2)
            App_RAM_Mio = [math]::Round($appRam / 1MB, 1)
            Child_RAM_Mio = [math]::Round($childRam / 1MB, 1)
            Private_Mio = [math]::Round($privateRam / 1MB, 1)
        }
        $previous = $current
        $last = $now
    }
)
if ($samples.Count -eq 0) { return }
$samples | Format-Table -AutoSize
foreach ($metric in @('App_CPU_pct','Child_CPU_pct','Total_CPU_pct','App_RAM_Mio','Child_RAM_Mio','Private_Mio')) {
    $stats = $samples | Measure-Object -Property $metric -Average -Maximum
    Write-Host ('{0}: moyenne {1:N2} ; pic {2:N2}' -f $metric, $stats.Average, $stats.Maximum)
}
Write-Host 'CPU: pourcentage de tous les coeurs logiques. Processus tres courts entre deux mesures non comptabilises. GPU et FPS a mesurer separement.'
