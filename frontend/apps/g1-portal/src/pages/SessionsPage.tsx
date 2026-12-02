import { useCallback, useEffect, useState } from 'react';
import { useG1Auth, type SessionInfo } from '@g1/auth-react';
import { StatusMessage } from '../components/StatusMessage';
import { formatDateTime } from '../format';

type LoadState = { kind: 'loading' } | { kind: 'error'; message: string } | { kind: 'ready'; sessions: SessionInfo[] };

export function SessionsPage() {
  const { api } = useG1Auth();
  const [state, setState] = useState<LoadState>({ kind: 'loading' });
  const [notice, setNotice] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const load = useCallback(async () => {
    try {
      const list = await api.listSessions(1, 100);
      setState({ kind: 'ready', sessions: list.items });
    } catch (error) {
      setState({ kind: 'error', message: error instanceof Error ? error.message : String(error) });
    }
  }, [api]);

  useEffect(() => {
    void load();
  }, [load]);

  const handleRevoke = async (session: SessionInfo) => {
    setBusy(true);
    try {
      await api.revokeSession(session.sessionId);
      setNotice(`Se ha cerrado la sesión de ${session.deviceLabel}.`);
      await load();
    } finally {
      setBusy(false);
    }
  };

  const handleRevokeOthers = async () => {
    setBusy(true);
    try {
      await api.revokeAllSessions(true);
      setNotice('Se han cerrado todas las demás sesiones.');
      await load();
    } finally {
      setBusy(false);
    }
  };

  if (state.kind === 'loading') {
    return <StatusMessage>Cargando sesiones…</StatusMessage>;
  }

  if (state.kind === 'error') {
    return (
      <StatusMessage tone="error" title="No se han podido cargar las sesiones">
        {state.message}
      </StatusMessage>
    );
  }

  const others = state.sessions.filter((session) => !session.current);

  return (
    <section aria-labelledby="sessions-title">
      <h1 id="sessions-title">Sesiones abiertas</h1>
      <p className="lead">
        Si no reconoces un dispositivo, cierra su sesión. Las aplicaciones del club dejarán de aceptarla en un máximo de 5 minutos.
      </p>
      <div aria-live="polite">{notice && <StatusMessage tone="success">{notice}</StatusMessage>}</div>
      <ul className="session-list">
        {state.sessions.map((session) => (
          <li key={session.sessionId} className="session">
            <div>
              <p className="session__device">
                {session.deviceLabel}
                {session.current && <span className="badge badge--ok">Esta sesión</span>}
              </p>
              <p className="session__meta">
                Iniciada el {formatDateTime(session.createdAt)} · Última actividad {formatDateTime(session.lastSeenAt)} · Aplicación{' '}
                <code>{session.clientId}</code>
              </p>
            </div>
            {!session.current && (
              <button
                type="button"
                className="button button--ghost"
                disabled={busy}
                onClick={() => void handleRevoke(session)}
                aria-label={`Cerrar la sesión de ${session.deviceLabel} iniciada el ${formatDateTime(session.createdAt)}`}
              >
                Cerrar sesión
              </button>
            )}
          </li>
        ))}
      </ul>
      {others.length > 0 && (
        <button type="button" className="button button--danger" disabled={busy} onClick={() => void handleRevokeOthers()}>
          Cerrar todas las demás sesiones
        </button>
      )}
    </section>
  );
}
