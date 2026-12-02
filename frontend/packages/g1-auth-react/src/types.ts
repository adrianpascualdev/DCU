/**
 * Tipos y constantes del contrato G1 Identity API 2.0.0 (acuerdo G1 v1.1)
 * (specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml).
 */

/** Roles comunes de G1 y roles de módulo que G1 serializa. Un rol no concede acceso por sí solo. */
export const G1Roles = {
  clubAdmin: 'club_admin',
  coach: 'coach',
  player: 'player',
  tutor: 'tutor',
  member: 'member',
  sponsor: 'sponsor',
  supporter: 'supporter',
  /** Rol de módulo asignado por G2. */
  sportsManager: 'sports_manager',
  /** Rol de módulo asignado por G4. */
  kitStaff: 'kit_staff',
  /** Rol de módulo asignado por G4. */
  communicationsStaff: 'communications_staff',
} as const;

/** Permisos de la API de identidad. Son concesiones explícitas: no se deducen de los roles. */
export const G1Permissions = {
  usersVerify: 'identity.users.verify',
  contactsRead: 'identity.contacts.read',
  usersSummaryRead: 'identity.users.summary.read',
  usersLookup: 'identity.users.lookup',
} as const;

/** Scopes de recurso. Cada access token tiene una sola audiencia: la del scope pedido. */
export const G1Scopes = {
  identityApi: 'identity.api',
  deportivaApi: 'deportiva.api',
  sociosApi: 'socios.api',
  g4Api: 'g4.api',
} as const;

/** Clientes públicos de los frontends. */
export const G1Clients = {
  g2Web: 'g2-web',
  g3Web: 'g3-web',
  g4Web: 'g4-web',
} as const;

/** Códigos estables de error (`code` de `application/problem+json`). */
export const G1ErrorCodes = {
  invalidRequest: 'INVALID_REQUEST',
  unauthenticated: 'UNAUTHENTICATED',
  forbidden: 'FORBIDDEN',
  userNotFound: 'USER_NOT_FOUND',
  delegationNotFound: 'DELEGATION_NOT_FOUND',
  notFound: 'NOT_FOUND',
  rateLimited: 'RATE_LIMITED',
  internalError: 'INTERNAL_ERROR',
} as const;

export type G1RoleCode = (typeof G1Roles)[keyof typeof G1Roles];
export type G1PermissionCode = (typeof G1Permissions)[keyof typeof G1Permissions];

/** Identidad de la persona autenticada, tomada del ID token y del access token. */
export interface G1Identity {
  /** `userId` opaco y estable (`sub`). Guárdalo como referencia; no lo interpretes. */
  userId: string;
  displayName: string;
  /** Roles; pueden aparecer códigos nuevos: trátalos como desconocidos. */
  roles: string[];
  /** Permisos del access token, solo los de su audiencia. */
  permissions: string[];
  /** Solo si se pidió el scope `email`. */
  email?: string;
  emailVerified?: boolean;
}

/** Identidad completa de `GET /api/v1/identity/me` (requiere un token de `identity.api`). */
export interface MeResponse {
  userId: string;
  displayName: string;
  email: string;
  emailVerified: boolean;
  phoneVerified: boolean;
  roles: string[];
  permissions: string[];
  sessionId: string;
  authenticatedAt: string;
  expiresAt: string;
  authenticationMethods: string[];
}

/** Delegación activa del tutor autenticado sobre un menor. */
export interface Delegation {
  subjectUserId: string;
  status: 'active';
  /** `deportiva` y/o `socios`. */
  modules: string[];
}

/** Resumen mínimo de otro usuario: sin correo, teléfono ni datos del tutor. */
export interface UserSummary {
  userId: string;
  displayName: string;
  roles: string[];
  active: boolean;
}

export interface LookupResponse {
  users: UserSummary[];
  missing: string[];
}

export interface SessionInfo {
  sessionId: string;
  current: boolean;
  createdAt: string;
  lastSeenAt: string;
  expiresAt: string;
  clientId: string;
  deviceLabel: string;
}

export interface SessionList {
  items: SessionInfo[];
  page: number;
  pageSize: number;
  total: number;
}

export interface RoleDefinition {
  code: string;
  label: string;
  description: string;
  kind: 'common' | 'module';
  ownerModule: string;
}

export interface PermissionDefinition {
  code: string;
  label: string;
  ownerModule: string;
  description: string;
}

export interface Catalog<TItem> {
  catalogVersion: string;
  provisional: boolean;
  items: TItem[];
}

export type RoleCatalog = Catalog<RoleDefinition>;
export type PermissionCatalog = Catalog<PermissionDefinition>;

/** Error `application/problem+json` (RFC 9457). */
export interface G1Problem {
  type: string;
  title: string;
  status: number;
  detail: string;
  instance: string;
  code: string;
  traceId?: string;
  errors?: Record<string, string[]>;
}
