# Guía de consumo de la identidad de G1

Guía para G2 (Gestión Deportiva), G3 (Socios y Cuotas) y G4 (Comunicaciones y Equipaciones). Aplica el acuerdo de integración G1 v1.1 y explica cómo probar contra el mock de G1: login en vuestro frontend, validación de tokens en vuestra API y llamadas de servicio a G1.

Ningún módulo implementa login, usuarios, contraseñas ni roles propios: todo eso lo da G1.

## Qué entrega G1

| Pieza | Para qué |
| --- | --- |
| Contrato `openapi.v1.yaml` (2.0.0) | Rutas, respuestas, errores y claims exactos. |
| Mock de identidad | Servidor OIDC de desarrollo con discovery, JWKS RS256 y personas ficticias. |
| Paquete NuGet `G1.Identity.Client` 2.0.0 | Validar tokens de G1 en vuestra API, exigir permisos y obtener tokens de servicio. |
| Paquete npm `@g1/auth-react` 2.0.0 | Login con PKCE en vuestro frontend React + TypeScript. |
| Scripts `get-mock-token` y `get-service-token` | Obtener tokens sin navegador para curl, Postman o pruebas. |

## 1. Arrancar el mock

Requisitos: runtime de ASP.NET Core 10 y el certificado HTTPS de desarrollo de confianza (`dotnet dev-certs https --trust`).

```powershell
./mock/arrancar-mock.ps1      # o mock/arrancar-mock.sh
```

Desde el repositorio de G1: `dotnet run --project src/G1.Identity.Mock --launch-profile https`.

| URL | Contenido |
| --- | --- |
| `https://localhost:7180/swagger` | Swagger UI con el contrato. |
| `https://localhost:7180/.well-known/openid-configuration` | Discovery. |
| `https://localhost:7180/api/v1/identity/mock/personas` | Personas con roles, canales, delegaciones y estado. |

Los datos son ficticios y se pierden al reiniciar. `POST /api/v1/identity/mock/reset` los restaura.

No fijéis el host en el código: leedlo de `Identity:Authority` u `OIDC_AUTHORITY` (backend) y de una variable de Vite (frontend). En otros entornos G1 os dará el issuer real.

## 2. Clientes, audiencias y permisos

| Módulo | Frontend (público, PKCE) | Scope de vuestra API | Audiencia que valida vuestra API | Cliente de servicio |
| --- | --- | --- | --- | --- |
| G2 | `g2-web` | `deportiva.api` | `deportiva-api` | — |
| G3 | `g3-web` | `socios.api` | `socios-api` | `g3-service` |
| G4 | `g4-web` | `g4.api` | `g4-api` | `g4-service` |

- Los tres frontends usan `https://localhost:5173`, con callback `/auth/callback` y retorno `/auth/logout-callback`. Se ejecutan por separado.
- Cada access token tiene una sola audiencia. Un token de `identity-api` no sirve en `socios-api`, ni al revés.
- No hay refresh tokens (`offline_access` está deshabilitado). Cuando el token caduca (5 minutos), se vuelve a iniciar sesión; con la sesión del mock abierta es inmediato.
- Permisos de servicio que emite G1:
  - `g3-service` → `identity-api`: `identity.users.verify`.
  - `g4-service` → `identity-api`: `identity.contacts.read`; `deportiva-api`: `deportiva.scope.read`, `deportiva.integration.read`; `socios-api`: `socios.events.read`, `socios.quota.status.read`, `socios.recipients.resolve`.
- Secretos del mock (solo desarrollo): `g3-service` → `mock-solo-desarrollo-g3-service`; `g4-service` → `mock-solo-desarrollo-g4-service`. En vuestro código, el secreto se lee de configuración (user-secrets o variables de entorno), nunca del repositorio ni del navegador.

## 3. Personas de prueba

Los `userId` son estables: usadlos en vuestros datos de prueba.

