#Requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateRange(1,1000)][int]$Rounds = 15,
    [ValidateRange(2,100)][int]$Warmup = 2,
    [ValidateRange(5,120)][int]$TimeoutSec = 20,
    [string]$MdmDir,
    [switch]$DryRun,
    [string]$DesktopDir = 'publish\desktop',
    [Alias('Paths')][string[]]$SelectedPaths
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
. (Join-Path $PSScriptRoot 'lib\Common.ps1')
. (Join-Path $PSScriptRoot 'lib\Clients.ps1')
. (Join-Path $PSScriptRoot 'lib\Stats.ps1')
Set-InvariantCulture
if (-not ('AddPathServer' -as [type])) {
    Add-Type -Path (Join-Path $PSScriptRoot 'lib\AddPathTiming.cs')
}

if (-not [IO.Path]::IsPathRooted($DesktopDir)) { $DesktopDir = Join-Path $repo $DesktopDir }
$DesktopDir = [IO.Path]::GetFullPath($DesktopDir)
$script:Paths = @{
    Desktop = Join-Path $DesktopDir 'BoltFetch.exe'
    Native = Join-Path $DesktopDir 'BoltFetch.NativeHost.exe'
    Cli = Join-Path $repo 'publish\cli\boltfetch.exe'
    MdmAppExe = $null
}
if ($MdmDir) {
    if (-not [IO.Path]::IsPathRooted($MdmDir)) { $MdmDir = Join-Path $repo $MdmDir }
    $script:Paths.MdmAppExe = Join-Path $MdmDir 'misterdownloadmanager.exe'
} elseif (-not $DryRun) {
    # Use the same default installation as Run-Bench when present.
    $candidate = Join-Path $env:USERPROFILE 'Downloads\MisterDownloadManager-0.5.2-x64\MisterDownloadManager-0.5.2-x64\misterdownloadmanager.exe'
    if (Test-Path -LiteralPath $candidate -PathType Leaf) { $script:Paths.MdmAppExe = $candidate }
}

# Derive the Chromium origin the same way as BrowserExtension in the host.
$manifest = Get-Content -Raw -Encoding UTF8 (Join-Path $repo 'extension\manifest.json') | ConvertFrom-Json
$sha = [Security.Cryptography.SHA256]::Create()
try { $digest = $sha.ComputeHash([Convert]::FromBase64String($manifest.key)) } finally { $sha.Dispose() }
$id = -join $(foreach ($b in $digest[0..15]) { [char](97 + ($b -shr 4)); [char](97 + ($b -band 15)) })
$nativeArgs = @("chrome-extension://$id/", '--parent-window=0')

