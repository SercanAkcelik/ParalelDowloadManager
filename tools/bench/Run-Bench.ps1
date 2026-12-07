<#
.SYNOPSIS
  Faz 14b: BoltFetch / IDM / MDM karsilastirmali hiz testi. Sunucuyu baslatir, olcer, sonuc yazar, temizler.
.DESCRIPTION
  Istemciler: BoltFetchCli, BoltFetchDesktop, IDM, MdmCli, MdmApp. Konfigler: default (herkes kendi varsayilani:
  CLI 8, masaustu 8 (Faz 15d; once 4), IDM 8, MDM 8) ve equal8 (herkes 8; MdmApp baglanti sayisi ayarlanamadigi icin yalniz default).
  Cikti: <OutDir>\[<Label>-]<zaman>\ runs.csv, summary.csv, summary.md, machine.json, bench.log, (-VerifyCleanup) cleanup-verify.txt.
  Windows PowerShell 5.1 uyumludur. Fare/klavye simulasyonu yoktur (yalniz surec baslatma + WM_CLOSE).
.PARAMETER Rounds       Olculen tur sayisi (varsayilan 7).
.PARAMETER Warmup       Istemci/senaryo basina atilan isinma turu (kaydedilir, warmup=true).
.PARAMETER Clients      BoltFetchCli,BoltFetchDesktop,IDM,MdmCli,MdmApp
.PARAMETER Scenarios    all ya da virgullu liste (scenarios.json adlari).
.PARAMETER Configs      default,equal8
.PARAMETER MdmDir       MDM klasoru (misterdownloadmanager.exe + -cli.exe). Yoksa MDM istemcileri atlanir.
.PARAMETER Internet     Range on kontrolunden gecen Hetzner/GitHub hedeflerini olcer.
.PARAMETER StopFile     Durma isareti (varsayilan: kosu klasorundeki STOP).
.PARAMETER BaselineCliPath  Eslesmis kosu icin taban boltfetch.exe yolu (goreli ise depo kokunden).
.PARAMETER CliExtraArgs Her BoltFetchCli cagrisi icin ek arguman dizisi: {scenario}, {round}, {config}, {outdir}.
.PARAMETER VerifyCleanup  Oncesi/sonrasi ortam durumunu karsilastirir (cleanup-verify.txt).
.PARAMETER Label        Sonuc klasoru adina on ek (ornek: dryrun).
.PARAMETER IdmStrictNag  Katı mod: IDM deneme surumu kayit/uyari penceresi turu basarisiz sayar (varsayilan: pencere kapatilir, tur gecerli, nagClosed sutununa sayilir).
#>
[CmdletBinding()]
param(
    [int]$Rounds = 7,
    [int]$Warmup = 1,
    [string[]]$Clients = @('BoltFetchCli', 'BoltFetchDesktop', 'IDM', 'MdmCli', 'MdmApp'),
    [string[]]$Scenarios = @('all'),
    [string[]]$Configs = @('default', 'equal8'),
    [string]$MdmDir = '%USERPROFILE%\Downloads\MisterDownloadManager-0.5.2-x64\MisterDownloadManager-0.5.2-x64',
    [switch]$Internet,
    [string]$OutDir = 'docs/bench/results',
    [int]$BasePort = 18080,
    [double]$TimeoutScale = 1,
    [switch]$VerifyCleanup,
    [switch]$IdmStrictNag,
    [string]$Label = '',
    [string]$StopFile,
    [string]$BaselineCliPath,
    [string[]]$CliExtraArgs = @()
)

$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$repoRoot = Split-Path -Parent (Split-Path -Parent $here)
. (Join-Path $here 'lib\Common.ps1')
. (Join-Path $here 'lib\Stats.ps1')
. (Join-Path $here 'lib\Clients.ps1')
. (Join-Path $here 'lib\Verify.ps1')
Set-InvariantCulture

$Clients = Split-List $Clients
$Scenarios = Split-List $Scenarios
$Configs = Split-List $Configs
$allClients = @('BoltFetchCli', 'BoltFetchDesktop', 'IDM', 'MdmCli', 'MdmApp')
foreach ($c in $Clients) { if ($allClients -notcontains $c) { throw "Bilinmeyen istemci: $c (gecerli: $($allClients -join ', '))" } }

if ($BaselineCliPath) {
    if ($Clients -notcontains 'BoltFetchCli') { $Clients = @($Clients) + 'BoltFetchCli' }
    $Clients = @($Clients) + 'BoltFetchCliBase'
    if (-not [System.IO.Path]::IsPathRooted($BaselineCliPath)) {
        $BaselineCliPath = Join-Path $repoRoot $BaselineCliPath
    }
}

