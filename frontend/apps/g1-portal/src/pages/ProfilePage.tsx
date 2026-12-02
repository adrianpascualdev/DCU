import { useEffect, useState } from 'react';
import { useG1Auth, type PermissionDefinition } from '@g1/auth-react';
import { formatDateTime, roleLabel } from '../format';

export function ProfilePage() {
  const { identity, api } = useG1Auth();
  const [permissionCatalog, setPermissionCatalog] = useState<PermissionDefinition[]>([]);

  useEffect(() => {
    const controller = new AbortController();
    api
      .getPermissionCatalog(controller.signal)
      .then((catalog) => setPermissionCatalog(catalog.items))
      .catch(() => setPermissionCatalog([]));
    return () => controller.abort();
  }, [api]);

  if (!identity) {
    return null;
  }

  const permissionLabel = (code: string) => permissionCatalog.find((permission) => permission.code === code)?.label ?? code;

  return (
    <section aria-labelledby="profile-title">
      <h1 id="profile-title">Mi perfil</h1>
      <dl className="details">
        <div>
          <dt>Nombre</dt>
          <dd>{identity.displayName}</dd>
        </div>
        <div>
          <dt>Correo</dt>
          <dd>
            {identity.email} <Badge ok={identity.emailVerified} />
          </dd>
        </div>
        <div>
          <dt>Teléfono</dt>
          <dd>
            <Badge ok={identity.phoneVerified} />
          </dd>
        </div>
        <div>
          <dt>Identificador</dt>
          <dd>
            <code>{identity.userId}</code>
          </dd>
        </div>
        <div>
          <dt>Roles</dt>
          <dd>{identity.roles.length === 0 ? 'Sin rol asignado' : identity.roles.map(roleLabel).join(', ')}</dd>
        </div>
        <div>
          <dt>Permisos de identidad</dt>
          <dd>
            {identity.permissions.length === 0 ? (
              'Ninguno'
            ) : (
              <ul className="plain-list">
                {identity.permissions.map((permission) => (
                  <li key={permission}>
                    {permissionLabel(permission)} <code>{permission}</code>
                  </li>
                ))}
              </ul>
            )}
          </dd>
        </div>
        <div>
          <dt>Sesión iniciada</dt>
          <dd>{formatDateTime(identity.authenticatedAt)}</dd>
        </div>
        <div>
          <dt>La sesión caduca por inactividad</dt>
          <dd>{formatDateTime(identity.expiresAt)}</dd>
        </div>
      </dl>
    </section>
  );
}

function Badge({ ok }: { ok: boolean }) {
  return <span className={ok ? 'badge badge--ok' : 'badge badge--warn'}>{ok ? 'Verificado' : 'Sin verificar'}</span>;
}
