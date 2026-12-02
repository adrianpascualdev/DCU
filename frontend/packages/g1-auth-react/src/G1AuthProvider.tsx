import { createContext, useCallback, useEffect, useMemo, useState, type ReactNode } from 'react';
import { UserManager, WebStorageStateStore, type User } from 'oidc-client-ts';
import { createG1IdentityApi, type AuthorizedFetch, type G1IdentityApi } from './api.js';
import type { G1Identity } from './types.js';

/** Configuración del cliente OIDC de G1 para un frontend. */
export interface G1AuthConfig {
  /** Emisor de G1 por entorno (`VITE_OIDC_AUTHORITY`). En desarrollo, el mock: `https://localhost:7180`. */
  authority: string;
  /** Cliente público de tu frontend: `g2-web`, `g3-web` o `g4-web`. */
  clientId: string;
  /**
   * Scope de la API de tu módulo: `deportiva.api`, `socios.api` o `g4.api`. El access token tendrá esa
   * única audiencia. Usa `identity.api` solo si el frontend llama directamente a G1.
   */
  apiScope?: string;
  /** Pide también `email`. Solo si una función necesita el correo. */
  requestEmail?: boolean;
  /** URI de retorno registrada. Por defecto, `${origin}/auth/callback`. */
  redirectUri?: string;
  /** URI tras cerrar sesión. Por defecto, `${origin}/auth/logout-callback`. */
  postLogoutRedirectUri?: string;
  /**
   * Dónde se guarda la sesión OIDC. `session` (por defecto) sobrevive a recargas de la pestaña;
   * `memory` obliga a volver a iniciar sesión al recargar.
   */
  storage?: 'session' | 'memory';
}

export type G1AuthStatus = 'loading' | 'anonymous' | 'authenticated' | 'error';

export interface G1LoginOptions {
  /** Ruta a la que volver tras el login. Por defecto, la ruta actual. */
  returnTo?: string;
  /** Solo en desarrollo con el mock: entra directamente con esa persona (por ejemplo, `coach.ana`). */
  mockPersona?: string;
}

export interface G1AuthContextValue {
  status: G1AuthStatus;
  /** Identidad del ID token; `null` sin sesión. */
  identity: G1Identity | null;
  error: Error | null;
  login(options?: G1LoginOptions): Promise<void>;
  /** Completa el login en la ruta de callback y devuelve la ruta a la que volver. */
  completeLogin(): Promise<string>;
  /** Completa el retorno tras el logout. */
  completeLogout(): Promise<void>;
  /** Cierra la sesión en G1 y vuelve a `postLogoutRedirectUri`. */
  logout(): Promise<void>;
  /** Permiso del access token; los códigos desconocidos se tratan como no concedidos. */
  hasPermission(permission: string): boolean;
  /** Indica si el usuario tiene alguno de los roles. */
  hasRole(...roles: string[]): boolean;
  /** Access token vigente para la API de tu módulo, o `null` si caducó (G1 no emite refresh tokens). */
  getAccessToken(): Promise<string | null>;
  /** `fetch` con `Authorization: Bearer`. Ante 401 o token caducado cierra la sesión local para volver a entrar. */
  authFetch: AuthorizedFetch;
  /** Cliente de la API de identidad; requiere `apiScope: 'identity.api'`. */
  api: G1IdentityApi;
  /** Vuelve a leer la sesión guardada. */
  refreshIdentity(): Promise<void>;
}

export const G1AuthContext = createContext<G1AuthContextValue | null>(null);

interface G1AuthProviderProps {
  config: G1AuthConfig;
  children: ReactNode;
}