# Konfig -> istemci basina baglanti sayisi (0 = istemci varsayilani, -1 = ayarlanamaz -> bu konfigde atlanir)
$ConfigSpec = @{
    default  = @{ BoltFetchCli = 0; BoltFetchDesktop = 8; IDM = 0; MdmCli = 0; MdmApp = 0 }
    equal8   = @{ BoltFetchCli = 8; BoltFetchDesktop = 8; IDM = 0; MdmCli = 8; MdmApp = -1 }
    internet = @{ BoltFetchCli = 0; BoltFetchDesktop = 8; IDM = 0; MdmCli = 0; MdmApp = 0 }
}
foreach ($spec in $ConfigSpec.Values) { $spec['BoltFetchCliBase'] = $spec['BoltFetchCli'] }
foreach ($c in $Configs) { if (-not $ConfigSpec.ContainsKey($c) -or $c -eq 'internet') { throw "Bilinmeyen konfig: $c (gecerli: default, equal8)" } }

$outRoot = if ([System.IO.Path]::IsPathRooted($OutDir)) { $OutDir } else { Join-Path $repoRoot $OutDir }
$stamp = (Get-Date).ToString('yyyyMMdd-HHmmss')
$runDir = [System.IO.Path]::GetFullPath((Join-Path $outRoot ($(if ($Label) { "$Label-$stamp" } else { $stamp }))))
if ($StopFile) { $StopFile = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($StopFile) }
else { $StopFile = Join-Path $runDir 'STOP' }
New-Item -ItemType Directory -Force -Path $runDir | Out-Null
$script:LogFile = Join-Path $runDir 'bench.log'
$runsCsv = Join-Path $runDir 'runs.csv'

$tempBase = Join-Path $env:TEMP 'boltfetch-bench'
$script:TempRoot = Join-Path $tempBase $stamp
$script:Paths = @{
    Cli       = Join-Path $repoRoot 'publish\cli\boltfetch.exe'
    CliBase   = $BaselineCliPath
    Desktop   = Join-Path $repoRoot 'publish\desktop\BoltFetch.exe'
    MdmDir    = $null
    MdmCliExe = $null
    MdmAppExe = $null
    IdmExe    = $null
}
if ($MdmDir -and (Test-Path -LiteralPath $MdmDir)) {
    $script:Paths.MdmDir = $MdmDir
    $script:Paths.MdmCliExe = Join-Path $MdmDir 'misterdownloadmanager-cli.exe'
    $script:Paths.MdmAppExe = Join-Path $MdmDir 'misterdownloadmanager.exe'
}

$script:Seq = 0
$script:IdmAllowNag = -not [bool]$IdmStrictNag
$script:NagClosed = 0
$script:NeedQuiet = $false
$script:InetRef = @{}
$script:Skipped = @{}      # istemci -> neden
$script:Notes = @()
$script:Stopped = $false
$script:InternetSkipped = [ordered]@{}
$script:MdmResume = $false
$script:DesktopConns = 8
$script:DesktopHandle = $null

$csvColumns = @('config', 'scenario', 'client', 'round', 'warmup', 'ok', 'reason', 'e2eMs', 'startMs', 'transferMs', 'mbps',
    'requests', 'connections', 's200', 's206', 's429', 's403', 'rejected', 'aborted', 'maxOpenConn', 'overfetch', 'extra', 'nagClosed')

function Add-RunRow {
    param([hashtable]$Row)
    $o = New-Object System.Collections.Specialized.OrderedDictionary
    foreach ($c in $csvColumns) { if ($Row.ContainsKey($c)) { $o[$c] = $Row[$c] } else { $o[$c] = $null } }
    [pscustomobject]$o | Export-Csv -LiteralPath $runsCsv -Append -NoTypeInformation -Delimiter ',' -Encoding UTF8
}

function Test-StopRequested {
    if (-not $script:Stopped -and (Test-Path -LiteralPath $StopFile -PathType Leaf)) {
        $script:Stopped = $true
        $msg = "Guvenli durdurma istendi: $StopFile"
        $script:Notes += $msg
        Write-Log $msg
    }
    return $script:Stopped
}

function Get-InternetProbeLength {
    param([string]$Url)
    $probeBytes = 1MB
    $minBytesPerSec = 256KB
    $timeoutMs = 10000
    [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.SecurityProtocolType]::Tls12
    $req = [System.Net.HttpWebRequest]::Create($Url)
    $req.Method = 'GET'
    $req.Timeout = $timeoutMs
    $req.UserAgent = 'BoltFetchBench/1.0'
    $req.AddRange(0, ($probeBytes - 1))
    $resp = $null
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        $resp = $req.GetResponse()
        $range = [string]$resp.Headers['Content-Range']
        if ([int]$resp.StatusCode -ne 206 -or $range -notmatch "^bytes 0-$($probeBytes - 1)/(\d+)$") {
            throw "Range desteklenmiyor (HTTP $([int]$resp.StatusCode), Content-Range: '$range')."
        }
        $size = [long]$Matches[1]
        if ($size -lt $probeBytes) { throw "Gecersiz Content-Range: '$range'." }

        $stream = $resp.GetResponseStream()
        $buffer = New-Object byte[] 65536
        $received = 0
        while ($received -lt $probeBytes) {
            $remainingMs = $timeoutMs - [int]$sw.ElapsedMilliseconds
            if ($remainingMs -le 0) { throw 'On kontrol zaman asimi (10 sn).' }
            $stream.ReadTimeout = $remainingMs
            $count = $stream.Read($buffer, 0, [Math]::Min($buffer.Length, ($probeBytes - $received)))
            if ($count -eq 0) { throw "Eksik Range govdesi ($received/$probeBytes bayt)." }
            $received += $count
        }
        if ($sw.ElapsedMilliseconds -ge $timeoutMs) { throw 'On kontrol zaman asimi (10 sn).' }
        $speed = $received / $sw.Elapsed.TotalSeconds
        if ($speed -lt $minBytesPerSec) {
            throw ('Hiz esik altinda ({0:N0} KiB/sn, esik {1} KiB/sn).' -f ($speed / 1KB), ($minBytesPerSec / 1KB))
        }
        return $size
    } catch {
        $errorCause = $_.Exception.GetBaseException()
        if ($errorCause -is [System.Net.WebException] -and $errorCause.Response) {
            $resp = $errorCause.Response
            throw "HTTP $([int]$resp.StatusCode) $($resp.StatusDescription)."
        }
        throw
    } finally {
        $req.Abort()
        if ($resp) { $resp.Close() }
    }
}

