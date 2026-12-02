import { existsSync, readFileSync } from 'node:fs';
import { fileURLToPath, URL } from 'node:url';
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// El acuerdo exige HTTPS en https://localhost:5173. Se usa el certificado de desarrollo de .NET,
// exportado con "npm run cert" (dotnet dev-certs https --export-path ... --format Pem).
const certFile = fileURLToPath(new URL('./.cert/localhost.pem', import.meta.url));
const keyFile = fileURLToPath(new URL('./.cert/localhost.key', import.meta.url));
const https = existsSync(certFile) && existsSync(keyFile) ? { cert: readFileSync(certFile), key: readFileSync(keyFile) } : undefined;

if (!https) {
  console.warn('Falta el certificado HTTPS de desarrollo. Ejecuta "npm run cert" en frontend/apps/g1-portal.');
}

// En desarrollo se usa el código fuente de la librería para no tener que compilarla antes.
export default defineConfig({
  plugins: [react()],
  resolve: {
    alias: {
      '@g1/auth-react': fileURLToPath(new URL('../../packages/g1-auth-react/src/index.ts', import.meta.url)),
    },
  },
  server: {
    port: 5173,
    strictPort: true,
    ...(https ? { https } : {}),
  },
});
