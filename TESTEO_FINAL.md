# Testeo final — Power BI + IA 1.3.0

Fecha: 29 de diciembre de 2026. Entorno: Windows x64 del equipo de desarrollo; no es una PC limpia.

## Resultados

| Comprobación | Resultado |
| --- | --- |
| Suite existente de la aplicación | 173 aprobadas, 0 fallidas; incluye 17 de carga de datos y 17 del asistente de informes |
| Inicio guiado y ejecución del preparador | 13 aprobadas, 0 fallidas |
| Notificaciones | 7 aprobadas, 0 fallidas |
| Script de requisitos | 6 aprobadas, 0 fallidas; instalación simulada, sin instalar software |
| Detección real de herramientas en esta PC | 11 componentes detectados, todos OK |
| Sesión ChatGPT existente | Comprobada por el CLI, sin tarea de IA ni generación de informes |
| Base incluida | PBIP limpio copiado a estado de prueba; TMDL cargado por MCP, 0 tablas, 0 medidas y 0 relaciones |
| Validación visual de la base en Desktop | Aprobada: esquema PBIR sin errores ni advertencias, apertura en Desktop y captura revisada de Inicio; base vacía esperada |
| Instalación, actualización y desinstalación de 1.3.0 | Aprobadas: ruta con espacios, integridad SHA256, arranque, actualización y conservación de datos reales |

El inicio guiado se prueba con sesión y detección simuladas para no instalar software ni cambiar las cuentas del equipo. Las pruebas del preparador ejecutan PowerShell real contra scripts de prueba aislados: rutas con espacios, fallo de proceso y cancelación. Se comprueba que no se guarda SetupComplete sin verificaciones, que los reintentos funcionan y que las carpetas y plantillas personalizadas válidas se conservan. La base incluida no contiene tablas, medidas, fuentes, credenciales, caché ni datos de ejemplo. La página Inicio está intencionalmente vacía.

## Evidencia reproducible

- `dotnet run --project tests/PowerBI.IA.Tests -c Release`
- `dotnet run --project tests/PowerBI.IA.Tests -c Release -- --setup-tests`
- `dotnet run --project tests/PowerBI.IA.Tests -c Release -- --notification-tests`
- `dotnet run --project tests/PowerBI.IA.Tests -c Release -- --check-setup-environment` (lee componentes y sesión existentes; no inicia sesión ni genera contenido)
- `powershell -NoProfile -ExecutionPolicy Bypass -File packaging/Test-Requisitos.ps1`
- `packaging/Test-Installer.ps1` usa estado de prueba y se niega a reemplazar una instalación ya registrada.
- Logs de esta ejecución en `artifacts/tests-1.3.0.log` y `artifacts/setup-tests-1.3.0.log`.

## Límites

No se descargaron ni instalaron todas las dependencias desde cero en una PC limpia. No se probó un proxy corporativo, un reinicio, la denegación real de UAC ni un inicio de sesión nuevo en navegador con otra cuenta. No se ejecutó una generación completa de un informe real con Codex. Las verificaciones automáticas no garantizan la disponibilidad de cuota de la cuenta ni sustituyen la revisión del informe final en Power BI.

## Plantilla: alcance y persistencia

| Comprobación | Resultado y evidencia |
| --- | --- |
| Alcance | Base nueva vacía; ninguna fuente, tabla, medida o dato privado. Cada copia obtiene un logicalId nuevo sin modificar el original. |
| Validez | TMDL cargado por MCP; PBIR validado por CLI; el proyecto abrió en Desktop y se revisó la página Inicio. |
| Cálculos y seguridad | No aplicable: la base no contiene medidas, datos ni roles. |
| Persistencia | Guardada en src/PowerBI.IA/Templates/Base y incluida en el instalador. No se publicó ningún informe ni modelo en Fabric. |

La revisión automática rechazó la eliminación de la captura temporal con el motivo "blocked by policy". Quedó pendiente retirar manualmente la carpeta de prueba `%LOCALAPPDATA%\Power BI Report Authoring\Screenshots\validation-Base-20261230T000427Z-cce27a3c-bac7-4267-8d91-aa9f1b276c36`. No se borraron carpetas compartidas ni archivos del usuario.
