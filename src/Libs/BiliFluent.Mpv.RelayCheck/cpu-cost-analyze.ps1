param([Parameter(Mandatory=$true)][string]$Data, [string]$Out = '', [string]$Comparison = '')
# Offline analysis only. No player, counter query, native call, or timing window is started.
$ErrorActionPreference = 'Stop'
if (!$Out) { $Out = $Data }
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$PrimaryGroups = @('mpv-demux', 'mpv-core', 'mpv-video-decode', 'mpv-curl', 'managed-threadpool')

function Get-Range([double[]]$Values) {
    $sorted = @($Values | Sort-Object)
    if ($sorted.Count -ne 3) { throw 'Each comparison arm must contain exactly three complete repetitions.' }
    return [pscustomobject][ordered]@{ Min=$sorted[0]; Median=$sorted[1]; Max=$sorted[2]; Span=$sorted[2]-$sorted[0] }
}

function Compare-Metric([double[]]$Baseline, [double[]]$Treatment) {
    $left = Get-Range $Baseline
    $right = Get-Range $Treatment
    $deltas = @(0..2 | ForEach-Object { $Treatment[$_] - $Baseline[$_] })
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
    if ($entries.Count -ne 6) {
        $skipped += [pscustomobject]@{ Comparison=$name; Reason='incomplete alternating manifest'; Entries=$entries.Count }
        continue
    }
    $leftRows = @()
    $rightRows = @()
    for ($index=0; $index -lt 6; $index++) {
        $entry = $entries[$index]
        $expectedArm = if ($index % 2 -eq 0) { 'baseline' } else { 'treatment' }
        if ($entry.Comparison -ne $name -or [int]$entry.Repetition -ne ([int][Math]::Floor($index/2)+1) -or $entry.Arm -ne $expectedArm) {
            throw 'Comparison manifest is not baseline,treatment repeated three times in chronological order.'
        }
        $file = Join-Path (Join-Path $Data $entry.Key) 'result.json'
        $row = Get-Content -Raw -LiteralPath $file | ConvertFrom-Json
        if ($row.Status -ne 'complete' -or !$row.Exclusive -or $row.SteadyInterrupted) {
            throw 'A comparison includes an incomplete, nonexclusive, or interrupted pass; preserve it and report the blocker.'
        }
        $initialSession = $row.Environment.'remote-desktop-session-at-start'
        if ($initialSession -and $initialSession -ne $row.Environment.'remote-desktop-session') {
            throw 'The desktop session changed during a comparison pass; exclude that pass before assigning a direction.'
        }
        if ($entry.Arm -eq 'baseline') { $leftRows += $row } else { $rightRows += $row }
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
        Comparison=$name; Sample=$leftRows[0].Sample; Treatment=$rightRows[0].Variant
        SourceKeys=@($entries | ForEach-Object Key); RemoteSessions=$sessions; DisplayFps=$displays
        MeasurementRevisions=$versions; EnvironmentConsistent=$script:CohortConsistent
        Phases=@()
    }
    foreach ($phaseName in @('fill','steady')) {
        $left = @($leftRows | ForEach-Object { $row=$_; @($row.Phases | Where-Object Name -eq $phaseName)[0] })
        $right = @($rightRows | ForEach-Object { $row=$_; @($row.Phases | Where-Object Name -eq $phaseName)[0] })
        if ($left.Count -ne 3 -or $right.Count -ne 3) { throw 'A comparison is missing a CPU phase.' }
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
            if ($values.Count -ne 6) { $gpu[$engine]=[pscustomobject]@{ Status='unavailable in one or more arms' }; continue }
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
            Comparison=$name; Phase=$phaseName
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
    Units='CPU milliseconds per actually played second; GPU percentages are remote-session-specific'
    PrimaryGroups=$PrimaryGroups
    Rule='Median of paired treatment-minus-baseline deltas must exceed both within-arm max-minus-min ranges to resolve a direction'
    Comparisons=$comparisons; SkippedComparisons=$skipped
}
$result | ConvertTo-Json -Depth 16 | Set-Content -LiteralPath (Join-Path $Out 'paired-summary.json') -Encoding UTF8
$flat | Export-Csv -LiteralPath (Join-Path $Out 'paired-summary.csv') -NoTypeInformation -Encoding UTF8
'ANALYSIS complete-comparisons=' + $comparisons.Count + ' skipped=' + $skipped.Count
