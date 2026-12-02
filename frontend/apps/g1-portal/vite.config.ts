import { fileURLToPath, URL } from 'node:url';
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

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
  },
});
