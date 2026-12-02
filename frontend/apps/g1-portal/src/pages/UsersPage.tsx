import { useState, type FormEvent } from 'react';
import { G1ApiError, useG1Auth, type LookupResponse } from '@g1/auth-react';
import { StatusMessage } from '../components/StatusMessage';
import { roleLabel } from '../format';

/** Resolución de usuarios por lote: requiere `identity.users.lookup`. */
export function UsersPage() {
  const { api } = useG1Auth();
  const [input, setInput] = useState('');
  const [result, setResult] = useState<LookupResponse | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const handleSubmit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const userIds = input.split(/[\s,;]+/).filter(Boolean);
    if (userIds.length === 0) {
      setError('Escribe al menos un identificador.');
      return;
    }

    setBusy(true);
    setError(null);
    try {
      setResult(await api.lookupUsers(userIds));
    } catch (caught) {
      setResult(null);
      setError(caught instanceof G1ApiError ? (caught.problem?.detail ?? caught.message) : String(caught));
    } finally {
      setBusy(false);
    }
  };

  return (
    <section aria-labelledby="users-title">
      <h1 id="users-title">Buscar usuarios</h1>
      <p className="lead">Resuelve identificadores de usuario a su nombre y roles. No muestra datos de contacto.</p>
      <form className="form" onSubmit={(event) => void handleSubmit(event)} noValidate>
        <label htmlFor="user-ids">Identificadores de usuario</label>
        <p id="user-ids-help" className="hint">
          Separados por comas, espacios o saltos de línea. Por ejemplo: usr_01HXCOACHANA, usr_01HXPLAYERMINOR
        </p>
        <textarea
          id="user-ids"
          rows={4}
          value={input}
          onChange={(event) => setInput(event.target.value)}
          aria-describedby={error ? 'user-ids-help user-ids-error' : 'user-ids-help'}
          aria-invalid={error ? true : undefined}
        />
        {error && (
          <p id="user-ids-error" className="field-error" role="alert">
            {error}
          </p>
        )}
        <button type="submit" className="button" disabled={busy}>
          {busy ? 'Buscando…' : 'Buscar'}
        </button>
      </form>

      {result && (
        <div aria-live="polite">
          {result.users.length === 0 ? (
            <StatusMessage>No se ha encontrado ningún usuario.</StatusMessage>
          ) : (
            <table className="table">
              <caption>Usuarios encontrados ({result.users.length})</caption>
              <thead>
                <tr>
                  <th scope="col">Nombre</th>
                  <th scope="col">Identificador</th>
                  <th scope="col">Roles</th>
                  <th scope="col">Estado</th>
                </tr>
              </thead>
              <tbody>
                {result.users.map((user) => (
                  <tr key={user.userId}>
                    <td>{user.displayName}</td>
                    <td>
                      <code>{user.userId}</code>
                    </td>
                    <td>{user.roles.length === 0 ? 'Sin rol' : user.roles.map(roleLabel).join(', ')}</td>
                    <td>{user.active ? 'Activo' : 'Inactivo'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          {result.missing.length > 0 && (
            <StatusMessage tone="error" title="Identificadores no encontrados">
              {result.missing.join(', ')}
            </StatusMessage>
          )}
        </div>
      )}
    </section>
  );
}
