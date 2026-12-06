<#
.SYNOPSIS
  runs.csv -> summary.csv + summary.md (yeniden calistirilabilir). Istemci basina medyan e2e, IQR, basari, medyan baglanti/istek;
  BoltFetchCli'ye karsi Mann-Whitney U (iki yonlu, normal yaklasim; kutuphanesiz).
.PARAMETER RunDir  runs.csv'nin bulundugu sonuc klasoru.
#>
[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$RunDir)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\Common.ps1')
. (Join-Path $PSScriptRoot 'lib\Stats.ps1')
Set-InvariantCulture

$runsPath = Join-Path $RunDir 'runs.csv'
if (-not (Test-Path -LiteralPath $runsPath)) { throw "runs.csv yok: $runsPath" }
$rows = @(Import-Csv -LiteralPath $runsPath -Delimiter ',')

function ConvertTo-Num {
    param($v)
    if ($null -eq $v -or [string]$v -eq '') { return $null }
    $d = 0.0
    if ([double]::TryParse([string]$v, [System.Globalization.NumberStyles]::Float, $script:Inv, [ref]$d)) { return $d }
    return $null
}

function Get-Col {
    param($Items, [string]$Name)
    $out = @()
    foreach ($i in $Items) { $n = ConvertTo-Num $i.$Name; if ($null -ne $n) { $out += $n } }
    return , $out
}

function Format-N {
    param($v, [string]$f = 'F1')
    if ($null -eq $v) { return '-' }
    if ($v -is [double] -and [double]::IsNaN($v)) { return '-' }
    return ([double]$v).ToString($f, $script:Inv)
}

function Format-P {
    param($p)
    if ($null -eq $p -or [double]::IsNaN([double]$p)) { return '-' }
    if ($p -lt 0.001) { return '<0.001' }
    return ([double]$p).ToString('F3', $script:Inv)
}

function New-SummaryRow {
    param([string]$Config, [string]$Scenario, [string]$Client, [int]$Count, [int]$Ok)
    return [ordered]@{
        config = $Config; scenario = $Scenario; client = $Client; n = $Count; ok = $Ok
        medianE2eMs = $null; q1Ms = $null; q3Ms = $null; iqrMs = $null; minMs = $null; maxMs = $null
        medianStartMs = $null; medianTransferMs = $null; medianMbps = $null
        medianConnections = $null; medianRequests = $null; medianMaxOpenConn = $null; medianOverfetch = $null
        sum429 = $null; sum403 = $null; sumRejected = $null; sumAborted = $null; sumNag = $null
        ratioVsCli = $null; mwU = $null; mwP = $null
    }
}

$clientOrder = @('BoltFetchCli', 'BoltFetchCliBase', 'BoltFetchDesktop', 'IDM', 'MdmCli', 'MdmApp')
$measured = @($rows | Where-Object { $_.warmup -ne 'true' })
$cfgOrder = @($rows | ForEach-Object { $_.config } | Select-Object -Unique)
$summary = @()