function Wait-ServerQuiet {
    param([string]$Admin, [string]$Name)
    $last = ''
    $since = [DateTime]::UtcNow
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    while ([DateTime]::UtcNow -lt $deadline) {
        $s = Get-Json "$Admin/_stats?scenario=$Name"
        $v = "$($s.lastBodyByteMs):$($s.bytesSent)"
        if ($v -ne $last) { $last = $v; $since = [DateTime]::UtcNow }
        elseif (([DateTime]::UtcNow - $since).TotalMilliseconds -ge 1500) { return }
        [System.Threading.Thread]::Sleep(250)
    }
    Write-Log "Sunucu $Name icin 30 sn icinde sakinlesmedi." 'WARN'
}

function Get-ClientDir {
    param([string]$Client)
    if ($Client -eq 'BoltFetchDesktop') { return $script:DesktopDlDir }
    $d = Join-Path $script:TempRoot ('dl\' + $Client)
    New-Item -ItemType Directory -Force -Path $d | Out-Null
    return $d
}

function Get-ServerNumbers {
    # Sunucu sayaclari -> satir alanlari.
    param($Row, [string]$Admin, $Scn, [string]$RunId, [long]$T0Ms, [double]$E2eMs, [long]$Size)
    $run = Get-Json "$Admin/_stats?run=$RunId"
    $sc = Get-Json "$Admin/_stats?scenario=$($Scn.name)"
    $Row['requests'] = $run.requests
    $Row['connections'] = $run.connections
    $Row['s200'] = $run.status.'200'
    $Row['s206'] = $run.status.'206'
    $Row['s429'] = $run.status.'429'
    $Row['s403'] = $run.status.'403'
    $Row['rejected'] = $sc.rejectedConnections
    $Row['aborted'] = $run.abortedConnections
    $Row['maxOpenConn'] = $run.maxOpenConnections
    if ($Size -gt 0) { $Row['overfetch'] = [Math]::Round([double]$run.bytesSent / [double]$Size, 4) }
    if ($run.firstRequestMs -gt 0) { $Row['startMs'] = [Math]::Round([double]($run.firstRequestMs - $T0Ms), 1) }
    if ($run.firstBodyByteMs -gt 0 -and $run.lastBodyByteMs -gt 0) { $Row['transferMs'] = [Math]::Round([double]($run.lastBodyByteMs - $run.firstBodyByteMs), 1) }
    return $run
}

function Invoke-BenchRound {
    param([string]$Client, [string]$Cfg, $Scn, [int]$Round, [bool]$Warm, [string]$Admin)
    $script:Seq++
    $script:NagClosed = 0
    $script:NagSeen = @{}
    $seq = $script:Seq
    $fileName = "bench-$seq.bin"
    $runId = "r$($stamp -replace '-', '')-$seq"
    $dir = Get-ClientDir $Client
    Clear-Directory $dir
    $target = Join-Path $dir $fileName
    $conns = $ConfigSpec[$Cfg][$Client]
    $row = @{ config = $Cfg; scenario = $Scn.name; client = $Client; round = $Round; warmup = $Warm.ToString().ToLowerInvariant(); ok = 'false'; reason = '' }

    if ($Scn.internet) {
        $url = $Scn.url + '?bench=' + $seq
        $fileName = [System.IO.Path]::GetFileName(([uri]$Scn.url).AbsolutePath)
        $target = Join-Path $dir $fileName
    } else {
        $base = "http://127.0.0.1:$($Scn.port)"
        $kind = if ($Scn.rules.signedTtlSeconds -gt 0) { 'sign' } else { 's' }
        $url = "$base/$kind/$($Scn.name)/$runId/$fileName"
        if ($script:NeedQuiet) { Wait-ServerQuiet $Admin $Scn.name; $script:NeedQuiet = $false }
        Send-Post "$Admin/_reset"
    }
    $size = [long]$Scn.size
    $ctx = @{ Url = $url; Dir = $dir; FileName = $fileName; Target = $target; Conns = $conns; Scenario = $Scn.name; Size = $size; RunId = $runId; Config = $Cfg; Round = $Round; OutDir = $runDir; CliExtraArgs = $CliExtraArgs }
    $timeoutMs = (Get-ScenarioTimeoutSec $Scn $TimeoutScale) * 1000

    $h = $null
    $failReason = $null
    $timedOut = $false
    $e2e = $null
    $t0Ms = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        $h = & "$Client-Start" $ctx
        while ($true) {
            if (Test-FileReady -Path $target -Size $size) { $e2e = $sw.Elapsed.TotalMilliseconds; break }
            $f = & "$Client-Failed" $ctx $h
            if ($f) { $failReason = $f; break }
            if ($sw.ElapsedMilliseconds -gt $timeoutMs) { $timedOut = $true; $failReason = "zaman asimi ($([int]($timeoutMs / 1000)) sn)"; break }
            [System.Threading.Thread]::Sleep(10)
        }
    } catch {
        $failReason = 'baslatma hatasi: ' + $_.Exception.Message
    }
    $sw.Stop()

    $okHash = $false
    if ($null -ne $e2e) {
        $issue = $null
        try { $issue = & "$Client-Complete" $ctx $h } catch { $issue = 'tamamlama hatasi: ' + $_.Exception.Message }
        $hex = $null
        try { $hex = Get-Sha256Hex -Path $target } catch { $hex = $null }
        $expected = $Scn.sha256
        if ($Scn.internet -and -not $expected -and $hex) {
            $script:InetRef[$Scn.name] = $hex      # ilk indirme referans
            $expected = $hex
            $Scn.sha256 = $hex
        }
        if (-not $hex) { $failReason = 'hash hesaplanamadi' }
        elseif ($hex -ne $expected) { $failReason = 'sha256 tutmadi' }
        elseif ($issue) { $failReason = $issue }
        else { $okHash = $true }
        $row['e2eMs'] = [Math]::Round($e2e, 1)
        $row['mbps'] = [Math]::Round(($size / 1e6) / ($e2e / 1000.0), 3)
    } else {
        if ($h) { try { & "$Client-AfterTimeout" $ctx $h } catch { Write-Log "AfterTimeout hatasi: $($_.Exception.Message)" 'WARN' } }
        $script:NeedQuiet = $true
    }

    if (-not $Scn.internet) {
        [System.Threading.Thread]::Sleep(300)
        try { $null = Get-ServerNumbers -Row $row -Admin $Admin -Scn $Scn -RunId $runId -T0Ms $t0Ms -E2eMs 0 -Size $size } catch { Write-Log "Sayac okunamadi: $($_.Exception.Message)" 'WARN' }
    }
    if ($okHash) { $row['ok'] = 'true' } else { $row['reason'] = $failReason }
    if ($Client -eq 'IDM') { $row['nagClosed'] = $script:NagClosed }
    Add-RunRow $row
    Clear-Directory $dir
    $msg = '{0}/{1} {2,-16} tur {3}{4}: {5}' -f $Cfg, $Scn.name, $Client, $Round, $(if ($Warm) { ' (isinma)' } else { '' }), $(if ($okHash) { ('OK {0:N0} ms conn={1} req={2}' -f $row['e2eMs'], $row['connections'], $row['requests']) } else { 'BASARISIZ: ' + $failReason })
    Write-Log $msg $(if ($okHash) { 'INFO' } else { 'WARN' })
    [System.Threading.Thread]::Sleep(300)
}

