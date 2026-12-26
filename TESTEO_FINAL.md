# Testeo final — Power BI + IA 1.2.0

Fecha: 25 de diciembre de 2026. Entorno: Windows x64, usuario de desarrollo; no es una máquina virtual limpia.

## Resultados

| Comprobación | Resultado |
| --- | --- |
| Suite completa de la aplicación | 173 aprobadas, 0 fallidas |
| Compilación Release y publicación autónoma win-x64 | Correctas |
| Construcción del instalador con Inno Setup 6.4.3 | Correcta |
| Instalación real por usuario en ruta con espacios | Correcta |
| Registro de desinstalación en Windows | Correcto |
| Integridad del contenido instalado | 481 archivos de publicación comparados por SHA256, coincidentes |
| Apertura de la app instalada | Correcta; seis pantallas capturadas |
| Actualización automática de archivos agregados desde fuera de la app | Correcta |
| Reinstalación sobre la misma carpeta | Reemplaza archivos de programa y conserva archivos ajenos |
| Desinstalación real | Retira ejecutable y registro; conserva archivos ajenos |
| Datos del usuario real | settings.json, clients.json, history.json y excel-reports.json conservan sus hashes |
| Sintaxis de scripts PowerShell | Correcta |
| Ejecución del BAT con -CheckOnly | Código 0; herramientas detectadas en el equipo actual |
| Exclusión de Power BI Desktop del instalador y de las acciones de instalación | Comprobada; solo se detecta la instalación existente |
| Datos privados en el payload | No se encontraron auth.json, settings.json, clients.json, .env, Excel, PBIX ni PBIP privados |
| Historial de validaciones de desarrollo | VALIDACION.md se excluye del instalador; la entrega incluye este reporte final |

La suite cubre validación e importación de Excel, rutas y copias, backup/restauración, lectura completa, construcción por etapas, recuperación, gestión de clientes/archivos, integración simulada de Codex y carga de datos, y navegación del asistente a diferentes escalas de pantalla. Las pruebas de interfaz usan ventanas de prueba y clics de mouse; no generan informes de producción.

## Evidencia para desarrollo

- `artifacts/final-tests-1.2.0.txt`: salida completa de la suite.
- `artifacts/build-installer.txt`: publicación y compilación del instalador.
- `artifacts/installer-test-1.2.0.txt`: pruebas de instalación, actualización y desinstalación.
- `artifacts/installer-test-*/`: logs del instalador y capturas de la app instalada con estado de prueba aislado.
- `packaging/Test-Installer.ps1`: prueba reproducible; se niega a ejecutarse si ya hay una instalación de la app registrada para ese usuario.

## Alcance pendiente en la PC del cliente

No se reinstalaron Node.js, Git ni Codex en una PC limpia, ni se probó un reinicio o un proxy corporativo. El BAT se ejecutó en modo de comprobación sobre este equipo, que ya tiene esas herramientas. La prueba de instalación valida el paquete y la aplicación publicada, no garantiza la instalación de dependencias en todos los entornos.

No se inició una nueva sesión de ChatGPT ni se consumió cuota para construir un informe real en esta ronda de empaquetado. La plantilla PBIP aprobada y la sesión del cliente se configuran en su PC. La aceptación final del flujo con datos reales requiere crear un informe de prueba, comprobar cifras, carga y guardado en su Power BI Desktop.

El instalador de la app no tiene firma digital. La distribución es Windows x64; ARM64, Linux y macOS no se validaron. El instalador no modifica Power BI Desktop y no elimina los datos del usuario al desinstalar.
