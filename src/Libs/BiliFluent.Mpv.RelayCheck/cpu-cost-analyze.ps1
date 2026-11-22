param([Parameter(Mandatory=$true)][string]$Data, [string]$Out = '', [string]$Comparison = '', [switch]$AllowDryRun)
# Offline analysis only. No player, counter query, native call, or timing window is started.
$ErrorActionPreference = 'Stop'
if (!$Out) { $Out = $Data }
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$PrimaryGroups = @('mpv-demux', 'mpv-core', 'mpv-video-decode', 'mpv-curl', 'managed-threadpool')

function Get-Range([double[]]$Values) {
    $sorted = @($Values | Sort-Object)
    if ($sorted.Count -notin @(2,3)) { throw 'Each comparison arm must contain two or three complete repetitions.' }
    $median = if ($sorted.Count -eq 2) { ($sorted[0]+$sorted[1])/2 } else { $sorted[1] }
    return [pscustomobject][ordered]@{ Count=$sorted.Count; Min=$sorted[0]; Median=$median; Max=$sorted[-1]; Span=$sorted[-1]-$sorted[0] }
}

function Compare-Metric([double[]]$Baseline, [double[]]$Treatment) {
    $left = Get-Range $Baseline
    $right = Get-Range $Treatment
    $deltas = @(0..($Baseline.Count-1) | ForEach-Object { $Treatment[$_] - $Baseline[$_] })
    $delta = Get-Range $deltas
    $limit = [Math]::Max($left.Span, $right.Span)
    # The caller's conservative rule: do not resolve an effect smaller than either arm's range.
    $resolved = [Math]::Abs($delta.Median) -gt $limit
    $verdict = 'indistinguishable'
    if ($resolved) { if ($delta.Median -lt 0) { $verdict='lower' } else { $verdict='higher' } }
    if (!$script:CohortConsistent) { $verdict='environment-changed' }
    return [pscustomobject][ordered]@{ Baseline=$left; Treatment=$right; PairedDelta=$delta; IntraArmRange=$limit; Verdict=$verdict }
}

function Get-Group($Phase, [string]$Name) {
    $property = $Phase.Groups.PSObject.Properties[$Name]
    if ($null -eq $property) { return 0.0 } # No sampled thread belongs to this group in this arm.
    return [double]$property.Value
}

function Get-Primary($Phase) {
    $total = 0.0
    foreach ($group in $PrimaryGroups) { $total += Get-Group $Phase $group }
    return $total
}

