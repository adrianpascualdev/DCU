<#
.SYNOPSIS
    Obtiene un token de servicio del mock de identidad G1 (Client Credentials).

.DESCRIPTION
    Pide un access token para g3-service o g4-service con un solo scope de recurso, que determina
    la audiencia. El secreto se lee de la variable de entorno G1_CLIENT_SECRET; si no existe, se usa
    el valor de prueba del mock en desarrollo. Nunca uses este secreto fuera del mock.

.PARAMETER ClientId
    g3-service o g4-service.

.PARAMETER Scope
    identity.api, deportiva.api o socios.api (según los permitidos al cliente).

.PARAMETER Authority
    Emisor del mock.

.EXAMPLE
    (./scripts/get-service-token.ps1 -ClientId g3-service -Scope identity.api).access_token

.EXAMPLE
    (./scripts/get-service-token.ps1 -ClientId g4-service -Scope socios.api).access_token
#>
param(
    [string] $ClientId = 'g4-service',
    [string] $Scope = 'identity.api',
    [string] $Authority = 'https://localhost:7180'
)

$ErrorActionPreference = 'Stop'

$secret = $env:G1_CLIENT_SECRET
if ([string]::IsNullOrEmpty($secret)) {
    $secret = "mock-solo-desarrollo-$ClientId"
}

$basic = [Convert]::ToBase64String([System.Text.Encoding]::UTF8.GetBytes("$($ClientId):$secret"))
Invoke-RestMethod -Method Post -Uri "$Authority/connect/token" -ContentType 'application/x-www-form-urlencoded' `
    -Headers @{ Authorization = "Basic $basic" } `
    -Body @{ grant_type = 'client_credentials'; scope = $Scope }