$stamp = (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + "-$PID"
$script:TempRoot = Join-Path ([IO.Path]::GetTempPath()) "boltfetch-addpath-$stamp"
$outDir = Join-Path $repo "docs\bench\results\addpath-$stamp"
$rows = New-Object 'System.Collections.Generic.List[object]'
$notes = New-Object 'System.Collections.Generic.List[string]'
$proof = New-Object 'System.Collections.Generic.List[string]'
$stages = New-Object 'System.Collections.Generic.List[object]'
$coldPaths = @('desktop-cold','native-cold')
$desktopResidentPaths = @('desktop-no-pipe','desktop-warm','native-warm')
$nativePaths = @('native-eof','native-warm','native-cold','dry-native-frame')
$server = $null
$lease = $null
$held = $false
$runBefore = $null
$nativeBefore = $null
$failure = $null

function Get-RegistrySnapshot {
    param([string]$Path, [string]$OnlyName)
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($Path)
    try {
        $values = @(
            if ($key) {
                foreach ($name in ($key.GetValueNames() | Sort-Object)) {
                    if ($OnlyName -and $name -ne $OnlyName) { continue }
                    [pscustomobject]@{
                        Name = $name
                        Kind = [string]$key.GetValueKind($name)
                        Value = $key.GetValue($name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
                    }
                }
            }
        )
        return [pscustomobject]@{ Exists = ($null -ne $key); Values = $values }
    } finally { if ($key) { $key.Dispose() } }
}

function Get-NativeRegistration {
    foreach ($vendor in @('Google\Chrome', 'Microsoft\Edge')) {
        Get-RegistrySnapshot -Path "Software\$vendor\NativeMessagingHosts\com.boltfetch.host"
    }
}

function ConvertTo-AddPathSnapshot {
    param($Value)
    [System.Management.Automation.PSSerializer]::Serialize($Value, 5)
}

function Restore-RunValue {
    $now = Get-RegistrySnapshot -Path $runPath -OnlyName BoltFetch
    $beforeXml = ConvertTo-AddPathSnapshot $runBefore
    if ((ConvertTo-AddPathSnapshot $now) -cne $beforeXml) {
        $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($runPath, $true)
        try {
            if ($runBefore.Values.Count) {
                if (-not $key) { $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($runPath) }
                $entry = $runBefore.Values[0]
                $key.SetValue($entry.Name, $entry.Value, [Microsoft.Win32.RegistryValueKind]$entry.Kind)
            } elseif ($key) {
                $key.DeleteValue('BoltFetch', $false)
            }
        } finally { if ($key) { $key.Dispose() } }
    }
    if ((ConvertTo-AddPathSnapshot (Get-RegistrySnapshot -Path $runPath -OnlyName BoltFetch)) -cne $beforeXml) {
        throw 'Run\BoltFetch degeri/anahtar durumu dogrulanamadi.'
    }
    $proof.Add('HKCU Run\BoltFetch: deger, tur ve varlik kontrolu basarili.')
}

function Enter-AddPathProfile {
    param([string]$DataDir, [string]$Name)
    # Same-parent rename preserves hidden files, empty directories, ACLs and file metadata.
    $data = [IO.Path]::GetFullPath($DataDir)
    $backup = [IO.Path]::GetFullPath("$data.addpath-$stamp")
    if ((Split-Path -Parent $data) -cne (Split-Path -Parent $backup)) { throw "Gecersiz yedek yolu: $backup" }
    $item = Get-Item -LiteralPath $data -Force -ErrorAction SilentlyContinue
    if ($item -and ((-not $item.PSIsContainer) -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint))) {
        throw "Profil normal bir klasor olmali: $data"
    }
    $hashes = Get-TreeHashLines -Root $data
    if ($hashes -cmatch "`tokunamadi$") { throw "Profil hash'i okunamadi: $data" }
    $state = [pscustomobject]@{ Name = $Name; Data = $data; Backup = $backup; Existed = [bool]$item; Hashes = $hashes; Active = $false }
    $stages.Add($state)
    if ($state.Existed) {
        [IO.Directory]::Move($data, $backup)
        Write-Host "$Name yedegi: $backup"
    }
    $state.Active = $true
}

function Restore-AddPathProfile {
    param($State)
    if (-not $State.Active) { return }
    if ($State.Existed -and ((Get-TreeHashLines -Root $State.Backup) -join "`n") -cne ($State.Hashes -join "`n")) {
        throw "$($State.Name) yedegi dogrulanamadi: $($State.Backup)"
    }
    if (-not (Remove-PathRetry -Path $State.Data)) { throw "Olcum profili silinemedi: $($State.Data)" }
    if ($State.Existed) { [IO.Directory]::Move($State.Backup, $State.Data) }
    if (((Get-TreeHashLines -Root $State.Data) -join "`n") -cne ($State.Hashes -join "`n")) {
        throw "$($State.Name) profil geri yuklemesi dogrulanamadi: $($State.Data)"
    }
    $proof.Add("$($State.Name) profili: klasor varligi ve dosya SHA-256 listesi dogrulandi.")
}

function Get-AddPathDesktopProcesses {
    Get-Process -Name BoltFetch -ErrorAction SilentlyContinue | Where-Object {
        $_.SessionId -eq $session -and $_.Path -eq $script:Paths.Desktop
    }
}

function Stop-AddPathProcess {
    param([Diagnostics.Process]$Process, [switch]$Desktop)
    if (-not $Process -or $Process.HasExited) { return }
    if ($Desktop) {
        foreach ($w in @(Get-ProcWindows -ProcessIds @($Process.Id))) {
            if ($w.Class -like 'HwndWrapper*') { Send-WindowClose -Hwnd $w.Hwnd }
        }
        if ($Process.WaitForExit(5000)) { return }
    }
    try { $Process.Kill() } catch { if (-not $Process.HasExited) { throw } }
    if (-not $Process.WaitForExit(5000)) { throw "Surec durdurulamadi: $($Process.Id)" }
    if ($Desktop) { Write-Warning "Olcum icin baslatilan masaustu normal kapanmadi ve sonlandirildi." }
}

function Wait-AddPathReady {
    param($Process, [string]$Marker)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt $TimeoutSec) {
        if ($Process.HasExited) { throw "Uygulama acilista cikti (kod $($Process.ExitCode))." }
        if (Test-Path -LiteralPath $Marker) {
            Start-Sleep -Milliseconds 2500
            if ($Process.HasExited) { throw "Uygulama acilista cikti (kod $($Process.ExitCode))." }
            return
        }
        Start-Sleep -Milliseconds 50
    }
    throw "Uygulama hazir olmadi: $Marker"
}