$comparisons = @()
$skipped = @()
$flat = @()
$manifests = @(Get-ChildItem -LiteralPath $Data -Filter 'comparison-*.csv' | Sort-Object Name)
foreach ($manifest in $manifests) {
    $entries = @(Import-Csv -LiteralPath $manifest.FullName)
    $name = $manifest.BaseName.Substring('comparison-'.Length)
    if ($Comparison -and $name -ne $Comparison) { continue }
    if ($entries.Count -notin @(4,6)) {
        $skipped += [pscustomobject]@{ Comparison=$name; Reason='incomplete alternating manifest'; Entries=$entries.Count }
        continue
    }
    $leftRows = @()
    $rightRows = @()
    $failures = @()
    $pairs = $entries.Count / 2
    for ($index=0; $index -lt $entries.Count; $index++) {
        $entry = $entries[$index]
        $expectedArm = if ($index % 2 -eq 0) { 'baseline' } else { 'treatment' }
        if ($entry.Comparison -ne $name -or [int]$entry.Repetition -ne ([int][Math]::Floor($index/2)+1) -or $entry.Arm -ne $expectedArm) {
            $failures += 'manifest-order-invalid'
            continue
        }
        $file = Join-Path (Join-Path $Data $entry.Key) 'result.json'
        if (!(Test-Path -LiteralPath $file)) { $failures += $entry.Key + ': missing result'; continue }
        try { $row = Get-Content -Raw -LiteralPath $file | ConvertFrom-Json }
        catch { $failures += $entry.Key + ': unreadable result'; continue }
        if ($row.DryRun -and !$AllowDryRun) { $failures += $entry.Key + ': empty test is not measurement data'; continue }
        if ($row.Status -ne 'complete' -or !$row.Exclusive -or $row.SteadyInterrupted) {
            $failures += $entry.Key + ': incomplete or interrupted (' + $row.Failure + ')'
            continue
        }
        if (@($row.Phases | Where-Object { !$_.Comparable }).Count -gt 0) {
            $failures += $entry.Key + ': playback comparability gate failed'
            continue
        }
        $initialSession = $row.Environment.'remote-desktop-session-at-start'
        if ($initialSession -and $initialSession -ne $row.Environment.'remote-desktop-session') {
            $failures += $entry.Key + ': desktop changed during pass'
            continue
        }
        if ($entry.Arm -eq 'baseline') { $leftRows += $row } else { $rightRows += $row }
    }
    if ($failures.Count -gt 0 -or $leftRows.Count -ne $pairs -or $rightRows.Count -ne $pairs) {
        $skipped += [pscustomobject][ordered]@{ Comparison=$name; Reason='not all planned pairs passed'; PlannedPairs=$pairs; Failures=$failures; SourceKeys=@($entries | ForEach-Object Key) }
        continue
    }
    $sessions = @(@($leftRows + $rightRows) | ForEach-Object { $_.Environment.'remote-desktop-session' } | Select-Object -Unique)
    $displays = @(@($leftRows + $rightRows) | ForEach-Object { $_.Environment.'display-fps' } | Select-Object -Unique)
    $versions = @(@($leftRows + $rightRows) | ForEach-Object { $_.Environment.'measurement-revision' } | Select-Object -Unique)
    $script:CohortConsistent = ($sessions.Count -eq 1 -and $displays.Count -eq 1 -and $versions.Count -eq 1)
    if (!$script:CohortConsistent) {
        $batches = @(@($leftRows + $rightRows) | Group-Object { $_.Environment.'remote-desktop-session' } | ForEach-Object {
            [pscustomobject][ordered]@{
                RemoteSession=$_.Name; SourceKeys=@($_.Group | ForEach-Object Key)
                BaselineCount=@($_.Group | Where-Object Variant -eq 'baseline').Count
                TreatmentCount=@($_.Group | Where-Object Variant -ne 'baseline').Count
            }
        })
        $skipped += [pscustomobject][ordered]@{ Comparison=$name; Reason='different desktop cohorts or measurement revisions; do not pool'; Batches=$batches }
        continue
    }
    $cohort = [pscustomobject][ordered]@{
        Comparison=$name; Sample=$leftRows[0].Sample; Treatment=$rightRows[0].Variant; Pairs=$pairs; DryRun=[bool]$leftRows[0].DryRun
        SourceKeys=@($entries | ForEach-Object Key); RemoteSessions=$sessions; DisplayFps=$displays
        MeasurementRevisions=$versions; EnvironmentConsistent=$script:CohortConsistent
        Phases=@()
    }
    foreach ($phaseName in @('fill','steady')) {
        $left = @($leftRows | ForEach-Object { $row=$_; @($row.Phases | Where-Object Name -eq $phaseName)[0] })
        $right = @($rightRows | ForEach-Object { $row=$_; @($row.Phases | Where-Object Name -eq $phaseName)[0] })
        if ($left.Count -ne $pairs -or $right.Count -ne $pairs) { $skipped += [pscustomobject]@{Comparison=$name;Reason='CPU phase missing';Phase=$phaseName}; continue }
        $primary = Compare-Metric @($left | ForEach-Object { Get-Primary $_ }) @($right | ForEach-Object { Get-Primary $_ })
        $process = Compare-Metric @($left | ForEach-Object ProcessMsPerSecond) @($right | ForEach-Object ProcessMsPerSecond)
        $groups = [ordered]@{}
        $groupNames = @(@($left + $right) | ForEach-Object { $_.Groups.PSObject.Properties.Name } | Sort-Object -Unique)
        foreach ($group in $groupNames) {
            $groups[$group] = Compare-Metric @($left | ForEach-Object { Get-Group $_ $group }) @($right | ForEach-Object { Get-Group $_ $group })
        }
        $gpu = [ordered]@{}
        $engineNames = @(@($left + $right) | ForEach-Object { $_.Gpu.Engines.PSObject.Properties.Name } | Sort-Object -Unique)
        foreach ($engine in $engineNames) {
            $values = @(@($left + $right) | ForEach-Object { $_.Gpu.Engines.PSObject.Properties[$engine] })
            if ($values.Count -ne $entries.Count) { $gpu[$engine]=[pscustomobject]@{ Status='unavailable in one or more arms' }; continue }
            $gpu[$engine] = [pscustomobject][ordered]@{
                WindowMedians=(Compare-Metric @($left | ForEach-Object { $_.Gpu.Engines.$engine.Median }) @($right | ForEach-Object { $_.Gpu.Engines.$engine.Median }))
                WindowP95=(Compare-Metric @($left | ForEach-Object { $_.Gpu.Engines.$engine.P95 }) @($right | ForEach-Object { $_.Gpu.Engines.$engine.P95 }))
            }
        }
        $phase = [pscustomobject][ordered]@{
            Name=$phaseName; Primary= $primary; Process=$process; Groups=$groups; Gpu=$gpu
            BaselineDrops=@($left | ForEach-Object Drops); TreatmentDrops=@($right | ForEach-Object Drops)
            BaselineComparable=@($left | ForEach-Object Comparable); TreatmentComparable=@($right | ForEach-Object Comparable)
            BaselineThreadGapPercent=@($left | ForEach-Object ThreadSumGapPercent); TreatmentThreadGapPercent=@($right | ForEach-Object ThreadSumGapPercent)
            BaselineGcPauseMs=@($left | ForEach-Object GcPauseMs); TreatmentGcPauseMs=@($right | ForEach-Object GcPauseMs)
        }
        $cohort.Phases += $phase
        $flat += [pscustomobject][ordered]@{
            Comparison=$name; Phase=$phaseName; Pairs=$pairs; DryRun=$cohort.DryRun
            BaselineMin=$primary.Baseline.Min; BaselineMedian=$primary.Baseline.Median; BaselineMax=$primary.Baseline.Max
            TreatmentMin=$primary.Treatment.Min; TreatmentMedian=$primary.Treatment.Median; TreatmentMax=$primary.Treatment.Max
            PairedDeltaMin=$primary.PairedDelta.Min; PairedDeltaMedian=$primary.PairedDelta.Median; PairedDeltaMax=$primary.PairedDelta.Max
            IntraArmRange=$primary.IntraArmRange; Verdict=$primary.Verdict; EnvironmentConsistent=$cohort.EnvironmentConsistent
        }
        'COMPARE ' + $name + ' phase=' + $phaseName + ' primary-baseline=' + $primary.Baseline.Median.ToString('F3',[Globalization.CultureInfo]::InvariantCulture) +
            ' primary-treatment=' + $primary.Treatment.Median.ToString('F3',[Globalization.CultureInfo]::InvariantCulture) +
            ' paired-delta=' + $primary.PairedDelta.Median.ToString('F3',[Globalization.CultureInfo]::InvariantCulture) + ' verdict=' + $primary.Verdict
    }
    $comparisons += $cohort
}
[void][IO.Directory]::CreateDirectory($Out)
$result = [pscustomobject][ordered]@{
    Units='CPU milliseconds per actually played second; GPU percentages are hardware/session-specific'
    DataKind=if ($AllowDryRun) { 'EMPTY TEST ONLY; not measurement data' } else { 'measurement data' }
    PrimaryGroups=$PrimaryGroups
    Rule='Median of paired treatment-minus-baseline deltas must exceed both within-arm max-minus-min ranges to resolve a direction'
    Comparisons=$comparisons; SkippedComparisons=$skipped
}
$result | ConvertTo-Json -Depth 16 | Set-Content -LiteralPath (Join-Path $Out 'paired-summary.json') -Encoding UTF8
$flat | Export-Csv -LiteralPath (Join-Path $Out 'paired-summary.csv') -NoTypeInformation -Encoding UTF8
$baselines = @()
$baselineFlat = @()
foreach ($sample in @('A','B','C','D','E','E120')) {
    $rows = @()
    $reasons = @()
    foreach ($pass in 1..3) {
        $file = Join-Path (Join-Path $Data ($sample + '-baseline-p' + $pass)) 'result.json'
        if (!(Test-Path -LiteralPath $file)) { $reasons += 'p' + $pass + ': missing'; continue }
        try { $row=Get-Content -Raw -LiteralPath $file | ConvertFrom-Json }
        catch { $reasons += 'p' + $pass + ': unreadable'; continue }
        if ($row.DryRun -and !$AllowDryRun) { $reasons += 'p' + $pass + ': empty test'; continue }
        if ($row.Status -ne 'complete' -or $row.SteadyInterrupted -or @($row.Phases | Where-Object { !$_.Comparable }).Count -gt 0) {
            $reasons += 'p' + $pass + ': failed playback gate'; continue
        }
        $rows += $row
    }
    if ($rows.Count -ne 3) { $baselines += [pscustomobject]@{Sample=$sample;Status='incomplete';Passed=$rows.Count;Reasons=$reasons}; continue }
    $entry=[pscustomobject][ordered]@{Sample=$sample;Status='complete';Phases=@();RemoteSessions=@($rows | ForEach-Object {$_.Environment.'remote-desktop-session'} | Select-Object -Unique)}
    foreach ($phaseName in @('fill','steady')) {
        $phases=@($rows | ForEach-Object {@($_.Phases | Where-Object Name -eq $phaseName)[0]})
        $primary=Get-Range @($phases | ForEach-Object {Get-Primary $_})
        $groups=[ordered]@{}
        $names=@($phases | ForEach-Object {$_.Groups.PSObject.Properties.Name} | Sort-Object -Unique)
        foreach ($group in $names) { $groups[$group]=Get-Range @($phases | ForEach-Object {Get-Group $_ $group}) }
        $gpu=[ordered]@{}
        $engines=@($phases | ForEach-Object {$_.Gpu.Engines.PSObject.Properties.Name} | Sort-Object -Unique)
        foreach ($engine in $engines) {
            $available=@($phases | ForEach-Object {$_.Gpu.Engines.PSObject.Properties[$engine]})
            if ($available.Count -eq 3) {
                $gpu[$engine]=[pscustomobject][ordered]@{WindowMedians=(Get-Range @($phases | ForEach-Object {$_.Gpu.Engines.$engine.Median}));WindowP95=(Get-Range @($phases | ForEach-Object {$_.Gpu.Engines.$engine.P95}))}
            } else { $gpu[$engine]=[pscustomobject]@{Status='unavailable in one or more repetitions'} }
        }
        $entry.Phases += [pscustomobject][ordered]@{Name=$phaseName;Primary=$primary;Process=(Get-Range @($phases | ForEach-Object ProcessMsPerSecond));Groups=$groups;Gpu=$gpu;Drops=@($phases | ForEach-Object Drops);ThreadGapPercent=@($phases | ForEach-Object ThreadSumGapPercent)}
        $baselineFlat += [pscustomobject][ordered]@{Sample=$sample;Phase=$phaseName;Min=$primary.Min;Median=$primary.Median;Max=$primary.Max}
    }
    $baselines += $entry
}
$baselines | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $Out 'baseline-summary.json') -Encoding UTF8
$baselineFlat | Export-Csv -LiteralPath (Join-Path $Out 'baseline-summary.csv') -NoTypeInformation -Encoding UTF8
$markdown=@('# CPU cost summary', '', $result.DataKind, '', 'Units: CPU milliseconds per actually played second.',
    'Primary: demux + core + video-decode + curl + managed-threadpool.',
    'Direction requires the paired median delta to exceed both within-arm ranges.', '',
    '## Baselines', '| Sample | Phase | Min | Median | Max |', '|---|---|---:|---:|---:|')
