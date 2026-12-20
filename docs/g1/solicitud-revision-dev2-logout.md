# Solicitud de revisión DEV2 — antiforgery de logout

- **Fecha**: 2026-12-13
- **Candidato**: `dev1/integracion-g1-2.0.0-final@3ba9b13` (código `4ed511b`)
- **Archivo**: `src/G1.Identity.Mock/Auth/RestoreLogoutConfirmationRequestHandler.cs`
- **Commit**: `4ed511b7cb9a2986274445b36312a0269fcaa976`
- **Ámbito**: OAuth/OIDC, logout RP-initiated y confirmación antiforgery.
- **Estado**: **cambio aplicado y CONFORME por DEV2 (2026-12-14).** Se conserva sin cambios.

## 1. Contexto

La composición DEV1 aprobada (`AddIdentityHostAuthentication()`) establece `G1.Smart` como esquema por defecto. Con esa composición real, el POST de `/connect/logout` devolvía `error: invalid_request` en el 100 % de los flujos de confirmación.

Sin la corrección, en el candidato:

- `LogoutFlowTests`: **11 de 19 fallos**, todos con `400 Bad Request` / `invalid_request`.
- Los fallos aparecen en el POST de confirmación, no en el GET que genera el formulario.

Con la corrección:

- `LogoutFlowTests`: **19/19**.
- `G1.Identity.ContractTests`: **410 total, 409 correctos, 1 omitido, 0 fallos**.
- `dotnet test --solution` (Chromium): **446 total, 439 correctos, 7 omitidos, 0 fallos**.

## 2. Causa

`RestoreLogoutConfirmationRequestHandler` valida el token antiforgery durante `ExtractEndSessionRequestContext`. La validación antiforgery se vincula a `HttpContext.User`. Con `G1.Smart` como esquema por defecto, el GET de confirmación genera el token con la identidad de la cookie, pero en el POST la cookie todavía no se había autenticado cuando se ejecutaba la validación. GET y POST usaban identidades distintas y el token se rechazaba.

## 3. Cambio aplicado

```diff
+            // La validación antiforgery se vincula a la identidad de HttpContext.User.
+            // Con G1.Smart como esquema por defecto, la cookie debe autenticarse antes
+            // de validar el token para que GET y POST usen la misma identidad.
+            var authentication = await httpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
+            if (authentication.Succeeded && authentication.Principal is not null)
+            {
+                httpContext.User = authentication.Principal;
+            }
+
             try
             {
                 await _antiforgery.ValidateRequestAsync(httpContext).ConfigureAwait(false);
             }
...
-            var authentication = await httpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
             var userId = authentication.Principal?.FindFirst(OpenIddictConstants.Claims.Subject)?.Value;
```

No se elimina ni se relaja `ValidateRequestAsync`. Solo se autentica la cookie antes de validar y se reutiliza el mismo resultado para `userId`.

## 4. Evidencia

| Prueba | Sin el cambio | Con el cambio |
| --- | --- | --- |
| `LogoutFlowTests` | 11/19 fallos (`400 invalid_request`) | **19/19** |
| `LogoutPostRejectsMissingAntiforgeryAndReusedRequestContext` | fallo | **correcta** |
| `LogoutConfirmationCannotBeUsedFromAnotherBrowser` | fallo | **correcta** |
| `G1.Identity.ContractTests` | 410/398/11/1 | **410/409/1/0** |

La prueba de rechazo de antiforgery ausente/reutilizada sigue pasando: el cambio no abre un bypass, solo alinea la identidad usada por el token.

## 5. Solicitud expresa a DEV2

> Se solicita revisión y conformidad explícita sobre el cambio en `RestoreLogoutConfirmationRequestHandler.cs` (`4ed511b`). El cambio afecta a OAuth/OIDC y al logout RP-initiated. Confirmad que:
>
> 1. autenticar la cookie antes de `ValidateRequestAsync` es el orden correcto con `G1.Smart` como esquema por defecto;
> 2. no se debilita la validación antiforgery ni la revocación de sesión;
> 3. el uso de `authentication.Principal` para `userId`/`browser_id` es equivalente al comportamiento previsto;
> 4. no existe una alternativa preferida en DEV2 (por ejemplo, resolver la identidad desde el `HttpContext` ya autenticado o cambiar el orden del pipeline).
>
> Hasta recibir esa conformidad, el cambio se mantiene en la rama de integración y **no se publica ni se abre PR**.

## 6. Respuesta de DEV2

DEV2 revisó el candidato remoto `693551d` y dio **conformidad expresa** al fix `4ed511b` el 2026-12-14. La revisión confirma el orden de autenticación de la cookie antes de `ValidateRequestAsync`, la reutilización de `authentication.Principal` y la ausencia de bypass.

Además, DEV2 solicitó dos pruebas adicionales, ya incorporadas en `LogoutFlowTests`:

- cambio de persona entre el GET y el POST de confirmación;
- POST con cookie SSO y `Authorization` simultáneamente, comprobando que no hay confusión de identidades ni revocación de una sesión ajena.

El conjunto de logout queda en **21/21** sin modificar las 19 aserciones originales. Con el diseño C, la suite de contrato queda en **423/422/1** y la solución completa en **459/452/7**.
