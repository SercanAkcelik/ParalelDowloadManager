# Istatistik yardimcilari (kutuphanesiz). Windows PowerShell 5.1.

function Get-Median {
    param([double[]]$Values)
    $v = @($Values | Sort-Object)
    $n = $v.Count
    if ($n -eq 0) { return [double]::NaN }
    if ($n % 2 -eq 1) { return [double]$v[($n - 1) / 2] }
    return ([double]$v[$n / 2 - 1] + [double]$v[$n / 2]) / 2.0
}

function Get-Quantile {
    # Dogrusal aradegerleme (R tipi 7).
    param([double[]]$Values, [double]$P)
    $v = @($Values | Sort-Object)
    $n = $v.Count
    if ($n -eq 0) { return [double]::NaN }
    if ($n -eq 1) { return [double]$v[0] }
    $h = ($n - 1) * $P
    $lo = [Math]::Floor($h)
    $hi = [Math]::Ceiling($h)
    return [double]$v[$lo] + ($h - $lo) * ([double]$v[$hi] - [double]$v[$lo])
}

function Get-Iqr {
    param([double[]]$Values)
    if (@($Values).Count -lt 2) { return [double]::NaN }
    return (Get-Quantile -Values $Values -P 0.75) - (Get-Quantile -Values $Values -P 0.25)
}

function Get-Erfc {
    # Numerical Recipes erfcc (bagil hata < 1.2e-7).
    param([double]$X)
    $z = [Math]::Abs($X)
    $t = 1.0 / (1.0 + 0.5 * $z)
    $r = $t * [Math]::Exp(-$z * $z - 1.26551223 + $t * (1.00002368 + $t * (0.37409196 + $t * (0.09678418 +
        $t * (-0.18628806 + $t * (0.27886807 + $t * (-1.13520398 + $t * (1.48851587 +
        $t * (-0.82215223 + $t * 0.17087277)))))))))
    if ($X -ge 0) { return $r } else { return 2.0 - $r }
}

function Get-MannWhitney {
    # Iki yonlu Mann-Whitney U, normal yaklasim (baglanti duzeltmesi + 0.5 sureklilik). U = A icin.
    # n < 2 ise p = NaN. Kucuk orneklemde yaklasim kabadir (tam dagilim kullanilmaz).
    param([double[]]$A, [double[]]$B)
    $a = @($A); $b = @($B)
    $n1 = $a.Count; $n2 = $b.Count
    $res = [pscustomobject]@{ U = [double]::NaN; Z = [double]::NaN; P = [double]::NaN; N1 = $n1; N2 = $n2 }
    if ($n1 -lt 2 -or $n2 -lt 2) { return $res }
    $all = New-Object System.Collections.ArrayList
    foreach ($x in $a) { [void]$all.Add(@([double]$x, 0)) }
    foreach ($x in $b) { [void]$all.Add(@([double]$x, 1)) }
    $sorted = @($all | Sort-Object { $_[0] })
    $n = $sorted.Count
    $ranks = New-Object 'double[]' $n
    $tieTerm = 0.0
    $i = 0
    while ($i -lt $n) {
        $j = $i
        while ($j + 1 -lt $n -and $sorted[$j + 1][0] -eq $sorted[$i][0]) { $j++ }
        $avg = ($i + $j) / 2.0 + 1.0
        for ($k = $i; $k -le $j; $k++) { $ranks[$k] = $avg }
        $t = $j - $i + 1
        $tieTerm += ([Math]::Pow($t, 3) - $t)
        $i = $j + 1
    }
    $r1 = 0.0
    for ($k = 0; $k -lt $n; $k++) { if ($sorted[$k][1] -eq 0) { $r1 += $ranks[$k] } }
    $u1 = $r1 - $n1 * ($n1 + 1) / 2.0
    $mu = $n1 * $n2 / 2.0
    $sigma2 = ($n1 * $n2 / 12.0) * (($n + 1) - $tieTerm / ($n * ($n - 1)))
    $res.U = $u1
    if ($sigma2 -le 0) { $res.Z = 0.0; $res.P = 1.0; return $res }
    $diff = $u1 - $mu
    $cc = 0.0
    if ($diff -gt 0) { $cc = -0.5 } elseif ($diff -lt 0) { $cc = 0.5 }
    $z = ($diff + $cc) / [Math]::Sqrt($sigma2)
    $p = Get-Erfc -X ([Math]::Abs($z) / [Math]::Sqrt(2.0))   # 2*(1-Phi(|z|)) = erfc(|z|/sqrt2)
    if ($p -gt 1.0) { $p = 1.0 }
    $res.Z = $z
    $res.P = $p
    return $res
}
