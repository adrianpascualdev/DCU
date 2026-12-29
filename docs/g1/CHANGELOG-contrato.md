# Historial del contrato de identidad G1

Contratos versionados en `specs/001-g1-identidad-contrato-mock/contracts/`:
[`openapi.v1.yaml`][openapi] (`1.0.0`, histórico) y [`openapi.v2.yaml`][openapi2]
(`2.0.0`, vigente en el mock). La versión del documento no es la versión de la ruta:
G1.md fija las rutas en `/api/v1/identity`.

## 2.0.0 — contrato vigente del mock

Alinea el contrato con el acuerdo de integración [`G1.md`][g1] v1.1. Es
incompatible con la 1.x: cambia clientes, audiencias, permisos, refresh tokens
y códigos de error. Las rutas siguen en `/api/v1/identity` porque así lo fija el
acuerdo. El mock integrado en la PR #41 sirve la 2.0.0 en `/openapi/v1.json`:
21 rutas y 23 operaciones, frente a las 19 operaciones de la 1.0.0 histórica.
Publicar el contrato no implica la aceptación formal de todas las tareas ni
la validación con proveedores o consumidores externos.

### Correcciones del mock

- 2026-12-21: la sesión SSO dura 30 minutos de inactividad, como la sesión de G1
  (D-004). Antes caducaba a los 5 minutos y el selector volvía a aparecer al
  renovar el access token. El contrato no cambia.
- 2026-12-21: los tokens de persona incluyen `roles` como lista, según la sección
  7 del contrato: siempre en el access token y, con el scope `profile`, en el ID
  token. Antes solo se emitía `role` en el access token; se conserva por
  compatibilidad. El contrato no cambia.

### Ampliaciones compatibles

- 2026-12-27: cinco personas ficticias de socio para los escenarios de cuotas de
  G3: `member.senior`, `member.adult`, `member.young`, `tutor.member` (tutor y
  socio) y `sponsor.member` (patrocinador y socio). Todas activas, mayores de
  edad y con correo verificado y consentido. El mock pasa de 16 a 21 personas;
  la primera página por defecto (`pageSize=20`) ya no las trae todas, así que
  para listarlas hay que pedir `pageSize=100`. No cambian rutas ni esquemas.
- 2026-12-21: `g4-web` puede solicitar `deportiva.api` y `socios.api`, en tokens
  separados, para la aplicación conjunta de G4. No cambian rutas, esquemas ni el
  resto de clientes, y la configuración anterior de `g4-web` sigue siendo válida.

### Nuevo

- Clientes `g2-web`, `g3-web` y `g4-web` (públicos, Authorization Code + PKCE
  S256, `token_endpoint_auth_method=none`, sin secreto ni refresh tokens) y
  `g3-service` y `g4-service` (confidenciales, Client Credentials, nunca en
  navegador).
- Audiencias `identity-api`, `deportiva-api`, `socios-api` y `g4-api`, con sus
  scopes. Cada access token tiene una sola audiencia; JWT RS256 con validación
  de `iss`, `aud`, firma, `exp`, `nbf`, scopes y permisos.
- `GET /api/v1/identity/users/{userId}/verification` (G3),
  `GET /api/v1/identity/me/delegations/{subjectUserId}` (G2 y G3) y
  `POST /api/v1/identity/contacts/lookup` (G4), con auditoría y minimización.
- Permisos de servicio explícitos por audiencia:
  `identity.users.verify`, `identity.contacts.read`,
  `deportiva.scope.read`, `deportiva.integration.read`,
  `socios.quota.status.read`, `socios.events.read` y
  `socios.recipients.resolve`.
- Metadatos `x-oauth-clients`, `x-audiences`, `x-service-permissions` y
  `x-permission-model` en el contrato.
- POST de `/connect/userinfo`, ya admitido por el host, documentado junto con
  GET. Ambos usan `401` sin cuerpo con `WWW-Authenticate`; UserInfo no publica
  `roles`. La corrección del `401` es la sexta diferencia de `oasdiff`, además
  de los cinco cambios intencionados descritos en [`MIGRATION-v2.md`][migracion].
- `GET /connect/logout` documenta su respuesta real `200 text/html` de
  confirmación (con `Cache-Control: no-store`), sin revocar la sesión hasta el
  POST protegido con antiforgery. Es un cambio aditivo que no altera las seis
  diferencias estrictas de `oasdiff`.

### Cambiado

- Los roles ya no conceden permisos. `RolePermission` no se usa para rellenar
  el claim `permissions` de los tokens intergrupales; los permisos son
  concesiones explícitas.
