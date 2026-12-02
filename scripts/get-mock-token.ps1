<#
.SYNOPSIS
    Obtiene un access token del mock de identidad G1 para una persona ficticia, sin navegador.

.DESCRIPTION
    Recorre el mismo flujo Authorization Code + PKCE S256 que una aplicación real y devuelve
    la respuesta de /connect/token (access_token, id_token, refresh_token, expires_in, scope).

.PARAMETER Persona
    Clave de la persona. Lista completa en GET /api/v1/identity/mock/personas.

.PARAMETER Authority
    Emisor del mock.

.PARAMETER ClientId
    Cliente público registrado en el mock.

.PARAMETER RedirectUri
    URI de redirección registrada para el cliente.

.EXAMPLE
    ./scripts/get-mock-token.ps1 -Persona admin.club | Select-Object -ExpandProperty access_token
#>
param(
    [string] $Persona = 'coach.ana',
    [string] $Authority = 'https://localhost:7180',
    [string] $ClientId = 'cli_mock_spa',
    [string] $RedirectUri = 'http://localhost:5173/callback'
)

$ErrorActionPreference = 'Stop'

function ConvertTo-Base64Url([byte[]] $Bytes) {
    [Convert]::ToBase64String($Bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}

function New-RandomBase64Url([int] $Length) {
    $bytes = New-Object byte[] $Length
    [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    ConvertTo-Base64Url $bytes
}

$verifier = New-RandomBase64Url 32
$challenge = ConvertTo-Base64Url ([System.Security.Cryptography.SHA256]::Create().ComputeHash([System.Text.Encoding]::ASCII.GetBytes($verifier)))

$query = @{
    response_type         = 'code'
    client_id             = $ClientId
    redirect_uri          = $RedirectUri
    scope                 = 'openid profile email offline_access identity.api'
    state                 = New-RandomBase64Url 12
    nonce                 = New-RandomBase64Url 12
    code_challenge        = $challenge
    code_challenge_method = 'S256'
    mock_persona          = $Persona
}
$queryString = ($query.GetEnumerator() | ForEach-Object { '{0}={1}' -f $_.Key, [Uri]::EscapeDataString($_.Value) }) -join '&'

$handler = New-Object System.Net.Http.HttpClientHandler
$handler.AllowAutoRedirect = $false
$client = New-Object System.Net.Http.HttpClient($handler)
try {
    $response = $client.GetAsync("$Authority/connect/authorize?$queryString").GetAwaiter().GetResult()
    $location = $response.Headers.Location
    if ($null -eq $location -or $location.Query -notmatch '[?&]code=([^&]+)') {
        throw "No se ha obtenido código de autorización. Redirección: $location"
    }
    $code = [Uri]::UnescapeDataString($Matches[1])
}
finally {
    $client.Dispose()
}

Invoke-RestMethod -Method Post -Uri "$Authority/connect/token" -ContentType 'application/x-www-form-urlencoded' -Body @{
    grant_type    = 'authorization_code'
    client_id     = $ClientId
    code          = $code
    redirect_uri  = $RedirectUri
    code_verifier = $verifier
}
