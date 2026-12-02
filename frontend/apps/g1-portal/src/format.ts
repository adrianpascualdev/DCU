const dateTimeFormat = new Intl.DateTimeFormat('es-ES', { dateStyle: 'medium', timeStyle: 'short' });

/** Fecha y hora local legible a partir de una fecha ISO 8601 en UTC. */
export function formatDateTime(isoDate: string): string {
  return dateTimeFormat.format(new Date(isoDate));
}

/** Etiquetas en castellano del catálogo v1 de roles, para no depender de una petición al pintar. */
const roleLabels: Record<string, string> = {
  club_admin: 'Administrador del club',
  sports_manager: 'Gestor deportivo',
  coach: 'Entrenador',
  player: 'Deportista',
  tutor: 'Familia o tutor',
  member: 'Socio',
  sponsor: 'Patrocinador',
  supporter: 'Simpatizante',
  kit_staff: 'Personal de material',
  communications_staff: 'Personal de comunicación',
};

/** Etiqueta del rol; un código desconocido se muestra tal cual. */
export function roleLabel(code: string): string {
  return roleLabels[code] ?? code;
}