- Códigos de error: los endpoints existentes **conservan `identity.*`**; los
  tres contratos intergrupales usan `INVALID_REQUEST`, `UNAUTHENTICATED`,
  `FORBIDDEN`, `USER_NOT_FOUND`, `DELEGATION_NOT_FOUND` y `RATE_LIMITED`.
  `INTERNAL_ERROR` no se publica porque G1.md no lo enumera. La equivalencia
  está en [`MIGRATION-v2.md`][migracion].
- La API distingue tokens de servicio (Client Credentials, sin `sid` ni roles
  de persona) de tokens de usuario (PKCE, con `sid` y sesión validada).
- Se retira `identity.admin` del catálogo; estaba reservado y no habilitaba
  ningún endpoint. Se añaden `identity.users.verify` e
  `identity.contacts.read`.
- El catálogo de roles conserva `code`, `label`, `description` y `assignable`.
  La distinción entre roles comunes y de módulo se documenta en prosa; no se
  añaden `kind` ni `ownerModule` porque G1.md no los define.

### Conservado deliberadamente

- `cli_mock_spa` como fixture interno del mock, solo en `Development`/`Testing`.
  **No es un cliente web intergrupal** y no debe usarse en G2, G3 o G4.
- La autenticación por cookie para los endpoints de usuario existentes, junto
  con Bearer. G1.md no elimina ese transporte y D-001 sigue abierta; no se
  debilitan las validaciones de sesión.
- `g2-web` mantiene exclusivamente `openid profile deportiva.api` y no puede
  solicitar `identity.api` mientras D-019 siga pendiente (decisión DEV2 del
  2026-12-20).
- El contrato histórico `openapi.v1.yaml` se conserva sin cambios. En la
  `2.0.0`, `cookieAuth` representa la cookie dedicada
  `__Host-g1.api-session` y la cookie SSO `__Host-g1.session` se documenta
  separada como `ssoCookie`. El cambio de nombre de cookie en `cookieAuth` es
  incompatible respecto a `1.0.0` y queda registrado en `MIGRATION-v2.md`.

### Eliminado

- Refresh tokens y `offline_access` para los clientes intergrupales.
- La audiencia provisional única para todos los access tokens.
- El uso de la matriz rol-permiso como fuente del claim `permissions`.

### Punto abierto

La delegación exige el token del tutor con audiencia `identity-api`, pero el
backend de G2 o G3 recibe un token de su propia audiencia. Falta acordar cómo
obtiene ese token (por ejemplo, un segundo flujo interactivo con
`identity.api`). Se registra como D-019 y no se resuelve por implementación.

### Ámbito documentado, no implementado

G1.md atribuye a G1 contactos consentidos, relación tutor-menor, licencias,
seguros y expediente federativo oficial. La constitución atribuye parte de ese
alcance a G2 y exige aprobación explícita para ampliarlo. Se documenta como
propuesta (D-020 y D-021), sin implementar funcionalidades fuera de los tres
endpoints acordados.

## 1.0.0

Versión de `info.version` del [contrato normativo][openapi], OpenAPI `3.1.0`,
revisado el **24 de noviembre de 2026** (`x-reviewed-at`). Es la referencia
inicial de **fase A** para G2, G3 y G4. El catálogo y la audiencia de acceso
de G1 son provisionales. La versión del documento no implica que todas las
operaciones estén disponibles en el host.

### Superficie definida

- OIDC/OAuth: descubrimiento y JWKS, Authorization Code con PKCE S256,
  canje y refresh rotativo, userinfo propio, revocación y logout del
  proveedor. La única vía contractual de emisión es `/connect/token`.
- API `/api/v1/identity`: identidad propia (`/me`), resúmenes mínimos y
  consulta por lote, sesiones propias, logout de API y catálogos.
- Fixtures de personas y reset sin token para `Development`/`Testing`.
  Datos ficticios y volátiles, según la excepción de persistencia anotada
  en `x-persistence-exception`.

En la rama revisada, Swagger/OpenAPI, sesiones/logout de API, catálogos y los
endpoints de identidad `/me`, `/summary` y `/lookup` están implementados y
cubiertos por las pruebas de contrato. Los tres exigen una sesión activa: sin
credencial devuelven `401 identity.session.required`; con una sesión revocada,
caducada, ajena o inexistente, `401 identity.session.invalid`; y `/summary` o
`/lookup` sin su permiso, `403 identity.permission.denied`. Las pruebas de
contrato verifican `Cache-Control: no-store` en las respuestas
correspondientes; falta comprobarlo en el host integrado. La integración del
host normal con el proveedor OIDC y un Bearer real sigue pendiente; el `404`
observado en el host temporal de DEV2 en la validación de fase A del 1 de
diciembre de 2026 es histórico. La [matriz de cobertura][cobertura] detalla
qué falta para el recorrido autenticado y la validación de las
operaciones. La [validación de fase A][validacion] recoge el flujo con el
proveedor OAuth del mock de DEV2 en un entorno temporal, sin incorporarlo a
esta rama. Esta versión no incluye el servidor OAuth definitivo, registro o
verificación reales, recuperación, 2FA, administración de usuarios,
introspección ni contacto de terceros.

