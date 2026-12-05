# Temizlik dogrulamasi (-VerifyCleanup): testten once/sonra ortam durumu karsilastirilir.
# Disari (OutDir) yalniz kategori, karar ve satir ozetleri (hash) yazilir; ham registry/kuyruk icerigi yazilmaz.

function Get-EnvState {
    param([string]$TempBase)
    $s = [ordered]@{}
    $s['bf-data'] = Get-TreeHashLines -Root (Get-DesktopDataDir)

    $reg = Join-Path $env:TEMP ('bench-verify-' + [guid]::NewGuid().ToString('N') + '.reg')
    try {
        $rx = Invoke-Reg @('export', 'HKCU\Software\DownloadManager', $reg, '/y')
        if ($rx.Code -eq 0 -and (Test-Path -LiteralPath $reg)) { $s['idm-reg'] = @(Get-Content -LiteralPath $reg) } else { $s['idm-reg'] = @('<yok>') }
    } finally { Remove-Item -LiteralPath $reg -Force -ErrorAction SilentlyContinue }

    $idm = Join-Path $env:APPDATA 'IDM'
    $s['idm-appdata'] = Get-TreeHashLines -Root $idm -ExcludeTop @('DwnlData')
    $dw = Join-Path $idm 'DwnlData'
    $dl = @()
    if (Test-Path -LiteralPath $dw) {
        $root = (Get-Item -LiteralPath $dw).FullName.TrimEnd('\')
        $dl = @(Get-ChildItem -LiteralPath $dw -Recurse -Force -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName.Substring($root.Length) } | Sort-Object)
    } else { $dl = @('<yok>') }
    $s['idm-dwnldata'] = $dl

    $run = @()
    try {
        $k = Get-Item -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
        foreach ($n in $k.GetValueNames()) { $run += ($n + '=' + [string]$k.GetValue($n)) }
    } catch { $run = @('<yok>') }
    $s['run-key'] = @($run | Sort-Object)

    $s['mdm-data'] = Get-TreeHashLines -Root (Get-MdmDataDir)
    $mq = Invoke-Reg @('query', 'HKCU\Software', '/s', '/f', 'mister', '/k')
    $mreg = @($mq.Out | Where-Object { $_ -match '^HKEY' } | Sort-Object)
    if ($mreg.Count -eq 0) { $mreg = @('<yok>') }
    $s['mdm-reg'] = $mreg

    $procs = @()
    foreach ($n in @('IDMan', 'BoltFetch', 'boltfetch', 'misterdownloadmanager', 'misterdownloadmanager-cli', 'BenchServer')) {
        $c = @(Get-Process -Name $n -ErrorAction SilentlyContinue).Count
        $procs += ('{0}={1}' -f $n.ToLowerInvariant(), $c)
    }
    $s['procs'] = @($procs | Sort-Object -Unique)

    $tmp = @()
    if ($TempBase -and (Test-Path -LiteralPath $TempBase)) {
        $tmp = @(Get-ChildItem -LiteralPath $TempBase -Force -ErrorAction SilentlyContinue | ForEach-Object { $_.Name })
    }
    $s['tmp-bench-icerik'] = $tmp
    return $s
}

function Compare-EnvState {
    # Dondurur: @{ Ok = bool; Lines = string[] (OutDir'e yazilabilir ozet); Details = string[] (yalniz konsol) }
    param($Before, $After)
    $lines = @(); $details = @(); $allOk = $true
    foreach ($k in $Before.Keys) {
        $b = @($Before[$k]); $a = @($After[$k])
        $d = @(Compare-Object -ReferenceObject $b -DifferenceObject $a -SyncWindow 100000 -CaseSensitive)
        if ($d.Count -eq 0) {
            $lines += ("{0}`tAYNI`t{1} satir" -f $k, $b.Count)
        } else {
            $allOk = $false
            $lines += ("{0}`tFARKLI`t{1} satir farki" -f $k, $d.Count)
            foreach ($x in $d) {
                $side = if ($x.SideIndicator -eq '<=') { 'once' } else { 'sonra' }
                $lines += ("  {0} {1}" -f $side, (Get-StringSha256 ([string]$x.InputObject)).Substring(0, 12))
                $t = [string]$x.InputObject
                if ($t.Length -gt 160) { $t = $t.Substring(0, 160) }
                $details += ("  [{0}] {1}: {2}" -f $k, $side, $t)
            }
        }
    }
    return @{ Ok = $allOk; Lines = $lines; Details = $details }
}
