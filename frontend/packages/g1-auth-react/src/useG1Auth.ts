import { useContext } from 'react';
import { G1AuthContext, type G1AuthContextValue } from './G1AuthProvider.js';

/** Acceso a la sesión de G1. Debe usarse dentro de `<G1AuthProvider>`. */
export function useG1Auth(): G1AuthContextValue {
  const context = useContext(G1AuthContext);
  if (!context) {
    throw new Error('useG1Auth debe usarse dentro de <G1AuthProvider>.');
  }

  return context;
}
