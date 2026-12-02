import { useEffect, useState, type ReactNode } from 'react';
import { useG1Auth } from './useG1Auth.js';

interface G1AuthCallbackProps {
  /** Recibe la ruta a la que volver; normalmente se navega a ella con el router. */
  onComplete: (returnTo: string) => void;
  /** Contenido mientras se completa el login. */
  children?: ReactNode;
  /** Contenido si G1 devolvió un error (por ejemplo, `access_denied`). */
  renderError?: (error: Error) => ReactNode;
}

/** Monta este componente en la ruta `redirectUri` (por defecto, `/callback`). */
export function G1AuthCallback({ onComplete, children = null, renderError }: G1AuthCallbackProps) {
  const { completeLogin } = useG1Auth();
  const [error, setError] = useState<Error | null>(null);

  useEffect(() => {
    let active = true;
    completeLogin()
      .then((returnTo) => {
        if (active) {
          onComplete(returnTo);
        }
      })
      .catch((caught: unknown) => {
        if (active) {
          setError(caught instanceof Error ? caught : new Error(String(caught)));
        }
      });

    return () => {
      active = false;
    };
  }, [completeLogin, onComplete]);

  if (error) {
    return <>{renderError ? renderError(error) : <p role="alert">No se ha podido iniciar sesión: {error.message}</p>}</>;
  }

  return <>{children}</>;
}
