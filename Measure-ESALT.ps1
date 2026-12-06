# Mesure locale du processus ESALT, hors FFmpeg. Aucune modification du PC.
& {
    $app = Get-Process -Name ESALTClip -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $app) { Write-Host 'Lance ESALT Clip avant la mesure.' -ForegroundColor Yellow; return }
    $appId = $app.Id
    $cores = [Environment]::ProcessorCount
    $previous = $app.TotalProcessorTime.TotalSeconds
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $last = $clock.Elapsed.TotalSeconds
    $samples = @()
    Write-Host 'Mesure pendant 15 secondes : laisse ESALT au repos OU navigue dans les menus.' -ForegroundColor Cyan
    for ($i = 0; $i -lt 15; $i++) {
        Start-Sleep -Seconds 1
        $app = Get-Process -Id $appId -ErrorAction SilentlyContinue
        if (-not $app) { Write-Host 'ESALT a ete ferme.'; break }
        $now = $clock.Elapsed.TotalSeconds
        $cpu = $app.TotalProcessorTime.TotalSeconds
        $samples += [PSCustomObject]@{
            CPU_pct = [math]::Round(100 * ($cpu - $previous) / [math]::Max(0.001, $now - $last) / $cores, 2)
            RAM_Mio = [math]::Round($app.WorkingSet64 / 1MB, 1)
            Private_Mio = [math]::Round($app.PrivateMemorySize64 / 1MB, 1)
        }
        $last = $now
        $previous = $cpu
    }
    if ($samples.Count -eq 0) { return }
    $samples | Format-Table -AutoSize
    foreach ($metric in @('CPU_pct','RAM_Mio','Private_Mio')) {
        $stats = $samples | Measure-Object -Property $metric -Average -Maximum
        Write-Host ('{0}: moyenne {1:N2} ; pic {2:N2}' -f $metric, $stats.Average, $stats.Maximum)
    }
}
