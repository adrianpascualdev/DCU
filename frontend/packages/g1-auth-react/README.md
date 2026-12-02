# @g1/auth-react

Login con la cuenta del club para los frontends React + TypeScript de G2, G3 y G4 (acuerdo G1 v1.1). Usa Authorization Code + PKCE S256 contra G1 (el mock en desarrollo), sin secreto, y obtiene un access token con la audiencia de la API de tu módulo.

## Instalación

```bash
npm install ./g1-auth-react-2.0.0.tgz
```

Requiere React 19.

## Configuración

```tsx
import { G1AuthProvider } from '@g1/auth-react';

<G1AuthProvider
  config={{
    authority: import.meta.env.VITE_OIDC_AUTHORITY, // https://localhost:7180 en desarrollo
    clientId: 'g3-web',                              // g2-web, g3-web o g4-web
    apiScope: 'socios.api',                          // deportiva.api, socios.api o g4.api
  }}
>
  <BrowserRouter>
    <App />
  </BrowserRouter>
</G1AuthProvider>
```

| Opción | Por defecto | Descripción |
| --- | --- | --- |
| `authority` | — | Emisor de G1, desde configuración de entorno. |
| `clientId` | — | Cliente público de tu frontend. |
| `apiScope` | — | Scope de la API de tu módulo. El token tendrá esa única audiencia. |
| `requestEmail` | `false` | Pide `email`. Solo si una función necesita el correo. |
| `redirectUri` | `${origin}/auth/callback` | Debe coincidir exactamente con la registrada. |
| `postLogoutRedirectUri` | `${origin}/auth/logout-callback` | Debe coincidir exactamente con la registrada. |
| `storage` | `session` | `session` mantiene la sesión al recargar; `memory` la pierde. |

Vite debe servir en `https://localhost:5173` (ver la guía de consumo para el certificado).

## Rutas de retorno

```tsx
import { G1AuthCallback, G1LogoutCallback } from '@g1/auth-react';

<Route path="/auth/callback" element={<G1AuthCallback onComplete={(returnTo) => navigate(returnTo, { replace: true })} />} />
<Route path="/auth/logout-callback" element={<G1LogoutCallback onComplete={() => navigate('/', { replace: true })} />} />
```

## Uso

```tsx
import { RequireAuth, RequireRole, useG1Auth, G1Roles } from '@g1/auth-react';

function MyPage() {
  const { identity, authFetch } = useG1Auth();
  const load = () => authFetch('https://localhost:7280/api/v1/socios/me');
  return <h1>Hola, {identity?.displayName}</h1>;
}

<RequireAuth fallback={<p>Comprobando la sesión…</p>}>
  <RequireRole roles={[G1Roles.member]} forbidden={<p>Sin permiso</p>}>
    <MyPage />
  </RequireRole>
</RequireAuth>
```

`useG1Auth()` devuelve:

| Miembro | Descripción |
| --- | --- |
| `status` | `loading`, `anonymous`, `authenticated` o `error`. |
| `identity` | `userId` (`sub`), `displayName`, `roles`, `permissions` (los del access token) y, con `requestEmail`, `email`. |
| `login({ returnTo?, mockPersona? })` | Redirige al login de G1. `mockPersona` entra directamente con una persona del mock. |
| `logout()` | Cierra la sesión en G1 y revoca el access token. |
| `hasRole(...roles)`, `hasPermission(code)` | Comprobaciones para la interfaz. Los códigos desconocidos se tratan como no concedidos. |
| `authFetch(url, init)` | `fetch` con `Authorization: Bearer`. Ante 401 cierra la sesión local para volver a entrar. |
| `getAccessToken()` | Token vigente o `null` si caducó. |
| `api` | Cliente de la API de identidad de G1; requiere `apiScope: 'identity.api'`. |

No hay refresh tokens: cuando el token caduca (5 minutos), `status` pasa a `anonymous` y `RequireAuth` vuelve a iniciar sesión. Con la sesión de G1 abierta es inmediato.

Los guards solo ocultan interfaz: vuestra API debe comprobar siempre audiencia, scope y permisos (por ejemplo, con el paquete NuGet `G1.Identity.Client`).

## Errores

`api` lanza `G1ApiError` con `status`, `code` (`UNAUTHENTICATED`, `FORBIDDEN`, `DELEGATION_NOT_FOUND`, …) y `problem` (el cuerpo `problem+json`).
