# Guía de consumo de la identidad de G1

Guía para los equipos G2 (Gestión Deportiva), G3 (Socios y Cuotas) y G4 (Comunicaciones y Equipaciones). Explica cómo arrancar el mock de identidad, cómo proteger vuestra API con el paquete NuGet y cómo añadir login a vuestro frontend React con el paquete npm.

Ningún módulo implementa login, usuarios, contraseñas ni roles propios: todo eso lo da G1.

## Qué entrega G1

| Pieza | Ubicación | Para qué |
| --- | --- | --- |
| Contrato OpenAPI 3.1 | [`specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml`](../../specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml) | Forma exacta de rutas, respuestas, errores y claims. |
| Mock de identidad | [`src/G1.Identity.Mock`](../../src/G1.Identity.Mock) | Servidor OIDC de desarrollo con personas ficticias. |
| Paquete NuGet `G1.Identity.Client` | [`src/G1.Identity.Client`](../../src/G1.Identity.Client) | Validar tokens de G1 en vuestra API, exigir roles y permisos, y llamar a la API de identidad. |
| Paquete npm `@g1/auth-react` | [`frontend/packages/g1-auth-react`](../../frontend/packages/g1-auth-react) | Login con PKCE, sesión, roles y permisos en vuestro frontend React + TypeScript. |
| Portal de ejemplo | [`frontend/apps/g1-portal`](../../frontend/apps/g1-portal) | Aplicación React que usa el paquete npm: perfil, sesiones y búsqueda de usuarios. |

## 1. Arrancar el mock

Requisitos: SDK de .NET 10 y el certificado HTTPS de desarrollo de confianza.

```bash
dotnet dev-certs https --trust
dotnet run --project src/G1.Identity.Mock --launch-profile https
```

| URL | Contenido |
| --- | --- |
| `https://localhost:7180/swagger` | Swagger UI con el contrato. |
| `https://localhost:7180/.well-known/openid-configuration` | Descubrimiento OIDC. |
| `https://localhost:7180/api/v1/identity/mock/personas` | Personas ficticias con sus roles y permisos. |

Los datos son ficticios y se pierden al reiniciar. `POST /api/v1/identity/mock/reset` los restaura sin reiniciar.

## 2. Personas de prueba

Los `userId` son estables: podéis usarlos en vuestros datos de prueba (por ejemplo, para asignar a `usr_01HXCOACHANA` como entrenadora de un equipo en G2).

| Persona | `userId` | Roles | Caso |
| --- | --- | --- | --- |
| `admin.club` | `usr_01HXADMINCLUB` | `club_admin` | Todos los permisos de G1. |
| `sports.manager` | `usr_01HXSPORTSMANAGER` | `sports_manager` | Gestión deportiva. |
| `coach.ana` | `usr_01HXCOACHANA` | `coach` | Entrenadora; el ámbito lo resuelve G2. |
| `player.minor` | `usr_01HXPLAYERMINOR` | `player` | Deportista menor de edad. |
| `tutor.familiar` | `usr_01HXTUTORFAMILIAR` | `tutor` | Tutor de `player.minor` (la relación la gestiona G3). |
| `member.active` | `usr_01HXMEMBERACTIVE` | `member` | Socio. |
| `member.phone-unverified` | `usr_01HXMEMBERPHONE` | `member` | Teléfono sin verificar. |
| `sponsor.acme` | `usr_01HXSPONSORACME` | `sponsor` | Patrocinador. |
| `supporter.fan` | `usr_01HXSUPPORTERFAN` | `supporter` | Simpatizante. |
| `kit.staff` | `usr_01HXKITSTAFF` | `kit_staff` | Material y equipaciones (G4). |
| `comms.staff` | `usr_01HXCOMMSSTAFF` | `communications_staff` | Comunicaciones (G4). |
| `user.no-role` | `usr_01HXNOROLE` | Ninguno | Estado vacío, sin permisos. |
| `user.unverified` | `usr_01HXUNVERIFIED` | `member` | Correo sin verificar: sin permisos. |
| `user.inactive`, `user.locked` | — | `member` | No pueden iniciar sesión (error genérico). |
| `token.expired` | `usr_01HXTOKENEXPIRED` | `coach` | Recibe un token ya caducado. |
| `token.revoked` | `usr_01HXTOKENREVOKED` | `coach` | Su sesión se revoca al emitir el token. |
| `token.wrong-audience` | `usr_01HXTOKENWRONGAUD` | `coach` | Token con `aud=unknown-api`. |
| `token.invalid-signature` | `usr_01HXTOKENBADSIGNATURE` | `coach` | Token con firma corrupta. |

Las cuatro personas `token.*` sirven para comprobar que vuestra API rechaza con 401 los tokens inválidos.

## 3. Obtener un token sin navegador

Para probar vuestra API con curl, Postman o pruebas automáticas:

