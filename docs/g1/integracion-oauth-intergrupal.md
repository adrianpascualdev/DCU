# Guía de integración OAuth/OIDC intergrupal

- **Fecha**: 2026-12-03
- **Ámbito**: emisión de tokens OAuth 2.0/OpenID Connect de G1 para `g2-web`, `g3-web`, `g4-web`, `g3-service` y `g4-service`
- **Fuente de verdad**: acuerdos intergrupales [G1](../../../Contratos%20intergrupales/G1.md), [G2](../../../Contratos%20intergrupales/G2.md), [G3](../../../Contratos%20intergrupales/G3.md) y [G4](../../../Contratos%20intergrupales/G4.md), versión 1.1
- **Estado**: guía de integración contra el mock de G1; no sustituye a los contratos ni implementa endpoints de negocio de otros módulos

Esta guía describe cómo obtener y validar tokens para la integración intergrupal. La emisión está implementada en el host de G1 con OpenIddict. La verificación de identidad, la delegación y la consulta de contactos son endpoints de negocio de G1 que se implementan fuera de este alcance; los consumidores no deben simular sus respuestas.

## Discovery y endpoints

Los clientes leen la autoridad de configuración (`Identity:Authority` u `OIDC_AUTHORITY`). No deben fijar hosts, claves ni endpoints en el código.

El documento discovery del entorno publica, como mínimo:

| Elemento | Ruta local del mock |
| --- | --- |
| Discovery | `https://localhost:7180/.well-known/openid-configuration` |
| Autorización | `/connect/authorize` |
| Token | `/connect/token` |
| UserInfo | `/connect/userinfo` |
| Logout | `/connect/logout` |
| JWKS | `/.well-known/jwks.json` |

El issuer local es `https://localhost:7180`. En producción, el propietario del despliegue proporciona el issuer, los dominios y el JWKS reales. El discovery debe ser la fuente de los valores usados por los clientes.

## Clientes de navegador

Los clientes de navegador son públicos, no tienen secreto y usan Authorization Code + PKCE S256. Las URI son exactas: no se admiten comodines ni fragmentos. Los tres frontends de desarrollo usan el mismo origen y las mismas rutas.

| Cliente | Scopes OIDC | Scopes de API permitidos | Audiencia por token |
| --- | --- | --- | --- |
| `g2-web` | `openid profile` | `deportiva.api` | `deportiva-api` |
| `g3-web` | `openid profile` | `socios.api`, `identity.api` | `socios-api` o `identity-api` |
| `g4-web` | `openid profile` | `g4.api`, `identity.api`, `deportiva.api`, `socios.api` | `g4-api`, `identity-api`, `deportiva-api` o `socios-api` |

Reglas de los clientes web:

- `token_endpoint_auth_method=none`; el canje del código no incluye `client_secret`.
- Callback exacto: `https://localhost:5173/auth/callback`.
- Retorno post-logout exacto: `https://localhost:5173/auth/logout-callback`.
- `offline_access` y refresh tokens están deshabilitados en esta versión.
- `email` no se solicita inicialmente; solo se habilitará si una función concreta lo necesita y el acuerdo se actualiza.
- Cada petición de autorización debe incluir exactamente un scope de API permitido. No se pueden pedir `socios.api` y `identity.api` en el mismo token.
- Un cliente que necesita APIs distintas solicita autorizaciones separadas y obtiene un token por API.
- `g2-web` no puede solicitar `identity.api`; mantiene exclusivamente `openid profile deportiva.api` mientras D-019 siga pendiente (decisión DEV2, 2026-12-20).

## Clientes de servicio

Los clientes de servicio son confidenciales y usan Client Credentials únicamente desde el backend. El secreto se guarda en el gestor de secretos del entorno y nunca se envía al navegador. Cada petición incluye exactamente un scope de API.

| Cliente | Scope solicitado | Audiencia | Permisos en `permissions` |
| --- | --- | --- | --- |
| `g3-service` | `identity.api` | `identity-api` | `identity.users.verify` |
| `g4-service` | `deportiva.api` | `deportiva-api` | `deportiva.scope.read`, `deportiva.integration.read` |
| `g4-service` | `socios.api` | `socios-api` | `socios.quota.status.read`, `socios.events.read`, `socios.recipients.resolve` |
| `g4-service` | `identity.api` | `identity-api` | `identity.contacts.read` |

Un cliente de servicio obtiene un token independiente por API. No puede combinar varios scopes de API, solicitar scopes OIDC ni usar el token para otra audiencia. Los permisos de servicio no se conceden a los clientes web.

