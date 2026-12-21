# Despliegue de G1 en Azure (entorno de integración)

Publica G1 con personas ficticias para que G2, G3 y G4 prueben juntos contra el mismo servidor. No es un entorno de producción: no hay registro ni datos reales.

## Qué se crea

Un App Service Linux con .NET 10 y **una sola instancia**, porque las sesiones y los datos viven en memoria.

| Plan | Coste | Comportamiento |
| --- | --- | --- |
| `F1` (por defecto) | Gratis | CPU diaria limitada; se apaga sin uso y se pierden las sesiones. |
| `B1` | De pago | Siempre encendido. |

## Desplegar

1. Instala Azure CLI y ejecuta `az login`. Hacen falta también el SDK de .NET, Node.js y Git Bash.
2. Desde Git Bash:

   ```bash
   deploy/azure/desplegar.sh g1-identidad-rugby F1
   ```

El entorno actual está en Austria con B1, porque no había capacidad en España:

   ```bash
   GRUPO=rg-g1-identidad-rugby-eu deploy/azure/desplegar.sh g1-identidad-rugby B1 austriaeast
   ```

El script muestra la suscripción y pide confirmación antes de crear nada. Después publica y ejecuta `comprobar.sh`. Con `SOLO_PREPARAR=1` genera el paquete sin tocar Azure.

Los secretos se generan una vez en `~/.g1-azure/<nombre>.env`, fuera del repositorio, y se reutilizan en los siguientes despliegues. Si se pierden y se generan otros, cambian las claves de firma y los secretos de servicio.

## Qué pasar a cada grupo

| Grupo | Datos |
| --- | --- |
| Todos | Authority `https://<nombre>.azurewebsites.net` y, por privado, la contraseña de pruebas. |
| G2 | `g2-web`, scope `openid profile deportiva.api`, audiencia `deportiva-api`. |
| G3 | `g3-web`, scope `openid profile socios.api`, audiencia `socios-api`; por privado, el secreto de `g3-service`. |
| G4 | `g4-web`, scope `openid profile g4.api`, audiencia `g4-api`; la aplicación conjunta pide además, en tokens separados, `deportiva.api` y `socios.api`; por privado, el secreto de `g4-service`. |

- El `issuer` de discovery y de los tokens termina en `/`. Validad el valor de discovery, no una copia escrita a mano.
- Los frontends siguen en `https://localhost:5173`. Para registrar además una web publicada, añádela a `AdditionalRedirectUris`, `AdditionalPostLogoutRedirectUris` y `Cors:AllowedOrigins` en `clientes.json` y vuelve a desplegar. Las de G2 (web y administración), G3, G4 y la aplicación conjunta de G4 ya están.
- El navegador pide la contraseña de pruebas al elegir persona. El usuario puede ser cualquiera.

## Qué resuelve de la auditoría de Azure

| Punto | Solución |
| --- | --- |
| Proxy HTTPS e IP del cliente | `ForwardedHeaders:TrustAppServiceFrontEnd` ([modelo de confianza](../../docs/g1/configuracion-proxy-inverso.md)): discovery y las cookies usan la URL pública, y el limitador, la IP real. |
| Claves efímeras | `Identity:Deployment:SigningKey` y `EncryptionKey`. |
| Data Protection | `Identity:Deployment:DataProtectionDirectory`, en el almacenamiento persistente. |
| Clientes y CORS | `clientes.json` de esta carpeta. |
| Restricción de acceso | `Identity:Deployment:TestAccessPassword` protege el selector y los endpoints del mock. |
| Límite de peticiones | Por IP y configurable en `Identity:RateLimits`; aquí, 120 por minuto. |

Sin estos ajustes el host usa claves efímeras y los límites de siempre, ahora contados por IP.

## Comprobado en Azure (21 de diciembre de 2026)

- Login completo de `g3-web`, y mismas claves de firma tras reiniciar.
- 135 peticiones con una IP inventada distinta en cada `X-Forwarded-For`: el limitador las cuenta como un solo cliente y responde 429 al superar 120.
- Mientras ese cliente está limitado, otro con distinta IP recibe 200.
- HTTP redirige a HTTPS.

Que no haya otra vía de acceso se ha comprobado revisando la configuración. No es una auditoría de intrusión.

## Pendiente

- Pipeline de GitHub Actions: necesita permisos de administración del repositorio y una identidad federada en Azure.
- Las claves de Data Protection se guardan sin cifrar en el almacenamiento de la aplicación.
