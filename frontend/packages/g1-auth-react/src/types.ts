/**
 * Tipos y constantes del contrato G1 Identity API v1
 * (specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml).
 */

/** Códigos de rol del catálogo v1 (provisional). */
export const G1Roles = {
  clubAdmin: 'club_admin',
  sportsManager: 'sports_manager',
  coach: 'coach',
  player: 'player',
  tutor: 'tutor',
  member: 'member',
  sponsor: 'sponsor',
  supporter: 'supporter',
  kitStaff: 'kit_staff',
  communicationsStaff: 'communications_staff',
} as const;

/** Códigos de permiso propiedad de G1 en v1. */
export const G1Permissions = {
  usersSummaryRead: 'identity.users.summary.read',
  usersLookup: 'identity.users.lookup',
  admin: 'identity.admin',
} as const;

/** Códigos estables de error de la API de identidad. */
export const G1ErrorCodes = {
  sessionRequired: 'identity.session.required',
  sessionInvalid: 'identity.session.invalid',
  permissionDenied: 'identity.permission.denied',
  userNotFound: 'identity.user.not_found',
  requestInvalid: 'identity.request.invalid',
  rateLimited: 'identity.rate_limited',
  internalError: 'identity.internal_error',
} as const;

export type G1RoleCode = (typeof G1Roles)[keyof typeof G1Roles];
export type G1PermissionCode = (typeof G1Permissions)[keyof typeof G1Permissions];

/** Identidad del usuario autenticado (`GET /api/v1/identity/me`). */
export interface MeResponse {
  userId: string;
  displayName: string;
  email: string;
  emailVerified: boolean;
  phoneVerified: boolean;
  /** Códigos de rol; pueden aparecer códigos nuevos: trátalos como desconocidos. */
  roles: string[];
  /** Permisos efectivos; un código desconocido se trata como no concedido. */
  permissions: string[];
  sessionId: string;
  authenticatedAt: string;
  expiresAt: string;
  authenticationMethods: string[];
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
  assignable: boolean;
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

/** Error `application/problem+json` (RFC 9457) de la API de identidad. */
export interface G1Problem {
  type: string;
  title: string;
  status: number;
  detail?: string;
  instance?: string;
  code: string;
  traceId: string;
  errors?: Record<string, string[]>;
}