function Set-AddPathTimings {
    param($Row, $Run, $Probe)
    if ($Run.SpawnTick) { $Row.t_spawn = [AddPathServer]::Milliseconds($Run.SpawnTick) }
    if ($Run.StartedTick) { $Row.t_started = [AddPathServer]::Milliseconds($Run.StartedTick); $Row.startMs = $Row.t_started - $Row.t_spawn }
    if ($Run.ExitTick) { $Row.t_exit = [AddPathServer]::Milliseconds($Run.ExitTick); $Row.exitMs = $Row.t_exit - $Row.t_spawn }
    if ($server.FirstTick) {
        $Row.t_req = [AddPathServer]::Milliseconds($server.FirstTick)
        $Row.requestMs = $Row.t_req - $Row.t_spawn
        $Row.method = $server.FirstMethod
    }
    if ($Run.SendTick) {
        $Row.t_send = [AddPathServer]::Milliseconds($Run.SendTick)
        if ($server.FirstTick) { $Row.sendToRequestMs = $Row.t_req - $Row.t_send }
        if ($Run.ReplyTick) {
            $Row.t_reply = [AddPathServer]::Milliseconds($Run.ReplyTick)
            $Row.sendToReplyMs = $Row.t_reply - $Row.t_send
        }
    }
    if ($Probe) {
        if ($Probe.DesktopPid) { $Row.desktopPid = $Probe.DesktopPid }
        if ($Probe.ProcTick) { $Row.t_proc = [AddPathServer]::Milliseconds($Probe.ProcTick) }
        if ($Probe.PipeTick) { $Row.t_pipe = [AddPathServer]::Milliseconds($Probe.PipeTick) }
        if ($Probe.WindowTick) { $Row.t_window = [AddPathServer]::Milliseconds($Probe.WindowTick) }
        elseif ($Row.path -eq 'native-cold') { $Row.windowNote = 'No matching HWND observed; --minimized can start in the tray without creating one.' }
        else { $Row.windowNote = 'No matching main-window HWND observed before shutdown.' }
        if ($Probe.ProcPollMaxTicks) { $Row.procPollMaxMs = $Probe.ProcPollMaxTicks * 1000.0 / [Diagnostics.Stopwatch]::Frequency }
        if ($Probe.PipePollMaxTicks) { $Row.pipePollMaxMs = $Probe.PipePollMaxTicks * 1000.0 / [Diagnostics.Stopwatch]::Frequency }
        if ($Probe.PipeDetectionGapTicks) { $Row.pipeDetectGapMs = $Probe.PipeDetectionGapTicks * 1000.0 / [Diagnostics.Stopwatch]::Frequency }
        if ($Probe.ProcTick) { $Row.procMs = $Row.t_proc - $Row.t_spawn }
        if ($Probe.PipeTick) {
            $Row.pipeMs = $Row.t_pipe - $Row.t_spawn
            if ($Probe.ProcTick) { $Row.procToPipeMs = $Row.t_pipe - $Row.t_proc }
            if ($server.FirstTick) { $Row.pipeToRequestMs = $Row.t_req - $Row.t_pipe }
            if ($Run.ReplyTick) { $Row.pipeToReplyMs = $Row.t_reply - $Row.t_pipe }
        }
        if ($Probe.ProcTick -and $server.FirstTick) { $Row.procToRequestMs = $Row.t_req - $Row.t_proc }
    }
}

