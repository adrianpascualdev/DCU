# Propuesta para DEV1: `mock_token_scenario`

## Estado

Propuesta de revisión para la integración de T049. No modifica
`contracts/openapi.v1.yaml` ni amplía la superficie pública de OIDC.

## Uso de pruebas

`mock_token_scenario` es un parámetro de `POST /connect/token` reservado para
pruebas controladas del mock. Solo se acepta cuando se cumplen todas estas
condiciones:

- El entorno es `Development` o `Testing`.
- El grant es `authorization_code` con PKCE S256 válido.
- El cliente está incluido en `Identity:Testing:EdgeCaseTokenClients`.
- El valor coincide exactamente con uno de los escenarios aprobados.

En cualquier otro caso, el servidor devuelve un error OAuth estándar. No hay
ningún endpoint alternativo de emisión de tokens y el parámetro se rechaza en
el grant `refresh_token`.

## Escenarios

| Valor | Efecto limitado al access token |
| --- | --- |
| `token.expired` | Emite un JWT con `exp` anterior al momento actual fuera de la tolerancia de reloj. |
| `token.revoked` | Emite un JWT válido y revoca su entrada persistida de OpenIddict mediante el identificador interno `oi_tkn_id`. |
| `token.wrong-audience` | Emite un JWT con `aud=mock-wrong-audience`. |
| `token.invalid-signature` | Altera la firma del JWT emitido para que falle frente al JWKS publicado. |

Los escenarios no alteran el ID token, el refresh token, la sesión ni otras
emisiones. El flujo normal permanece sin cambios.

## Semántica de revocación

Para `token.revoked`, el JWT se firma normalmente y se conserva válido para un
consumidor externo que valide de forma local con JWKS hasta `exp`. En cambio,
`/connect/userinfo` consulta el estado de OpenIddict y responde `401` con
`WWW-Authenticate: Bearer error="invalid_token"` para ese mismo JWT.

Esta diferencia reproduce el límite contractual de revocación de JWT sin
introspección: G1 puede rechazarlo en su propio servidor, mientras que los
consumidores externos no observan la revocación solo con JWKS.

## Propuesta contractual para revisión

No publicar el parámetro en OpenAPI v1: es un mecanismo exclusivo de fixtures
de desarrollo y pruebas, protegido por entorno y lista blanca de cliente.

Si DEV1 decide documentarlo, la adición debe limitarse a la guía de consumo de
desarrollo y declarar explícitamente que no es parte del contrato intergrupal,
no se habilita en producción y no sustituye Authorization Code + PKCE.
