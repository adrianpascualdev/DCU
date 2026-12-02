import { useEffect, useState } from 'react';
import { useG1Auth, type MeResponse, type PermissionDefinition } from '@g1/auth-react';
import { StatusMessage } from '../components/StatusMessage';
import { formatDateTime, roleLabel } from '../format';

export function ProfilePage() {
  const { api } = useG1Auth();
  const [me, setMe] = useState<MeResponse | null>(null);
  const [failed, setFailed] = useState(false);
  const [permissionCatalog, setPermissionCatalog] = useState<PermissionDefinition[]>([]);

  useEffect(() => {
    const controller = new AbortController();
    api
      .getMe(controller.signal)
      .then(setMe)
      .catch(() => {
        if (!controller.signal.aborted) {
          setFailed(true);
        }
      });
    api
      .getPermissionCatalog(controller.signal)
      .then((catalog) => setPermissionCatalog(catalog.items))
      .catch(() => setPermissionCatalog([]));
    return () => controller.abort();
  }, [api]);

  if (failed) {
    return (
      <StatusMessage tone="error" title="No se ha podido cargar el perfil">
        Vuelve a intentarlo en unos segundos.
      </StatusMessage>
    );
  }

  if (!me) {
    return <StatusMessage>Cargando el perfil…</StatusMessage>;
  }

  const permissionLabel = (code: string) => permissionCatalog.find((permission) => permission.code === code)?.label ?? code;

  return (
    <section aria-labelledby="profile-title">
      <h1 id="profile-title">Mi perfil</h1>
      <dl className="details">
        <div>
          <dt>Nombre</dt>
          <dd>{me.displayName}</dd>
        </div>
        <div>
          <dt>Correo</dt>
          <dd>
            {me.email} <Badge ok={me.emailVerified} />
          </dd>
        </div>
        <div>
          <dt>Teléfono</dt>
          <dd>
            <Badge ok={me.phoneVerified} />
          </dd>
        </div>
        <div>
          <dt>Identificador</dt>
          <dd>
            <code>{me.userId}</code>
          </dd>
        </div>
        <div>
          <dt>Roles</dt>
          <dd>{me.roles.length === 0 ? 'Sin rol asignado' : me.roles.map(roleLabel).join(', ')}</dd>
        </div>
        <div>
          <dt>Permisos de identidad</dt>
          <dd>
            {me.permissions.length === 0 ? (
              'Ninguno'
            ) : (
              <ul className="plain-list">
                {me.permissions.map((permission) => (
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
          <dd>{formatDateTime(me.authenticatedAt)}</dd>
        </div>
        <div>
          <dt>La sesión caduca por inactividad</dt>
          <dd>{formatDateTime(me.expiresAt)}</dd>
        </div>
      </dl>
    </section>
  );
}

function Badge({ ok }: { ok: boolean }) {
  return <span className={ok ? 'badge badge--ok' : 'badge badge--warn'}>{ok ? 'Verificado' : 'Sin verificar'}</span>;
}