function Invoke-AddPathTrial {
    param([string]$Path, [int]$Round, [string]$Dir)
    $file = 'tiny-{0:0000}.bin' -f $Round
    $route = "/$file"
    $url = "http://127.0.0.1:$($server.Port)$route"
    $target = Join-Path $Dir $file
    $cold = $Path -in $coldPaths
    $desktopCold = $Path -eq 'desktop-cold'
    $wantRequest = $cold -or $Path -in @('desktop-warm','native-warm','cli','mdm')
    $native = $Path -in $nativePaths
    $wantReply = $native -and $Path -ne 'native-eof'
    $expectCode = 0
    $frame = $null
    switch ($Path) {
        'desktop-no-pipe' { $exe = $script:Paths.Desktop; $argv = @('--minimized') }
        { $_ -in @('desktop-warm','desktop-cold') } { $exe = $script:Paths.Desktop; $argv = @('--add', $url, '--start') }
        'cli' { $exe = $script:Paths.Cli; $argv = @('download', $url, '-o', $target, '--quiet') }
        'mdm' { $exe = $script:Paths.MdmAppExe; $argv = @('/d', $url, '/p', $Dir, '/f', $file, '/n') }
        default {
            $exe = $script:Paths.Native
            $argv = $nativeArgs
            if ($wantReply) {
                $version = 1
                if ($Path -eq 'dry-native-frame') { $version = 0; $expectCode = 1 }
                $json = [ordered]@{ v = $version; url = $url; start = $true } | ConvertTo-Json -Compress
                $frame = [AddPathProcess]::EncodeFrame($json)
            }
        }
    }
    $server.Arm($(if ($wantRequest) { $route } else { $null }))
    $row = [pscustomobject][ordered]@{
        path = $Path; round = $Round; warmup = (-not $DryRun -and $Round -le $Warmup); status = 'failed'
        url = $(if ($wantRequest) { $url }); pid = $null; exitCode = $null; method = $null
        t_spawn = $null; t_started = $null; t_exit = $null; t_req = $null; t_send = $null; t_reply = $null
        startMs = $null; exitMs = $null; requestMs = $null; sendToReplyMs = $null; sendToRequestMs = $null
        desktopPid = $null; t_proc = $null; t_pipe = $null; t_window = $null; windowNote = $null
        procMs = $null; pipeMs = $null; procToPipeMs = $null; pipeToRequestMs = $null; procToRequestMs = $null; pipeToReplyMs = $null
        procPollMaxMs = $null; pipePollMaxMs = $null; pipeDetectGapMs = $null; error = $null
    }
    $info = New-Object Diagnostics.ProcessStartInfo
    $info.FileName = $exe
    $info.WorkingDirectory = Split-Path -Parent $exe
    $info.Arguments = ($argv | ForEach-Object { ConvertTo-QuotedArg $_ }) -join ' '
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardInput = $native
    $info.RedirectStandardOutput = $native -or $Path -eq 'cli'
    $info.RedirectStandardError = $info.RedirectStandardOutput
    $run = New-Object AddPathProcess
    $started = $false
    $probe = $null
    try {
        if ($cold) { $probe = New-Object AddPathColdProbe($script:Paths.Desktop, $desktopPipe, $session) }
        $run.Start($info)
        $started = $true
        $row.pid = $run.Process.Id
        if ($info.RedirectStandardOutput) { $run.Redirect($frame) }
        $deadline = [Diagnostics.Stopwatch]::StartNew()
        if ($wantReply) {
            if (-not $run.Reply.Wait($TimeoutSec * 1000)) { throw 'NativeHost yanit vermedi.' }
            $reply = ConvertFrom-Json $run.Reply.Result
            if ($reply.ok -isnot [bool] -or $reply.ok -ne ($expectCode -eq 0)) { throw "NativeHost: $($reply.error)" }
        }
        if (-not $desktopCold) {
            if (-not $run.Process.WaitForExit([Math]::Max(0, $TimeoutSec * 1000 - [int]$deadline.ElapsedMilliseconds))) {
                throw 'Ekleyen surec zamaninda cikmadi.'
            }
            if ($run.Process.ExitCode -ne $expectCode) {
                $detail = if ($run.ErrorText -and $run.ErrorText.IsCompleted) { $run.ErrorText.Result.Trim() }
                throw "Cikis kodu $($run.Process.ExitCode). $detail"
            }
        }
        if ($wantRequest) {
            while ($deadline.Elapsed.TotalSeconds -lt $TimeoutSec -and -not (Test-FileReady -Path $target -Size ([AddPathServer]::Size))) {
                if ($desktopCold -and $run.Process.HasExited) { break }
                Start-Sleep -Milliseconds 10
            }
            if (-not $server.FirstTick) {
                $hint = if ($desktopCold -and $run.Process.HasExited) { " Cikis kodu $($run.Process.ExitCode)." }
                throw "Ilk GET/HEAD gelmedi.$hint"
            }
            if (-not (Test-FileReady -Path $target -Size ([AddPathServer]::Size))) { throw 'Deneme dosyasi tamamlanmadi.' }
        }
        if ($desktopCold -and $run.Process.HasExited) { throw 'Masaustu kapatma istenmeden cikti.' }
        $row.status = 'ok'
    } catch { $row.error = $_.Exception.Message }
    finally {
        try {
            if ($probe) {
                $probe.Dispose()
                if ($row.status -eq 'ok' -and ($probe.Error -or -not ($probe.ProcTick -and $probe.PipeTick))) {
                    $row.status = 'failed'
                    $row.error = if ($probe.Error) { $probe.Error } else { 'Soguk turun surec veya pipe damgasi eksik.' }
                }
            }
            try {
                if ($started) {
                    Stop-AddPathProcess -Process $run.Process -Desktop:($Path -like 'desktop-*')
                    $run.Process.WaitForExit()
                    $row.exitCode = $run.Process.ExitCode
                }
            } finally {
                if ($run.Process) { $run.Process.Dispose() }
                if ($Path -eq 'native-cold' -and $started) {
                    # The host may have launched the desktop even when its frame or download failed.
                    foreach ($desktop in @(Get-AddPathDesktopProcesses)) {
                        try { Stop-AddPathProcess -Process $desktop -Desktop }
                        finally { $desktop.Dispose() }
                    }
                }
            }
        } catch {
            $row.status = 'failed'
            $row.error = (@($row.error, $_.Exception.Message) | Where-Object { $_ }) -join ' / '
        } finally {
            Set-AddPathTimings -Row $row -Run $run -Probe $probe
            $rows.Add($row)
            if ($row.status -ne 'ok') { Write-Warning "$Path tur ${Round}: $($row.error)" }
        }
    }
}

