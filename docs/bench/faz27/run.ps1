param([switch]$Tls)
$ErrorActionPreference = 'Stop'
$artifacts = Join-Path $PSScriptRoot 'artifacts'
$setup = Join-Path $artifacts 'setup'
$build = Join-Path $artifacts $(if ($Tls) { 'build-tls' } else { 'build-h2c' })
$project = Join-Path $PSScriptRoot 'Faz27.csproj'
New-Item -ItemType Directory -Force -Path $setup | Out-Null

# H2C bypasses Windows Schannel in restricted sessions. TLS uses the original files.
$mockPath = Join-Path $PSScriptRoot '../../../tests/BoltFetch.Tests/TestServer/MockDownloadServer.cs'
$mock = Get-Content -Raw -Encoding UTF8 -LiteralPath $mockPath
$h2c = (-not $Tls).ToString().ToLowerInvariant()
if (-not $Tls) {
    $mock = $mock.Replace('var certificate = CreateSelfSignedCertificate();', '')
    $mock = $mock.Replace('listen.Protocols = HttpProtocols.Http1AndHttp2; // TLS + ALPN', 'listen.Protocols = HttpProtocols.Http2;')
    $mock = $mock.Replace('listen.UseHttps(certificate);', '')
    if (-not $mock.Contains('listen.Protocols = HttpProtocols.Http2;') -or $mock.Contains('listen.UseHttps(certificate);')) {
        throw 'Mock transport setup changed. Review the generated copy.'
    }

    $factoryPath = Join-Path $PSScriptRoot '../../../src/BoltFetch.Core/Engine/ConnectionFactory.cs'
    $factory = Get-Content -Raw -Encoding UTF8 -LiteralPath $factoryPath
    $pattern = '(?s)(case HttpVersionPreference\.Http2:\s*message\.Version = HttpVersion\.Version20;\s*)message\.VersionPolicy = HttpVersionPolicy\.RequestVersionOrLower;'
    $replacement = '$1message.VersionPolicy = message.RequestUri is { IsLoopback: true, Scheme: "http" } ? HttpVersionPolicy.RequestVersionExact : HttpVersionPolicy.RequestVersionOrLower;'
    $h2cFactory = $factory -replace $pattern, $replacement
    if ($h2cFactory -eq $factory) { throw 'HTTP/2 version policy changed. Review the generated copy.' }
    Set-Content -Encoding UTF8 -LiteralPath (Join-Path $setup 'ConnectionFactory.cs') -Value $h2cFactory
}
Set-Content -Encoding UTF8 -LiteralPath (Join-Path $setup 'MockDownloadServer.cs') -Value $mock

$previousAppData = $env:APPDATA
try {
    $env:APPDATA = Join-Path $artifacts 'appdata'
    dotnet restore $project --configfile (Join-Path $PSScriptRoot 'NuGet.Config') --artifacts-path $build -p:IsAotCompatible=false -p:UseAppHost=false
    if ($LASTEXITCODE -ne 0) { throw 'Restore failed' }
    $targets = Join-Path $PSScriptRoot 'BenchTransport.targets'
    $runArguments = @()
    if ($Tls) { $runArguments += '--tls' }
    dotnet run --no-restore --project $project --artifacts-path $build -c Release -p:IsAotCompatible=false -p:UseAppHost=false "-p:CustomAfterMicrosoftCommonTargets=$targets" "-p:Faz27H2c=$h2c" -- $artifacts @runArguments
    if ($LASTEXITCODE -ne 0) { throw 'Benchmark failed' }
} finally {
    $env:APPDATA = $previousAppData
}