foreach ($cfg in $cfgOrder) {
    $scnNames = @($rows | Where-Object { $_.config -eq $cfg } | ForEach-Object { $_.scenario } | Select-Object -Unique)
    foreach ($scn in $scnNames) {
        $cliOk = @()
        $cliRows = @($measured | Where-Object { $_.config -eq $cfg -and $_.scenario -eq $scn -and $_.client -eq 'BoltFetchCli' -and $_.ok -eq 'true' })
        $cliVals = Get-Col $cliRows 'e2eMs'
        $cliMedian = if ($cliVals.Count -gt 0) { Get-Median $cliVals } else { $null }
        $clientsHere = @($clientOrder | Where-Object { $c = $_; @($rows | Where-Object { $_.config -eq $cfg -and $_.scenario -eq $scn -and $_.client -eq $c }).Count -gt 0 })
        foreach ($cl in $clientsHere) {
            $all = @($measured | Where-Object { $_.config -eq $cfg -and $_.scenario -eq $scn -and $_.client -eq $cl })
            $ok = @($all | Where-Object { $_.ok -eq 'true' })
            $e = Get-Col $ok 'e2eMs'
            $o = New-SummaryRow -Config $cfg -Scenario $scn -Client $cl -Count $all.Count -Ok $ok.Count
            if ($e.Count -gt 0) {
                $o.medianE2eMs = [Math]::Round((Get-Median $e), 1)
                $o.q1Ms = [Math]::Round((Get-Quantile $e 0.25), 1)
                $o.q3Ms = [Math]::Round((Get-Quantile $e 0.75), 1)
                $o.iqrMs = [Math]::Round(($o.q3Ms - $o.q1Ms), 1)
                $o.minMs = [Math]::Round((($e | Measure-Object -Minimum).Minimum), 1)
                $o.maxMs = [Math]::Round((($e | Measure-Object -Maximum).Maximum), 1)
                foreach ($pair in @(@('medianStartMs', 'startMs'), @('medianTransferMs', 'transferMs'), @('medianMbps', 'mbps'),
                        @('medianConnections', 'connections'), @('medianRequests', 'requests'), @('medianMaxOpenConn', 'maxOpenConn'), @('medianOverfetch', 'overfetch'))) {
                    $v = Get-Col $ok $pair[1]
                    if ($v.Count -gt 0) { $o[$pair[0]] = [Math]::Round((Get-Median $v), 3) }
                }
                if ($null -ne $cliMedian -and $cliMedian -gt 0) { $o.ratioVsCli = [Math]::Round($o.medianE2eMs / $cliMedian, 3) }
            }
            foreach ($pair in @(@('sum429', 's429'), @('sum403', 's403'), @('sumRejected', 'rejected'), @('sumAborted', 'aborted'), @('sumNag', 'nagClosed'))) {
                $v = Get-Col $all $pair[1]
                if ($v.Count -gt 0) { $o[$pair[0]] = ($v | Measure-Object -Sum).Sum }
            }
            if ($cl -ne 'BoltFetchCli' -and $cliVals.Count -ge 2 -and $e.Count -ge 2) {
                $mw = Get-MannWhitney -A $cliVals -B $e
                $o.mwU = [Math]::Round($mw.U, 2)
                $o.mwP = [Math]::Round($mw.P, 4)
            }
            $summary += [pscustomobject]$o
        }
    }
}

$summaryPath = Join-Path $RunDir 'summary.csv'
if ($summary.Count -gt 0) {
    $summary | Export-Csv -LiteralPath $summaryPath -NoTypeInformation -Delimiter ',' -Encoding UTF8
} else {
    $header = [pscustomobject](New-SummaryRow) | ConvertTo-Csv -NoTypeInformation | Select-Object -First 1
    $header | Set-Content -LiteralPath $summaryPath -Encoding UTF8
}

# ------------------------------------------------------------------ summary.md
$md = New-Object System.Collections.Generic.List[string]
$md.Add('# Karsilastirmali hiz testi - ozet')
$md.Add('')
$machinePath = Join-Path $RunDir 'machine.json'
if (Test-Path -LiteralPath $machinePath) {
    try {
        $m = Get-Content -LiteralPath $machinePath -Raw -Encoding UTF8 | ConvertFrom-Json
        $md.Add(('Makine: {0}, {1} GB RAM, {2}; .NET SDK {3}; IDM {4}; MDM {5}.' -f $m.cpu.name, $m.ramGB, $m.os.caption, $m.dotnetSdk, $m.idm.idmvers, $m.mdm.cliVersion))
        $md.Add('')
    } catch { }
}
$nWarm = @($rows | Where-Object { $_.warmup -eq 'true' }).Count
$md.Add(('Tur satiri: {0} olculen + {1} isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.' -f $measured.Count, $nWarm))
$md.Add('Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.')
$md.Add('')