function Format-AddPathStats {
    param([double[]]$Values)
    if (-not $Values.Count) { return '-' }
    $sorted = @($Values | Sort-Object)
    return ('{0:F2} / {1:F2} / {2:F2} - {3:F2}' -f (Get-Median $sorted),
        (Get-Quantile $sorted 0.90), $sorted[0], $sorted[-1])
}

function Write-AddPathResult {
    if ($rows.Count) {
        $rows | Export-Csv -LiteralPath (Join-Path $outDir 'runs.csv') -NoTypeInformation -Encoding UTF8
    } else {
        '"path","round","warmup","status","url","pid","exitCode","method","t_spawn","t_started","t_exit","t_req","t_send","t_reply","startMs","exitMs","requestMs","sendToReplyMs","sendToRequestMs","desktopPid","t_proc","t_pipe","t_window","windowNote","procMs","pipeMs","procToPipeMs","pipeToRequestMs","procToRequestMs","pipeToReplyMs","procPollMaxMs","pipePollMaxMs","pipeDetectGapMs","error"' |
            Set-Content -LiteralPath (Join-Path $outDir 'runs.csv') -Encoding UTF8
    }
    $summary = @(
        '# Faz 17d2 - Add path'
        ''
        ('Desktop publish directory: `{0}`' -f $DesktopDir)
        ''
        if ($DryRun) { 'Dry run: CLI and native framing checks only. These are not measurement results.' }
        else { "Requested per path: $Rounds measured + $Warmup warm-up. Successful measured rows enter the statistics." }
        ''
        'Each timing cell shows median / p90 / min - max (ms).'
        ''
        '| Path | OK / attempted | Start call | Process exit | First GET/HEAD | Send to reply | Send to GET/HEAD |'
        '| --- | ---: | ---: | ---: | ---: | ---: | ---: |'
        foreach ($path in $pathOrder) {
            $attempts = @($rows | Where-Object { $_.path -eq $path -and -not $_.warmup })
            $valid = @($attempts | Where-Object { $_.status -eq 'ok' })
            $cells = foreach ($metric in @('startMs','exitMs','requestMs','sendToReplyMs','sendToRequestMs')) {
                Format-AddPathStats @($valid | ForEach-Object { $_.$metric } | Where-Object { $null -ne $_ })
            }
            '| {0} | {1} / {2} | {3} |' -f $path, $valid.Count, $attempts.Count, ($cells -join ' | ')
        }
        ''
        'All timestamps in runs.csv are milliseconds on one Stopwatch clock. t_spawn is just before Process.Start and t_started is its return. Exit and reply are timestamped by the event callback and frame reader. t_req is recorded after the server reads the first matching request headers. Cold means application stopped, with normal OS caches. On desktop-cold, t_exit includes test-requested desktop shutdown and may have a nonzero exit code. On native-cold, t_exit and pid refer to NativeHost, and desktopPid identifies the desktop.'
        ''
        if (@($pathOrder | Where-Object { $_ -in $coldPaths }).Count) {
            '## Cold startup'
            ''
            '| Path | Start to process | Start to pipe | Start to first GET/HEAD | Process to pipe | Pipe to GET/HEAD | Process to GET/HEAD | Pipe to reply |'
            '| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |'
            foreach ($path in $pathOrder) {
                if ($path -notin $coldPaths) { continue }
                $valid = @($rows | Where-Object { $_.path -eq $path -and $_.status -eq 'ok' -and -not $_.warmup })
                $cells = foreach ($metric in @('procMs','pipeMs','requestMs','procToPipeMs','pipeToRequestMs','procToRequestMs','pipeToReplyMs')) {
                    Format-AddPathStats @($valid | ForEach-Object { $_.$metric } | Where-Object { $null -ne $_ })
                }
                '| {0} | {1} |' -f $path, ($cells -join ' | ')
            }
            ''
            'Cold timestamps record the first observation. The probe waits 1 ms between pipe queries and 2 ms between desktop queries. procPollMaxMs and pipePollMaxMs capture the largest actual gaps, including scheduling and query time. pipeDetectGapMs is the interval from the final absent reading to the first present one. A process snapshot can precede its reported timestamp by the time taken to enumerate it. Pipe presence is queried with WaitNamedPipe. Window detection looks for the BoltFetch WPF main-window title, including hidden HWNDs. windowNote explains absent observations.'
            $latePolls = @($rows | Where-Object { $_.pipePollMaxMs -gt 5 }).Count
            $lateDetections = @($rows | Where-Object { $_.pipeDetectGapMs -gt 5 }).Count
            if ($latePolls) { "Pipe sampling exceeded 5 ms in $latePolls trial(s), including $lateDetections at first detection." }
            'On native-cold, Pipe to reply includes the wait for a NativeHost retry (250 ms delay between attempts), connection, dispatch and response. Deltas are calculated per trial before aggregation. Close observations can appear out of order.'
            ''
        }
        if (-not $DryRun) {
            $comparisonRows = foreach ($comparison in @(
                @{ Label = 'Desktop warm exit minus desktop no-pipe exit'; A = 'desktop-warm'; B = 'desktop-no-pipe'; Metric = 'exitMs' }
                @{ Label = 'Desktop warm first request minus desktop no-pipe exit'; A = 'desktop-warm'; B = 'desktop-no-pipe'; Metric = 'requestMs'; Baseline = 'exitMs' }
                @{ Label = 'NativeHost first request minus NativeHost EOF exit'; A = 'native-warm'; B = 'native-eof'; Metric = 'requestMs'; Baseline = 'exitMs' }
                @{ Label = 'NativeHost exit minus NativeHost EOF exit'; A = 'native-warm'; B = 'native-eof'; Metric = 'exitMs' }
                @{ Label = 'Desktop warm first request minus CLI first request'; A = 'desktop-warm'; B = 'cli'; Metric = 'requestMs' }
                @{ Label = 'Desktop cold first request minus CLI first request'; A = 'desktop-cold'; B = 'cli'; Metric = 'requestMs' }
                @{ Label = 'NativeHost first request minus CLI first request'; A = 'native-warm'; B = 'cli'; Metric = 'requestMs' }
                @{ Label = 'Desktop warm exit minus MDM second-process exit'; A = 'desktop-warm'; B = 'mdm'; Metric = 'exitMs' }
            )) {
                if ($comparison.A -notin $pathOrder -or $comparison.B -notin $pathOrder) { continue }
                $baselineMetric = $comparison.Metric
                if ($comparison.Baseline) { $baselineMetric = $comparison.Baseline }
                $a = @($rows | Where-Object { $_.path -eq $comparison.A -and $_.status -eq 'ok' -and -not $_.warmup } |
                    ForEach-Object { $_.($comparison.Metric) } | Where-Object { $null -ne $_ })
                $b = @($rows | Where-Object { $_.path -eq $comparison.B -and $_.status -eq 'ok' -and -not $_.warmup } |
                    ForEach-Object { $_.$baselineMetric } | Where-Object { $null -ne $_ })
                $difference = '-'
                if ($a.Count -and $b.Count) { $difference = '{0:F2}' -f ((Get-Median $a) - (Get-Median $b)) }
                '| {0} | {1} |' -f $comparison.Label, $difference
            }
            if ($comparisonRows) {
                '## Startup proxies and differences'
                ''
                'Desktop --minimized against the running instance exits before pipe delivery. NativeHost with empty stdin exits before delivery. Their lifetimes approximate process/runtime overhead. Differences below are signed differences of medians, with overlapping stages and exit/dispatch overhead.'
                ''
                '| Comparison | Difference (ms) |'
                '| --- | ---: |'
                $comparisonRows
                ''
            }
        }
        '## Cleanup'
        ''
        foreach ($line in $proof) { '- ' + $line }
        foreach ($line in $script:RestoreFailures) { '- FAILED: ' + $line }
        if ($notes.Count -or $failure) {
            ''
            '## Notes'
            ''
            foreach ($line in $notes) { '- ' + $line }
            if ($failure) { '- ' + $failure }
        }
    )
    $summary | Set-Content -LiteralPath (Join-Path $outDir 'summary.md') -Encoding UTF8
    Write-Host ("`n" + ($summary -join "`n"))
    Write-Host "`nSonuc: $outDir"
}

