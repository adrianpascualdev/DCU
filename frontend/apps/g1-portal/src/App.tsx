import { useCallback } from 'react';
import { Route, Routes, useNavigate } from 'react-router';
import { G1AuthCallback, G1LogoutCallback, G1Permissions, RequireAuth, RequirePermission } from '@g1/auth-react';
import { Layout } from './components/Layout';
import { StatusMessage } from './components/StatusMessage';
import { HomePage } from './pages/HomePage';
import { ProfilePage } from './pages/ProfilePage';
import { SessionsPage } from './pages/SessionsPage';
import { UsersPage } from './pages/UsersPage';

export function App() {
  const navigate = useNavigate();
  const handleLoginComplete = useCallback((returnTo: string) => navigate(returnTo, { replace: true }), [navigate]);
  const handleLogoutComplete = useCallback(() => navigate('/', { replace: true }), [navigate]);

  const checkingSession = <StatusMessage>Comprobando la sesión…</StatusMessage>;
  const forbidden = (
    <StatusMessage tone="error" title="Sin permiso">
      Tu usuario no tiene el permiso necesario para ver esta sección.
    </StatusMessage>
  );

  return (
    <Routes>
      <Route
        path="/auth/callback"
        element={
          <G1AuthCallback
            onComplete={handleLoginComplete}
            renderError={(error) => (
              <StatusMessage tone="error" title="No se ha podido iniciar sesión">
                {error.message}. <a href="/">Volver al inicio</a>
              </StatusMessage>
            )}
          >
            <StatusMessage>Completando el inicio de sesión…</StatusMessage>
          </G1AuthCallback>
        }
      />
      <Route
        path="/auth/logout-callback"
        element={
          <G1LogoutCallback onComplete={handleLogoutComplete}>
            <StatusMessage>Cerrando la sesión…</StatusMessage>
          </G1LogoutCallback>
        }
      />
      <Route element={<Layout />}>
        <Route index element={<HomePage />} />
        <Route
          path="perfil"
          element={
            <RequireAuth fallback={checkingSession}>
              <ProfilePage />
            </RequireAuth>
          }
        />
        <Route
          path="sesiones"
          element={
            <RequireAuth fallback={checkingSession}>
              <SessionsPage />
            </RequireAuth>
          }
        />
        <Route
          path="usuarios"
          element={
            <RequireAuth fallback={checkingSession}>
              <RequirePermission permission={G1Permissions.usersLookup} forbidden={forbidden}>
                <UsersPage />
              </RequirePermission>
            </RequireAuth>
          }
        />
        <Route
          path="*"
          element={
            <StatusMessage tone="error" title="Página no encontrada">
              La dirección no existe. <a href="/">Volver al inicio</a>
            </StatusMessage>
          }
        />
      </Route>
    </Routes>
  );
}
