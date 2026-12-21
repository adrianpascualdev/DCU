// Entorno de integración de G1: una sola instancia, porque las sesiones y los datos ficticios viven en memoria.
targetScope = 'resourceGroup'

@description('Nombre único de la aplicación; forma la URL https://<nombre>.azurewebsites.net.')
@minLength(3)
@maxLength(60)
param appName string

param location string = resourceGroup().location

@description('F1 es gratis, pero limita la CPU diaria y se apaga sin uso. B1 tiene coste y está siempre encendido.')
@allowed(['F1', 'B1'])
param sku string = 'F1'

@secure()
param signingKey string

@secure()
param encryptionKey string

@secure()
param testAccessPassword string

@secure()
param g3ServiceSecret string

@secure()
param g4ServiceSecret string

resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: '${appName}-plan'
  location: location
  kind: 'linux'
  sku: {
    name: sku
    capacity: 1
  }
  properties: {
    reserved: true
  }
}

resource app 'Microsoft.Web/sites@2023-12-01' = {
  name: appName
  location: location
  kind: 'app,linux'
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    clientAffinityEnabled: false
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      alwaysOn: sku != 'F1'
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
      http20Enabled: true
    }
  }
}

resource settings 'Microsoft.Web/sites/config@2023-12-01' = {
  parent: app
  name: 'appsettings'
  properties: {
    // Testing publica el selector y las personas ficticias, sin páginas de error de desarrollo.
    ASPNETCORE_ENVIRONMENT: 'Testing'
    // Azure termina el HTTPS y su frontal es la única entrada.
    // La imagen de .NET de App Service activa esta variable por defecto: hay que desactivarla de forma explícita,
    // porque procesaría las cabeceras dos veces y el host no arranca con ella.
    ASPNETCORE_FORWARDEDHEADERS_ENABLED: 'false'
    ForwardedHeaders__Enabled: 'true'
    ForwardedHeaders__TrustAppServiceFrontEnd: 'true'
    SCM_DO_BUILD_DURING_DEPLOYMENT: 'false'
    Identity__Authority: 'https://${app.properties.defaultHostName}'
    Identity__Deployment__SigningKey: signingKey
    Identity__Deployment__EncryptionKey: encryptionKey
    Identity__Deployment__DataProtectionDirectory: '/home/g1/data-protection'
    Identity__Deployment__TestAccessPassword: testAccessPassword
    // Los índices siguen el orden de ServiceClients en clientes.json.
    Identity__IntegrationClients__ServiceClients__0__ClientSecret: g3ServiceSecret
    Identity__IntegrationClients__ServiceClients__1__ClientSecret: g4ServiceSecret
  }
}

output authority string = 'https://${app.properties.defaultHostName}'
