import { Link } from 'react-router';
import { useG1Auth } from '@g1/auth-react';
import { StatusMessage } from '../components/StatusMessage';
import { roleLabel } from '../format';

export function HomePage() {
  const { status, identity, error, login, refreshIdentity } = useG1Auth();

  const handleLogin = () => void login({ returnTo: '/' });
  const handleRetry = () => void refreshIdentity();

  if (status === 'loading') {
    return <StatusMessage>Comprobando la sesión…</StatusMessage>;
  }

  if (status === 'error') {
    return (
      <StatusMessage tone="error" title="No se ha podido contactar con el servicio de identidad">
        {error?.message}{' '}
        <button type="button" className="button button--ghost" onClick={handleRetry}>
          Reintentar
        </button>
      </StatusMessage>
    );
  }

  if (status === 'anonymous' || !identity) {
    return (
      <section className="hero" aria-labelledby="hero-title">
        <h1 id="hero-title">Accede con tu cuenta del club</h1>
        <p className="lead">
          Una sola cuenta para la gestión deportiva, los socios y cuotas, y las comunicaciones del club.
        </p>
        <button type="button" className="button button--large" onClick={handleLogin}>
          Iniciar sesión
        </button>
      </section>
    );
  }

  return (
    <section aria-labelledby="welcome-title">
      <h1 id="welcome-title">Hola, {identity.displayName}</h1>
      <p className="lead">Has iniciado sesión con tu cuenta del club.</p>
      <ul className="tag-list" aria-label="Tus roles">
        {identity.roles.length === 0 ? (
          <li className="tag tag--muted">Sin rol asignado</li>
        ) : (
          identity.roles.map((role) => (
            <li key={role} className="tag">
              {roleLabel(role)}
            </li>
          ))
        )}
      </ul>
      {identity.emailVerified === false && (
        <StatusMessage tone="error" title="Correo sin verificar">
          Hasta que verifiques tu correo, tu cuenta tiene permisos limitados.
        </StatusMessage>
      )}
      <div className="card-grid">
        <Link className="card" to="/perfil">
          <span className="card__title">Mi perfil</span>
          <span className="card__text">Tus datos, roles y permisos.</span>
        </Link>
        <Link className="card" to="/sesiones">
          <span className="card__title">Sesiones</span>
          <span className="card__text">Dispositivos con la sesión abierta.</span>
        </Link>
      </div>
    </section>
  );
}
