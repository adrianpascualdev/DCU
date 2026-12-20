# Consulta a DEV2/DEV5 — nombre público de `cookieAuth` en OpenAPI

- **Fecha**: 2026-12-16
- **Rama local**: `dev1/fix-logout-cookie-dedicada` (sin publicar)
- **Estado**: **respondida por DEV2 (2026-12-20)**: `cookieAuth` representa `__Host-g1.api-session`; la cookie SSO se documenta por separado como `ssoCookie`. Aplicado en `openapi.v2.yaml`; `openapi.v1.yaml` preservado.
- **Referencia técnica**: [`analisis-openapi-cookie-dedicada.md`](./analisis-openapi-cookie-dedicada.md)

## Contexto verificado

El host emite dos cookies distintas:

- `__Host-g1.session`: cookie SSO del selector, sin `sid`.
- `__Host-g1.api-session`: cookie de sesión dedicada de la API, firmada con
  `sub`, `sid` y vínculo `browser_id`, validada contra el almacén de sesiones.

Los contratos `openapi.v1.yaml` y `openapi.v2.yaml` declaran actualmente:

```yaml
cookieAuth:
  type: apiKey
  in: cookie
  name: __Host-g1.session
```

Por tanto, la documentación OpenAPI no identifica la cookie que autentica los
endpoints de usuario y no menciona la cookie dedicada. No se ha cambiado el
contrato ni la copia runtime `ContractDocument.json`.

## Consulta concreta

Se solicita a DEV2/DEV5 confirmación de la siguiente propuesta, que conserva la
clave de seguridad `cookieAuth` para no romper a consumidores que referencian
ese nombre de esquema:

1. Cambiar en `openapi.v1.yaml` y `openapi.v2.yaml` únicamente:
   - `components.securitySchemes.cookieAuth.name` a
     `__Host-g1.api-session`;
   - la descripción de `cookieAuth` para indicar cookie de sesión dedicada,
     `HttpOnly`, `Secure`, `SameSite=Lax`, validación contra el almacén de
     sesiones, independencia de la cookie SSO `__Host-g1.session`, antiforgery
     en escrituras y ausencia de fallback cuando hay `Authorization`.
2. Ajustar la descripción de `getCurrentIdentity` para reflejar la
   equivalencia cookie dedicada/Bearer de la misma sesión.
3. Actualizar `tests/G1.Identity.ContractTests/OpenApiDocumentTests.cs` y
   regenerar `src/G1.Identity.Mock/OpenApi/ContractDocument.json` con
   `scripts/export-openapi.sh all`.
4. Repetir Redocly v1/v2, oasdiff 1.0→2.0, `export-openapi.sh check` y
   `check-openapi-breaking.sh`.

Alternativa si no se desea cambiar el `name` del esquema existente: mantener
`name: __Host-g1.session` y documentar explícitamente que se trata de la cookie
SSO, añadiendo un segundo esquema para la cookie dedicada y actualizando las
operaciones de usuario. DEV1 considera preferible la primera opción porque
describe la credencial realmente aceptada por los endpoints de usuario y evita
introducir un esquema redundante.

## Respuesta solicitada

Confirmar si se aprueba el cambio de `name`/`description` manteniendo la clave
`cookieAuth`, o indicar la alternativa preferida. Hasta recibir respuesta no se
modificará el contrato ni la copia runtime en la rama definitiva.
