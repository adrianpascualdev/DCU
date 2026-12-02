# @g1/auth-react

Login con la cuenta del club para los frontends React + TypeScript de G2, G3 y G4. Usa OIDC Authorization Code + PKCE contra G1 (el mock en desarrollo) y expone la identidad, los roles y los permisos del usuario.

## Instalación

Desde el repositorio de G1, en `frontend/`:

```bash
npm install
npm run pack:auth
```

Se genera `artifacts/npm/g1-auth-react-1.0.0.tgz`. En vuestro proyecto:

```bash
npm install ../ruta-al-repo-g1/artifacts/npm/g1-auth-react-1.0.0.tgz
```

Requiere React 19.

## Configuración

```tsx
import { G1AuthProvider } from '@g1/auth-react';

<G1AuthProvider
  config={{
    authority: import.meta.env.VITE_G1_AUTHORITY, // https://localhost:7180
    clientId: import.meta.env.VITE_G1_CLIENT_ID, // cli_g2_web, cli_g3_web o cli_g4_web
  }}
>
  <BrowserRouter>
    <App />
  </BrowserRouter>
</G1AuthProvider>
```

| Opción | Por defecto | Descripción |
| --- | --- | --- |
| `authority` | — | Emisor de G1. |
| `clientId` | — | Cliente público registrado en G1 para vuestro frontend. |
| `redirectUri` | `${origin}/callback` | Debe coincidir exactamente con la registrada. |
| `postLogoutRedirectUri` | `${origin}/` | Debe coincidir exactamente con la registrada. |
| `scope` | `openid profile email offline_access identity.api` | Scopes solicitados. |
| `storage` | `session` | `session` mantiene la sesión al recargar; `memory` la pierde al recargar. |

## Ruta de callback

```tsx
import { G1AuthCallback } from '@g1/auth-react';

<Route
  path="/callback"
  element={<G1AuthCallback onComplete={(returnTo) => navigate(returnTo, { replace: true })} />}
/>
```

## Uso

```tsx
import { RequireAuth, RequireRole, useG1Auth, G1Roles } from '@g1/auth-react';

function TeamPage() {
  const { identity, hasRole, authFetch } = useG1Auth();

  // Llamada a la API de vuestro módulo con el token de G1.
  const loadTeams = () => authFetch('https://localhost:7280/api/v1/teams/mine');

  return <h1>Hola, {identity?.displayName}</h1>;
}

<RequireAuth fallback={<p>Comprobando la sesión…</p>}>
  <RequireRole roles={[G1Roles.coach, G1Roles.sportsManager]} forbidden={<p>Sin permiso</p>}>
    <TeamPage />
  </RequireRole>
</RequireAuth>
```

`useG1Auth()` devuelve:

| Miembro | Descripción |
| --- | --- |
| `status` | `loading`, `anonymous`, `authenticated` o `error`. |
| `identity` | Respuesta de `/api/v1/identity/me`: `userId`, `displayName`, `roles`, `permissions`, … |
| `login({ returnTo?, mockPersona? })` | Redirige al login de G1. `mockPersona` entra directamente con una persona del mock. |
| `logout()` | Cierra la sesión en G1 y revoca el refresh token. |
| `hasRole(...roles)`, `hasPermission(code)` | Comprobaciones para la interfaz. Los códigos desconocidos se tratan como no concedidos. |
| `authFetch(url, init)` | `fetch` con `Authorization: Bearer`, renovación automática y un reintento tras 401. |
| `getAccessToken()` | Token vigente, para clientes HTTP propios. |
| `api` | Cliente tipado de la API de identidad (`getMe`, `lookupUsers`, `listSessions`, …). |

Los guards solo ocultan interfaz: vuestra API debe comprobar siempre roles y permisos (por ejemplo, con el paquete NuGet `G1.Identity.Client`).

## Errores

Las llamadas de `api` lanzan `G1ApiError` con `status`, `code` (por ejemplo, `identity.permission.denied`) y `problem` (el cuerpo `problem+json`). Si G1 invalida la sesión (logout en otro dispositivo, revocación o caducidad), `status` pasa a `anonymous`.

## Seguridad

- Solo se usa Authorization Code + PKCE S256, con `state` y `nonce`.
- El refresh token es rotativo; se revoca al cerrar sesión.
- Con `storage: 'session'` los tokens se guardan en `sessionStorage` de la pestaña. La decisión entre SPA y BFF (D-001) sigue abierta; si se adopta BFF, este paquete cambiará sin romper `useG1Auth()`.