| Persona | `userId` | Roles | Caso |
| --- | --- | --- | --- |
| `admin.club` | `usr_01HXADMINCLUB` | `club_admin` | Sin permisos deportivos implícitos. |
| `sports.manager` | `usr_01HXSPORTSMANAGER` | `sports_manager` | Rol de módulo de G2. |
| `coach.ana` | `usr_01HXCOACHANA` | `coach` | Entrenadora; los equipos los resuelve G2. |
| `player.minor` | `usr_01HXPLAYERMINOR` | `player` | Menor con delegación en `deportiva` y `socios`. |
| `player.minor-sport` | `usr_01HXPLAYERMINORSPORT` | `player` | Menor con delegación solo en `deportiva`. |
| `tutor.familiar` | `usr_01HXTUTORFAMILIAR` | `tutor`, `member` | Tutor con delegaciones sobre los dos menores. |
| `tutor.no-delegation` | `usr_01HXTUTORNODELEGATION` | `tutor` | Rol `tutor` sin delegación: debe ser denegado. |
| `member.active` | `usr_01HXMEMBERACTIVE` | `member` | Identidad activa; correo y teléfono consentidos. |
| `member.phone-unverified` | `usr_01HXMEMBERPHONE` | `member` | Solo el correo es canal autorizado. |
| `member.no-consent` | `usr_01HXMEMBERNOCONSENT` | `member` | Sin consentimiento: no aparece en contactos. |
| `user.inactive`, `user.locked` | `usr_01HXINACTIVE`, `usr_01HXLOCKED` | `member` | Identidad inactiva; no pueden iniciar sesión. |
| `sponsor.acme`, `supporter.fan` | — | `sponsor`, `supporter` | Roles comunes sin acceso por sí solos. |
| `kit.staff`, `comms.staff` | — | `kit_staff`, `communications_staff` | Roles de módulo de G4. |
| `user.no-role`, `user.unverified` | — | —, `member` | Sin rol; correo sin verificar. |
| `token.expired` | — | `coach` | Recibe un token caducado. |
| `token.revoked` | — | `coach` | Su sesión se revoca al emitir el token. |
| `token.wrong-audience` | — | `coach` | Token con `aud=unknown-api`. |
| `token.invalid-signature` | — | `coach` | Token con firma corrupta. |

Un `userId` como `usr_01HXDESCONOCIDO` sirve para el caso de identidad inexistente. Vuestra API debe rechazar con 401 los cuatro `token.*`.

## 4. Obtener tokens sin navegador

En el zip, los scripts están en la raíz; en el repositorio de G1, en `scripts/`.

```powershell
# Usuario: token para vuestra API (una sola audiencia)
$user = (./scripts/get-mock-token.ps1 -Persona coach.ana -ClientId g2-web -Scope 'openid profile deportiva.api').access_token

# Servicio: token de g4-service para la API de socios
$service = (./scripts/get-service-token.ps1 -ClientId g4-service -Scope socios.api).access_token
```

```bash
TOKEN=$(scripts/get-mock-token.sh coach.ana g2-web "openid profile deportiva.api" | jq -r .access_token)
SERVICE=$(scripts/get-service-token.sh g4-service socios.api | jq -r .access_token)
```

## 5. Proteger vuestra API (.NET)

Añadid la carpeta de paquetes del zip como origen en el `nuget.config` de vuestra solución y luego:

```bash
dotnet add package G1.Identity.Client --version 2.0.0
```

`appsettings.Development.json` (ejemplo de G3):

```json
"Identity": {
  "Authority": "https://localhost:7180",
  "Audience": "socios-api"
}
```

```csharp
using G1.Identity.Client;

builder.Services.AddG1Authentication(builder.Configuration);   // valida RS256, iss, aud, exp, nbf y el scope socios.api

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/api/v1/socios/me", (ClaimsPrincipal user) => user.GetG1UserId()).RequireAuthorization();

// Endpoint para G4: exige el permiso de servicio.
app.MapPost("/api/v1/socios/integration/recipients/resolve", handler)
   .RequireG1Permission(G1ModulePermissions.SociosRecipientsResolve);
```

Sin audiencia o sin el scope de vuestra API, el token se rechaza con 401 `UNAUTHENTICATED`; sin permiso, 403 `FORBIDDEN`, ambos en `application/problem+json`.

## 6. Llamar a G1 desde vuestro backend

Configurad el cliente de servicio con el secreto fuera del repositorio:

```bash
dotnet user-secrets set "Identity:ServiceClient:ClientId" "g3-service"
dotnet user-secrets set "Identity:ServiceClient:ClientSecret" "mock-solo-desarrollo-g3-service"
```

### G3: verificar la identidad antes de crear una membresía

```csharp
builder.Services.AddG1IdentityClient(builder.Configuration).UseG1ServiceCredentials();

var verification = await g1.VerifyUserAsync(userId, ct);   // null si 404
if (verification is null) return Problem(422, "IDENTITY_NOT_FOUND");
if (!verification.IsActive) return Problem(403, "IDENTITY_INACTIVE");
// 401, 403 o error de red lanzan excepción: no creéis la membresía y permitid reintentar.
```

### G4: contactos consentidos y tokens para G2 y G3

