import type {
  Delegation,
  G1Problem,
  LookupResponse,
  MeResponse,
  PermissionCatalog,
  RoleCatalog,
  SessionList,
  UserSummary,
} from './types.js';

const BASE_PATH = '/api/v1/identity';
const MAX_LOOKUP_BATCH = 100;

/** Error devuelto por una API protegida con G1. */
export class G1ApiError extends Error {
  readonly status: number;
  readonly problem: G1Problem | null;

  constructor(status: number, problem: G1Problem | null) {
    super(problem?.detail ?? problem?.title ?? `La API respondió ${status}.`);
    this.name = 'G1ApiError';
    this.status = status;
    this.problem = problem;
  }

  /** Código estable del error (`FORBIDDEN`, `UNAUTHENTICATED`, …), si existe. */
  get code(): string | undefined {
    return this.problem?.code;
  }
}

/** Petición HTTP con el access token de G1 ya añadido. */
export type AuthorizedFetch = (input: string | URL, init?: RequestInit) => Promise<Response>;

/** Lanza `G1ApiError` si la respuesta no es correcta. */
export async function ensureOk(response: Response): Promise<Response> {
  if (response.ok) {
    return response;
  }

  let problem: G1Problem | null = null;
  const contentType = response.headers.get('content-type') ?? '';
  if (contentType.includes('json')) {
    try {
      problem = (await response.json()) as G1Problem;
    } catch {
      problem = null;
    }
  }

  throw new G1ApiError(response.status, problem);
}

/** Cliente tipado de `/api/v1/identity`. Requiere un access token de `identity.api`. */
export interface G1IdentityApi {
  getMe(signal?: AbortSignal): Promise<MeResponse>;
  /** Delegación del usuario autenticado (tutor) sobre un menor; `null` si no existe (404 `DELEGATION_NOT_FOUND`). */
  getDelegation(subjectUserId: string, signal?: AbortSignal): Promise<Delegation | null>;
  /** Devuelve `null` si el usuario no existe o no es visible (404). Requiere `identity.users.summary.read`. */
  getUserSummary(userId: string, signal?: AbortSignal): Promise<UserSummary | null>;
  /** Deduplica y divide en lotes de 100. Requiere `identity.users.lookup`. */
  lookupUsers(userIds: readonly string[], signal?: AbortSignal): Promise<LookupResponse>;
  listSessions(page?: number, pageSize?: number, signal?: AbortSignal): Promise<SessionList>;
  /** Devuelve `false` si la sesión no existe o es ajena (404). */
  revokeSession(sessionId: string): Promise<boolean>;
  revokeAllSessions(keepCurrentSession?: boolean): Promise<void>;
  logout(): Promise<void>;
  getRoleCatalog(signal?: AbortSignal): Promise<RoleCatalog>;
  getPermissionCatalog(signal?: AbortSignal): Promise<PermissionCatalog>;
}

/**
 * Crea el cliente de la API de identidad sobre una función `fetch` que ya añade el token.
 * @param authority URL del emisor de G1 (por ejemplo, `https://localhost:7180`).
 * @param authorizedFetch Función que añade `Authorization: Bearer`.
 */
export function createG1IdentityApi(authority: string, authorizedFetch: AuthorizedFetch): G1IdentityApi {
  const url = (path: string) => `${authority.replace(/\/$/, '')}${BASE_PATH}${path}`;

  const getJson = async <T>(path: string, signal?: AbortSignal): Promise<T> => {
    const response = await ensureOk(await authorizedFetch(url(path), signal ? { signal } : {}));
    return (await response.json()) as T;
  };

  const send = (path: string, method: 'POST' | 'DELETE', body?: unknown, signal?: AbortSignal) =>
    authorizedFetch(url(path), {
      method,
      ...(body === undefined ? {} : { body: JSON.stringify(body), headers: { 'Content-Type': 'application/json' } }),
      ...(signal ? { signal } : {}),
    });

  return {
    getMe: (signal) => getJson<MeResponse>('/me', signal),

    async getDelegation(subjectUserId, signal) {
      const response = await authorizedFetch(url(`/me/delegations/${encodeURIComponent(subjectUserId)}`), signal ? { signal } : {});
      if (response.status === 404) {
        return null;
      }

      return (await (await ensureOk(response)).json()) as Delegation;
    },

    async getUserSummary(userId, signal) {
      const response = await authorizedFetch(url(`/users/${encodeURIComponent(userId)}/summary`), signal ? { signal } : {});
      if (response.status === 404) {
        return null;
      }

      return (await (await ensureOk(response)).json()) as UserSummary;
    },

    async lookupUsers(userIds, signal) {
      const unique = [...new Set(userIds)];
      const result: LookupResponse = { users: [], missing: [] };
      for (let start = 0; start < unique.length; start += MAX_LOOKUP_BATCH) {
        const batch = unique.slice(start, start + MAX_LOOKUP_BATCH);
        const response = await ensureOk(await send('/users/lookup', 'POST', { userIds: batch }, signal));
        const page = (await response.json()) as LookupResponse;
        result.users.push(...page.users);
        result.missing.push(...page.missing);
      }

      return result;
    },

    listSessions: (page = 1, pageSize = 20, signal) =>
      getJson<SessionList>(`/sessions?page=${page}&pageSize=${pageSize}`, signal),

    async revokeSession(sessionId) {
      const response = await send(`/sessions/${encodeURIComponent(sessionId)}`, 'DELETE');
      if (response.status === 404) {
        return false;
      }

      await ensureOk(response);
      return true;
    },

    async revokeAllSessions(keepCurrentSession = true) {
      await ensureOk(await send('/sessions/revoke-all', 'POST', { keepCurrentSession }));
    },

    async logout() {
      await ensureOk(await send('/logout', 'POST'));
    },

    getRoleCatalog: (signal) => getJson<RoleCatalog>('/catalog/roles', signal),
    getPermissionCatalog: (signal) => getJson<PermissionCatalog>('/catalog/permissions', signal),
  };
}
