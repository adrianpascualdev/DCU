# Documentación OpenAPI de la cookie dedicada `__Host-g1.api-session`

- **Fecha**: 2026-12-16
- **Estado**: **confirmado por DEV2 (2026-12-20) e implementado en `openapi.v2.yaml`**: `cookieAuth` representa `__Host-g1.api-session` y la cookie SSO se documenta separada como `ssoCookie`. `openapi.v1.yaml` se conserva sin cambios como contrato histórico.
- **Ámbito**: `specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml`,
  `openapi.v2.yaml`, copia runtime `src/G1.Identity.Mock/OpenApi/ContractDocument.json`
  y pruebas `OpenApiDocumentTests`.

## 1. Comportamiento real del host

1. El selector emite la cookie SSO `__Host-g1.session` (`HttpOnly`, `Secure`,
   `SameSite=Lax`). Su principal contiene la persona y `browser_id`, pero no
   `sid`.
2. Al completar `/connect/authorize`, el host crea la sesión en `ISessionService`
   y emite la cookie dedicada `__Host-g1.api-session` (`G1.Session`), con
   `sub`, `sid` y el vínculo `browser_id` firmado.
3. Los endpoints de usuario autentican la cookie dedicada contra el almacén de
   sesiones en cada petición. Una cookie SSO sin cookie dedicada no resuelve
   `/me` (`401 identity.session.invalid`).
4. `G1.Smart` prioriza `Authorization` (Bearer) sin fallback a cookie; después
   usa la cookie dedicada si está presente y, por último, la cookie SSO para
   los flujos que la requieren.
5. La cookie dedicada es de sesión de navegador (sin `Expires` persistente) y
   su vigencia absoluta y por inactividad la gobierna el servidor. Las
   escrituras autenticadas con cookie requieren antiforgery.

## 2. Estado actual de OpenAPI

Ambos contratos declaran:

```yaml
components:
  securitySchemes:
    cookieAuth:
      type: apiKey
      in: cookie
      name: __Host-g1.session
      description: >-
        Cookie de sesión HttpOnly, Secure y SameSite=Lax para los endpoints de usuario
        existentes. Las escrituras requieren antiforgery. ...
```

La descripción no distingue la cookie SSO de la cookie dedicada de la API y el
campo `name` apunta a `__Host-g1.session`, que el host ya no acepta sola en
`/me`. Por tanto, la documentación OpenAPI actual **no refleja con exactitud**
el nombre de la cookie que autentica los endpoints de usuario.

Pruebas afectadas si se actualiza el contrato:

- `tests/G1.Identity.ContractTests/OpenApiDocumentTests.cs` afirma
  `cookieAuth.name == "__Host-g1.session"`.
- `src/G1.Identity.Mock/OpenApi/ContractDocumentInvariants.cs` exige que
  existan `cookieAuth` y `bearerAuth`, pero no fija el nombre.
- `scripts/export-openapi.sh` debe regenerar `ContractDocument.json` y
  comprobar la equivalencia runtime.
- `oasdiff` v1→v2, Redocly y `check-openapi-breaking.sh` deben repetirse.

## 3. Propuesta concreta (sin aplicar)

Mantener la clave de requisito `cookieAuth` para no romper consumidores que
referencian el nombre del esquema; cambiar solo el nombre de la cookie y la
descripción en v1 y v2:

```yaml
    cookieAuth:
      type: apiKey
      in: cookie
      name: __Host-g1.api-session
      description: >-
        Cookie de sesión dedicada de la API, HttpOnly, Secure y SameSite=Lax.
        Se emite al completar la autorización y se valida contra el almacén de
        sesiones en cada petición. Es independiente de la cookie SSO
        __Host-g1.session del selector. Las escrituras requieren antiforgery.
        Si la petición incluye Authorization, se valida como Bearer y no hay
        fallback a cookie.
```

Ajustes complementarios propuestos:

1. Actualizar la descripción de `getCurrentIdentity` en v1/v2 para indicar que
   la cookie dedicada y el Bearer de la misma sesión producen la misma
   identidad.
2. Actualizar `OpenApiDocumentTests` para exigir
   `cookieAuth.name == "__Host-g1.api-session"` y mantener las aserciones de
   `bearerAuth`.
3. Regenerar `src/G1.Identity.Mock/OpenApi/ContractDocument.json` con
   `scripts/export-openapi.sh all` si se aprueba el cambio.
4. Revisar `contracts/MIGRATION-v2.md` (fila de cookie de sesión) y
   `docs/g1/validacion-fase-a.md` (mención histórica de `__Host-g1.session`)
   para distinguir SSO de cookie de API.
5. No usar el cambio para declarar cumplimiento de T083/T090/T093 ni para
   ocultar una discrepancia de scopes.

## 4. Decisión pendiente

El nombre público de la cookie en OpenAPI y el cambio de contrato asociado
requieren coordinación con DEV2/DEV5. Hasta entonces se mantiene el contrato
vigente sin modificar y esta nota deja constancia de la desviación.