/** Proporciona la sesión de G1 a la aplicación. Colócalo por encima del router. */
export function G1AuthProvider({ config, children }: G1AuthProviderProps) {
  const [status, setStatus] = useState<G1AuthStatus>('loading');
  const [identity, setIdentity] = useState<G1Identity | null>(null);
  const [error, setError] = useState<Error | null>(null);

  const userManager = useMemo(() => createUserManager(config), [config]);

  const signOutLocally = useCallback(async () => {
    await userManager.removeUser();
    setIdentity(null);
    setStatus('anonymous');
  }, [userManager]);

  const refreshIdentity = useCallback(async () => {
    try {
      const user = await userManager.getUser();
      if (!user || user.expired) {
        await signOutLocally();
        return;
      }

      setIdentity(toIdentity(user));
      setError(null);
      setStatus('authenticated');
    } catch (caught) {
      setError(caught instanceof Error ? caught : new Error(String(caught)));
      setStatus('error');
    }
  }, [signOutLocally, userManager]);

  useEffect(() => {
    void refreshIdentity();

    const handleUserLoaded = () => void refreshIdentity();
    const handleSignedOut = () => {
      setIdentity(null);
      setStatus('anonymous');
    };

    userManager.events.addUserLoaded(handleUserLoaded);
    userManager.events.addUserUnloaded(handleSignedOut);
    userManager.events.addAccessTokenExpired(handleSignedOut);

    return () => {
      userManager.events.removeUserLoaded(handleUserLoaded);
      userManager.events.removeUserUnloaded(handleSignedOut);
      userManager.events.removeAccessTokenExpired(handleSignedOut);
    };
  }, [refreshIdentity, userManager]);

  const getAccessToken = useCallback(async (): Promise<string | null> => {
    const user = await userManager.getUser();
    if (!user || user.expired) {
      await signOutLocally();
      return null;
    }

    return user.access_token;
  }, [signOutLocally, userManager]);

  const authFetch = useCallback<AuthorizedFetch>(
    async (input, init) => {
      const token = await getAccessToken();
      const headers = new Headers(init?.headers);
      if (token) {
        headers.set('Authorization', `Bearer ${token}`);
      }

      const response = await fetch(input, { ...init, headers });
      if (response.status === 401) {
        // Token caducado o sesión revocada en G1: sin refresh token, se vuelve a iniciar sesión.
        await signOutLocally();
      }

      return response;
    },
    [getAccessToken, signOutLocally],
  );

  const api = useMemo(() => createG1IdentityApi(config.authority, authFetch), [config.authority, authFetch]);

  const completeLogin = useCallback(async () => {
    const callbackUrl = window.location.href;
    let pending = pendingCallbacks.get(callbackUrl);
    if (!pending) {
      pending = userManager.signinCallback(callbackUrl).then((user) => {
        const state = user?.state as { returnTo?: string } | undefined;
        return state?.returnTo ?? '/';
      });
      pendingCallbacks.set(callbackUrl, pending);
    }

    return pending;
  }, [userManager]);

  const completeLogout = useCallback(async () => {
    try {
      await userManager.signoutCallback(window.location.href);
    } finally {
      await signOutLocally();
    }
  }, [signOutLocally, userManager]);

  const login = useCallback(
    async (options?: G1LoginOptions) => {
      const returnTo = options?.returnTo ?? `${window.location.pathname}${window.location.search}`;
      await userManager.signinRedirect({
        nonce: randomToken(),
        state: { returnTo },
        ...(options?.mockPersona ? { extraQueryParams: { mock_persona: options.mockPersona } } : {}),
      });
    },
    [userManager],
  );

  const logout = useCallback(async () => {
    const user = await userManager.getUser();
    if (!user) {
      setStatus('anonymous');
      return;
    }

    // oidc-client-ts añade id_token_hint, client_id y post_logout_redirect_uri, y revoca el access token.
    await userManager.signoutRedirect();
  }, [userManager]);

  const value = useMemo<G1AuthContextValue>(
    () => ({
      status,
      identity,
      error,
      login,
      completeLogin,
      completeLogout,
      logout,
      hasPermission: (permission) => identity?.permissions.includes(permission) ?? false,
      hasRole: (...roles) => roles.some((role) => identity?.roles.includes(role) ?? false),
      getAccessToken,
      authFetch,
      api,
      refreshIdentity,
    }),
    [status, identity, error, login, completeLogin, completeLogout, logout, getAccessToken, authFetch, api, refreshIdentity],
  );

  return <G1AuthContext.Provider value={value}>{children}</G1AuthContext.Provider>;
}

