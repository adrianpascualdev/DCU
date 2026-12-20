# T054 — evidencia consolidada de accesibilidad y NVDA

- **Fecha de consolidación**: 2026-12-20
- **Origen DEV5**: `docs/g1/validacion-dev5.md`, sección «Validación manual NVDA — 2026-12-15», incorporada en `a1fce87`/`f790b19` (PR30).
- **Rama de integración**: `dev1/integracion-g1-2.0.0-definitiva`
- **Alcance**: evidencia aportada por DEV5 para T054/SC-008/NFR-005; no se añade evidencia nueva ni se modifica `tasks.md`.

## Evidencia automatizada

- `tests/G1.Identity.E2E/AccessibilitySpecs.cs` con axe-core sobre el selector y las páginas de error 400/403/503.
- Ejecución con `G1_RUN_SELECTOR_E2E=1` y `G1_RUN_SELECTOR_ERROR_A11Y=1`: **7/7 aprobadas en Chromium y 7/7 en Firefox** en la validación de DEV5 sobre `0c65e54` (`docs/g1/validacion-dev5.md`).
- Cubre axe-core/contraste, navegación solo con teclado y foco visible, estados del selector y documentos reales de error 400/403/503 con aserciones de estado HTTP, cabeceras, H1 y texto de recuperación.

## Revisión manual NVDA aportada por DEV5

| Escenario | Observación confirmada | Resultado | Límite documentado |
| --- | --- | --- | --- |
| Error HTTP 400 | Host integrado; Chrome Network mostró 400; NVDA anunció H1 y leyó el mensaje y las instrucciones de recuperación | **Aprobado** | No consta versión de NVDA ni recorrido exhaustivo de foco |
| Selector válido HTTP 200 | NVDA reconoció H1, etiqueta «Persona de prueba», obligatoriedad y cuadro combinado; `Tab` llegó a «Continuar» | **Aprobado en los elementos comprobados** | No se afirma recorrido completo del formulario ni todos los estados de foco |
| Error HTTP 403 | Arnés con `SelectorHostFixture` y persona bloqueada `user.locked`; NVDA reconoció H1 y leyó el mensaje completo | **Aprobado en lectura y navegación** | No consta comprobación manual independiente de Network |
| Error HTTP 503 | Arnés con build no publicado; NVDA reconoció H1 y leyó el mensaje de recuperación | **Aprobado en lectura** | No consta comprobación manual independiente de Network |

- Entorno declarado por DEV5: Windows 11, Google Chrome y NVDA; versión de NVDA no registrada.
- No se guardaron capturas, grabaciones, logs ni transcripciones.
- La revisión manual no sustituye a axe ni a las aserciones HTTP.

## Criterios y valoración

DEV5 documenta en `docs/g1/validacion-dev5.md` que T054, SC-008 y NFR-005 quedan cubiertos en el
alcance local de `0c65e54` y propone marcar T054 como completada. Las limitaciones
manuales constan expresamente; no se declara cubierto todo el formulario ni una
comprobación manual de Network en 403/503.

Esta evidencia se conserva como aportación de DEV5. **No se modifica
`tasks.md` en esta integración**; el cierre formal de T054 y de US6/T057/T092
corresponde a la revisión de DEV5 y del equipo.
