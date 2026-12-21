# Configuración de proxy inverso y cabeceras reenviadas

Esta nota documenta la adaptación de `G1.Identity.Mock` para ejecutarse detrás de un proxy inverso que termina TLS y reenvía las peticiones por HTTP. El despliegue en Azure App Service está en [`deploy/azure`](../../deploy/azure/README.md).

## Modelo de confianza

- Por defecto `ForwardedHeaders:Enabled` es `false`. El host conserva el comportamiento local y no lee cabeceras reenviadas.
- Al habilitarlo, se exige al menos una entrada en `KnownProxies` o `KnownNetworks`, salvo en el [modo App Service](#modo-app-service). Si no hay ninguna, la validación de opciones falla al arrancar; no se usa la lista implícita de loopback de ASP.NET Core ni se confía en todos los orígenes.
- Las cabeceras solo se aceptan si la conexión inmediata procede de una dirección IP o red CIDR configurada explícitamente. No se incluyen rangos de Azure en el repositorio y se rechazan las redes universales (`/0`).
- Se procesan `X-Forwarded-Proto`, `X-Forwarded-For` y, cuando `AllowedHosts` no está vacío, `X-Forwarded-Host`. `X-Forwarded-Prefix` no se procesa.
- El límite de peticiones usa `HttpContext.Connection.RemoteIpAddress` después del middleware y nunca lee la cabecera. Si `X-Forwarded-For` falta, cuenta la IP de la conexión, que es la del proxy.
- `AllowedHosts` contiene nombres de host exactos, sin esquema, puerto ni comodines. Si está vacío, `X-Forwarded-Host` se ignora.
- El middleware se registra al inicio del pipeline, antes de autenticación, CORS y OpenIddict. Las opciones de ASP.NET Core se mapean siempre desde la configuración propia para que variables como `ASPNETCORE_FORWARDEDHEADERS_ENABLED` no activen la confianza por defecto del framework.

## Modo App Service

App Service no publica la IP de su frontal, así que no se puede poner en una lista. `ForwardedHeaders:TrustAppServiceFrontEnd=true` acepta las cabeceras de cualquier conexión, con `ForwardLimit=1`: solo cuenta la última entrada de `X-Forwarded-For`, la que añade Azure. Las anteriores las puede escribir el cliente y se ignoran.

**Solo es seguro si todas las peticiones llegan por el frontal de App Service.** Si hay otra vía hasta el proceso (otro proxy delante, un contenedor expuesto o una red privada que lo alcance directamente), cualquiera podría inyectar cabeceras. En ese caso, usa `KnownProxies` o `KnownNetworks`.

El host no arranca con este modo si se cumple alguna de estas condiciones:

- No está en App Service (falta `WEBSITE_SITE_NAME`).
- Hay proxies o redes de confianza configurados, o `ForwardLimit` no es 1.
- `ASPNETCORE_FORWARDEDHEADERS_ENABLED` está activa. El framework procesaría las cabeceras una segunda vez y aceptaría la IP escrita por el cliente. La imagen de .NET de App Service para Linux la trae activada: hay que ponerla a `false` en la configuración de la aplicación, como hace la plantilla.

## Claves de configuración

| Clave | Variable de entorno equivalente | Valor por defecto | Descripción |
| --- | --- | --- | --- |
| `ForwardedHeaders:Enabled` | `ForwardedHeaders__Enabled` | `false` | Activa el procesamiento de cabeceras reenviadas. |
| `ForwardedHeaders:TrustAppServiceFrontEnd` | `ForwardedHeaders__TrustAppServiceFrontEnd` | `false` | Confía en el frontal de App Service sin lista de IP. |
| `ForwardedHeaders:KnownProxies` | `ForwardedHeaders__KnownProxies__0`, `...__1`, ... | `[]` | Direcciones IP de los proxies de confianza. |
| `ForwardedHeaders:KnownNetworks` | `ForwardedHeaders__KnownNetworks__0`, `...__1`, ... | `[]` | Redes CIDR de los proxies de confianza. |
| `ForwardedHeaders:ForwardLimit` | `ForwardedHeaders__ForwardLimit` | `1` | Saltos de proxy procesados por petición; rango `1..10`. |
| `ForwardedHeaders:AllowedHosts` | `ForwardedHeaders__AllowedHosts__0`, `...__1`, ... | `[]` | Hosts exactos permitidos en `X-Forwarded-Host`. |

Ejemplo con marcadores, sin un dominio ni rangos reales:

```text
ForwardedHeaders__Enabled=true
ForwardedHeaders__KnownProxies__0=<ip-del-proxy-de-confianza>
ForwardedHeaders__KnownNetworks__0=<cidr-de-la-red-de-confianza>
ForwardedHeaders__AllowedHosts__0=<host-publico-de-identidad>
ForwardedHeaders__ForwardLimit=1
Identity__Authority=https://<host-publico-de-identidad>
```

`Identity:Authority` mantiene la precedencia sobre `OIDC_AUTHORITY` y `Identity:Issuer`. El emisor debe ser una URL absoluta HTTPS y no depende del host de la petición.

## Efecto en Discovery y JWKS

- `issuer` procede de la configuración (`Identity:Authority`, `OIDC_AUTHORITY` o `Identity:Issuer`) y no cambia con `X-Forwarded-Proto` ni `X-Forwarded-Host`.
- Los endpoints OIDC y `jwks_uri` se construyen con el origen efectivo de la petición. Con un proxy de confianza que envíe `X-Forwarded-Proto: https` y un `X-Forwarded-Host` permitido, discovery anuncia URLs HTTPS con el host público y el puerto por defecto, sin `localhost` ni el puerto interno.
- Si el origen no es de confianza o el host reenviado no está permitido, las cabeceras se ignoran y se conserva el origen local de la petición.
- `AllowedHosts` de la raíz sigue siendo `*` en el mock local. En el despliegue, DEV1 debe restringir el host de entrada en el proxy o en la configuración del host, además de configurar estas claves.

## Validación local

Las pruebas `ForwardedHeadersTests` cubren valores por defecto, validación fail-fast, confianza por IP y por red CIDR, rechazo de orígenes no confiables, hosts no permitidos, `ForwardLimit`, el modo App Service, la IP falsificada en `X-Forwarded-For`, el limitador por IP, discovery/JWKS con origen HTTPS externo simulado y la neutralización de la variable del framework. El resto de la suite de contrato, integración y OIDC se ejecuta como regresión.
