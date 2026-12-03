$ErrorActionPreference = 'Stop'
try {
    $inputJson = [Console]::In.ReadToEnd() | ConvertFrom-Json
    $rates = [ordered]@{}
    foreach ($name in @('five_hour', 'seven_day')) {
        $sample = $inputJson.rate_limits.$name
        if ($null -eq $sample -or $null -eq $sample.used_percentage) { continue }
        $percent = [double]$sample.used_percentage
        if ([double]::IsNaN($percent) -or [double]::IsInfinity($percent) -or $percent -lt 0 -or $percent -gt 100) { continue }
        $rates[$name] = @{ used_percentage = $percent; resets_at = $sample.resets_at }
    }
    $local = [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
    $dir = [IO.Path]::Combine($local, 'DesktopHardwareMonitor')
    [IO.Directory]::CreateDirectory($dir) | Out-Null
    $target = [IO.Path]::Combine($dir, 'claude-usage.json')
    $temporary = [IO.Path]::Combine($dir, [Guid]::NewGuid().ToString('N') + '.tmp')
    try {
        $json = @{ rate_limits = $rates } | ConvertTo-Json -Depth 5 -Compress
        [IO.File]::WriteAllText($temporary, $json, [Text.UTF8Encoding]::new($false))
        if ([IO.File]::Exists($target)) { [IO.File]::Replace($temporary, $target, $null) }
        else { [IO.File]::Move($temporary, $target) }
    }
    finally {
        if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
    }
    $summary = foreach ($name in $rates.Keys) {
        $label = if ($name -eq 'five_hour') { '5h' } else { '7d' }
        "$label $($rates[$name].used_percentage)%"
    }
    if ($summary) { $summary -join ' | ' } else { 'Usage pending' }
}
catch {
    'Usage export unavailable'
}
