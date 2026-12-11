# Cierre DEV2 — identidad G1

Validación local del 9 de diciembre de 2026 sobre `dev2/authentication`, base `47b5c8c` y cambios locales de FR-062. Hitos: servidor real G1 el 9 de diciembre, inicio de integración intergrupal el 14 y entrega definitiva el 22. Estas evidencias del mock no acreditan el despliegue del servidor real ni la conformidad 2.0.0.

## T032: flujo real del selector

Con los assets del selector publicados y el host `G1.Identity.Mock` arrancado en `Development` en `https://localhost:7180`, ejecutar las [secciones 4–6 del quickstart](../../specs/001-g1-identidad-contrato-mock/quickstart.md#4-flujo-authorization-code--pkce) en la misma sesión de Bash. En la comprobación se ejecutaron los bloques de autenticación de la sección 4 con Git Bash y se usó Python para inspeccionar el JSON de las secciones 5 y 6. Para reproducir la evidencia basta con registrar estados HTTP, nombres de campos y los claims `iss` y `aud`; no copiar los archivos temporales ni su contenido de autenticación.

- Selector: GET `200`, selección POST `303`, autorización reanudada `302` al callback registrado; `state` coincide.
- Canje Authorization Code + PKCE S256: `200`. Access token con `aud=identity-api`; ID token con `aud=cli_mock_spa`; ambos con `iss=https://localhost:7180/`.
- `/api/v1/identity/me` con Bearer: `200` y `Cache-Control: no-store`; presentes los campos de identidad y sesión documentados. Sin credencial y con Bearer inválido: `401` en la comprobación focalizada previa.
- `/connect/userinfo` con Bearer: `200`, campos `sub`, `name`, `email`, `email_verified`.

## FR-062: Authority, issuer y JWKS

La precedencia es `Identity:Authority` > `OIDC_AUTHORITY` > `Identity:Issuer`. La prueba `AuthorityConfigurationIsConsistentAcrossOptionsDiscoveryAndTokens` verifica la igualdad entre las opciones del mock, el servidor y la validación OpenIddict, el `issuer` de discovery y el `iss` de ambos tokens. El emisor efectivo usa la URI absoluta canónica: para una autoridad en la raíz incluye la barra final. Los consumidores deben comparar el `iss` con el `issuer` publicado, sin eliminar esa barra.

En Kestrel local se configuraron `Identity__Authority=https://identity.example.test` e `Identity__Issuer=https://legacy.example.test`. Las dos consultas a discovery publicaron `issuer=https://identity.example.test/`:

- Con el Host local, `jwks_uri=https://localhost:7180/.well-known/jwks.json`; la ruta respondió `200` con una clave pública.
- Con el Host público simulado sobre HTTPS local, `jwks_uri=https://identity.example.test/.well-known/jwks.json`; la consulta local a la ruta con ese Host también respondió `200` con una clave pública. No se verificó DNS, TLS ni conectividad públicos.

**Condición para consumidores externos:** el `jwks_uri` se construye a partir del origen de la petición, no de `Authority`. Si el backend ve el Host público y el esquema HTTPS, discovery anuncia una URL de JWKS pública. Si el proxy cambia el Host o termina TLS y reenvía por HTTP, no queda garantizado: no se encontró procesamiento de cabeceras reenviadas en el host revisado. Antes de integrar el 14 de diciembre, la comprobación desde la red consumidora debe consultar discovery por la autoridad pública, comprobar su `issuer` y abrir el `jwks_uri` exacto con validación TLS, sin sustituir el host ni desactivar la validación del certificado.

## Matriz HTTP de `/api/v1/identity/me`

Ejecución previa contra el host local: **7 de 12** resultados coincidieron con lo esperado. Cinco desviaciones:

- `g2-web`, `aud=deportiva-api`: observado `200`; esperado `401`.
- `g3-web`, `aud=socios-api`: observado `200`; esperado `401`.
- `g4-web`, `aud=g4-api`: observado `200`; esperado `401`.
- Escenario `token.wrong-audience`, `aud=mock-wrong-audience`: observado `200`; esperado `401`.
- `g3-service`, Client Credentials, `aud=identity-api`: observado `401`; esperado `403`. El endpoint deniega el acceso, pero devuelve un estado distinto del contrato.

El ID token usado como Bearer recibió `401` como se esperaba. Las desviaciones de aceptación HTTP se trasladan a DEV4 para la integración; no invalidan por sí mismas la comprobación de emisión de audiencias.

## Estado de aceptación

- **T032 cerrada:** selector real, canje PKCE, `/me` y `userinfo` verificados.
- **T043 cerrada:** `LogoutFlowTests` en Release, 19/19. Cubre confirmación GET, POST protegido, redirección permitida, rechazo de redirección inválida y revocación. Esta evidencia es del logout OIDC, independiente del logout REST de la matriz.
- **T067 cerrada:** `TokenAudienceTests` en Release, 2/2. Cubre audiencias de access/ID y rechazo por un consumidor con audiencia distinta. D-016 sigue abierta.
- **T080 cerrada en local:** `IntegrationClientsTests` cubre el registro separado de los cinco clientes intergrupales y la configuración sin secretos de despliegue en el repositorio.
- **T081 cerrada en local:** pruebas de discovery, firma, scopes, audiencias y grants de emisión. La accesibilidad del JWKS público requiere la comprobación de despliegue indicada arriba.
- **T082 bloqueada:** tras `git fetch origin`, `origin/dev3/users-persistence` en `3067a9d` no publica `UserPermissionAssignment` ni una fuente de concesiones directas en el código revisado (T084/D-018).
- **T083 abierta:** existen pruebas de emisión y validación, pero el rechazo cruzado en el host real incumple SC-014. La denegación del servicio no devuelve el `403` previsto y T082 impide cerrar la parte de permisos por audiencia. No se da por aceptado el conjunto SC-013/SC-014/SC-017.

Evidencia previa: build Release sin errores ni avisos, ContractTests 356 correctas y una omitida, CompatibilityTests 7/7. E2E Chromium: 14 correctas y 9 omitidas; Firefox: 13 correctas, un fallo y 9 omitidas. El fixture de DEV5 duplica `GET /connect/authorize` y provoca una `AmbiguousMatchException`; queda pendiente de coordinación con DEV5. No se repitió la batería completa para este cierre documental.
