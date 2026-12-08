param(
    [Parameter(Mandatory=$true)][string]$Root,
    [Parameter(Mandatory=$true)][string]$Media,
    [Parameter(Mandatory=$true)][string]$Out,
    [Parameter(Mandatory=$true)][string]$Lease,
    [Parameter(Mandatory=$true)][string]$NugetPackages,
    [string]$Ass = '',
    [int]$Passes = 20,
    [int]$ControlPasses = 10,
    [ValidateRange(1,2400)][int]$MaxSeconds = 2400,
    [string]$CheckDll = ''
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object Text.UTF8Encoding($false)
$clock = [Diagnostics.Stopwatch]::StartNew()
$env:TEMP = Join-Path $env:LOCALAPPDATA 'Temp\bf-dmstall'
$env:TMP = $env:TEMP
$env:NUGET_PACKAGES = $NugetPackages
[void](New-Item -ItemType Directory -Force -Path $env:TEMP)
[IO.File]::WriteAllText((Join-Path $Out 'runner.pid'), "$PID")
$rows = New-Object 'Collections.Generic.List[object]'
Add-Type -AssemblyName System.Windows.Forms
$terminalServer = [Windows.Forms.SystemInformation]::TerminalServerSession
Add-Type -TypeDefinition @'
using System.Runtime.InteropServices;
public static class DmStallSession {
    [DllImport("kernel32.dll")] public static extern uint WTSGetActiveConsoleSessionId();
}
'@
$consoleSession = [DmStallSession]::WTSGetActiveConsoleSessionId()
$processSession = [Diagnostics.Process]::GetCurrentProcess().SessionId
$isConsole = ($consoleSession -eq $processSession)
function Clean([string]$text) {
    $text = $text.Replace($Root, '<repo>').Replace($Media, '<media>').Replace($Out, '<run>').Replace($env:TEMP, '<temp>')
    return ($text -replace '(?i)[A-Z]:\\Users\\[^\\\s"'']+', '<user>' -replace '(?i)/mnt/[a-z]/Users/[^/\s"'']+', '<user>' `
        -replace '(?m)^Debug session time:.*$', 'Debug session time: <see result.json UTC timestamp>')
}
function Summary {
    $lines = @('# 弹幕停顿测量', '', "TerminalServerSession=$terminalServer；console-session=$consoleSession；process-session=$processSession；独占锁=是；总时限=$MaxSeconds 秒。", '',
        '探针：独立线程每 20 ms 同步读取 time-pos；阈值 100 ms；起播段（读取前位置 <5 秒或装载后墙时 <5 秒）只记数，之后为稳态段。',
        '结论、触发率和转储只看稳态段；watchdog 每 5 ms 检查进行中的稳态读取，每遍最多 3 份转储。',
        '丢帧/缓存使用独立旁路线程采样，前后值附采样墙时；计时线程不做其他同步属性调用，避免先吞掉阻塞。',
        '读取耗时包含转储干扰，TriggerElapsedMs 是转储前已阻塞的时间；栈是否命中真实阻塞须结合日志确认。',
        'baseline/none/warmup/font 轮流交替；字体相关选项保持默认。warmup 在同一 ASS 的 61 秒附加字形事件，暂停渲染截图后精确跳回 0 秒。',
        '未设置缓存选项臂：未确认有不改变外观且适用于副 ASS 轨的缓存选项。', '',
        '| 臂 | 完成/计划 | 失败 | 起播读数 | 稳态命中遍数 | 稳态读数 | 稳态最大 ms | 会话 |', '|---|---:|---:|---:|---:|---:|---:|---|')
    foreach ($arm in @('baseline','none','warmup','font')) {
        $group = @($rows | Where-Object Arm -eq $arm)
        $done = @($group | Where-Object Status -eq 'complete')
        $planned = $ControlPasses; if ($arm -eq 'baseline') { $planned = $Passes }
        $stalled = @($done | Where-Object StallCount -gt 0).Count
        $count = ($done | Measure-Object StallCount -Sum).Sum
        $startup = ($done | Measure-Object StartupStallCount -Sum).Sum
        $maximum = ($done | Measure-Object MaxReadMs -Maximum).Maximum
        $sessions = ($group | Select-Object -ExpandProperty Session -Unique) -join ','
        $lines += "| $arm | $($done.Count)/$planned | $(@($group | Where-Object Status -ne 'complete').Count) | $startup | $stalled | $count | $maximum | $sessions |"
    }
    $lines += @('', "已用秒数=$([Math]::Round($clock.Elapsed.TotalSeconds, 2))；未执行的计划项保留为未验证（40 分钟上限可能截断默认计划）。", '',
        '各遍目录 result.json 保存全部探针、计时、丢帧前后值、线程名称与 OS ID；命中遍保留 mpv.log、dmp 和 threads.txt；未命中遍只保留结果摘要和 ASS。',
        '原始 dmp 仅供本机分析，不应上传。远程/断开会话结果不能替代本地 console 会话结论。')
    [IO.File]::WriteAllLines((Join-Path $Out 'summary.md'), $lines, (New-Object Text.UTF8Encoding($false)))
    $rows | ConvertTo-Json -Depth 8 | Set-Content -Encoding UTF8 (Join-Path $Out 'trials.json')
}
function Run-Bounded([string]$exe, [string[]]$arguments, [string]$prefix, [double]$seconds) {
    $process = Start-Process -FilePath $exe -ArgumentList $arguments -PassThru -WindowStyle Hidden -RedirectStandardOutput "$prefix.stdout" -RedirectStandardError "$prefix.stderr"
    $null = $process.Handle
    if (!$process.WaitForExit([int]([Math]::Max(1,$seconds) * 1000))) {
        & taskkill.exe /PID $process.Id /T /F 2>&1 | Out-Null
        $process.WaitForExit()
        return -1
    }
    $process.WaitForExit()
    $process.Refresh()
    return $process.ExitCode
}
try {
    Summary
    if ($Passes -lt 0 -or $ControlPasses -lt 0 -or $Passes -gt 100 -or $ControlPasses -gt 100) { throw 'Invalid pass count.' }
    if (!(Test-Path (Join-Path $Media 'B.m4s')) -or !(Test-Path (Join-Path $Media 'audio.m4a'))) { throw 'Prepared B/audio media is missing.' }
    $dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
    if (!$CheckDll) {
        $bundle = Join-Path $env:TEMP 'bf-relaycheck-net11'
        $CheckDll = Join-Path $bundle 'BiliFluent.Mpv.RelayCheck\bin\BiliFluent.Mpv.RelayCheck.dll'
        # Build with the installed net11 SDK without changing the application's global.json.
        $build = @('build', ('"' + (Join-Path $Root 'src\Libs\BiliFluent.Mpv.RelayCheck\BiliFluent.Mpv.RelayCheck.csproj') + '"'), '-c', 'Debug',
            ('"-p:BuildOutDir=' + $bundle + '/"'), ('"-p:SolutionDir=' + $Root + '\src/"'), '-nologo', '-v:q')
        Push-Location $env:TEMP
        try { $exit = Run-Bounded $dotnet $build (Join-Path $Out 'build') ([Math]::Min(300,$MaxSeconds - $clock.Elapsed.TotalSeconds - 5)) }
        finally { Pop-Location }
        if ($exit -ne 0) { throw 'RelayCheck Debug build failed; see build.stdout.' }
    }
    $native = Join-Path $Root 'src\Desktop\BiliFluent.App\Assets\libmpv\x64\libmpv-2.dll'
    $cdb = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\Debuggers\x64\cdb.exe'
    for ($pass = 1; $pass -le [Math]::Max($Passes,$ControlPasses); $pass++) {
        foreach ($arm in @('baseline','none','warmup','font')) {
            if (($arm -eq 'baseline' -and $pass -gt $Passes) -or ($arm -ne 'baseline' -and $pass -gt $ControlPasses)) { continue }
            if ($clock.Elapsed.TotalSeconds -gt $MaxSeconds - 120) { break }
            $name = "$arm-p$pass"
            $directory = Join-Path $Out $name
            [void](New-Item -ItemType Directory -Path $directory)
            $arguments = @(('"' + $CheckDll + '"'), 'danmaku-stall', ('"dll=' + $native + '"'), ('"media=' + $Media + '"'),
                ('"out=' + $directory + '"'), ('"lock=' + $Lease + '"'), "arm=$arm")
            if ($Ass) { $arguments += ('"ass=' + $Ass + '"') }
            $exit = Run-Bounded $dotnet $arguments (Join-Path $directory 'runner') ([Math]::Min(135,$MaxSeconds - $clock.Elapsed.TotalSeconds - 5))
            $row = [ordered]@{ Arm=$arm; Pass=$pass; Status='failed'; ExitCode=$exit; Session='unknown'; StartupStallCount=0; StallCount=0; MaxReadMs=0; Reason='result-missing'; StackStatus=@() }
            $resultFile = Join-Path $directory 'result.json'
            if (Test-Path $resultFile) {
                $result = Get-Content -Raw $resultFile | ConvertFrom-Json
                $row.Status = $result.Status; $row.Reason = $result.Failure
                if ($exit -ne 0) { $row.Status = 'failed' }
                $row.Session = 'local'
                if ($result.Session.ConnectionState -ne 0) { $row.Session = 'disconnected' }
                elseif ($result.Session.Remote -or $terminalServer -or !$isConsole) { $row.Session = 'remote' }
                $row.StartupStallCount = @($result.Probes | Where-Object { $_.Phase -eq 'startup' -and $_.Milliseconds -ge 100 }).Count
                $steady = @($result.Probes | Where-Object Phase -eq 'steady')
                $row.StallCount = @($steady | Where-Object Milliseconds -ge 100).Count
                $row.MaxReadMs = ($steady | Measure-Object Milliseconds -Maximum).Maximum
                if ($row.StallCount -eq 0) { Remove-Item -ErrorAction SilentlyContinue (Join-Path $directory 'mpv.log') }
            }
            foreach ($dump in @(Get-ChildItem $directory -Filter '*.dmp')) {
                if (Test-Path $cdb) {
                    $stack = [IO.Path]::ChangeExtension($dump.FullName, '.threads')
                    # Export-only local lookup is bounded; network symbol loading can exceed a short stall's entire trial budget.
                    $debugArgs = @('-z', ('"' + $dump.FullName + '"'), '-y', ('"' + (Join-Path $env:TEMP 'symbols') + '"'),
                        '-c', '".echo BEGIN_THREADS; ~; ~* kp 80; lmvm libmpv_2; q"')
                    $debugExit = Run-Bounded $cdb $debugArgs $stack ([Math]::Min(45,$MaxSeconds - $clock.Elapsed.TotalSeconds - 5))
                    $row.StackStatus += ($dump.Name + ':cdb-exit=' + $debugExit)
                    [IO.File]::WriteAllText(($stack + '.txt'), (Clean ([IO.File]::ReadAllText(($stack + '.stdout')))))
                    Remove-Item ($stack + '.stdout'),($stack + '.stderr')
                }
                else { $row.StackStatus += ($dump.Name + ':cdb-unavailable') }
            }
            foreach ($file in @(Get-ChildItem $directory -File | Where-Object Extension -in @('.log','.stdout','.stderr'))) {
                [IO.File]::WriteAllText($file.FullName, (Clean ([IO.File]::ReadAllText($file.FullName))))
            }
            $rows.Add([pscustomobject]$row)
            Summary
            Write-Output ("TRIAL=$name STATUS=" + $row.Status + ' SESSION=' + $row.Session + ' STARTUP_STALLS=' + $row.StartupStallCount + ' STEADY_STALLS=' + $row.StallCount + ' STEADY_MAX_MS=' + $row.MaxReadMs)
        }
    }
}
catch { [IO.File]::WriteAllText((Join-Path $Out 'failure.txt'), (Clean $_.Exception.Message)); Write-Output ('FAILED=' + (Clean $_.Exception.Message)) }
finally {
    Summary
    foreach ($file in @(Get-ChildItem $Out -File | Where-Object Extension -in @('.stdout','.stderr'))) {
        [IO.File]::WriteAllText($file.FullName, (Clean ([IO.File]::ReadAllText($file.FullName))))
    }
    Remove-Item -ErrorAction SilentlyContinue (Join-Path $Out 'runner.pid')
}
if (@($rows | Where-Object Status -eq 'complete').Count -eq 0 -or @($rows | Where-Object Status -ne 'complete').Count -gt 0) { exit 1 }