foreach ($row in $baselineFlat) { $markdown += ('| {0} | {1} | {2:F3} | {3:F3} | {4:F3} |' -f $row.Sample,$row.Phase,$row.Min,$row.Median,$row.Max) }
$markdown += @('', '## Paired comparisons', '| Comparison | Phase | Pairs | Baseline median | Treatment median | Paired delta median | Range threshold | Direction |', '|---|---|---:|---:|---:|---:|---:|---|')
foreach ($row in $flat) { $markdown += ('| {0} | {1} | {2} | {3:F3} | {4:F3} | {5:F3} | {6:F3} | {7} |' -f $row.Comparison,$row.Phase,$row.Pairs,$row.BaselineMedian,$row.TreatmentMedian,$row.PairedDeltaMedian,$row.IntraArmRange,$row.Verdict) }
foreach ($cohort in $comparisons) {
    foreach ($phase in $cohort.Phases) {
        $markdown += @('', ('### ' + $cohort.Comparison + ' / ' + $phase.Name), '| CPU group | Baseline min/median/max | Treatment min/median/max | Paired delta | Direction |', '|---|---|---|---:|---|')
        foreach ($property in $phase.Groups.GetEnumerator()) {
            $metric=$property.Value
            $markdown += ('| {0} | {1:F3}/{2:F3}/{3:F3} | {4:F3}/{5:F3}/{6:F3} | {7:F3} | {8} |' -f $property.Key,$metric.Baseline.Min,$metric.Baseline.Median,$metric.Baseline.Max,$metric.Treatment.Min,$metric.Treatment.Median,$metric.Treatment.Max,$metric.PairedDelta.Median,$metric.Verdict)
        }
    }
}
$markdown += @('', '## Incomplete / excluded comparisons')
foreach ($item in $skipped) { $markdown += '- ' + $item.Comparison + ': ' + $item.Reason }
$markdown | Set-Content -LiteralPath (Join-Path $Out 'summary.md') -Encoding UTF8
'ANALYSIS complete-comparisons=' + $comparisons.Count + ' skipped=' + $skipped.Count