function Invoke-PauseRound {
    # BoltFetchCli (ve resume destekliyorsa MdmCli): baslat -> ~%40'ta oldur -> resume -> toplam sure + bytesSent/size.
    param([string]$Client, [string]$Cfg, $Scn, [int]$Round, [bool]$Warm, [string]$Admin)
    $script:Seq++
    $seq = $script:Seq
    $fileName = "bench-$seq.bin"
    $runId = "r$($stamp -replace '-', '')-$seq"
    $dir = Get-ClientDir $Client
    Clear-Directory $dir
    $target = Join-Path $dir $fileName
    $conns = $ConfigSpec[$Cfg][$Client]
    $row = @{ config = $Cfg; scenario = $Scn.name; client = $Client; round = $Round; warmup = $Warm.ToString().ToLowerInvariant(); ok = 'false'; reason = '' }
    $url = "http://127.0.0.1:$($Scn.port)/s/$($Scn.name)/$runId/$fileName"
    if ($script:NeedQuiet) { Wait-ServerQuiet $Admin $Scn.name; $script:NeedQuiet = $false }
    Send-Post "$Admin/_reset"
    $size = [long]$Scn.size
    $ctx = @{ Url = $url; Dir = $dir; FileName = $fileName; Target = $target; Conns = $conns; Scenario = $Scn.name; Size = $size; RunId = $runId; Config = $Cfg; Round = $Round; OutDir = $runDir; CliExtraArgs = $CliExtraArgs }
    $timeoutMs = (Get-ScenarioTimeoutSec $Scn $TimeoutScale) * 1000
    $t0Ms = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $fail = $null
    $e2e = $null
    $killedAt = 0
    $h = $null
    try {
        $h = & "$Client-Start" $ctx
        $limit = [long]($size * 0.4)
        while ($true) {
            $st = Get-Json "$Admin/_stats?run=$runId"
            if ([long]$st.bytesSent -ge $limit) { $killedAt = [long]$st.bytesSent; break }
            if ($h.Proc.HasExited) { $fail = ('sureç %40 dolmadan cikti (kod {0}): {1}' -f $h.Proc.ExitCode, (Get-ProcText $h)); break }
            if ($sw.ElapsedMilliseconds -gt $timeoutMs) { $fail = 'zaman asimi (%40 bekleniyor)'; break }
            [System.Threading.Thread]::Sleep(25)
        }
        if (-not $fail) {
            Stop-HandleProcess $h
            if (Test-Path -LiteralPath $target) { if ((Get-Item -LiteralPath $target).Length -eq $size) { $fail = 'oldurmeden once dosya tamamlanmis' } }
        }
        if (-not $fail) {
            if ($Client -in @('BoltFetchCli', 'BoltFetchCliBase')) {
                $h2 = Start-BoltFetchCli -Ctx $ctx -Command 'resume' -Baseline:($Client -eq 'BoltFetchCliBase')
            } else {
                $state = @(Get-ChildItem -LiteralPath $dir -Recurse -Force -Filter '*.mdm.json' -ErrorAction SilentlyContinue | Select-Object -First 1)
                if ($state.Count -eq 0) { throw 'MDM durum dosyasi (.mdm.json) bulunamadi' }
                $h2 = Start-BenchProcess -Exe $script:Paths.MdmCliExe -ArgList @('resume', $state[0].FullName) -Redirect
            }
            $h = $h2
            while ($true) {
                if (Test-FileReady -Path $target -Size $size) { $e2e = $sw.Elapsed.TotalMilliseconds; break }
                if ($h.Proc.HasExited -and $h.Proc.ExitCode -ne 0) { $fail = ('resume cikis kodu {0}: {1}' -f $h.Proc.ExitCode, (Get-ProcText $h)); break }
                if ($sw.ElapsedMilliseconds -gt ($timeoutMs * 2)) { $fail = 'zaman asimi (resume)'; break }
                [System.Threading.Thread]::Sleep(10)
            }
        }
    } catch { $fail = 'hata: ' + $_.Exception.Message }
    $sw.Stop()
    $ok = $false
    if ($null -ne $e2e) {
        $null = $h.Proc.WaitForExit(15000)
        $hex = Get-Sha256Hex -Path $target
        if ($hex -ne $Scn.sha256) { $fail = 'sha256 tutmadi' }
        elseif ($h.Proc.HasExited -and $h.Proc.ExitCode -ne 0) { $fail = 'resume cikis kodu ' + $h.Proc.ExitCode }
        else { $ok = $true }
        $row['e2eMs'] = [Math]::Round($e2e, 1)
        $row['mbps'] = [Math]::Round(($size / 1e6) / ($e2e / 1000.0), 3)
    } else {
        Stop-HandleProcess $h
        $script:NeedQuiet = $true
    }
    [System.Threading.Thread]::Sleep(300)
    try { $null = Get-ServerNumbers -Row $row -Admin $Admin -Scn $Scn -RunId $runId -T0Ms $t0Ms -E2eMs 0 -Size $size } catch { Write-Log "Sayac okunamadi: $($_.Exception.Message)" 'WARN' }
    $row['extra'] = "killedAtBytes=$killedAt"
    if ($ok) { $row['ok'] = 'true' } else { $row['reason'] = $fail }
    Add-RunRow $row
    Clear-Directory $dir
    Write-Log ('{0}/{1} {2,-16} tur {3}{4}: {5}' -f $Cfg, $Scn.name, $Client, $Round, $(if ($Warm) { ' (isinma)' } else { '' }), $(if ($ok) { ('OK toplam {0:N0} ms overfetch={1}' -f $row['e2eMs'], $row['overfetch']) } else { 'BASARISIZ: ' + $fail })) $(if ($ok) { 'INFO' } else { 'WARN' })
    [System.Threading.Thread]::Sleep(300)
}