$pathOrder = @('desktop-no-pipe','desktop-warm','native-eof','native-warm','desktop-cold','native-cold','cli','mdm')
if ($DryRun) { $pathOrder = @('cli','native-eof','dry-native-frame') }
if ($PSBoundParameters.ContainsKey('SelectedPaths')) {
    $requested = @($SelectedPaths -split ',' | ForEach-Object { $_.Trim().ToLowerInvariant() } | Select-Object -Unique)
    $invalid = @($requested | Where-Object { $_ -notin $pathOrder })
    if (-not $requested.Count -or $invalid.Count) {
        throw "Gecersiz -Paths listesi. Desteklenen yollar: $($pathOrder -join ', ')."
    }
    $pathOrder = $requested
} elseif (-not $DryRun -and -not $script:Paths.MdmAppExe) {
    $pathOrder = @($pathOrder | Where-Object { $_ -ne 'mdm' })
    $notes.Add('MDM bulunamadi. Ozel kurulum yolu icin -MdmDir kullanin.')
}
$needsDesktop = @($pathOrder | Where-Object { $_ -in $desktopResidentPaths -or $_ -in $coldPaths }).Count -gt 0
$runPath = 'Software\Microsoft\Windows\CurrentVersion\Run'
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$session = (Get-Process -Id $PID).SessionId
$desktopPipe = "\\.\pipe\BoltFetch.Desktop.$sid.$session"
$null = [IO.Directory]::CreateDirectory($outDir)

