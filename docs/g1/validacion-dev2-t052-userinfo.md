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

## Integración en la rama de PR #41 (2026-12-20)

- **Integración**: fast-forward sobre `fb83f3539ad6b1032b95306e1e573cde176f1dfc`; commits `68b673f` y `c66a25e` conservan autoría e historial (`Roobeeer <furybtw1@gmail.com>`). No se añadieron implementaciones duplicadas.
- **UserInfo**: GET y POST comparten `UserInfoResponse` sin `roles`; ambos devuelven el mismo cuerpo con Bearer válido y `401` vacío con `WWW-Authenticate` para Bearer inválido.
- **Histórico**: `git diff fb83f35..HEAD -- specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml` tiene **0 líneas**; `openapi.v1.yaml` permanece intacto.
- **Build Release**: `G1.Identity.slnx` correcto, **0 avisos / 0 errores**.
- **ContractTests**: **470 total, 469 correctos, 1 omitido (T061), 0 fallos**.
- **CompatibilityTests**: **8/8**.
- **Pruebas enfocadas OpenAPI/runtime/TokenValidation**: **23/23**.
- **Redocly**: v1 válido (5 avisos); v2 válido (6 avisos); 0 errores.
- **oasdiff 1.43.0**: **6/6 diferencias conocidas** (cinco incompatibilidades intencionadas y la corrección del 401 de UserInfo).
- **Exportación OpenAPI**: `export-openapi.sh all` **OK**; ETag del documento publicado `"2B91E2379374124A06D1E5DFA1F8D5997378A2B8A4ECECCA95471A608801E67A"`; v2/copia/runtime y v1 histórico verificados.
- **E2E**: Chromium **28/22/6/0**; Firefox **28/22/6/0**; las 6 omitidas son `AuthorizationFlowSpecs` por no configurar proveedor externo.
- **NuGet / secretos**: sin paquetes vulnerables y sin hallazgos de secretos; `git diff --check` OK.
- **T052**: **permanece abierta**; no se marca como completada y sigue pendiente la validación HTTP éxito/error contra esquema de todas las operaciones.
- **D-022/T090**: conformidad de DEV2 registrada en `conformidades-candidato-final.md`; T090 no se cierra en esta integración.

## Cierre final de T052 (2026-12-21)

Sobre la común `b0f663ecee1100baa4a022a135521078cec5f6dc` se completó la
matriz de las 23 operaciones de `openapi.v2.yaml`:

- `OpenIddictConfigurationTests` provoca fallo propio de discovery y JWKS y
  valida el `500 application/problem+json`; mantiene el `200` contra esquema.
- `PkceFlowTests` valida el `302` de autorización con `Location` y
  `Cache-Control: no-store`, y los errores `400 OAuthError` JSON.
- `TokenValidationTests` valida `/connect/token` 200 con cabeceras y esquema,
  y UserInfo GET/POST 200/401 (cabeceras y cuerpo vacío).
- `RefreshTokenFlowTests` valida revocación 200 vacía y error 400 JSON.
- `LogoutFlowTests` valida GET 200 HTML de confirmación con `Cache-Control`
  y POST 204/302/400 contra `openapi.v2.yaml`; el contrato documenta el
  `200 text/html` añadido de forma aditiva.
- Se corrigieron defectos concretos detectados: cabeceras `no-store` en
  respuestas OIDC, normalización a JSON de errores OAuth no redirigidos y
  validación de entradas de token revocadas en `/me` (con `InvalidTokenTests`).

Resultado final: **T052 cerrada**, matriz **23/23** operaciones con éxito y
error contra esquema; ContractTests **480 total, 479 correctas, 1 omitida
(T061 sin host), 0 fallidas**; `PerformanceTests` aparte **1/1** con p95
**3.652 ms**. `openapi.v1.yaml` permanece sin cambios y `oasdiff` conserva
las seis diferencias conocidas. Véase
[`cierre-final-g1-2.0.0.md`](./cierre-final-g1-2.0.0.md).
