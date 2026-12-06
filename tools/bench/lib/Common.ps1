# Ortak yardimcilar (Run-Bench.ps1 ve istemci suruculeri tarafindan dot-source edilir).
# Windows PowerShell 5.1 uyumlu: '&&', '??', '?:' yok; Add-Type kodu C# 5.

$script:Inv = [System.Globalization.CultureInfo]::InvariantCulture

function Set-InvariantCulture {
    # Turkce yerelde -f / ToString / Export-Csv virgul-nokta karismasin.
    [System.Threading.Thread]::CurrentThread.CurrentCulture = $script:Inv
    [System.Threading.Thread]::CurrentThread.CurrentUICulture = $script:Inv
}

function Split-List {
    # '-Clients A,B' (powershell -File ile tek dize gelebilir) -> temiz dizi.
    param([object[]]$Value)
    $out = @()
    foreach ($v in @($Value)) {
        foreach ($p in ([string]$v -split ',')) {
            $t = $p.Trim()
            if ($t.Length -gt 0) { $out += $t }
        }
    }
    return $out
}

function Write-Log {
    param([string]$Message, [string]$Level = 'INFO')
    $line = '{0} [{1}] {2}' -f (Get-Date).ToString('HH:mm:ss.fff'), $Level, $Message
    if ($Level -eq 'WARN') { Write-Host $line -ForegroundColor Yellow }
    elseif ($Level -eq 'ERROR') { Write-Host $line -ForegroundColor Red }
    else { Write-Host $line }
    if ($script:LogFile) {
        try { [System.IO.File]::AppendAllText($script:LogFile, $line + "`r`n", (New-Object System.Text.UTF8Encoding($true))) } catch { }
    }
}

# ---- Win32 (yalniz pencere mesajlari; fare/klavye yok) ----
if (-not ('BenchWin' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class BenchWin
{
    private delegate bool EnumProc(IntPtr h, IntPtr l);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern IntPtr GetDlgItem(IntPtr h, int id);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

    // Her satir: hwnd, pid, sinif, baslik, gorunur(1/0)
    public static List<string[]> WindowsOf(int[] pids)
    {
        HashSet<int> set = new HashSet<int>(pids);
        List<string[]> rows = new List<string[]>();
        EnumProc cb = delegate (IntPtr h, IntPtr l)
        {
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if (set.Contains((int)pid))
            {
                StringBuilder c = new StringBuilder(256);
                StringBuilder t = new StringBuilder(512);
                GetClassName(h, c, c.Capacity);
                GetWindowText(h, t, t.Capacity);
                rows.Add(new string[] { h.ToInt64().ToString(), pid.ToString(), c.ToString(), t.ToString(), IsWindowVisible(h) ? "1" : "0" });
            }
            return true;
        };
        EnumWindows(cb, IntPtr.Zero);
        GC.KeepAlive(cb);
        return rows;
    }

    public static void Close(long hwnd)
    {
        PostMessage(new IntPtr(hwnd), 0x0010, IntPtr.Zero, IntPtr.Zero);
    }

    // Evet/Hayir MessageBox'ini WM_COMMAND(IDNO) ile yanitlar (girdi simulasyonu yok).
    public static bool AnswerNo(long hwnd)
    {
        IntPtr h = new IntPtr(hwnd);
        IntPtr b = GetDlgItem(h, 7);   // IDNO
        if (b != IntPtr.Zero)
        {
            PostMessage(h, 0x0111, (IntPtr)7, b);
            return true;
        }
        b = GetDlgItem(h, 2);          // IDCANCEL
        if (b != IntPtr.Zero)
        {
            PostMessage(h, 0x0111, (IntPtr)2, b);
            return true;
        }
        PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero);
        return false;
    }
}
'@
}

function Get-ProcWindows {
    param([int[]]$ProcessIds)
    if (-not $ProcessIds -or $ProcessIds.Count -eq 0) { return @() }
    $rows = [BenchWin]::WindowsOf($ProcessIds)
    $out = @()
    foreach ($r in $rows) {
        $out += [pscustomobject]@{
            Hwnd = [long]$r[0]; ProcessId = [int]$r[1]; Class = $r[2]; Title = $r[3]; Visible = ($r[4] -eq '1')
        }
    }
    return $out
}

function Send-WindowClose {
    param([long]$Hwnd)
    [BenchWin]::Close($Hwnd)
}

# ---- Surecler ----
function ConvertTo-QuotedArg {
    param([string]$Arg)
    if ($Arg.Length -gt 0 -and $Arg -notmatch '[\s"]') { return $Arg }
    return '"' + ($Arg -replace '(\\*)"', '$1$1\"' -replace '(\\+)$', '$1$1') + '"'
}

