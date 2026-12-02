import { NavLink, Outlet } from 'react-router';
import { G1Permissions, useG1Auth } from '@g1/auth-react';

export function Layout() {
  const { status, identity, login, logout, hasPermission } = useG1Auth();

  const handleLogin = () => void login({ returnTo: '/' });
  const handleLogout = () => void logout();

  return (
    <>
      <a className="skip-link" href="#contenido">
        Saltar al contenido
      </a>
      <header className="topbar">
        <div className="topbar__inner">
          <p className="brand">
            <span className="brand__mark" aria-hidden="true">
              G1
            </span>
            Identidad del club
          </p>
          {status === 'authenticated' && (
            <nav aria-label="Principal">
              <ul className="nav">
                <li>
                  <NavLink to="/" end>
                    Inicio
                  </NavLink>
                </li>
                <li>
                  <NavLink to="/perfil">Mi perfil</NavLink>
                </li>
                <li>
                  <NavLink to="/sesiones">Sesiones</NavLink>
                </li>
                {hasPermission(G1Permissions.usersLookup) && (
                  <li>
                    <NavLink to="/usuarios">Usuarios</NavLink>
                  </li>
                )}
              </ul>
            </nav>
          )}
          <div className="topbar__account">
            {status === 'authenticated' && identity ? (
              <>
                <span className="topbar__user">{identity.displayName}</span>
                <button type="button" className="button button--ghost" onClick={handleLogout}>
                  Cerrar sesión
                </button>
              </>
            ) : (
              status !== 'loading' && (
                <button type="button" className="button" onClick={handleLogin}>
                  Iniciar sesión
                </button>
              )
            )}
          </div>
        </div>
      </header>
      <main id="contenido" className="content" tabIndex={-1}>
        <Outlet />
      </main>
    </>
  );
}
