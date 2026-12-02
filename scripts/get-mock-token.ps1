<#
.SYNOPSIS
    Obtiene un token de usuario del mock de identidad G1 para una persona ficticia, sin navegador.

.DESCRIPTION
    Recorre el mismo flujo Authorization Code + PKCE S256 que un frontend y devuelve la respuesta
    de /connect/token (access_token, id_token, expires_in, scope). No hay refresh token.

.PARAMETER Persona
    Clave de la persona. Lista completa en GET /api/v1/identity/mock/personas.

.PARAMETER ClientId
    Cliente público: g2-web, g3-web o g4-web.

.PARAMETER Scope
    Scopes. Incluye un solo scope de recurso: deportiva.api, socios.api, g4.api o identity.api.

.PARAMETER Authority
    Emisor del mock.

.PARAMETER RedirectUri
    URI de redirección registrada.

.EXAMPLE
    (./scripts/get-mock-token.ps1 -Persona coach.ana -ClientId g2-web -Scope 'openid profile deportiva.api').access_token

.EXAMPLE
    # Token del tutor para consultar su delegación en G1.
    (./scripts/get-mock-token.ps1 -Persona tutor.familiar -Scope 'openid profile identity.api').access_token
#>
param(
    [string] $Persona = 'coach.ana',
    [string] $ClientId = 'g3-web',
    [string] $Scope = 'openid profile socios.api',
    [string] $Authority = 'https://localhost:7180',
    [string] $RedirectUri = 'https://localhost:5173/auth/callback'
)

$ErrorActionPreference = 'Stop'

# Windows PowerShell 5.1 no carga System.Net.Http por defecto.
Add-Type -AssemblyName System.Net.Http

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
    scope                 = $Scope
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
