import type { ReactNode } from 'react';

interface StatusMessageProps {
  title?: string;
  tone?: 'info' | 'error' | 'success';
  children: ReactNode;
}

/** Mensaje de estado anunciado a lectores de pantalla (carga, vacío, error o éxito). */
export function StatusMessage({ title, tone = 'info', children }: StatusMessageProps) {
  return (
    <div className={`status status--${tone}`} role={tone === 'error' ? 'alert' : 'status'}>
      {title && <p className="status__title">{title}</p>}
      <p>{children}</p>
    </div>
  );
}
