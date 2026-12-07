# Istemci suruculeri. Run-Bench.ps1 dot-source eder; Common.ps1 once yuklenmis olmali.
# Her istemci: <Ad>-Available / <Ad>-Init / <Ad>-Start / <Ad>-Failed / <Ad>-Complete / <Ad>-AfterTimeout / <Ad>-Restore
# Baglam ($ctx): Url, Dir (indirme klasoru), FileName, Target (tam dosya yolu), Conns (0 = istemci varsayilani),
#                Scenario, Size, RunId, Config; BoltFetch CLI icin Round, OutDir, CliExtraArgs
# Fare/klavye simulasyonu YOK: yalniz surec baslatma ve pencere mesajlari (WM_CLOSE).

$script:RunKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

# ---------------------------------------------------------------- BoltFetchCli
function BoltFetchCli-Available {
    if (-not (Test-Path -LiteralPath $script:Paths.Cli)) { return "yok: $($script:Paths.Cli)" }
    return $null
}
function BoltFetchCli-Init { }
function Start-BoltFetchCli {
    param($Ctx, [string]$Command = 'download', [switch]$Baseline)
    $exe = if ($Baseline) { $script:Paths.CliBase } else { $script:Paths.Cli }
    $a = @($Command, $Ctx.Url, '-o', $Ctx.Target, '--quiet')
    if ($Ctx.Conns -gt 0) { $a += @('-c', [string]$Ctx.Conns) }
    if (-not $Baseline -and $Ctx.CliExtraArgs.Count -gt 0) {
        $values = @{ scenario = $Ctx.Scenario; round = [string]$Ctx.Round; config = $Ctx.Config; outdir = $Ctx.OutDir }
        $extra = @(
            foreach ($arg in $Ctx.CliExtraArgs) {
                [regex]::Replace($arg, '\{(scenario|round|config|outdir)\}', { param($m) $values[$m.Groups[1].Value] })
            }
        )
        for ($i = 0; $i -lt $extra.Count - 1; $i++) {
            if ($extra[$i] -ne '--trace' -or -not $extra[$i + 1]) { continue }
            $traceDir = Split-Path -LiteralPath $extra[$i + 1]
            if ($traceDir) { $null = [System.IO.Directory]::CreateDirectory($traceDir) }
        }
        $a += $extra
    }
    return Start-BenchProcess -Exe $exe -ArgList $a -Redirect
}
function BoltFetchCli-Start { param($ctx) Start-BoltFetchCli -Ctx $ctx }
function BoltFetchCli-Failed {
    param($ctx, $h)
    if ($h.Proc.HasExited -and $h.Proc.ExitCode -ne 0) { return ("cikis kodu {0}: {1}" -f $h.Proc.ExitCode, (Get-ProcText $h)) }
    return $null
}
function BoltFetchCli-Complete {
    param($ctx, $h)
    if (-not $h.Proc.WaitForExit(15000)) { Stop-HandleProcess $h; return 'surec bitmedi (15 sn)' }
    if ($h.Proc.ExitCode -ne 0) { return ("cikis kodu {0}: {1}" -f $h.Proc.ExitCode, (Get-ProcText $h)) }
    return $null
}
function BoltFetchCli-AfterTimeout { param($ctx, $h) Stop-HandleProcess $h }
function BoltFetchCli-Restore { }

# ---------------------------------------------------------------- BoltFetchCliBase
function BoltFetchCliBase-Available {
    if (-not (Test-Path -LiteralPath $script:Paths.CliBase -PathType Leaf)) { return "yok: $($script:Paths.CliBase)" }
    return $null
}
function BoltFetchCliBase-Init { }
function BoltFetchCliBase-Start { param($ctx) Start-BoltFetchCli -Ctx $ctx -Baseline }
function BoltFetchCliBase-Failed { param($ctx, $h) BoltFetchCli-Failed $ctx $h }
function BoltFetchCliBase-Complete { param($ctx, $h) BoltFetchCli-Complete $ctx $h }
function BoltFetchCliBase-AfterTimeout { param($ctx, $h) BoltFetchCli-AfterTimeout $ctx $h }
function BoltFetchCliBase-Restore { }

