# ADR-0003: Contrato intergrupal 2.0.0 y permisos explícitos

- **Estado**: Propuesto — pendiente de revisión del equipo y de implementación
- **Fecha**: 2026-12-07
- **Decisores**: equipo G1 (DEV1–DEV5) con G2, G3 y G4
- **Alcance**: clientes OAuth, audiencias, scopes, permisos y contratos intergrupales de G1
- **Relacionado**: [`docs/g1/G1.md`](../g1/G1.md), [`spec.md`](../../specs/001-g1-identidad-contrato-mock/spec.md), [`openapi.v2.yaml`](../../specs/001-g1-identidad-contrato-mock/contracts/openapi.v2.yaml), [`MIGRATION-v2.md`](../../specs/001-g1-identidad-contrato-mock/contracts/MIGRATION-v2.md), [ADR-0001](./ADR-0001-servidor-oauth-propio-identity-openiddict.md)

## 1. Contexto

El acuerdo de integración G1.md v1.1, fechado el 2 de diciembre de 2026, cierra las decisiones de clientes, audiencias, scopes y permisos entre G1 y los módulos G2, G3 y G4. La especificación y el contrato 1.0.0 no modelaban esos acuerdos: usaban un único cliente de desarrollo, una audiencia provisional y una matriz rol-permiso que rellenaba el claim `permissions`.

El equipo necesita un contrato estable para implementar sin deducir permisos de roles ni compartir clientes. Al mismo tiempo, la constitución exige que cualquier ampliación de alcance se especifique y apruebe, y que no se debilite la seguridad ni la trazabilidad.

## 2. Decisión

1. Publicar un contrato OpenAPI **2.0.0 propuesto** en `contracts/openapi.v2.yaml`, conservando `openapi.v1.yaml` como referencia histórica y las rutas `/api/v1/identity`.
2. Registrar cinco clientes intergrupales:
   - `g2-web`, `g3-web` y `g4-web`: públicos, Authorization Code + PKCE S256, `token_endpoint_auth_method=none`, sin secreto ni refresh tokens.
   - `g3-service` y `g4-service`: confidenciales, Client Credentials, nunca en navegador, secreto externo.
   - `cli_mock_spa`: fixture interno separado, solo `Development`/`Testing`.
3. Usar una audiencia por access token: `identity-api`/`identity.api`, `deportiva-api`/`deportiva.api`, `socios-api`/`socios.api` y `g4-api`/`g4.api`.
4. Separar roles y permisos: los roles no conceden permisos; `RolePermission` no se usa para rellenar el claim `permissions` de los tokens intergrupales. Los permisos de servicio son concesiones explícitas por audiencia; los permisos internos de usuario se asignan explícitamente (D-018).
5. Especificar los tres contratos intergrupales: verificación de identidad (G3), delegación tutor-menor (G2/G3) y contactos consentidos (G4).
6. Mantener la cookie de sesión para los endpoints de usuario existentes y no debilitar sus validaciones. Los tokens de servicio no llevan `sid` ni roles de persona.
7. Adoptar los códigos de error de G1.md **solo en los tres contratos intergrupales** (`INVALID_REQUEST`, `UNAUTHENTICATED`, `FORBIDDEN`, `USER_NOT_FOUND`, `DELEGATION_NOT_FOUND`, `NOT_FOUND`, `RATE_LIMITED`). Los endpoints existentes conservan `identity.*`. No se publica `INTERNAL_ERROR` porque G1.md no lo enumera; la API existente mantiene `identity.internal_error`.

## 3. Consecuencias

### Positivas

- G2, G3 y G4 tienen un contrato explícito de clientes, audiencias, scopes y permisos.
- Se elimina la elevación implícita de privilegios por roles.
- Los servicios no necesitan una sesión de usuario y los usuarios no reciben permisos de servicio.
- La 1.0.0 queda disponible para trazabilidad y comparación.

### Negativas y riesgos

- La 2.0.0 es incompatible: cambia clientes, refresh, audiencias y permisos, y añade códigos de error en los contratos intergrupales. Los endpoints existentes conservan `identity.*`.
- El runtime actual sigue en 1.0.0; existe una brecha documentada hasta completar T073–T093.
- La delegación requiere un token `identity-api` que el backend de G2/G3 no recibe hoy (D-019).
- La ampliación de alcance (licencias, seguros, expediente federativo) puede contradecir la constitución y requiere D-020.
- El endpoint de contactos amplía la superficie de datos personales y exige consentimiento y auditoría (D-021).
- La revocación de permisos no es inmediata en APIs que validan JWT localmente; se propone documentarla y probarla (D-022).

### Neutrales

- Las rutas no cambian a `/api/v2`; la versión `2.0.0` es la del documento OpenAPI.
- `cli_mock_spa` se conserva como fixture interno, no como cliente intergrupal.

## 4. Alternativas consideradas

- **Mantener la 1.0.0 y añadir campos aditivos**: no refleja el cambio de audiencias, permisos ni clientes y oculta las rupturas.
- **Cambiar las rutas a `/api/v2`**: contradice G1.md y rompe consumidores sin necesidad.
- **Un cliente compartido para G2/G3/G4**: prohibido por el acuerdo y contrario al aislamiento por módulo.
- **Permisos derivados de roles**: contradice G1.md y la denegación por defecto.
- **Eliminar la cookie de sesión**: no lo exige el acuerdo y debilitaría el soporte existente; D-001 sigue abierta.

## 5. Implementación

La implementación se reparte en T073–T093 de `tasks.md`:

- DEV1: contrato, especificación, migración, CI y validación.
- DEV2: clientes, discovery, emisión, claims, audiencias y Client Credentials.
- DEV3: permisos explícitos de usuario, persistencia, fixtures, `/me` y endpoints.
- DEV4: políticas, autorización, auditoría, sesiones y revocación.
- DEV5: aceptación de US6, pruebas pendientes y adaptación mínima del frontend/guía.

No se declara implementada hasta que el código, las pruebas y la validación de runtime estén integrados. Las pruebas de la 1.0.0 no se debilitan para simular conformidad.

## 6. Referencias

- [`docs/g1/G1.md`](../g1/G1.md)
- [`spec.md`](../../specs/001-g1-identidad-contrato-mock/spec.md)
- [`plan.md`](../../specs/001-g1-identidad-contrato-mock/plan.md)
- [`openapi.v1.yaml`](../../specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml)
- [`openapi.v2.yaml`](../../specs/001-g1-identidad-contrato-mock/contracts/openapi.v2.yaml)
- [`MIGRATION-v2.md`](../../specs/001-g1-identidad-contrato-mock/contracts/MIGRATION-v2.md)
- [`pending-decisions.md`](./pending-decisions.md)