```powershell
$token = (./scripts/get-mock-token.ps1 -Persona coach.ana).access_token
```

```bash
TOKEN=$(scripts/get-mock-token.sh coach.ana | jq -r .access_token)
```

Los scripts recorren el flujo real (Authorization Code + PKCE S256) con el parámetro de desarrollo `mock_persona`. El token dura 5 minutos.

## 4. Proteger vuestra API (.NET)

Compilad el paquete (`dotnet build src/G1.Identity.Client`); se genera en `artifacts/packages`. Añadid esa carpeta como origen en el `nuget.config` de vuestra solución y luego:

```bash
dotnet add package G1.Identity.Client --version 1.0.0
```

`appsettings.Development.json` (cambiad la audiencia por la vuestra):

```json
"G1Identity": {
  "Authority": "https://localhost:7180",
  "Audience": "g2-api"
}
```

`Program.cs`:

```csharp
using G1.Identity.Client;

builder.Services.AddG1Authentication(builder.Configuration);
builder.Services.AddG1IdentityClient(builder.Configuration).ForwardCurrentUserAccessToken();

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/api/v1/teams/mine", (ClaimsPrincipal user) => /* filtrar por user.GetG1UserId() */)
   .RequireAuthorization();

app.MapPost("/api/v1/callups", handler)
   .RequireG1Role(G1Roles.Coach, G1Roles.SportsManager);
```

Más ejemplos (controladores, claims y errores) en el [README del paquete](../../src/G1.Identity.Client/README.md).

## 5. Login en vuestro frontend (React + TypeScript)

Cada frontend tiene un cliente registrado en el mock:

| Módulo | `clientId` | Puerto de Vite | URI de retorno |
| --- | --- | --- | --- |
| G1 (portal) | `cli_mock_spa` | 5173 | `http://localhost:5173/callback` |
| G2 | `cli_g2_web` | 5174 | `http://localhost:5174/callback` |
| G3 | `cli_g3_web` | 5175 | `http://localhost:5175/callback` |
| G4 | `cli_g4_web` | 5176 | `http://localhost:5176/callback` |

Si necesitáis otro puerto o ruta, pedidlo a G1: se añade en `G1Mock:Clients` de `src/G1.Identity.Mock/appsettings.json`.

Generad el paquete con `npm run pack:auth` en `frontend/` (deja el `.tgz` en `artifacts/npm`) e instaladlo:

```bash
npm install ../ruta-al-repo-g1/artifacts/npm/g1-auth-react-1.0.0.tgz
```

```tsx
import { G1AuthProvider, G1AuthCallback, RequireAuth, useG1Auth, G1Roles } from '@g1/auth-react';

<G1AuthProvider config={{ authority: 'https://localhost:7180', clientId: 'cli_g2_web' }}>
  <App />
</G1AuthProvider>

// En la ruta /callback:
<G1AuthCallback onComplete={(returnTo) => navigate(returnTo, { replace: true })} />

// En cualquier componente:
const { identity, hasRole, authFetch, logout } = useG1Auth();
const response = await authFetch('https://localhost:7280/api/v1/teams/mine');
```

`authFetch` añade el token, lo renueva si caduca y reintenta una vez ante un 401. Más detalle en el [README del paquete npm](../../frontend/packages/g1-auth-react/README.md).

## 6. Reglas que debéis cumplir

- Guardad solo el `userId` (`usr_…`) como referencia al usuario. No lo interpretéis ni lo generéis.
- Los ámbitos (equipos, categorías, colectivos) los resolvéis vosotros con el `userId` y vuestros datos. G1 no sabe qué equipo entrena `coach.ana`.
- Tratad los roles y permisos desconocidos como no concedidos, e ignorad los campos JSON que no conozcáis.
- Comprobad los permisos siempre en la API. Los guards del frontend solo ocultan interfaz.
- G1 no da correos ni teléfonos de terceros. Los contactos de socios y familias los da G3.
- Un token sigue siendo válido en vuestra API hasta su `exp` (como máximo 5 minutos) aunque el usuario cierre sesión o pierda un rol.

## 7. Errores

Todas las APIs de identidad responden con `application/problem+json` y un `code` estable:

| `code` | HTTP | Cuándo |
| --- | --- | --- |
| `identity.session.required` | 401 | No se envió token. |
| `identity.session.invalid` | 401 | Token caducado, revocado, con firma o audiencia incorrectas. |
| `identity.permission.denied` | 403 | Falta el rol o el permiso. |
| `identity.user.not_found` | 404 | Usuario o sesión inexistente o no visible. |
| `identity.request.invalid` | 400 | Petición inválida (por ejemplo, lote de más de 100). |
| `identity.rate_limited` | 429 | Demasiadas peticiones; ver `Retry-After`. |

`AddG1Authentication()` hace que vuestra API devuelva los 401 y 403 con este mismo formato.
