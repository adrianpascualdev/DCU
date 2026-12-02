export { buildScope, G1AuthProvider } from './G1AuthProvider.js';
export type { G1AuthConfig, G1AuthContextValue, G1AuthStatus, G1LoginOptions } from './G1AuthProvider.js';
export { useG1Auth } from './useG1Auth.js';
export { RequireAuth, RequirePermission, RequireRole } from './guards.js';
export { G1AuthCallback, G1LogoutCallback } from './G1AuthCallback.js';
export { createG1IdentityApi, ensureOk, G1ApiError } from './api.js';
export type { AuthorizedFetch, G1IdentityApi } from './api.js';
export { G1Clients, G1ErrorCodes, G1Permissions, G1Roles, G1Scopes } from './types.js';
export type {
  Catalog,
  Delegation,
  G1Identity,
  G1PermissionCode,
  G1Problem,
  G1RoleCode,
  LookupResponse,
  MeResponse,
  PermissionCatalog,
  PermissionDefinition,
  RoleCatalog,
  RoleDefinition,
  SessionInfo,
  SessionList,
  UserSummary,
} from './types.js';
