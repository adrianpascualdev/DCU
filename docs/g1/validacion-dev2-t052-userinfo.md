# DEV2 — UserInfo y actualización del alcance T052

- **Fecha**: 2026-12-20
- **Base**: `dev1/integracion-g1-2.0.0-definitiva@fb83f3539ad6b1032b95306e1e573cde176f1dfc`
- **Rama de trabajo**: `dev2/fix-userinfo-contract-t052-pr41`
- **Alcance**: resolver la discrepancia de roles de UserInfo, documentar el POST ya soportado y alinear T052 con OpenAPI 2.0.0. B1–B3 no se reimplementan.

## Decisión sobre roles en UserInfo

No se encontró requisito normativo que ordene emitir `roles` desde `/connect/userinfo`:

- `docs/g1/G1.md` declara `roles` como claim de los tokens y separa roles de permisos, pero no especifica `roles` como respuesta de UserInfo.
- D-003 y la especificación exigen que `/me` entregue `roles` y `permissions`; la aclaración D-017 limita UserInfo a los datos del usuario autenticado y deriva los contactos de terceros a G3.
- `openapi.v1.yaml` conserva UserInfo con `sub`, `name` y, bajo `email`, `email`/`email_verified`; su ejemplo no incluye `roles`.
- El runtime de `OidcEndpoints.UserInfoAsync` ya filtra y serializa `sub`, `name`, `email` y `email_verified`; no agrega roles.

**Corrección mínima**: retirar `roles` únicamente de la descripción, ejemplo y `UserInfoResponse` en OpenAPI v2. No se toca la emisión de claims de roles en tokens ni `/me`; no se añaden claims ni scopes.

## GET y POST

`OidcEndpoints.RegisterEndpoints` mapea ambos verbos para `/connect/userinfo`. La v2 publicaba solo GET, por lo que había una laguna de contrato real. Se añadió POST a OpenAPI v2 como operación `postUserInfo`, con Bearer en `Authorization` y formulario URL-encoded vacío requerido. Se probó que GET y POST, con el mismo access token, devuelven el mismo cuerpo y cumplen `UserInfoResponse`.

Para un bearer inválido, ambos verbos producen `401`, cuerpo vacío y `WWW-Authenticate`; la v2 se corrigió para describir la respuesta real. La v1 histórica queda intacta. Esta diferencia adicional de `oasdiff` es una corrección pre-publicación del contrato v2 frente a una promesa de cuerpo `application/problem+json` que el runtime no emite; no introduce cambio de comportamiento.

## T052: alcance y correspondencia

- **Contrato vigente**: `openapi.v2.yaml`, 23 operaciones en 21 rutas.
- **Histórico**: `openapi.v1.yaml`, 19 operaciones en 18 rutas, sin modificaciones.
- `OpenApiDocumentTests.HistoricalV1OperationsRemainAvailableInCurrentV2Contract` verifica la conservación de las 19 operaciones por método/ruta y enumera exactamente las cuatro adiciones de v2: tres operaciones intergrupales y POST UserInfo.
- `OpenApiDocumentTests.AllContractOperationsHaveSuccessAndErrorExamples` comprueba ejemplos para las 19 operaciones históricas y las 23 vigentes.
- `README.md` presenta la matriz de 23 operaciones y su estado de validación HTTP/esquema.
- Las cinco diferencias incompatibles previstas (clientes, grants/refresh y cookie `cookieAuth`) siguen en `MIGRATION-v2.md`. La revisión añade la corrección documentada del media type 401 de UserInfo; el control estricto `check-openapi-2.0.sh` espera las seis diferencias exactas y rechaza cualquier otra.

**T052 permanece sin marcar como completada**: la matriz identifica respuestas HTTP que aún no tienen aserción éxito/error contra esquema para cada operación. La prueba de ejemplos y la prueba de correspondencia no sustituyen esa cobertura.

## Validación local registrada

- Build Release de `G1.Identity.ContractTests` y sus dependencias: **correcto, 0 avisos/0 errores**.
- `G1.Identity.ContractTests`: **470 total; 469 correctas, 1 omitida, 0 fallidas**. Única omitida: `PerformanceTests.CurrentIdentityP95IsBelow200MillisecondsAfterWarmup` (T061 requiere `G1_ME_ORIGIN` y un Bearer real).
- Pruebas dirigidas (`ClaimsTransformationTests`, `TokenValidationTests`, `IntegrationAuthorizationTests`, `RefreshTokenFlowTests`, `DedicatedSessionCookieTests`, `LogoutFlowTests`): **93/93 correctas; 0 omitidas**.
- `G1.Identity.CompatibilityTests`: **8/8 correctas**.
- `OpenApiDocumentTests`, `SwaggerAvailabilityTests` y `TokenValidationTests`: **23/23 correctas** en la ejecución enfocada, incluidas las comprobaciones GET/POST, respuestas sin roles, contrato y runtime publicado.
- Redocly 2.83.0: v2 válido (6 avisos preexistentes/documentados, 0 errores); v1 válido (5 avisos, 0 errores).
- `scripts/check-openapi-2.0.sh` con oasdiff 1.43.0: **6/6 diferencias documentadas**, ninguna inesperada.
- `scripts/export-openapi.sh all`: **correcto**; copia incrustada y respuesta de `/openapi/v1.json` coinciden con v2, v1 histórico conservado, Swagger/ETag/304/CSP verificados.
- Build de `G1.Identity.slnx`: no ejecutable en este entorno por `FileNotFoundException` de `Microsoft.VisualStudio.SolutionPersistence`; los builds Release de los proyectos ContractTests, Mock y CompatibilityTests sí pasaron.
- `git diff --check`: **OK** después de las ediciones finales.

Estos son resultados locales del worktree de esta rama. No son resultados de CI remota en esta rama; todavía no está publicada ni integrada en la PR #41.