## Configuración por entorno

Los clientes se declaran en `Identity:IntegrationClients`. La configuración de `appsettings.Development.json` contiene los clientes web y los clientes de servicio sin secretos. Los clientes de servicio solo se registran cuando reciben un `ClientSecret` por configuración externa.

```json
{
  "Identity": {
    "IntegrationClients": {
      "WebClients": [
        {
          "ClientId": "g3-web",
          "RedirectUri": "https://localhost:5173/auth/callback",
          "PostLogoutRedirectUri": "https://localhost:5173/auth/logout-callback",
          "Scopes": ["socios.api", "identity.api"]
        }
      ],
      "ServiceClients": [
        {
          "ClientId": "g3-service",
          "Scopes": ["identity.api"]
        }
      ]
    }
  }
}
```

El `ClientSecret` no se incluye en el repositorio. En PowerShell, para el entorno local, se puede aportar mediante variables de entorno:

```powershell
$env:Identity__IntegrationClients__ServiceClients__0__ClientSecret = "<secreto-g3-service>"
$env:Identity__IntegrationClients__ServiceClients__1__ClientSecret = "<secreto-g4-service>"
```

Los índices corresponden al orden de `ServiceClients` en la configuración cargada. Si se reordena la lista, hay que ajustar las variables. Los secretos de las pruebas son valores de test y no deben reutilizarse.

Reglas de configuración:

- Los identificadores de cliente deben ser únicos y pertenecer a la matriz acordada.
- Los scopes deben ser únicos, explícitos y estar permitidos para ese cliente.
- Las URI de retorno deben ser HTTPS, absolutas, exactas y sin comodines; las URI de loopback solo se aceptan en Development y Testing.
- Los clientes de servicio necesitan un secreto para registrarse. La rotación se hace actualizando el secreto configurado; el secreto anterior deja de ser válido.
- Los orígenes CORS se configuran por entorno y deben coincidir exactamente con los orígenes HTTPS de los frontends. No se usa `*`.

La configuración de pruebas se carga desde `integrationclients.testing.json`; no se usa `appsettings.Testing.json` porque el patrón `appsettings.*.json` está ignorado por Git.

## Authorization Code + PKCE

Ejemplo de petición de autorización para `g3-web` y la API de socios:

```text
GET /connect/authorize
  ?response_type=code
  &client_id=g3-web
  &redirect_uri=https%3A%2F%2Flocalhost%3A5173%2Fauth%2Fcallback
  &scope=openid%20profile%20socios.api
  &state=<estado-opaco>
  &nonce=<nonce-opaco>
  &code_challenge=<challenge-S256>
  &code_challenge_method=S256
```

El navegador completa la autenticación y vuelve al callback con `code` y `state`. El backend o el cliente público canjea el código:

```http
POST /connect/token
Content-Type: application/x-www-form-urlencoded

grant_type=authorization_code
&client_id=g3-web
&code=<codigo>
&redirect_uri=https%3A%2F%2Flocalhost%3A5173%2Fauth%2Fcallback
&code_verifier=<verificador-PKCE>
```

No se envía `client_secret`. Una respuesta correcta contiene `access_token`, `id_token`, `token_type=Bearer`, `expires_in` y `scope`; no contiene `refresh_token` para estos clientes.

Para llamar a `identity-api`, `g3-web` solicita una autorización con `scope=openid profile identity.api`. No reutiliza el token de `socios-api`. `g4-web` aplica la misma regla con `g4.api`, `identity.api`, `deportiva.api` y `socios.api`.

### Aplicación conjunta de G4

La aplicación conjunta usa `g4-web` con su propia URL publicada, sin sustituir las ya registradas:

- Se pide una autorización por API; `prompt=login` solo en la primera, o se mostrará el selector cada vez.
- El access token dura cinco minutos y no hay refresh token ni renovación en iframe: se vuelve a autorizar por redirección.
- El token identifica a la persona (`sub`, `roles`), con `client_id=g4-web` y sin `permissions`. G2 y G3 validan la audiencia, deciden qué puede leer o modificar y añaden el origen a su CORS.
- Se reutiliza `g4-web` porque el acuerdo fija cinco clientes y otro obligaría a G4 a aceptar un `client_id` nuevo. Para revertirlo basta con retirar los dos scopes y las URI añadidas.

## Client Credentials

Ejemplo para `g4-service` y la API de socios:

```http
POST /connect/token
Content-Type: application/x-www-form-urlencoded

grant_type=client_credentials
&client_id=g4-service
&client_secret=<secreto-g4-service>
&scope=socios.api
```