foreach ($cfg in $cfgOrder) {
    $title = switch ($cfg) { 'default' { 'Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)' } 'equal8' { 'Konfigurasyon (b): herkes 8 baglanti' } 'internet' { 'Gercek internet (sunucu sayaci yok; yalniz uctan uca; hat sinirina dayanir)' } default { $cfg } }
    $md.Add("## $title")
    $md.Add('')
    $scnNames = @($summary | Where-Object { $_.config -eq $cfg } | ForEach-Object { $_.scenario } | Select-Object -Unique)
    foreach ($scn in $scnNames) {
        $md.Add("### $scn")
        $md.Add('')
        $md.Add('| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |')
        $md.Add('|---|---|---|---|---|---|---|---|---|---|---|---|---|')
        foreach ($s in @($summary | Where-Object { $_.config -eq $cfg -and $_.scenario -eq $scn })) {
            $sec = { param($v) if ($null -eq $v -or [string]$v -eq '') { '-' } else { (([double]$v) / 1000.0).ToString('F2', $script:Inv) } }
            $mm = if ($null -ne $s.minMs -and [string]$s.minMs -ne '') { (& $sec $s.minMs) + '-' + (& $sec $s.maxMs) } else { '-' }
            $cnt = '{0}/{1}/{2}/{3}' -f (Format-N $s.sum429 'F0'), (Format-N $s.sum403 'F0'), (Format-N $s.sumRejected 'F0'), (Format-N $s.sumAborted 'F0')
            $md.Add(('| {0} | {1}/{2} | {3} | {4} | {5} | {6} | {7} | {8} | {9} | {10} | {11} | {12} | {13} |' -f
                    $s.client, $s.ok, $s.n, (& $sec $s.medianE2eMs), (& $sec $s.iqrMs), $mm, (Format-N $s.ratioVsCli 'F2'),
                    (Format-N $s.medianMbps 'F1'), (Format-N $s.medianStartMs 'F0'), (Format-N $s.medianConnections 'F0'),
                    (Format-N $s.medianRequests 'F0'), (Format-N $s.medianOverfetch 'F2'), $cnt, (Format-P $s.mwP)))
        }
        $idmRow = @($summary | Where-Object { $_.config -eq $cfg -and $_.scenario -eq $scn -and $_.client -eq 'IDM' })
        if ($idmRow.Count -gt 0 -and $idmRow[0].sumNag -and [double]$idmRow[0].sumNag -gt 0) { $md.Add(''); $md.Add(('IDM: bu senaryoda kapatilan deneme surumu penceresi sayisi: {0}.' -f $idmRow[0].sumNag)); $md.Add('') }
        $md.Add('')
    }
}

if (Test-Path -LiteralPath $machinePath) {
    try {
        $m2 = Get-Content -LiteralPath $machinePath -Raw -Encoding UTF8 | ConvertFrom-Json
        $sk = @()
        if ($m2.skippedClients) { $sk = @($m2.skippedClients.PSObject.Properties) }
        $nt = @($m2.notes | Where-Object { $_ })
        if ($sk.Count -gt 0 -or $nt.Count -gt 0) {
            $md.Add('## Atlananlar / notlar')
            $md.Add('')
            foreach ($p in $sk) { $md.Add(('- Atlandi: {0} - {1}' -f $p.Name, $p.Value)) }
            foreach ($n in $nt) { $md.Add('- ' + $n) }
            $md.Add('')
        }
    } catch { }
}

$fails = @($measured | Where-Object { $_.ok -ne 'true' })
if ($fails.Count -gt 0) {
    $md.Add('## Basarisiz turlar')
    $md.Add('')
    $md.Add('| konfig | senaryo | istemci | tur | neden |')
    $md.Add('|---|---|---|---|---|')
    foreach ($f in $fails) { $md.Add(('| {0} | {1} | {2} | {3} | {4} |' -f $f.config, $f.scenario, $f.client, $f.round, ([string]$f.reason -replace '\|', '/'))) }
    $md.Add('')
}
[System.IO.File]::WriteAllText((Join-Path $RunDir 'summary.md'), (($md -join "`r`n") + "`r`n"), (New-Object System.Text.UTF8Encoding($true)))
Write-Host ("summary.csv ve summary.md yazildi: {0}" -f $RunDir)
