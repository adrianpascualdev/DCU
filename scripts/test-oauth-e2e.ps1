param(
    [ValidateSet('chromium', 'firefox')]
    [string]$Browser = 'chromium'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$mock = Join-Path $root 'src/G1.Identity.Mock'
$tests = Join-Path $root 'tests/G1.Identity.E2E/bin/Release/net10.0/G1.Identity.E2E.dll'
$callback = Join-Path $root 'tests/G1.Identity.E2E.Callback'
$callbackProject = Join-Path $callback 'G1.Identity.E2E.Callback.csproj'
$dotnet = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$curl = (Get-Command curl -CommandType Application | Select-Object -First 1).Source
$origin = 'https://localhost:7180'
$nullDevice = if ([Environment]::OSVersion.Platform -eq 'Win32NT') { 'NUL' } else { '/dev/null' }

if (!(Test-Path $tests) -or !(Test-Path (Join-Path $mock 'wwwroot/selector/index.html'))) {
    throw 'Compila primero el selector y la solución en Release (consulta quickstart §10).'
}

$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:DOTNET_ENVIRONMENT = 'Development'
$env:ASPNETCORE_URLS = $origin
$env:Identity__Issuer = $origin
$env:Logging__LogLevel__Default = 'Warning'
Set-Item 'Env:Logging__LogLevel__Microsoft.AspNetCore' 'Warning'
$env:Logging__LogLevel__OpenIddict = 'Warning'
$env:G1_RUN_SELECTOR_E2E = '1'
$env:G1_PLAYWRIGHT_BROWSER = $Browser
$env:G1_OIDC_ORIGIN = $origin
$env:G1_ME_ORIGIN = $origin

foreach ($port in 3000, 7180) {
    $connection = [Net.Sockets.TcpClient]::new()
    try {
        $connection.Connect('localhost', $port)
    } catch [Net.Sockets.SocketException] {
        continue
    } finally {
        $connection.Dispose()
    }
    throw "El puerto local $port ya está ocupado."
}

& $dotnet dev-certs https
if ($LASTEXITCODE) { throw 'No se pudo preparar el certificado HTTPS de desarrollo.' }
& $dotnet build $callbackProject --configuration Release
if ($LASTEXITCODE) { throw 'No se pudo compilar el callback de pruebas.' }

function Wait-ForEndpoint($process, $url) {
    $deadline = [DateTime]::UtcNow.AddSeconds(35)
    while (!$process.HasExited -and [DateTime]::UtcNow -lt $deadline) {
        $status = & $curl --insecure --silent --max-time 2 --output $nullDevice --write-out '%{http_code}' $url
        if ($LASTEXITCODE -eq 0 -and $status -eq '200') { return }
        Start-Sleep -Milliseconds 250
    }
    throw "No arrancó el servicio local en $url."
}

function Stop-TestHost($process) {
    if (!$process.HasExited) {
        Stop-Process -Id $process.Id -ErrorAction SilentlyContinue
        $process.WaitForExit()
    }
    $process.Dispose()
}

$scenarios = @(
    @{ Name = 'PKCE'; Filter = @('-method', '*HostedSelectorContinuesAuthorizationWithS256WithoutBrowserTokenStorage') },
    @{ Name = 'Refresh'; Filter = @('-method', '*RefreshRotationRejectsPreviousToken') },
    @{ Name = 'Revocación'; Filter = @('-method', '*RevocationRejectsActiveRefreshToken') },
    @{ Name = 'Logout con retorno'; Filter = @('-preEnumerateTheories', '-displayName', '*LogoutClearsSessionAndRejectsRefreshToken(redirectAfterLogout: True)') },
    @{ Name = 'Logout sin retorno'; Filter = @('-preEnumerateTheories', '-displayName', '*LogoutClearsSessionAndRejectsRefreshToken(redirectAfterLogout: False)') },
    @{ Name = '/me'; Filter = @('-method', '*HostedSelectorAccessTokenReadsCurrentIdentityAndRejectsRevokedSession') }
)

$callbackDll = Join-Path $callback 'bin/Release/net10.0/G1.Identity.E2E.Callback.dll'
$mockDll = Join-Path $mock 'bin/Release/net10.0/G1.Identity.Mock.dll'
$callbackProcess = Start-Process $dotnet -ArgumentList "`"$callbackDll`"" -WorkingDirectory $callback -NoNewWindow -PassThru
try {
    Wait-ForEndpoint $callbackProcess 'https://localhost:3000/'
    foreach ($scenario in $scenarios) {
        # El mock limita las solicitudes OAuth por host; cada caso necesita un almacén y cuotas nuevos.
        $provider = Start-Process $dotnet -ArgumentList "`"$mockDll`"" -WorkingDirectory $mock -NoNewWindow -PassThru
        $report = [IO.Path]::GetTempFileName()
        try {
            Wait-ForEndpoint $provider "$origin/openapi/v1.json"
            $filter = $scenario.Filter
            Write-Host "OAuth $Browser — $($scenario.Name)"
            $output = & $dotnet $tests @filter -result-xml $report
            $exitCode = $LASTEXITCODE
            $output | Where-Object { $_ -match '^\s*G1\.Identity\.E2E\s+Total:' }
            if ($exitCode) {
                # Sin el detalle, en CI solo se vería el código de salida.
                $start = [Math]::Max(0, [Array]::FindIndex([string[]]$output, [Predicate[string]] { $args[0] -match '\[FAIL\]' }))
                $detail = ($output | Select-Object -Skip $start -First 25) -join "`n"
                Write-Host $detail
                if ($env:GITHUB_ACTIONS) {
                    Write-Host "::error title=OAuth $Browser - $($scenario.Name)::$($detail.Replace('%', '%25').Replace("`r", '').Replace("`n", '%0A'))"
                }
            }
            if ($exitCode) { throw "Falló el escenario $($scenario.Name) (código $exitCode)." }
            [xml]$result = Get-Content $report -Raw
            $assembly = $result.assemblies.assembly
            if ([int]$assembly.total -ne 1 -or [int]$assembly.passed -ne 1) {
                throw "El escenario $($scenario.Name) no registró exactamente una prueba aprobada."
            }
        } finally {
            Stop-TestHost $provider
            Remove-Item -LiteralPath $report
        }
    }
} finally {
    Stop-TestHost $callbackProcess
}

if ($env:GITHUB_STEP_SUMMARY) {
    "OAuth ($Browser): $($scenarios.Count) correctas, 0 fallidas, 0 omitidas." |
        Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Encoding utf8
}