```csharp
builder.Services.AddG1IdentityClient(builder.Configuration).UseG1ServiceCredentials();   // identity.api
builder.Services.AddHttpClient("socios", c => c.BaseAddress = new(sociosUrl)).UseG1ServiceCredentials(G1Scopes.SociosApi);
builder.Services.AddHttpClient("deportiva", c => c.BaseAddress = new(deportivaUrl)).UseG1ServiceCredentials(G1Scopes.DeportivaApi);

var contacts = await g1.LookupContactsAsync(recipientUserIds, ct);   // solo canales verificados y consentidos; no los guardéis
```

El paquete pide un token por audiencia, lo guarda en memoria y lo renueva antes de que caduque.

### G2 y G3: delegación del tutor

`GET /api/v1/identity/me/delegations/{subjectUserId}` usa el **token del tutor** con audiencia `identity-api`. El actor es el `sub` del token: no enviéis un `guardianUserId`. Si no hay delegación, 404 `DELEGATION_NOT_FOUND`. Después aplicad vuestros permisos y ámbitos; el rol `tutor` no basta.

Punto abierto: el token que llega a vuestra API tiene la audiencia de vuestra API, no `identity-api`. Mientras el acuerdo no defina cómo obtener el de G1 (por ejemplo, un segundo login silencioso del frontend con `identity.api`), probad la delegación con un token obtenido con `get-mock-token -Scope 'openid profile identity.api'`.

## 7. Login en vuestro frontend (React + TypeScript)

```bash
npm install ./g1-auth-react-2.0.0.tgz
```

`.env.development`:

```
VITE_OIDC_AUTHORITY=https://localhost:7180
```

```tsx
import { G1AuthProvider, G1AuthCallback, G1LogoutCallback, RequireAuth, useG1Auth } from '@g1/auth-react';

<G1AuthProvider config={{ authority: import.meta.env.VITE_OIDC_AUTHORITY, clientId: 'g3-web', apiScope: 'socios.api' }}>
  <App />
</G1AuthProvider>

// Rutas:
<Route path="/auth/callback" element={<G1AuthCallback onComplete={(to) => navigate(to, { replace: true })} />} />
<Route path="/auth/logout-callback" element={<G1LogoutCallback onComplete={() => navigate('/')} />} />

// En un componente:
const { identity, hasRole, authFetch, logout } = useG1Auth();
const response = await authFetch('https://localhost:7280/api/v1/socios/me');
```

Vite debe servir en `https://localhost:5173`. Con el certificado de desarrollo de .NET:

```bash
dotnet dev-certs https --export-path ./.cert/localhost.pem --format Pem --no-password
```

```ts
// vite.config.ts
server: { port: 5173, strictPort: true, https: { cert: readFileSync('.cert/localhost.pem'), key: readFileSync('.cert/localhost.key') } }
```

No metáis `.cert/` en el repositorio.

## 8. Reglas del acuerdo

- Guardad solo el `userId` (`sub`) como referencia a la persona. Es opaco y estable.
- Validad en servidor `iss`, `aud`, firma, `exp`, `nbf`, scope y permiso; denegad por defecto. Los guards del frontend solo ocultan interfaz.
- El ID token no es un token de API. Los roles o permisos que envíe el navegador no son autoridad.
- No accedáis a la persistencia de otro grupo ni copiéis sus datos: G4 no guarda contactos ni cuotas.
- Sin secretos en el frontend, el repositorio, los paquetes o la documentación (los del mock son valores de prueba).
- Un token sigue siendo válido en vuestra API hasta su `exp` (como máximo 5 minutos) aunque el usuario cierre sesión.
- La integración no termina porque el mock funcione: cada consumidor ejecuta sus pruebas de contrato y confirma la aceptación.

## 9. Errores

| `code` | HTTP | Cuándo |
| --- | --- | --- |
| `INVALID_REQUEST` | 400 | Petición mal formada (por ejemplo, más de 100 `userIds`). |
| `UNAUTHENTICATED` | 401 | Token ausente, caducado, revocado, con firma o audiencia incorrectas. |
| `FORBIDDEN` | 403 | Falta el permiso. |
| `USER_NOT_FOUND` | 404 | La identidad no existe. |
| `DELEGATION_NOT_FOUND` | 404 | No hay delegación activa. |
| `NOT_FOUND` | 404 | Otro recurso inexistente. |
| `RATE_LIMITED` | 429 | Demasiadas peticiones; ver `Retry-After`. |

`AddG1Authentication()` hace que vuestra API devuelva los 401 y 403 con este mismo formato.
