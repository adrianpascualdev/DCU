import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { BrowserRouter } from 'react-router';
import { G1AuthProvider, type G1AuthConfig } from '@g1/auth-react';
import { App } from './App';
import './styles.css';

// El portal llama directamente a la API de identidad, así que pide un token de identity.api.
const authConfig: G1AuthConfig = {
  authority: import.meta.env.VITE_OIDC_AUTHORITY,
  clientId: import.meta.env.VITE_G1_CLIENT_ID,
  apiScope: 'identity.api',
  requestEmail: true,
};

const container = document.getElementById('root');
if (!container) {
  throw new Error('No se encuentra el elemento #root.');
}

createRoot(container).render(
  <StrictMode>
    <G1AuthProvider config={authConfig}>
      <BrowserRouter>
        <App />
      </BrowserRouter>
    </G1AuthProvider>
  </StrictMode>,
);
