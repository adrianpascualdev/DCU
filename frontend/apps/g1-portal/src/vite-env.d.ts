/// <reference types="vite/client" />

interface ImportMetaEnv {
  readonly VITE_OIDC_AUTHORITY: string;
  readonly VITE_G1_CLIENT_ID: string;
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}