function Test-MdmCliResume {
    # MDM CLI icin sert oldurme + resume dene (kisa, 'tiny' degil: yavas senaryo gerekir). Basarisizsa pause'da MdmCli atlanir.
    param($Scn, [string]$Admin)
    try {
        $dir = Join-Path $script:TempRoot 'dl\mdm-resume-probe'
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        $runId = "probe$($script:Seq)"
        $script:Seq++
        $name = 'probe.bin'
        $target = Join-Path $dir $name
        $url = "http://127.0.0.1:$($Scn.port)/s/$($Scn.name)/$runId/$name"
        Send-Post "$Admin/_reset"
        $h = Start-BenchProcess -Exe $script:Paths.MdmCliExe -ArgList @('get', $url, '-o', $target) -Redirect
        $deadline = [DateTime]::UtcNow.AddSeconds(30)
        while ([DateTime]::UtcNow -lt $deadline) {
            $st = Get-Json "$Admin/_stats?run=$runId"
            if ([long]$st.bytesSent -ge ([long]$Scn.size * 0.3)) { break }
            [System.Threading.Thread]::Sleep(50)
        }
        Stop-HandleProcess $h
        $state = @(Get-ChildItem -LiteralPath $dir -Recurse -Force -Filter '*.mdm.json' -ErrorAction SilentlyContinue | Select-Object -First 1)
        if ($state.Count -eq 0) { return $false }
        $h2 = Start-BenchProcess -Exe $script:Paths.MdmCliExe -ArgList @('resume', $state[0].FullName) -Redirect
        $ok = $h2.Proc.WaitForExit(120000) -and $h2.Proc.ExitCode -eq 0 -and (Test-FileReady -Path $target -Size ([long]$Scn.size))
        if (-not $ok) { Stop-HandleProcess $h2 }
        return $ok
    } catch { return $false }
    finally { Remove-PathRetry (Join-Path $script:TempRoot 'dl\mdm-resume-probe') | Out-Null }
}