# ---------------------------------------------------------------- MdmCli
function MdmCli-Available {
    if (-not $script:Paths.MdmDir) { return 'MdmDir verilmedi' }
    if (-not (Test-Path -LiteralPath $script:Paths.MdmCliExe)) { return "yok: $($script:Paths.MdmCliExe)" }
    return $null
}
function MdmCli-Init { }
function MdmCli-Start {
    param($ctx)
    $a = @('get', $ctx.Url, '-o', $ctx.Target)
    if ($ctx.Conns -gt 0) { $a += @('-c', [string]$ctx.Conns) }
    return Start-BenchProcess -Exe $script:Paths.MdmCliExe -ArgList $a -Redirect
}
function MdmCli-Failed { param($ctx, $h) return (BoltFetchCli-Failed $ctx $h) }
function MdmCli-Complete { param($ctx, $h) return (BoltFetchCli-Complete $ctx $h) }
function MdmCli-AfterTimeout { param($ctx, $h) Stop-HandleProcess $h }
function MdmCli-Restore { }

# ---------------------------------------------------------------- IDM
function Get-IdmExePath {
    $p = $null
    try { $p = [string](Get-ItemProperty -LiteralPath 'HKCU:\Software\DownloadManager' -ErrorAction Stop).ExePath } catch { }
    if ($p -and (Test-Path -LiteralPath $p)) { return $p }
    foreach ($pf in @(${env:ProgramFiles(x86)}, $env:ProgramFiles)) {
        if (-not $pf) { continue }
        $c = Join-Path $pf 'Internet Download Manager\IDMan.exe'
        if (Test-Path -LiteralPath $c) { return $c }
    }
    return $null
}

function Get-IdmProcesses { return , @(Get-Process -Name 'IDMan' -ErrorAction SilentlyContinue) }

function IDM-Available {
    $exe = Get-IdmExePath
    if (-not $exe) { return 'IDM kurulu degil (ExePath/Program Files)' }
    $script:Paths.IdmExe = $exe
    return $null
}

function Start-IdmOnBoot {
    # Notta: IDM kapaliyken /d COM '-Embedding' ornegi baslatir ve INDIRMEZ; once /onboot.
    $null = Start-BenchProcess -Exe $script:Paths.IdmExe -ArgList @('/onboot')
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    while ([DateTime]::UtcNow -lt $deadline) {
        if ((Get-IdmProcesses).Count -gt 0) { break }
        [System.Threading.Thread]::Sleep(200)
    }
    [System.Threading.Thread]::Sleep(4000)
}

