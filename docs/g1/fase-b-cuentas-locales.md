# Fase B: cuentas locales (propuesta en revisión)

Registro, verificación de correo, login con contraseña y recuperación, sobre ASP.NET Core Identity (ADR-0001). Está **desactivado por defecto**: sin la configuración de abajo, el host se comporta como en la fase A. No cambia el contrato OpenAPI 2.0.0 ni lo que usan G2, G3 y G4.

## Probarlo

Desde `src/G1.Identity.Mock`, en PowerShell:

```powershell
$env:Identity__LocalAccounts__Enabled = 'true'
$env:Identity__LocalAccounts__MessageDirectory = "$env:TEMP\g1-correos"
$env:Identity__LocalAccounts__DatabasePath = "$env:TEMP\g1-fase-b.db"
dotnet run
```

1. Abre `https://localhost:7180/identity/account/register` y crea una cuenta.
2. Abre el enlace del último fichero de `g1-correos` (los correos son simulados) y confirma.
3. Inicia sesión desde una aplicación cliente: `/connect/authorize` lleva ahora a la página de login.

Sin `DatabasePath`, las cuentas se pierden al reiniciar.

## Cómo encaja

- El código está en `src/G1.Identity.Mock/Accounts/`. Una cuenta son sus credenciales (`LocalAccount`) y un perfil en `MockPersonas` con el mismo `userId`, así que `/me`, los tokens y los contratos intergrupales funcionan sin cambios.
- Una cuenta nueva recibe solo el rol `supporter`, que en G1 no concede permisos ni acceso a recursos protegidos. `amr` vale `pwd`.
- El selector, `mock_persona`, la lista de personas y el reset no alcanzan a las cuentas registradas.
- Los enlaces de los correos usan el emisor configurado (`Identity:Issuer` u `OIDC_AUTHORITY`).

## Seguridad

- Contraseñas de 12 a 128 caracteres, guardadas con el hash de ASP.NET Core Identity. Se rechazan las muy previsibles.
- Bloqueo de 15 minutos tras 5 fallos y límite de envíos por IP.
- Las respuestas no dicen si un correo está registrado. El login da el mismo mensaje para correo inexistente, contraseña incorrecta, cuenta bloqueada y correo sin confirmar; en este último caso, el titular recibe un enlace nuevo.
- **Limitación conocida:** el tiempo de respuesta podría delatar si una cuenta existe, y no se ha medido. Afecta al login (solo se envía correo si falta confirmar), al registro (una cuenta nueva se guarda en la base de datos y una existente no) y a la recuperación (solo se envía correo si la cuenta existe).
- **Requisito para un proveedor de correo real:** usar una cola de envío asíncrona, de forma que la respuesta HTTP no dependa del envío.
- Cambiar la contraseña revoca las sesiones de G1 y la cookie SSO. Un token ya emitido sigue valiendo en otras API hasta su `exp`.
- `MessageDirectory` contiene enlaces de un solo uso: no debe ser público.

## Valores provisionales que debe decidir el equipo

| Decisión | Valor provisional |
| --- | --- |
| D-007, menores | Solo se registran mayores de 18 años, por declaración propia. |
| D-007, teléfono y términos | No se piden todavía. |
| D-010, correo | Simulado en ficheros para la entrega (acordado). El envío real se configura implementando `IAccountMessageSender`. |
| ADR-0002, base de datos | SQLite opcional, creado con `EnsureCreated`, sin migraciones. |

## Pendiente

- Segundo factor (D-006), verificación de teléfono y registro de menores: fuera de la entrega salvo que el profesor los exija.
- Página para que el administrador del club asigne los siete roles comunes, con autorización y auditoría. `sports_manager` lo asigna G2; `kit_staff` y `communications_staff`, G4. La creación del primer administrador la define DEV1. En `Production` tampoco se cargan los catálogos de roles y permisos.
- Migraciones y sesiones persistentes. Las claves de firma ya lo son si se configura `Identity:Deployment`.
- Pruebas de navegador automáticas de estas páginas. El 21 de diciembre de 2026 se revisaron con Chromium y axe-core mediante un recorrido que no está en el repositorio: flujo completo, teclado, 320 px y modos claro y oscuro. Falta un lector de pantalla y Firefox.