function Start-BenchProcess {
    # ProcessStartInfo ile baslatir (Start-Process'in ek gecikmesi olmadan). -Redirect: stdout/stderr toplanir.
    param([string]$Exe, [string[]]$ArgList = @(), [switch]$Redirect, [string]$WorkDir)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $Exe
    $psi.Arguments = (($ArgList | ForEach-Object { ConvertTo-QuotedArg $_ }) -join ' ')
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    if ($WorkDir) { $psi.WorkingDirectory = $WorkDir }
    if ($Redirect) {
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
        $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8
    }
    $p = [System.Diagnostics.Process]::Start($psi)
    $h = @{ Proc = $p; OutTask = $null; ErrTask = $null }
    if ($Redirect) {
        $h.OutTask = $p.StandardOutput.ReadToEndAsync()
        $h.ErrTask = $p.StandardError.ReadToEndAsync()
    }
    return $h
}

function Get-ProcText {
    param($Handle)
    $s = ''
    try {
        if ($Handle.ErrTask -and $Handle.ErrTask.Wait(1000)) { $s = $Handle.ErrTask.Result }
        if (-not $s -and $Handle.OutTask -and $Handle.OutTask.Wait(1000)) { $s = $Handle.OutTask.Result }
    } catch { }
    $s = ($s -replace '\s+', ' ').Trim()
    if ($s.Length -gt 200) { $s = $s.Substring(0, 200) }
    return $s
}

function Stop-ProcessTree {
    param([int]$ProcessId)
    try { & taskkill.exe /PID $ProcessId /T /F 2>&1 | Out-Null } catch { }
}

function Stop-HandleProcess {
    param($Handle)
    if ($Handle -and $Handle.Proc) {
        try {
            if (-not $Handle.Proc.HasExited) { Stop-ProcessTree -ProcessId $Handle.Proc.Id; $null = $Handle.Proc.WaitForExit(5000) }
        } catch { }
    }
}

function Get-ProcessesByPath {
    param([string]$Name, [string]$PathLike)
    $out = @()
    foreach ($p in @(Get-Process -Name $Name -ErrorAction SilentlyContinue)) {
        $path = $null
        try { $path = $p.MainModule.FileName } catch { }
        if (-not $PathLike -or ($path -and $path -like $PathLike)) { $out += $p }
    }
    return $out
}

function Get-CommandLineOf {
    param([int]$ProcessId)
    try {
        $w = Get-WmiObject -Class Win32_Process -Filter ("ProcessId=" + $ProcessId) -ErrorAction Stop
        return [string]$w.CommandLine
    } catch { return '' }
}

# ---- Dosya / hash ----
function Test-FileReady {
    # Hedef dosya tam boyutta VE FileShare.None ile acilabiliyor (hemen kapatilir).
    param([string]$Path, [long]$Size)
    try {
        $fi = New-Object System.IO.FileInfo $Path
        if (-not $fi.Exists -or $fi.Length -ne $Size) { return $false }
        $fs = [System.IO.File]::Open($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::None)
        $fs.Close()
        return $true
    } catch { return $false }
}

function Get-Sha256Hex {
    param([string]$Path)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $fs = [System.IO.File]::Open($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
    try {
        $b = $sha.ComputeHash($fs)
        return (($b | ForEach-Object { $_.ToString('x2') }) -join '')
    } finally { $fs.Dispose(); $sha.Dispose() }
}

function Get-StringSha256 {
    param([string]$Text)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $b = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($Text))
        return (($b | ForEach-Object { $_.ToString('x2') }) -join '')
    } finally { $sha.Dispose() }
}

function Clear-Directory {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) { New-Item -ItemType Directory -Force -Path $Path | Out-Null; return }
    foreach ($c in @(Get-ChildItem -LiteralPath $Path -Force -ErrorAction SilentlyContinue)) {
        for ($i = 0; $i -lt 10; $i++) {
            try { Remove-Item -LiteralPath $c.FullName -Recurse -Force -ErrorAction Stop; break } catch { [System.Threading.Thread]::Sleep(100) }
        }
    }
}

function Remove-PathRetry {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) { return $true }
    for ($i = 0; $i -lt 20; $i++) {
        try { Remove-Item -LiteralPath $Path -Recurse -Force -ErrorAction Stop; return $true } catch { [System.Threading.Thread]::Sleep(200) }
    }
    return (-not (Test-Path -LiteralPath $Path))
}