> **Nota de coordinación:** los acuerdos de integración G1 v1.1 ya están
> incorporados como contrato propuesto `2.0.0` en `openapi.v2.yaml` y en esta
> entrada. No forman parte de la versión `1.0.0` ni se presupone su
> implementación en runtime; la 1.0.0 se conserva como referencia histórica.

### Estado de las decisiones

| Estado | Decisiones que afectan a esta versión |
| --- | --- |
| Resueltas para fase A | **D-002:** catálogo provisional de 10 roles y 3 permisos de G1, con denegación por defecto. **D-003:** cada módulo resuelve sus ámbitos por `userId`. **D-004:** vigencias aprobadas solo para desarrollo y pruebas. **D-017:** G1 expone contacto propio; G4 obtiene el de terceros de G3, pendiente de su contrato. |
| Alcance parcial | **D-005:** v1 no ofrece introspección. La revocación de sesión y refresh debe ser efectiva en G1 en la siguiente validación; un JWT ya emitido puede conservar validez hasta `exp` fuera de G1. La estrategia de producción sigue abierta. |
| Excepción ratificada | **D-009 / [ADR-0002][adr2]:** el equipo G1 ratificó InMemory para desarrollo, demostración y pruebas académicas el 25 de noviembre de 2026. La persistencia definitiva y las migraciones siguen pendientes. |
| Abiertas | **D-001:** BFF o SPA. **D-012:** consentimiento de primera parte. **D-014:** duración definitiva de la convivencia. **D-016:** audiencias definitivas; en v1 `identity-api` es provisional para el access token de G1 y el ID token usa el `client_id`. |
| Propuesta | **[ADR-0001][adr1]:** arquitectura del servidor propio OAuth/OIDC con ASP.NET Core Identity y OpenIddict, pendiente de ratificar para fase B. |

El [registro de decisiones][decisiones] conserva los estados y propuestas
completos. Esta versión no aprueba nuevas relaciones tutor–menor, roles
adicionales ni navegación común.

## Política de cambios

1. Propón los cambios en la especificación y el contrato y acuerda su
   alcance con G1 y los consumidores afectados.
2. Publica los cambios aditivos compatibles en `v1` y anúncialos aquí.
   Los consumidores deben ignorar campos desconocidos y tratar los permisos
   desconocidos como no concedidos.
3. Si el cambio rompe compatibilidad, publica `/api/v2`, prepara una nota
   y plan de migración, avisa a G2/G3/G4 y acuerda un periodo explícito de
   convivencia. El [contrato][contrato] cita un semestre o la duración del
   curso como mínimo recomendado; la ventana definitiva sigue abierta en
   [D-014][d014]. Esta entrada no anuncia una `v2` ni una retirada de `v1`.
4. Valida OpenAPI 3.1, ejecuta las pruebas de contrato y compara con
   `oasdiff`. CI ejecuta `oasdiff` contra la rama común para detectar cambios
   incompatibles. Actualiza el README del contrato, la [guía de consumo][guia],
   este historial y los ejemplos según el cambio.

**Revisión:** DEV1 confirmó el 2026-12-21 la exactitud contractual de la entrada `1.0.0`, la política de versionado, la entrada `2.0.0` y la documentación del logout GET/POST frente a `openapi.v2.yaml`, `MIGRATION-v2.md` y la guía de consumo. La revisión no modifica las decisiones abiertas ni declara conformidades externas.

[openapi]: ../../specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml
[openapi2]: ../../specs/001-g1-identidad-contrato-mock/contracts/openapi.v2.yaml
[g1]: G1.md
[migracion]: ../../specs/001-g1-identidad-contrato-mock/contracts/MIGRATION-v2.md
[contrato]: ../../specs/001-g1-identidad-contrato-mock/contracts/README.md
[cobertura]: ../../tests/G1.Identity.ContractTests/README.md
[decisiones]: ../decisions/pending-decisions.md
[adr1]: ../decisions/ADR-0001-servidor-oauth-propio-identity-openiddict.md
[adr2]: ../decisions/ADR-0002-inmemory-persistencia-academica.md
[d014]: ../decisions/pending-decisions.md#d-014-política-de-deprecación-de-versiones
[guia]: guia-consumo-identidad.md
[validacion]: validacion-fase-a.md