try {
    $required = @(
        if ($needsDesktop) { $script:Paths.Desktop }
        if (@($pathOrder | Where-Object { $_ -in $nativePaths }).Count) { $script:Paths.Native }
        if ('cli' -in $pathOrder) { $script:Paths.Cli }
        if ('mdm' -in $pathOrder) {
            if (-not $script:Paths.MdmAppExe) { throw 'MDM exe bulunamadi (-MdmDir).' }
            $script:Paths.MdmAppExe
        }
    )
    if ('native-cold' -in $pathOrder -and -not (Test-Path -LiteralPath $script:Paths.Native -PathType Leaf)) {
        throw "native-cold icin BoltFetch.NativeHost.exe, BoltFetch.exe ile ayni DesktopDir klasorunde bulunmali: $DesktopDir"
    }
    foreach ($exe in $required) {
        if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw "Yayinlanmis exe bulunamadi: $exe" }
    }
    $null = [IO.Directory]::CreateDirectory($script:TempRoot)
    $server = New-Object AddPathServer
    $null = [AddPathServer]::Milliseconds([Diagnostics.Stopwatch]::GetTimestamp())
    if (-not $DryRun) {
        $lease = New-Object Threading.Mutex($false, "Local\BoltFetch.MeasureAddPath.$sid")
        try { $held = $lease.WaitOne(0) } catch [Threading.AbandonedMutexException] { $held = $true }
        if (-not $held) { throw 'Baska bir Faz 17d olcumu calisiyor.' }
        if ($needsDesktop -and ((Test-DesktopRunning) -or @(Get-AddPathDesktopProcesses).Count)) { throw 'Once BoltFetch masaustunu kapatin.' }
        $runBefore = Get-RegistrySnapshot -Path $runPath -OnlyName BoltFetch
        $nativeBefore = ConvertTo-AddPathSnapshot @(Get-NativeRegistration)
        $runBefore | Export-Clixml -LiteralPath (Join-Path $script:TempRoot 'desktop-run-before.clixml')
        if ($needsDesktop) { Enter-AddPathProfile -DataDir (Get-DesktopDataDir) -Name Desktop }
    }

    $coldRoundSeen = $false
    foreach ($path in $pathOrder) {
        $dir = Join-Path $script:TempRoot $path
        $null = [IO.Directory]::CreateDirectory($dir)
        $resident = $null
        $desktopResident = $path -in $desktopResidentPaths
        $cold = $path -in $coldPaths
        Write-Host "Olcum: $path"
        try {
            if ($desktopResident -or $cold) {
                if ((Test-DesktopRunning) -or @(Get-AddPathDesktopProcesses).Count) { throw 'Masaustu halen calisiyor.' }
                Write-DesktopSettings -Conns 8 -DownloadDir $dir
                $settingsPath = Join-Path (Get-DesktopDataDir) 'settings.json'
                $settings = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
                $settings | Add-Member -NotePropertyName ShowCompletionDialog -NotePropertyValue $false
                [IO.File]::WriteAllText($settingsPath, ($settings | ConvertTo-Json), (New-Object Text.UTF8Encoding($false)))
                if ($desktopResident) {
                    $resident = (Start-BenchProcess -Exe $script:Paths.Desktop -ArgList @('--minimized')).Proc
                    Wait-AddPathReady -Process $resident -Marker $desktopPipe
                }
            } elseif ($path -eq 'mdm') {
                if (-not (Test-Path -LiteralPath $script:Paths.MdmAppExe -PathType Leaf)) { throw 'MDM exe bulunamadi (-MdmDir).' }
                if ((Get-MdmAppProcesses).Count) { throw 'Once MDM uygulamasini kapatin.' }
                Enter-AddPathProfile -DataDir (Get-MdmDataDir) -Name MDM
                $resident = (Start-BenchProcess -Exe $script:Paths.MdmAppExe -WorkDir (Split-Path -Parent $script:Paths.MdmAppExe)).Proc
                Wait-AddPathReady -Process $resident -Marker (Join-Path (Get-MdmDataDir) 'ipc.json')
            }
            $total = if ($DryRun) { 1 } else { $Rounds + $Warmup }
            $consecutiveFailures = 0
            for ($round = 1; $round -le $total; $round++) {
                if ($resident -and $resident.HasExited) { throw 'Yerlesik uygulama erken cikti.' }
                if ($cold) {
                    if ($coldRoundSeen) { Start-Sleep -Seconds 1 }
                    $coldRoundSeen = $true
                    if ((Test-DesktopRunning) -or @(Get-AddPathDesktopProcesses).Count) { throw 'Soguk tur oncesi masaustu kapali degil.' }
                    foreach ($name in @('queue.json', 'queue.json.tmp')) {
                        $queue = Join-Path (Get-DesktopDataDir) $name
                        if (Test-Path -LiteralPath $queue) { Remove-Item -LiteralPath $queue -Force }
                    }
                }
                Invoke-AddPathTrial -Path $path -Round $round -Dir $dir
                if ($rows[$rows.Count - 1].status -eq 'ok') { $consecutiveFailures = 0 }
                else { $consecutiveFailures++ }
                if ($consecutiveFailures -ge 3) { throw 'Uc ardisik basarisiz tur; bu yol durduruldu.' }
            }
        } catch {
            $notes.Add("${path}: $($_.Exception.Message)")
            Write-Warning $notes[$notes.Count - 1]
        } finally {
            if ($resident) {
                Stop-AddPathProcess -Process $resident -Desktop:$desktopResident
                $resident.Dispose()
            }
        }
    }
    $minimum = if ($DryRun) { 1 } else { $Rounds }
    foreach ($path in $pathOrder) {
        $count = @($rows | Where-Object { $_.path -eq $path -and $_.status -eq 'ok' -and -not $_.warmup }).Count
        if ($count -lt $minimum) { $notes.Add("${path}: $count / $minimum gecerli tekrar.") }
    }
    if ($notes -match 'gecerli tekrar') { $failure = 'Eksik olcum veya basarisiz kuru kosu.' }
} catch { $failure = $_.Exception.Message }
finally {
    try {
        if ($server) { $server.Dispose() }
        foreach ($state in $stages) {
            try {
                if ($state.Active -and $state.Name -eq 'Desktop' -and ((Test-DesktopRunning) -or @(Get-AddPathDesktopProcesses).Count)) {
                    throw "Masaustu calisiyor. Profil yedegi: $($state.Backup)"
                }
                if ($state.Active -and $state.Name -eq 'MDM' -and (Get-MdmAppProcesses).Count) {
                    throw "MDM calisiyor. Profil yedegi: $($state.Backup)"
                }
                Restore-AddPathProfile $state
            } catch { Add-RestoreFailure $_.Exception.Message }
        }
        if ($runBefore) {
            try { Restore-RunValue } catch { Add-RestoreFailure $_.Exception.Message }
        }
        if ($nativeBefore) {
            try {
                if ((ConvertTo-AddPathSnapshot @(Get-NativeRegistration)) -cne $nativeBefore) {
                    throw 'Chrome/Edge native messaging kaydi degisti.'
                }
                $proof.Add('Chrome/Edge HKCU native messaging kaydi: once/sonra ayni.')
            } catch { Add-RestoreFailure $_.Exception.Message }
        }
        if ($DryRun) { $proof.Add('Kuru kosu, masaustu/MDM profili ve kayit defterini kullanmadi.') }
        if (-not $script:RestoreFailures.Count) {
            if (Remove-PathRetry -Path $script:TempRoot) { $proof.Add('Gecici dizin temizlendi.') }
            else { Add-RestoreFailure "Gecici dizin temizlenemedi: $script:TempRoot" }
        }
        if ($script:RestoreFailures.Count) { $notes.Add("Kurtarma dosyalari: $script:TempRoot") }
    } finally {
        if ($held) { $lease.ReleaseMutex() }
        if ($lease) { $lease.Dispose() }
        Write-AddPathResult
    }
}
if ($failure -or $script:RestoreFailures.Count) { exit 1 }