La respuesta contiene un `access_token` con audiencia `socios-api` y los permisos de socios de la matriz. No contiene `id_token`, `refresh_token` ni `sid`. Para consultar G1, se solicita otro token con `scope=identity.api`; para G2, otro con `scope=deportiva.api`.

Un intento de combinar APIs, usar un scope no autorizado, autenticar un cliente web o presentar un secreto incorrecto debe rechazarse sin emitir token.

## Claims y validación

Los access tokens son JWT firmados con RS256. Los consumidores validan, como mínimo:

- firma con el JWKS publicado y algoritmo permitido;
- `iss` exacto del entorno;
- `aud` exacta de la API que recibe la petición;
- `exp` y `nbf` con tolerancia de reloj acotada;
- `scope` y `permissions` requeridos por la operación;
- una sola audiencia de API por token.

Un token para `identity-api` no autoriza `socios-api`, `deportiva-api` ni `g4-api`. Un ID token no se acepta como bearer de API.

Claims relevantes:

| Claim | Uso |
| --- | --- |
| `sub` | `userId` opaco y estable en tokens de persona; `client_id` en tokens de servicio |
| `aud` | Audiencia exacta de la API |
| `scope` | Scope OAuth de la API solicitada |
| `client_id` | Cliente que solicita o recibe el token |
| `permissions` | Permisos emitidos por G1; en servicio, solo los de la audiencia |
| `roles` | Lista JSON con los roles de la persona, también con uno solo; `[]` si no tiene. El access token conserva además `role` (texto con un rol, lista con varios) por compatibilidad: no lo uses en código nuevo |
| `sid` | Sesión de la persona; no aparece en tokens de servicio |
| `jti` | Identificador del token |
| `nonce` | Solo en el ID token, cuando se solicitó |

Los tokens de servicio llevan `sub=client_id`, no representan a una persona y no incluyen `sid`, roles personales, `id_token` ni refresh token. Los tokens web no incluyen permisos de cuentas de servicio.

## Errores y diagnóstico

Los errores del endpoint de token son errores OAuth estándar. Los casos esperados son:

| Situación | Respuesta esperada |
| --- | --- |
| Cliente web sin ningún scope de API | `invalid_scope` |
| Varias APIs en una petición | `invalid_request` |
| Scope de API no permitido | `invalid_scope` o `invalid_request`, sin token |
| `offline_access` en cliente web | `invalid_scope`, sin refresh token |
| Cliente web usando Client Credentials | `unauthorized_client` |
| Secreto incorrecto o cliente desconocido | `invalid_client` |
| Código o verificador PKCE inválido | `invalid_grant` |

Los errores de autorización pueden devolverse como redirección al `redirect_uri` con `error` y `state`, o como respuesta `400` del mock. El cliente debe tratar cualquier respuesta sin token como fallo y no continuar con datos simulados.

## Comprobaciones locales

Para compilar y ejecutar la suite de contrato:

```powershell
dotnet build G1.Identity.slnx --configuration Release --no-restore --no-incremental
dotnet test --solution G1.Identity.slnx --configuration Release --no-build
```

Las pruebas específicas de esta integración están en:

- `tests/G1.Identity.ContractTests/IntegrationClientsTests.cs`
- `tests/G1.Identity.ContractTests/IntegrationAuthorizationTests.cs`
- `tests/G1.Identity.ContractTests/ServiceClientCredentialsTests.cs`

La suite comprueba PKCE, audiencias, un solo scope de API, permisos por audiencia, ausencia de refresh en clientes de módulo, rotación de secretos, discovery y validación de tokens con JWKS.

## Alcance y pendientes

- Esta guía cubre la emisión y validación de tokens del proveedor. Los endpoints de verificación, delegación y contactos pertenecen al contrato de negocio de G1 y no se implementan en esta guía.
- Los endpoints de G2, G3 y G4 son responsabilidad de sus módulos; G1 no los simula.
- El build del selector de DEV5 no está versionado. Hasta que DEV5 lo publique, un checkout limpio puede no tener `wwwroot/selector` y la comprobación de interfaz/CI puede quedar incompleta. No se resuelve modificando workflows ni versionando assets.
- La interpretación de `permissions` de usuario frente a roles requiere ratificación de DEV2/DEV4: el código conserva la transformación existente de permisos por `RolePermissions`. Los permisos de servicio de esta guía sí son explícitos y exactos por audiencia.
- El issuer, dominios, CORS y secretos reales se configuran al desplegar; no forman parte del repositorio.