function IDM-Init {
    $s = @{}
    $s.Dir = Join-Path $script:TempRoot 'idm-backup'
    New-Item -ItemType Directory -Force -Path $s.Dir | Out-Null
    $s.RegFile = Join-Path $s.Dir 'before.reg'
    $r = Invoke-Reg @('export', 'HKCU\Software\DownloadManager', $s.RegFile, '/y')
    if ($r.Code -ne 0) { throw 'IDM registry disa aktarilamadi (reg export).' }
    $s.SubKeys = @(Get-ChildItem -LiteralPath 'HKCU:\Software\DownloadManager' | ForEach-Object { $_.PSChildName })
    $s.ValueNames = @((Get-Item -LiteralPath 'HKCU:\Software\DownloadManager').GetValueNames())
    $s.AppData = Join-Path $env:APPDATA 'IDM'
    $s.Backup = Join-Path $s.Dir 'appdata'
    New-Item -ItemType Directory -Force -Path $s.Backup | Out-Null
    foreach ($c in @(Get-ChildItem -LiteralPath $s.AppData -Force -ErrorAction SilentlyContinue)) {
        if ($c.Name -eq 'DwnlData') { continue }
        Copy-Item -LiteralPath $c.FullName -Destination $s.Backup -Recurse -Force
    }
    $dw = Join-Path $s.AppData 'DwnlData'
    $s.DwnlList = @()
    if (Test-Path -LiteralPath $dw) {
        $s.DwnlList = @(Get-ChildItem -LiteralPath $dw -Recurse -Force -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
    }
    $procs = Get-IdmProcesses
    $s.RegLines = @(Get-Content -LiteralPath $s.RegFile)
    $s.AppHashes = Get-TreeHashLines -Root $s.AppData -ExcludeTop @('DwnlData')
    $s.WasRunning = ($procs.Count -gt 0)
    $s.WasEmbedding = $false
    foreach ($p in $procs) { if ((Get-CommandLineOf $p.Id) -match '-Embedding') { $s.WasEmbedding = $true } }
    $script:IdmState = $s

    # Ilk durum: calisan ama '-Embedding' (COM) ornegi /d ile indirmez -> kapat, /onboot ile baslat.
    $needStart = $true
    if ($s.WasRunning) {
        $embedOnly = $true
        foreach ($p in $procs) { if ((Get-CommandLineOf $p.Id) -notmatch '-Embedding') { $embedOnly = $false } }
        if ($embedOnly) {
            Write-Log "IDM '-Embedding' ornegi olarak calisiyor; kapatilip /onboot ile baslatilacak (temizlikte /onboot ile birakilir)." 'WARN'
            foreach ($p in $procs) { try { Stop-Process -Id $p.Id -Force -ErrorAction Stop } catch { } }
            [System.Threading.Thread]::Sleep(1500)
        } else { $needStart = $false }
    }
    if ($needStart) { Start-IdmOnBoot }
}

function IDM-Start {
    param($ctx)
    return Start-BenchProcess -Exe $script:Paths.IdmExe -ArgList @('/d', $ctx.Url, '/p', $ctx.Dir, '/f', $ctx.FileName, '/n')
}
$script:IdmNagRegex = '^Internet Download Manager( [0-9][0-9.a-z]*| Kay.*)?$'
$script:NagSeen = @{}
$script:NagSw = [System.Diagnostics.Stopwatch]::StartNew()
$script:NagLastMs = -1000

function Close-IdmNag {
    # Deneme surumu Evet/Hayir diyalogunu 'Hayir' (IDNO) ile yanitlar. Bu cagrida islenen pencere sayisini dondurur.
    $pids = @((Get-IdmProcesses) | ForEach-Object { $_.Id })
    $n = 0
    foreach ($w in @(Get-ProcWindows -ProcessIds $pids | Where-Object { $_.Visible -and $_.Class -eq '#32770' })) {
        if ($w.Title -notmatch $script:IdmNagRegex) { continue }
        Write-Log ("IDM deneme surumu penceresi yanitlandi (Hayir): '{0}'" -f $w.Title)
        $key = [string]$w.Hwnd
        if (-not $script:NagSeen.ContainsKey($key)) { $script:NagSeen[$key] = $true; $script:NagClosed++ }
        $null = [BenchWin]::AnswerNo($w.Hwnd)
        $n++
    }
    return $n
}

function IDM-Failed {
    param($ctx, $h)
    $now = $script:NagSw.ElapsedMilliseconds
    if (($now - $script:NagLastMs) -ge 250) {
        $script:NagLastMs = $now
        $null = Close-IdmNag
    }
    if (-not $script:IdmAllowNag -and $script:NagClosed -gt 0) { return 'deneme surumu penceresi' }
    return $null
}

function IDM-Complete {
    param($ctx, $h)
    # Tamamlanma penceresi (#32770, baslik 'Indirme tamamlandi' ya da '100% <dosya>') WM_CLOSE ile kapatilir, tur gecerli kalir.
    # Baska her gorunur pencere (deneme surumu kayit/uyari diyalogu dahil) kapatilir, basligi loga yazilir ve tur BASARISIZ sayilir.
    # Bos basikli diyalog bir yoklama atlanir (gecici olabilir).
    $pids = @((Get-IdmProcesses) | ForEach-Object { $_.Id })
    $closed = 0
    $unexpected = @()
    $emptySeen = @{}
    $end = [DateTime]::UtcNow.AddSeconds(3)
    $quiet = 0
    while ([DateTime]::UtcNow -lt $end) {
        $vis = @(Get-ProcWindows -ProcessIds $pids | Where-Object { $_.Visible })
        $found = $false
        foreach ($w in $vis) {
            $isComplete = ($w.Class -eq '#32770') -and (($w.Title -like '*ndirme tamamland*') -or ($w.Title -like ('*' + $ctx.FileName + '*')))
            if ($isComplete) {
                Write-Log ("IDM tamamlanma penceresi kapatildi: '{0}'" -f $w.Title)
                Send-WindowClose -Hwnd $w.Hwnd
                $closed++; $found = $true
                continue
            }
            if ($script:IdmAllowNag -and $w.Class -eq '#32770' -and $w.Title -match $script:IdmNagRegex) {
                Write-Log ("IDM deneme surumu penceresi yanitlandi (Hayir): '{0}'" -f $w.Title)
                if (-not $script:NagSeen.ContainsKey([string]$w.Hwnd)) { $script:NagSeen[[string]$w.Hwnd] = $true; $script:NagClosed++ }
                $null = [BenchWin]::AnswerNo($w.Hwnd)
                $found = $true
                continue
            }
            if ($w.Title -eq '' -and -not $emptySeen.ContainsKey([string]$w.Hwnd)) { $emptySeen[[string]$w.Hwnd] = $true; $found = $true; continue }
            $key = ("{0}|{1}" -f $w.Class, $w.Title)
            if ($unexpected -notcontains $key) {
                $unexpected += $key
                Write-Log ("IDM beklenmeyen gorunur pencere: sinif='{0}' baslik='{1}' (kapatiliyor, tur basarisiz)" -f $w.Class, $w.Title) 'WARN'
            }
            Send-WindowClose -Hwnd $w.Hwnd
            $found = $true
        }
        if ($found) { $quiet = 0 } elseif ($closed -gt 0) { $quiet++; if ($quiet -ge 3) { break } }
        [System.Threading.Thread]::Sleep(100)
    }
    if ($unexpected.Count -gt 0) { return ('beklenmeyen IDM penceresi: ' + ($unexpected -join '; ')) }
    return $null
}

function IDM-AfterTimeout {
    param($ctx, $h)
    # Teshis: zaman asiminda gorunur tum IDM pencerelerini logla.
    $pids = @((Get-IdmProcesses) | ForEach-Object { $_.Id })
    foreach ($w in @(Get-ProcWindows -ProcessIds $pids | Where-Object { $_.Visible })) {
        Write-Log ("IDM zaman asiminda gorunur pencere: sinif='{0}' baslik='{1}'" -f $w.Class, $w.Title) 'WARN'
    }
    # Zaman asimina ugrayan IDM indirmesi surer ve sonraki turu bozar: IDM'i kapat, yeniden baslat.
    foreach ($p in (Get-IdmProcesses)) { try { Stop-Process -Id $p.Id -Force -ErrorAction Stop } catch { } }
    [System.Threading.Thread]::Sleep(1500)
    Start-IdmOnBoot
}

function IDM-Restore {
    $s = $script:IdmState
    if (-not $s) { return }
    Write-Log 'IDM durumu geri yukleniyor...'
    foreach ($p in (Get-IdmProcesses)) { try { Stop-Process -Id $p.Id -Force -ErrorAction Stop } catch { } }
    for ($i = 0; $i -lt 30 -and (Get-IdmProcesses).Count -gt 0; $i++) { [System.Threading.Thread]::Sleep(200) }
    [System.Threading.Thread]::Sleep(500)
    $key = 'HKCU:\Software\DownloadManager'
    # Yeni alt anahtarlar
    foreach ($k in @(Get-ChildItem -LiteralPath $key -ErrorAction SilentlyContinue)) {
        if ($s.SubKeys -notcontains $k.PSChildName) {
            try { Remove-Item -LiteralPath (Join-Path $key $k.PSChildName) -Recurse -Force -ErrorAction Stop } catch { }
        }
    }
    # Yeni degerler (Last*CmdLine dahil)
    $item = Get-Item -LiteralPath $key
    foreach ($n in @($item.GetValueNames())) {
        if ($s.ValueNames -notcontains $n -or $n -match '^Last\w*CmdLine') {
            try { Remove-ItemProperty -LiteralPath $key -Name $n -ErrorAction Stop } catch { }
        }
    }
    $ri = Invoke-Reg @('import', $s.RegFile)
    if ($ri.Code -ne 0) { Write-Log 'IDM reg import basarisiz' 'ERROR' }
    # %APPDATA%\IDM dosyalari (DwnlData haric)
    if (Test-Path -LiteralPath $s.Backup) {
        foreach ($c in @(Get-ChildItem -LiteralPath $s.Backup -Force)) {
            Copy-Item -LiteralPath $c.FullName -Destination $s.AppData -Recurse -Force
        }
    }
    $backupRoot = (Get-Item -LiteralPath $s.Backup).FullName.TrimEnd('\')
    $appRoot = (Get-Item -LiteralPath $s.AppData).FullName.TrimEnd('\')
    $extra = @(Get-ChildItem -LiteralPath $s.AppData -Recurse -Force -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName.Substring($appRoot.Length + 1).Split('\')[0] -ne 'DwnlData' } |
        Sort-Object { $_.FullName.Length } -Descending)
    foreach ($e in $extra) {
        $rel = $e.FullName.Substring($appRoot.Length + 1)
        if (-not (Test-Path -LiteralPath (Join-Path $backupRoot $rel))) { try { Remove-Item -LiteralPath $e.FullName -Recurse -Force -ErrorAction Stop } catch { } }
    }
    # DwnlData: yeni girdiler
    $dw = Join-Path $s.AppData 'DwnlData'
    if (Test-Path -LiteralPath $dw) {
        $now = @(Get-ChildItem -LiteralPath $dw -Recurse -Force -ErrorAction SilentlyContinue | Sort-Object { $_.FullName.Length } -Descending)
        foreach ($e in $now) {
            if ($s.DwnlList -notcontains $e.FullName) { try { Remove-Item -LiteralPath $e.FullName -Recurse -Force -ErrorAction Stop } catch { } }
        }
    }
    # Dogrulama: registry ve %APPDATA%\IDM baslangicla ayni mi?
    $vf = Join-Path $s.Dir 'after.reg'
    $rv = Invoke-Reg @('export', 'HKCU\Software\DownloadManager', $vf, '/y')
    if ($rv.Code -ne 0 -or @(Compare-Object -ReferenceObject $s.RegLines -DifferenceObject @(Get-Content -LiteralPath $vf) -SyncWindow 100000 -CaseSensitive).Count -ne 0) {
        Add-RestoreFailure ('IDM registry geri yuklemesi dogrulanamadi. Yedek: ' + $s.Dir)
    }
    $ah = Get-TreeHashLines -Root $s.AppData -ExcludeTop @('DwnlData')
    if (($ah -join "`n") -ne ($s.AppHashes -join "`n")) { Add-RestoreFailure ('IDM %APPDATA%\IDM geri yuklemesi dogrulanamadi. Yedek: ' + $s.Dir) }
    if ($s.WasRunning) {
        Write-Log 'IDM onceden calisiyordu: /onboot ile yeniden baslatiliyor.'
        $null = Start-BenchProcess -Exe $script:Paths.IdmExe -ArgList @('/onboot')
    }
    $script:IdmState = $null
}

# ---------------------------------------------------------------- BoltFetchDesktop
function Get-DesktopMutexName {
    $sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    return ('Local\BoltFetch.Desktop.' + $sid)
}

function Test-DesktopRunning {
    $m = $null
    $ok = $false
    try { $ok = [System.Threading.Mutex]::TryOpenExisting((Get-DesktopMutexName), [ref]$m) } catch { $ok = $false }
    if ($ok -and $m) { $m.Dispose() }
    return $ok
}

function Get-DesktopDataDir { return (Join-Path $env:LOCALAPPDATA 'BoltFetch') }

function BoltFetchDesktop-Available {
    if (-not (Test-Path -LiteralPath $script:Paths.Desktop)) { return "yok: $($script:Paths.Desktop)" }
    if (Test-DesktopRunning) { return 'BoltFetch masaustu zaten calisiyor (kullanici oturumuna dokunulmaz)' }
    return $null
}

function Write-DesktopSettings {
    param([int]$Conns, [string]$DownloadDir)
    $dataDir = Get-DesktopDataDir
    New-Item -ItemType Directory -Force -Path $dataDir | Out-Null
    $folderJson = $DownloadDir.Replace('\', '\\')
    $budget = [Math]::Max(8, $Conns)
    $json = @"
{
  "FormatVersion": 2,
  "DefaultFolder": "$folderJson",
  "CategorizeDownloads": false,
  "DefaultConnections": $Conns,
  "MaxConcurrentDownloads": 3,
  "HostConnectionBudget": $budget,
  "GlobalSpeedLimitBytesPerSecond": null,
  "GlobalSpeedLimitEnabled": false,
  "ProxyMode": "System",
  "ProxyAddress": null,
  "HttpVersion": "Http2",
  "UserAgent": null,
  "ComputeHash": false,
  "MonitorClipboard": false,
  "StartWithWindows": false,
  "ProtectedProxyCredentials": null,
  "ProxyCredentialsUnavailable": false
}
"@
    [System.IO.File]::WriteAllText((Join-Path $dataDir 'settings.json'), $json, (New-Object System.Text.UTF8Encoding($false)))
    foreach ($f in @('queue.json', 'queue.json.tmp', 'settings.json.tmp')) {
        $p = Join-Path $dataDir $f
        if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force -ErrorAction SilentlyContinue }
    }
}

function Get-DesktopProcesses {
    return , @(Get-ProcessesByPath -Name 'BoltFetch' -PathLike $script:Paths.Desktop)
}

function Start-DesktopApp {
    param([int]$Conns)
    $script:DesktopConns = $Conns
    Write-DesktopSettings -Conns $Conns -DownloadDir $script:DesktopDlDir
    $h = Start-BenchProcess -Exe $script:Paths.Desktop -ArgList @('--minimized')
    $script:DesktopHandle = $h
    # Pipe sunucusu hazir olana kadar bekle.
    $sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $sess = (Get-Process -Id $PID).SessionId
    $pipe = "\\.\pipe\BoltFetch.Desktop.$sid.$sess"
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    $up = $false
    while ([DateTime]::UtcNow -lt $deadline) {
        if ($h.Proc.HasExited) { throw ("BoltFetch masaustu acilista cikti (kod {0})" -f $h.Proc.ExitCode) }
        if (Test-Path -LiteralPath $pipe) { $up = $true; break }
        [System.Threading.Thread]::Sleep(200)
    }
    if (-not $up) { throw 'BoltFetch masaustu pipe sunucusu 30 sn icinde hazir olmadi.' }
    [System.Threading.Thread]::Sleep(2500)   # Initialize / kuyruk yuklemesi otursun
}

function Stop-DesktopApp {
    $procs = Get-DesktopProcesses
    if ($procs.Count -eq 0) { return }
    $pids = @($procs | ForEach-Object { $_.Id })
    foreach ($w in @(Get-ProcWindows -ProcessIds $pids)) {
        if ($w.Class -like 'HwndWrapper*') { Send-WindowClose -Hwnd $w.Hwnd }
    }
    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    while ([DateTime]::UtcNow -lt $deadline -and (Get-DesktopProcesses).Count -gt 0) { [System.Threading.Thread]::Sleep(200) }
    foreach ($p in (Get-DesktopProcesses)) {
        Write-Log 'BoltFetch masaustu WM_CLOSE ile kapanmadi; sonlandiriliyor.' 'WARN'
        try { Stop-Process -Id $p.Id -Force -ErrorAction Stop } catch { }
    }
    for ($i = 0; $i -lt 25 -and (Get-DesktopProcesses).Count -gt 0; $i++) { [System.Threading.Thread]::Sleep(200) }
    $script:DesktopHandle = $null
}

function BoltFetchDesktop-Init {
    $dataDir = Get-DesktopDataDir
    $s = @{}
    $s.Existed = (Test-Path -LiteralPath $dataDir)
    $s.Backup = Join-Path $script:TempRoot 'desktop-backup'
    $s.Hashes = @()
    if ($s.Existed) {
        New-Item -ItemType Directory -Force -Path $s.Backup | Out-Null
        Copy-Item -Path (Join-Path $dataDir '*') -Destination $s.Backup -Recurse -Force
        $s.Hashes = Get-TreeHashLines -Root $dataDir
        $bh = Get-TreeHashLines -Root $s.Backup
        if ((($s.Hashes) -join "`n") -ne (($bh) -join "`n")) { throw 'BoltFetch veri klasoru yedegi dogrulanamadi (hash farki); devam edilmiyor.' }
        Write-Log ("BoltFetch veri klasoru yedeklendi ({0} dosya, hash dogrulandi)." -f $s.Hashes.Count)
    }
    $s.RunValues = @{}
    try {
        $k = Get-Item -LiteralPath $script:RunKey
        foreach ($n in $k.GetValueNames()) { if ($n -like 'BoltFetch*') { $s.RunValues[$n] = [string]$k.GetValue($n) } }
    } catch { }
    $script:DesktopState = $s
    $script:DesktopDlDir = Join-Path $script:TempRoot 'dl\BoltFetchDesktop'
    New-Item -ItemType Directory -Force -Path $script:DesktopDlDir | Out-Null
}

function Set-DesktopConfig {
    # Konfig degisince: kapat, yeni ayarla ac.
    param([int]$Conns)
    Stop-DesktopApp
    Start-DesktopApp -Conns $Conns
    Write-Log ("BoltFetch masaustu baslatildi (DefaultConnections={0}, --minimized)." -f $Conns)
}

function BoltFetchDesktop-Start {
    param($ctx)
    return Start-BenchProcess -Exe $script:Paths.Desktop -ArgList @('--add', $ctx.Url, '--start')
}

function BoltFetchDesktop-Failed {
    param($ctx, $h)
    if ($h.Proc.HasExited -and $h.Proc.ExitCode -ne 0) { return ("--add sureci cikis kodu {0}" -f $h.Proc.ExitCode) }
    return $null
}

function BoltFetchDesktop-Complete {
    param($ctx, $h)
    if (-not $h.Proc.WaitForExit(10000)) { Stop-HandleProcess $h; return '--add sureci bitmedi (10 sn)' }
    if ($h.Proc.ExitCode -ne 0) { return ("--add sureci cikis kodu {0}" -f $h.Proc.ExitCode) }
    # Beklenmeyen gorunur diyalog (MessageBox) var mi?
    $pids = @((Get-DesktopProcesses) | ForEach-Object { $_.Id })
    $bad = @()
    foreach ($w in @(Get-ProcWindows -ProcessIds $pids | Where-Object { $_.Visible -and $_.Class -eq '#32770' })) {
        Write-Log ("BoltFetch masaustu beklenmeyen diyalog: '{0}'" -f $w.Title) 'WARN'
        Send-WindowClose -Hwnd $w.Hwnd
        $bad += $w.Title
    }
    if ($bad.Count -gt 0) { return ('beklenmeyen masaustu diyalogu: ' + ($bad -join '; ')) }
    return $null
}

function BoltFetchDesktop-AfterTimeout {
    param($ctx, $h)
    Stop-HandleProcess $h
    # Surmekte olan indirme kuyrukta kalir: uygulamayi sonlandir, kuyrugu sil, ayni ayarla yeniden ac.
    foreach ($p in (Get-DesktopProcesses)) { try { Stop-Process -Id $p.Id -Force -ErrorAction Stop } catch { } }
    [System.Threading.Thread]::Sleep(1500)
    Start-DesktopApp -Conns $script:DesktopConns
}

function BoltFetchDesktop-Restore {
    $s = $script:DesktopState
    if (-not $s) { return }
    Write-Log 'BoltFetch masaustu geri yukleniyor...'
    Stop-DesktopApp
    $dataDir = Get-DesktopDataDir
    if ($s.Existed -and ((((Get-TreeHashLines -Root $s.Backup)) -join "`n") -ne (($s.Hashes) -join "`n"))) {
        Add-RestoreFailure ('Yedek bozuk/eksik; mevcut klasor SILINMEDI. Yedek: ' + $s.Backup)
        return
    }
    $null = Remove-PathRetry -Path $dataDir
    if ($s.Existed) {
        New-Item -ItemType Directory -Force -Path $dataDir | Out-Null
        Copy-Item -Path (Join-Path $s.Backup '*') -Destination $dataDir -Recurse -Force
        $now = Get-TreeHashLines -Root $dataDir
        if ((($now) -join "`n") -eq (($s.Hashes) -join "`n")) { Write-Log 'BoltFetch veri klasoru birebir geri yuklendi (hash dogrulandi).' }
        else { Add-RestoreFailure ('BoltFetch veri klasoru geri yuklemesinde hash FARKI var. Yedek: ' + $s.Backup) }
    }
    # Run degeri (StartWithWindows) degismis olabilir
    try {
        $k = Get-Item -LiteralPath $script:RunKey
        foreach ($n in $k.GetValueNames()) {
            if ($n -like 'BoltFetch*' -and -not $s.RunValues.ContainsKey($n)) { Remove-ItemProperty -LiteralPath $script:RunKey -Name $n -ErrorAction SilentlyContinue }
        }
        foreach ($n in $s.RunValues.Keys) {
            if ([string]$k.GetValue($n) -ne $s.RunValues[$n]) { Set-ItemProperty -LiteralPath $script:RunKey -Name $n -Value $s.RunValues[$n] }
        }
    } catch { }
    $script:DesktopState = $null
}

# ---------------------------------------------------------------- MdmApp
function Get-MdmDataDir { return (Join-Path $env:APPDATA 'misterdownloadmanager') }
function Get-MdmAppProcesses { return , @(Get-Process -Name 'misterdownloadmanager' -ErrorAction SilentlyContinue) }

function MdmApp-Available {
    if (-not $script:Paths.MdmDir) { return 'MdmDir verilmedi' }
    if (-not (Test-Path -LiteralPath $script:Paths.MdmAppExe)) { return "yok: $($script:Paths.MdmAppExe)" }
    if ((Get-MdmAppProcesses).Count -gt 0) { return 'MDM uygulamasi zaten calisiyor (kullanici oturumuna dokunulmaz)' }
    return $null
}

function MdmApp-Init {
    $dataDir = Get-MdmDataDir
    $s = @{}
    $s.Existed = (Test-Path -LiteralPath $dataDir)
    $s.Backup = Join-Path $script:TempRoot 'mdm-backup'
    $s.Hashes = @()
    if ($s.Existed) {
        New-Item -ItemType Directory -Force -Path $s.Backup | Out-Null
        Copy-Item -Path (Join-Path $dataDir '*') -Destination $s.Backup -Recurse -Force
        $s.Hashes = Get-TreeHashLines -Root $dataDir
        $bh = Get-TreeHashLines -Root $s.Backup
        if ((($s.Hashes) -join "`n") -ne (($bh) -join "`n")) { throw 'MDM veri klasoru yedegi dogrulanamadi.' }
    }
    $script:MdmState = $s
    # Sicak baslangic: uygulama bir kez arguemansiz acilir (IDM/masaustu ile adil: ilk turdan once bellekte).
    $null = Start-BenchProcess -Exe $script:Paths.MdmAppExe -ArgList @()
    $ipc = Join-Path $dataDir 'ipc.json'
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    while ([DateTime]::UtcNow -lt $deadline -and -not (Test-Path -LiteralPath $ipc)) { [System.Threading.Thread]::Sleep(250) }
    if (-not (Test-Path -LiteralPath $ipc)) { throw 'MDM uygulamasi 30 sn icinde hazir olmadi (ipc.json yok).' }
    [System.Threading.Thread]::Sleep(3000)
}

function MdmApp-Start {
    param($ctx)
    return Start-BenchProcess -Exe $script:Paths.MdmAppExe -ArgList @('/d', $ctx.Url, '/p', $ctx.Dir, '/f', $ctx.FileName, '/n')
}
function MdmApp-Failed { param($ctx, $h) return $null }
function MdmApp-Complete {
    param($ctx, $h)
    # /d cagrisi calisan ornege devredip cikar; takilirsa sonlandir.
    if (-not $h.Proc.WaitForExit(5000)) { Stop-HandleProcess $h }
    return $null
}
function MdmApp-AfterTimeout {
    param($ctx, $h)
    Stop-HandleProcess $h
    foreach ($p in (Get-MdmAppProcesses)) { try { Stop-Process -Id $p.Id -Force -ErrorAction Stop } catch { } }
    [System.Threading.Thread]::Sleep(1500)
    $null = Start-BenchProcess -Exe $script:Paths.MdmAppExe -ArgList @()
    [System.Threading.Thread]::Sleep(5000)
}

function MdmApp-Restore {
    $s = $script:MdmState
    if (-not $s) { return }
    Write-Log 'MDM uygulama durumu geri yukleniyor...'
    foreach ($p in (Get-MdmAppProcesses)) { try { Stop-Process -Id $p.Id -Force -ErrorAction Stop } catch { } }
    for ($i = 0; $i -lt 25 -and (Get-MdmAppProcesses).Count -gt 0; $i++) { [System.Threading.Thread]::Sleep(200) }
    $dataDir = Get-MdmDataDir
    if ($s.Existed -and ((((Get-TreeHashLines -Root $s.Backup)) -join "`n") -ne (($s.Hashes) -join "`n"))) {
        Add-RestoreFailure ('Yedek bozuk/eksik; mevcut klasor SILINMEDI. Yedek: ' + $s.Backup)
        return
    }
    $null = Remove-PathRetry -Path $dataDir
    if ($s.Existed) {
        New-Item -ItemType Directory -Force -Path $dataDir | Out-Null
        Copy-Item -Path (Join-Path $s.Backup '*') -Destination $dataDir -Recurse -Force
    }
    if ($s.Existed) {
        if ((((Get-TreeHashLines -Root $dataDir)) -join "`n") -ne (($s.Hashes) -join "`n")) { Add-RestoreFailure ('MDM veri klasoru geri yuklemesinde hash FARKI var. Yedek: ' + $s.Backup); return }
    } elseif (Test-Path -LiteralPath $dataDir) { Add-RestoreFailure 'MDM veri klasoru silinemedi.'; return }
    $script:MdmState = $null
}
