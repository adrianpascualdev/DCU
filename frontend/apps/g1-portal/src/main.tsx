import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { BrowserRouter } from 'react-router';
import { G1AuthProvider, type G1AuthConfig } from '@g1/auth-react';
import { App } from './App';
import './styles.css';

const authConfig: G1AuthConfig = {
  authority: import.meta.env.VITE_G1_AUTHORITY,
  clientId: import.meta.env.VITE_G1_CLIENT_ID,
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