function Write-MachineJson {
    param($Meta)
    $cpu = Get-WmiObject Win32_Processor | Select-Object -First 1
    $cs = Get-WmiObject Win32_ComputerSystem
    $os = Get-WmiObject Win32_OperatingSystem
    $sdk = ''
    try { $sdk = (& dotnet --version 2>&1 | Select-Object -First 1) } catch { }
    $commit = ''
    try { $commit = (& git -C $repoRoot rev-parse --short HEAD 2>&1 | Select-Object -First 1) } catch { }
    function Get-ExeInfo([string]$p) {
        if ($p -and (Test-Path -LiteralPath $p)) {
            $i = Get-Item -LiteralPath $p
            return [ordered]@{ lastWrite = $i.LastWriteTime.ToString('s'); version = [string]$i.VersionInfo.ProductVersion; sizeBytes = $i.Length }
        }
        return $null
    }
    $idmvers = ''
    try { $idmvers = [string](Get-ItemProperty -LiteralPath 'HKCU:\Software\DownloadManager' -ErrorAction Stop).idmvers } catch { }
    $mdmVer = ''
    if ($script:Paths.MdmCliExe -and (Test-Path -LiteralPath $script:Paths.MdmCliExe)) { try { $mdmVer = (& $script:Paths.MdmCliExe -V 2>&1 | Select-Object -First 1) } catch { } }
    $skipped = [ordered]@{}
    foreach ($k in $script:Skipped.Keys) { $skipped[$k] = $script:Skipped[$k] }
    $m = [ordered]@{
        createdAt = (Get-Date).ToString('s')
        cpu = [ordered]@{ name = ([string]$cpu.Name).Trim(); cores = $cpu.NumberOfCores; logical = $cpu.NumberOfLogicalProcessors }
        ramGB = [Math]::Round($cs.TotalPhysicalMemory / 1GB, 1)
        os = [ordered]@{ caption = $os.Caption; version = $os.Version; build = $os.BuildNumber }
        dotnetSdk = [string]$sdk
        gitCommit = [string]$commit
        boltfetchCli = Get-ExeInfo $script:Paths.Cli
        boltfetchDesktop = Get-ExeInfo $script:Paths.Desktop
        idm = [ordered]@{ idmvers = $idmvers; exe = (Get-ExeInfo (Get-IdmExePath)) }
        mdm = [ordered]@{ cliVersion = [string]$mdmVer; app = (Get-ExeInfo $script:Paths.MdmAppExe) }
        parameters = [ordered]@{ rounds = $Rounds; warmup = $Warmup; clients = $Clients; scenarios = $Scenarios; configs = $Configs; internet = [bool]$Internet; timeoutScale = $TimeoutScale; basePort = $BasePort }
        skippedClients = $skipped
        notes = $script:Notes
        boltfetchCliBase = Get-ExeInfo $script:Paths.CliBase
        stopped = $script:Stopped
        stopFile = $StopFile
        internetSkipped = $script:InternetSkipped
    }
    $json = ConvertTo-Json $m -Depth 6
    [System.IO.File]::WriteAllText((Join-Path $runDir 'machine.json'), $json, (New-Object System.Text.UTF8Encoding($false)))
}