function Get-TreeHashLines {
    # "rel<TAB>sha256" satirlari (siralanmis). -ExcludeTop: ust duzey adlar atlanir.
    param([string]$Root, [string[]]$ExcludeTop = @())
    $lines = @()
    if (-not (Test-Path -LiteralPath $Root)) { return , @('<yok>') }
    $rootFull = (Get-Item -LiteralPath $Root).FullName.TrimEnd('\')
    foreach ($f in @(Get-ChildItem -LiteralPath $Root -Recurse -Force -File -ErrorAction SilentlyContinue)) {
        $rel = $f.FullName.Substring($rootFull.Length + 1)
        $top = $rel.Split('\')[0]
        if ($ExcludeTop -contains $top) { continue }
        $h = ''
        try { $h = Get-Sha256Hex -Path $f.FullName } catch { $h = 'okunamadi' }
        $lines += ($rel + "`t" + $h)
    }
    return , @($lines | Sort-Object)
}

# ---- HTTP (yonetim portu) ----
function Get-Json {
    param([string]$Url)
    $wc = New-Object System.Net.WebClient
    $wc.Proxy = $null
    $wc.Encoding = [System.Text.Encoding]::UTF8
    try { return (ConvertFrom-Json ($wc.DownloadString($Url))) } finally { $wc.Dispose() }
}

function Send-Post {
    param([string]$Url)
    $wc = New-Object System.Net.WebClient
    $wc.Proxy = $null
    try { $null = $wc.UploadString($Url, 'POST', '') } finally { $wc.Dispose() }
}

# ---- Bench sunucusu ----
function Start-BenchServer {
    param([string]$RepoRoot, [int]$BasePort, [int]$ReadyTimeoutSec = 120)
    $csproj = Join-Path $RepoRoot 'tools\bench\BenchServer\BenchServer.csproj'
    Write-Log 'BenchServer derleniyor (Release)...'
    $out = & dotnet build $csproj -c Release --nologo -v q 2>&1
    if ($LASTEXITCODE -ne 0) { throw ("BenchServer derlenemedi: " + (($out | Select-Object -Last 5) -join ' | ')) }
    $exe = Join-Path $RepoRoot 'tools\bench\BenchServer\bin\Release\net10.0\BenchServer.exe'
    if (-not (Test-Path -LiteralPath $exe)) { throw "BenchServer.exe bulunamadi: $exe" }

    $admin = $BasePort - 1
    try {
        $null = Get-Json ("http://127.0.0.1:$admin/_meta")
        throw "Yonetim portu $admin zaten yanit veriyor (baska bir BenchServer calisiyor olabilir)."
    } catch {
        if ($_.Exception.Message -like 'Yonetim portu*') { throw }
    }

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $exe
    $psi.Arguments = "--port $BasePort --exit-on-stdin-close"
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    $deadline = [DateTime]::UtcNow.AddSeconds($ReadyTimeoutSec)
    $ready = $false
    while ([DateTime]::UtcNow -lt $deadline) {
        $t = $p.StandardOutput.ReadLineAsync()
        while (-not $t.Wait(500)) {
            if ($p.HasExited) { break }
            if ([DateTime]::UtcNow -ge $deadline) { break }
        }
        if (-not $t.IsCompleted) { break }
        $line = $t.Result
        if ($null -eq $line) { break }
        if ($line.Trim() -eq 'READY') { $ready = $true; break }
    }
    if (-not $ready) {
        try { if (-not $p.HasExited) { $p.Kill() } } catch { }
        throw 'BenchServer READY vermedi.'
    }
    # stdout bos okunsun (yazilirsa tampon dolmasin)
    $null = $p.StandardOutput.ReadToEndAsync()
    return $p
}

function Stop-BenchServer {
    param($Process)
    if (-not $Process) { return }
    try {
        if (-not $Process.HasExited) {
            try { $Process.StandardInput.Close() } catch { }
            if (-not $Process.WaitForExit(5000)) { $Process.Kill(); $null = $Process.WaitForExit(5000) }
        }
    } catch { }
}

function Get-ScenarioTimeoutSec {
    # Boyut ve kurallardan makul tavan: en az 30 sn.
    param($Scenario, [double]$Scale = 1.0)
    if ($Scenario.PSObject.Properties["internet"] -and $Scenario.internet) { return [int][Math]::Ceiling(300 * $Scale) }
    $r = $Scenario.rules
    $size = [double]$Scenario.size
    $rate = 100e6
    if ($r.totalBps -gt 0) { $rate = [double]$r.totalBps }
    elseif ($r.perConnBps -gt 0) { $rate = [double]$r.perConnBps * 2 }
    $t = 3 * $size / $rate + 20
    if ($r.slowBps -gt 0) {
        $t = [Math]::Max($t, 1.5 * $size / ([double]$r.slowBps * 3))
    }
    if ($r.latencyMs -gt 0) { $t += 30 }
    if ($t -lt 30) { $t = 30 }
    return [int][Math]::Ceiling($t * $Scale)
}

function Invoke-Reg {
    # reg.exe stderr'e yazabilir; $ErrorActionPreference='Stop' iken istisna olmasin.
    param([string[]]$RegArgs)
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $out = & reg.exe @RegArgs 2>&1
        $code = $LASTEXITCODE
        return @{ Code = $code; Out = @($out | ForEach-Object { [string]$_ }) }
    } finally { $ErrorActionPreference = $old }
}

$script:RestoreFailures = @()
function Add-RestoreFailure {
    param([string]$Message)
    $script:RestoreFailures += $Message
    Write-Log $Message 'ERROR'
}
