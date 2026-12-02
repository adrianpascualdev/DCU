import { useEffect, type ReactNode } from 'react';
import { useG1Auth } from './useG1Auth.js';

interface RequireAuthProps {
  children: ReactNode;
  /** Se muestra mientras se comprueba la sesión o se redirige al login. */
  fallback?: ReactNode;
}

/** Muestra el contenido solo con sesión; si no la hay, inicia el login de G1. */
export function RequireAuth({ children, fallback = null }: RequireAuthProps) {
  const { status, login } = useG1Auth();

  useEffect(() => {
    if (status === 'anonymous') {
      void login();
    }
  }, [status, login]);

  return status === 'authenticated' ? <>{children}</> : <>{fallback}</>;
}

interface RequirePermissionProps {
  /** Código de permiso exigido. Los desconocidos se tratan como no concedidos. */
  permission: string;
  children: ReactNode;
  /** Se muestra si el usuario no tiene el permiso. */
  forbidden?: ReactNode;
}

/** Muestra el contenido solo si el usuario tiene el permiso. No sustituye la comprobación en la API. */
export function RequirePermission({ permission, children, forbidden = null }: RequirePermissionProps) {
  const { hasPermission } = useG1Auth();
  return hasPermission(permission) ? <>{children}</> : <>{forbidden}</>;
}

interface RequireRoleProps {
  /** Se acepta cualquiera de estos roles. */
  roles: string[];
  children: ReactNode;
  forbidden?: ReactNode;
}

/** Muestra el contenido solo si el usuario tiene alguno de los roles. No sustituye la comprobación en la API. */
export function RequireRole({ roles, children, forbidden = null }: RequireRoleProps) {
  const { hasRole } = useG1Auth();
  return hasRole(...roles) ? <>{children}</> : <>{forbidden}</>;
}