const userManagers = new Map<string, UserManager>();

/** Evita canjear dos veces el mismo código (React StrictMode ejecuta los efectos dos veces). */
const pendingCallbacks = new Map<string, Promise<string>>();

/** Scopes que se piden: `openid profile`, `email` si se indica y el scope de la API. */
export function buildScope(config: Pick<G1AuthConfig, 'apiScope' | 'requestEmail'>): string {
  return ['openid', 'profile', ...(config.requestEmail ? ['email'] : []), ...(config.apiScope ? [config.apiScope] : [])].join(' ');
}

/** Reutiliza el `UserManager` por configuración para que el callback y el provider compartan estado. */
export function createUserManager(config: G1AuthConfig): UserManager {
  const origin = window.location.origin;
  const key = JSON.stringify(config);
  const existing = userManagers.get(key);
  if (existing) {
    return existing;
  }

  const manager = new UserManager({
    authority: config.authority,
    client_id: config.clientId,
    redirect_uri: config.redirectUri ?? `${origin}/auth/callback`,
    post_logout_redirect_uri: config.postLogoutRedirectUri ?? `${origin}/auth/logout-callback`,
    scope: buildScope(config),
    response_type: 'code',
    loadUserInfo: false,
    // G1 no emite refresh tokens en la v1: al caducar el token se vuelve a iniciar sesión.
    automaticSilentRenew: false,
    revokeTokenTypes: ['access_token'],
    revokeTokensOnSignout: true,
    userStore: new WebStorageStateStore({
      store: config.storage === 'memory' ? new InMemoryStorage() : window.sessionStorage,
    }),
  });

  userManagers.set(key, manager);
  return manager;
}

function toIdentity(user: User): G1Identity {
  const profile = user.profile as Record<string, unknown>;
  const identity: G1Identity = {
    userId: user.profile.sub,
    displayName: typeof profile.name === 'string' ? profile.name : user.profile.sub,
    roles: toStringArray(profile.roles),
    permissions: toStringArray(decodeJwtPayload(user.access_token).permissions),
  };

  if (typeof profile.email === 'string') {
    identity.email = profile.email;
  }

  if (typeof profile.email_verified === 'boolean') {
    identity.emailVerified = profile.email_verified;
  }

  return identity;
}

function toStringArray(value: unknown): string[] {
  if (Array.isArray(value)) {
    return value.filter((item): item is string => typeof item === 'string');
  }

  return typeof value === 'string' ? [value] : [];
}

/** Lee los claims del access token sin validarlo: solo para decidir qué mostrar. La API valida siempre. */
function decodeJwtPayload(token: string): Record<string, unknown> {
  try {
    const payload = token.split('.')[1] ?? '';
    const base64 = payload.replace(/-/g, '+').replace(/_/g, '/').padEnd(Math.ceil(payload.length / 4) * 4, '=');
    const json = new TextDecoder().decode(Uint8Array.from(atob(base64), (character) => character.charCodeAt(0)));
    return JSON.parse(json) as Record<string, unknown>;
  } catch {
    return {};
  }
}

function randomToken(): string {
  const bytes = crypto.getRandomValues(new Uint8Array(24));
  return btoa(String.fromCharCode(...bytes)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

class InMemoryStorage implements Storage {
  private readonly values = new Map<string, string>();

  get length(): number {
    return this.values.size;
  }

  clear(): void {
    this.values.clear();
  }

  getItem(key: string): string | null {
    return this.values.get(key) ?? null;
  }

  key(index: number): string | null {
    return [...this.values.keys()][index] ?? null;
  }

  removeItem(key: string): void {
    this.values.delete(key);
  }

  setItem(key: string, value: string): void {
    this.values.set(key, value);
  }
}