# ======================================================================= ANA AKIS
$server = $null
$initialized = @()
$beforeState = $null
$exitCode = 0
$cleanupOk = $true
try {
    Write-Log "Sonuc klasoru: $runDir"
    if ($VerifyCleanup) {
        Write-Log 'Temizlik dogrulamasi icin ONCE durumu alinıyor...'
        $beforeState = Get-EnvState -TempBase $tempBase
    }
    New-Item -ItemType Directory -Force -Path $script:TempRoot | Out-Null

    # Yayin guncel mi? (bilgi amacli)
    try {
        $lastCore = (& git -C $repoRoot log -1 --format=%cI -- src 2>&1 | Select-Object -First 1)
        if ($lastCore -match '^\d{4}-') {
            $lc = [DateTime]::Parse($lastCore).ToUniversalTime()
            foreach ($exe in @($script:Paths.Cli, $script:Paths.Desktop)) {
                if ((Test-Path -LiteralPath $exe) -and (Get-Item -LiteralPath $exe).LastWriteTimeUtc -lt $lc) {
                    Write-Log "UYARI: $(Split-Path -Leaf $exe) son src degisikliginden eski; build\publish.ps1 ile yeniden yayimlayin." 'WARN'
                    $script:Notes += "$(Split-Path -Leaf $exe) son src commit'inden eski"
                }
            }
        }
    } catch { }

    # Istemci uygunlugu
    $active = @()
    foreach ($c in $Clients) {
        $why = & "$c-Available"
        if ($why) { $script:Skipped[$c] = $why; Write-Log "ATLANDI: $c - $why" 'WARN' } else { $active += $c }
    }
    if ($active.Count -eq 0) { throw 'Kullanilabilir istemci yok.' }

    $server = Start-BenchServer -RepoRoot $repoRoot -BasePort $BasePort
    $admin = "http://127.0.0.1:$($BasePort - 1)"
    $meta = Get-Json "$admin/_meta"
    Write-Log ("BenchServer hazir, {0} senaryo." -f @($meta.scenarios).Count)

    $scnAll = @($meta.scenarios)
    $scnList = @()
    if ($Scenarios.Count -eq 1 -and $Scenarios[0] -eq 'all') { $scnList = $scnAll }
    else {
        foreach ($n in $Scenarios) {
            $f = @($scnAll | Where-Object { $_.name -eq $n })
            if ($f.Count -eq 0) { throw "Bilinmeyen senaryo: $n" }
            $scnList += $f[0]
        }
    }
    foreach ($s in $scnList) { $s | Add-Member -NotePropertyName internet -NotePropertyValue $false -Force }

    # Istemci hazirliklari (geri yuklenecek durum her biri Init'te alinir)
    foreach ($c in $active) {
        Write-Log "$c hazirlaniyor..."
        $initialized += $c
        & "$c-Init"
    }
    $script:MdmAppActive = ($active -contains 'MdmApp')
    $pauseScn = @($scnList | Where-Object { $_.name -eq 'pause' })
    if ($pauseScn.Count -gt 0 -and ($active -contains 'MdmCli')) {
        $script:MdmResume = Test-MdmCliResume -Scn $pauseScn[0] -Admin $admin
        Write-Log ("MdmCli sert-oldur + resume destegi: {0}" -f $script:MdmResume)
        if (-not $script:MdmResume) { $script:Notes += 'MdmCli pause/resume denemesi basarisiz: pause senaryosunda MdmCli yok' }
    }
    Write-MachineJson -Meta $meta

    $totalRounds = $Warmup + $Rounds
    $passes = @($Configs)
    if ($Internet) { $passes += 'internet' }
    :passes foreach ($cfg in $passes) {
        if (Test-StopRequested) { break }
        $scns = $scnList
        if ($cfg -eq 'internet') {
            $scns = @()
            foreach ($d in @(@{ n = 'inet-hetzner'; u = 'https://fsn1-speed.hetzner.com/100MB.bin' },
                    @{ n = 'inet-github'; u = 'https://github.com/PowerShell/PowerShell/releases/download/v7.4.6/PowerShell-7.4.6-win-x64.zip' })) {
                if (Test-StopRequested) { break passes }
                try {
                    $len = Get-InternetProbeLength $d.u
                } catch {
                    $reason = $_.Exception.Message
                    $script:InternetSkipped[$d.n] = $reason
                    $msg = "Internet senaryosu atlandi ($($d.n)): $reason"
                    $script:Notes += $msg
                    Write-Log $msg 'WARN'
                    continue
                }
                $scns += [pscustomobject]@{ name = $d.n; port = 0; size = $len; sha256 = $null; url = $d.u; internet = $true
                    rules = [pscustomobject]@{ totalBps = 12500000; perConnBps = 0; slowBps = 0; latencyMs = 0; signedTtlSeconds = 0 } }
            }
        }
        if ($active -contains 'BoltFetchDesktop') { Set-DesktopConfig -Conns $ConfigSpec[$cfg]['BoltFetchDesktop'] }
        foreach ($scn in $scns) {
            $applicable = @()
            foreach ($c in $active) {
                if ($ConfigSpec[$cfg][$c] -lt 0) {
                    $msg = "$c baglanti sayisi ayarlanamiyor: $cfg konfiginde atlandi."
                    if ($script:Notes -notcontains $msg) { $script:Notes += $msg; Write-Log $msg 'WARN' }
                    continue
                }
                if ($scn.name -eq 'pause') {
                    if ($c -in @('BoltFetchCli', 'BoltFetchCliBase') -or ($c -eq 'MdmCli' -and $script:MdmResume)) { $applicable += $c }
                    continue
                }
                $applicable += $c
            }
            if ($applicable.Count -eq 0) { continue }
            Write-Log ("=== {0} / {1} ({2}) : {3} ===" -f $cfg, $scn.name, $(if ($scn.internet) { 'internet' } else { "$([Math]::Round($scn.size / 1MB, 1)) MB" }), ($applicable -join ', '))
            $paired = ($applicable -contains 'BoltFetchCli') -and ($applicable -contains 'BoltFetchCliBase')
            $rotation = @($applicable)
            if ($paired) { $rotation = @($rotation | Where-Object { $_ -ne 'BoltFetchCliBase' }) }
            for ($r = 0; $r -lt $totalRounds; $r++) {
                if (Test-StopRequested) { break passes }
                $order = @()
                for ($i = 0; $i -lt $rotation.Count; $i++) {
                    $next = $rotation[($i + $r) % $rotation.Count]
                    if ($paired -and $next -eq 'BoltFetchCli') {
                        if ($r % 2 -eq 0) { $order += @('BoltFetchCli', 'BoltFetchCliBase') }
                        else { $order += @('BoltFetchCliBase', 'BoltFetchCli') }
                    } else { $order += $next }
                }
                foreach ($c in $order) {
                    if ($scn.name -eq 'pause') { Invoke-PauseRound -Client $c -Cfg $cfg -Scn $scn -Round ($r + 1) -Warm ($r -lt $Warmup) -Admin $admin }
                    else { Invoke-BenchRound -Client $c -Cfg $cfg -Scn $scn -Round ($r + 1) -Warm ($r -lt $Warmup) -Admin $admin }
                }
            }
        }
    }

    $null = Test-StopRequested
    if (-not (Test-Path -LiteralPath $runsCsv)) {
        ('"' + ($csvColumns -join '","') + '"') | Set-Content -LiteralPath $runsCsv -Encoding UTF8
    }
    Write-MachineJson -Meta $meta
    Write-Log 'Ozet uretiliyor...'
    & (Join-Path $here 'Summarize-Bench.ps1') -RunDir $runDir
}
catch {
    $exitCode = 1
    Write-Log ("HATA: " + $_.Exception.Message) 'ERROR'
    Write-Log ($_.ScriptStackTrace) 'ERROR'
}
finally {
    Write-Log 'Temizlik basliyor...'
    try { Stop-BenchServer $server } catch { Write-Log "Sunucu durdurulamadi: $($_.Exception.Message)" 'WARN' }
    # Ters sirada geri yukle
    $revInit = @($initialized)
    [array]::Reverse($revInit)
    foreach ($c in $revInit) {
        try { & "$c-Restore" } catch { Write-Log "$c geri yukleme hatasi: $($_.Exception.Message)" 'ERROR'; $cleanupOk = $false }
    }
    $keepBackups = (-not $cleanupOk) -or ($script:RestoreFailures.Count -gt 0)
    if ($keepBackups) {
        $cleanupOk = $false
        Write-Log ("GERI YUKLEME DOGRULANAMADI. Yedekler SILINMEDI: " + $script:TempRoot + " (README'deki elle geri yukleme talimatina bakin)") 'ERROR'
    } else {
        $null = Remove-PathRetry -Path $script:TempRoot
    }
    if (-not $keepBackups -and (Test-Path -LiteralPath $tempBase) -and @(Get-ChildItem -LiteralPath $tempBase -Force -ErrorAction SilentlyContinue).Count -eq 0) {
        $null = Remove-PathRetry -Path $tempBase
    }
    if ($VerifyCleanup -and $beforeState) {
        try {
            [System.Threading.Thread]::Sleep(3000)   # /onboot ile yeniden baslayan surecler otursun
            $after = Get-EnvState -TempBase $tempBase
            $cmp = Compare-EnvState -Before $beforeState -After $after
            $hdr = @("Temizlik dogrulamasi: " + $(if ($cmp.Ok) { 'TUMU AYNI' } else { 'FARK VAR' }), "Zaman: $((Get-Date).ToString('s'))", '')
            [System.IO.File]::WriteAllText((Join-Path $runDir 'cleanup-verify.txt'), (($hdr + $cmp.Lines) -join "`r`n") + "`r`n", (New-Object System.Text.UTF8Encoding($true)))
            foreach ($l in $cmp.Lines) { Write-Host $l }
            foreach ($l in $cmp.Details) { Write-Host $l -ForegroundColor Yellow }
            Write-Log ("Temizlik dogrulamasi: " + $(if ($cmp.Ok) { 'TUMU AYNI' } else { 'FARK VAR' })) $(if ($cmp.Ok) { 'INFO' } else { 'ERROR' })
            if (-not $cmp.Ok) { $exitCode = 3 }
        } catch { Write-Log "Dogrulama hatasi: $($_.Exception.Message)" 'ERROR' }
    }
    if (-not $cleanupOk) { $exitCode = 4 }
}
exit $exitCode
