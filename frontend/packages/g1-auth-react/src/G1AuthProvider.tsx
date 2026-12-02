import { createContext, useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { UserManager, WebStorageStateStore, type User } from 'oidc-client-ts';
import { createG1IdentityApi, G1ApiError, type AuthorizedFetch, type G1IdentityApi } from './api.js';
import type { MeResponse } from './types.js';

/** Configuración del cliente OIDC de G1 para un frontend. */
export interface G1AuthConfig {
  /** Emisor de G1. En desarrollo, el mock: `https://localhost:7180`. */
  authority: string;
  /** Cliente público registrado en G1 (por ejemplo, `cli_g2_web`). */
  clientId: string;
  /** URI de retorno registrada. Por defecto, `${origin}/callback`. */
  redirectUri?: string;
  /** URI tras cerrar sesión. Por defecto, `${origin}/`. */
  postLogoutRedirectUri?: string;
  /** Scopes. Por defecto, `openid profile email offline_access identity.api`. */
  scope?: string;
  /**
   * Dónde se guarda la sesión OIDC del navegador. `session` (por defecto) sobrevive a recargas
   * de la pestaña; `memory` obliga a volver a iniciar sesión al recargar.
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
  /** Identidad de `/me`; `null` si no hay sesión. */
  identity: MeResponse | null;
  error: Error | null;
  login(options?: G1LoginOptions): Promise<void>;
  /** Completa el login en la ruta de callback y devuelve la ruta a la que volver. */
  completeLogin(): Promise<string>;
  /** Cierra la sesión en G1 (revoca sesión y refresh token) y vuelve a `postLogoutRedirectUri`. */
  logout(): Promise<void>;
  /** Permiso efectivo; los códigos desconocidos se tratan como no concedidos. */
  hasPermission(permission: string): boolean;
  /** Indica si el usuario tiene alguno de los roles. */
  hasRole(...roles: string[]): boolean;
  /** Access token vigente (renovándolo si hace falta) para llamar a la API de tu módulo. */
  getAccessToken(): Promise<string | null>;
  /** `fetch` que añade `Authorization: Bearer` y reintenta una vez tras renovar el token si recibe 401. */
  authFetch: AuthorizedFetch;
  /** Cliente tipado de la API de identidad de G1. */
  api: G1IdentityApi;
  /** Vuelve a cargar `/me`. */
  refreshIdentity(): Promise<void>;
}

export const G1AuthContext = createContext<G1AuthContextValue | null>(null);

const DEFAULT_SCOPE = 'openid profile email offline_access identity.api';

interface G1AuthProviderProps {
  config: G1AuthConfig;
  children: ReactNode;
}

/** Proporciona la sesión de G1 a la aplicación. Colócalo por encima del router. */
export function G1AuthProvider({ config, children }: G1AuthProviderProps) {
  const [status, setStatus] = useState<G1AuthStatus>('loading');
  const [identity, setIdentity] = useState<MeResponse | null>(null);
  const [error, setError] = useState<Error | null>(null);
  const loadingRef = useRef<Promise<void> | null>(null);

  const userManager = useMemo(() => createUserManager(config), [config]);

  const getAccessToken = useCallback(async (): Promise<string | null> => {
    const user = await userManager.getUser();
    if (!user) {
      return null;
    }

    if (!user.expired) {
      return user.access_token;
    }

    return (await renew(userManager))?.access_token ?? null;
  }, [userManager]);

  const authFetch = useCallback<AuthorizedFetch>(
    async (input, init) => {
      const send = (token: string | null) => {
        const headers = new Headers(init?.headers);
        if (token) {
          headers.set('Authorization', `Bearer ${token}`);
        }

        return fetch(input, { ...init, headers });
      };

      const response = await send(await getAccessToken());
      if (response.status !== 401) {
        return response;
      }

      const renewed = await renew(userManager);
      return renewed ? send(renewed.access_token) : response;
    },
    [getAccessToken, userManager],
  );

  const api = useMemo(() => createG1IdentityApi(config.authority, authFetch), [config.authority, authFetch]);

  const loadIdentity = useCallback(async () => {
    const user = await userManager.getUser();
    if (!user) {
      setIdentity(null);
      setStatus('anonymous');
      return;
    }

    try {
      setIdentity(await api.getMe());
      setError(null);
      setStatus('authenticated');
    } catch (caught) {
      if (caught instanceof G1ApiError && caught.status === 401) {
        // La sesión ya no es válida en G1 (logout en otro dispositivo, revocación o caducidad).
        await userManager.removeUser();
        setIdentity(null);
        setStatus('anonymous');
        return;
      }

      setError(caught instanceof Error ? caught : new Error(String(caught)));
      setStatus('error');
    }
  }, [api, userManager]);

  const refreshIdentity = useCallback(() => {
    loadingRef.current ??= loadIdentity().finally(() => {
      loadingRef.current = null;
    });
    return loadingRef.current;
  }, [loadIdentity]);

  useEffect(() => {
    void refreshIdentity();

    // Tras el callback o una renovación hay un usuario nuevo: se carga siempre, sin reutilizar una carga en curso.
    const handleUserLoaded = () => void loadIdentity();
    const handleUserSignedOut = () => {
      setIdentity(null);
      setStatus('anonymous');
    };

    userManager.events.addUserLoaded(handleUserLoaded);
    userManager.events.addUserUnloaded(handleUserSignedOut);
    userManager.events.addSilentRenewError(handleUserSignedOut);

    return () => {
      userManager.events.removeUserLoaded(handleUserLoaded);
      userManager.events.removeUserUnloaded(handleUserSignedOut);
      userManager.events.removeSilentRenewError(handleUserSignedOut);
    };
  }, [loadIdentity, refreshIdentity, userManager]);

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

    // oidc-client-ts añade id_token_hint, client_id y post_logout_redirect_uri del usuario guardado.
    await userManager.signoutRedirect();
  }, [userManager]);

  const value = useMemo<G1AuthContextValue>(
    () => ({
      status,
      identity,
      error,
      login,
      completeLogin,
      logout,
      hasPermission: (permission) => identity?.permissions.includes(permission) ?? false,
      hasRole: (...roles) => roles.some((role) => identity?.roles.includes(role) ?? false),
      getAccessToken,
      authFetch,
      api,
      refreshIdentity,
    }),
    [status, identity, error, login, completeLogin, logout, getAccessToken, authFetch, api, refreshIdentity],
  );

  return <G1AuthContext.Provider value={value}>{children}</G1AuthContext.Provider>;
}

const userManagers = new Map<string, UserManager>();

/** Evita canjear dos veces el mismo código (React StrictMode ejecuta los efectos dos veces). */
const pendingCallbacks = new Map<string, Promise<string>>();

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
    redirect_uri: config.redirectUri ?? `${origin}/callback`,
    post_logout_redirect_uri: config.postLogoutRedirectUri ?? `${origin}/`,
    scope: config.scope ?? DEFAULT_SCOPE,
    response_type: 'code',
    loadUserInfo: false,
    automaticSilentRenew: true,
    revokeTokenTypes: ['refresh_token'],
    revokeTokensOnSignout: true,
    userStore: new WebStorageStateStore({
      store: config.storage === 'memory' ? new InMemoryStorage() : window.sessionStorage,
    }),
  });

  userManagers.set(key, manager);
  return manager;
}

async function renew(userManager: UserManager): Promise<User | null> {
  try {
    return await userManager.signinSilent();
  } catch {
    await userManager.removeUser();
    return null;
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
