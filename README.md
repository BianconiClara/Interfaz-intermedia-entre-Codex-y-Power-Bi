# Power BI + IA

Aplicación de escritorio Windows 10/11 en C# y WinForms, .NET 8. Usa el Codex CLI instalado y la sesión ChatGPT del usuario. No utiliza una API de OpenAI, no pide claves y no requiere VS Code para operar.

## Entrega instalable 1.3.0

La distribución para el cliente está en `dist/Entrega-1.3.0`: instalador Windows x64, BAT y PowerShell de requisitos, guía y resultados de testeo. Seguí [README_INSTALACION.md](README_INSTALACION.md). El primer inicio ofrece **Preparar mi equipo**: detecta herramientas, instala las que falten, configura una base PBIP limpia incluida y comprueba la sesión ChatGPT después del acceso en el navegador. El usuario solo confirma dónde guardar sus informes. El BAT queda como alternativa de soporte. Las rutas técnicas están en **Configuración avanzada**. Para reconstruir: `build-installer.bat` con Inno Setup 6 y SDK .NET.

## Compilar y ejecutar

Requisitos de desarrollo: SDK .NET compatible con `net8.0-windows`, Windows y acceso a NuGet para restaurar paquetes de referencia/runtime.

```powershell
dotnet build PowerBI.IA.sln -c Release
dotnet run --project src/PowerBI.IA -c Release
dotnet run --project tests/PowerBI.IA.Tests -c Release
dotnet run --project tests/PowerBI.IA.Tests -c Release -- --real-codex
.\publish.bat
```

El último test es optativo: usa la sesión real de Codex, consume su cuota y solicita una respuesta fija sin usar herramientas. Las demás pruebas usan archivos temporales y un proceso simulado; no modifican Power BI.

Publicación autónoma x64: `dist/PowerBI-IA/PowerBI.IA.exe`. Distribuir la carpeta completa. No se usa single-file para mantener los prompts editables y evitar extracción de bibliotecas en tiempo de ejecución. No se instala software automáticamente.

## Arquitectura y estructura

La pantalla principal ofrece **Crear informe desde Excel**. El usuario elige un `.xlsx`, describe el resultado y revisa un plan antes de construir un proyecto nuevo. Las tareas avanzadas de informes existentes están en **Inicio → Otras tareas**.

**Archivos** muestra carpetas físicas por cliente bajo `Settings.FilesFolder`, por defecto `%LOCALAPPDATA%/PowerBI_IA/Archivos/`. No requiere PBIP para crear una carpeta de cliente. Permite subir copias de archivos, navegar subcarpetas, abrir el Explorador y elegir un Excel para el flujo de creación. Un watcher con debounce actualiza la lista cuando cambia la carpeta en Windows; también hay Actualizar. Las colisiones de nombre crean copias numeradas y no sobrescriben archivos.

```text
PowerBI.IA.sln
src/PowerBI.IA/
  Program.cs                    Inicio, manejo de errores y smoke test
  Models/Domain.cs              Clientes, acciones, configuración e historial
  Persistence/LocalStore.cs     JSON local y logs de metadatos
  Services/
    CodexExecService.cs         ICodexService, procesos, JSONL y cancelación
    EnvironmentChecker.cs      Detección de herramientas e inicio de Desktop
    ProjectService.cs          Plantillas, rutas, backups, diferencias y aplicación
    PromptTemplates.cs         Sustitución de variables
    ExcelImportService.cs      Lectura Open XML acotada e importación sin Office
    ExcelBuildValidator.cs     Integridad del Excel, fuentes y evidencia de generación
    ClientFilesService.cs      Carpetas por cliente y carga sin sobrescritura
    WindowsReparsePoints.cs    OneDrive compatible sin seguir symlinks/junctions
  UI/                          Inicio, clientes, acciones, historial, configuración
  Prompts/                     Instrucciones editables por acción
tests/PowerBI.IA.Tests/         Suite ejecutable sin framework externo
publish.bat
README_INSTALACION.md
README_USUARIO.md
```

La interfaz depende de servicios pequeños. `ICodexService` permite agregar posteriormente un adaptador app-server sin cambiar el flujo de tareas. Las tareas siguen usando codex exec. El cartel de cuota consulta únicamente account/read y account/rateLimits/read mediante app-server, sin crear conversaciones ni tareas de IA. JSON evita dependencias de SQLite; las escrituras se hacen mediante archivo temporal y reemplazo. No ejecutar dos instancias simultáneamente sobre la misma configuración.

## Configuración

El primer inicio abre el asistente **Preparar mi equipo → Iniciar sesión con ChatGPT → Comprobar y continuar**. La base PBIP limpia se copia a `%LOCALAPPDATA%\PowerBI_IA\Plantillas\Base-1`; el usuario no elige ejecutables ni skills. Las rutas manuales, las plantillas personalizadas y VS Code opcional están en **Configuración avanzada**. La aplicación detecta Codex en PATH y dentro del paquete npm de `@openai`; utiliza el ejecutable nativo. Detecta Power BI Desktop, incluida Microsoft Store. El asistente verifica la sesión mediante el CLI sin iniciar una tarea de IA ni consumir cuota de generación.

Archivos por usuario: `%LOCALAPPDATA%/PowerBI_IA/`.

- `settings.json`: rutas y estado del asistente.
- `clients.json`: lista de proyectos.
- `excel-reports.json`: solicitudes, planes y estado de informes creados desde Excel.
- `history.json`: resultados, duración, estado y referencia al backup.
- `Logs/`: inicio/final de tareas, identificador del cliente, acción, exit code. No se persisten stdout ni variables de entorno en logs.
- `Backups/<id-cliente>/<fecha-hora-id>/`: copia previa.
- `Work/<id-ejecución>/`: copia aislada que se conserva para revisión y recuperación.
- `Transactions/<id>/`: archivos previos utilizados para recuperar una aplicación de cambios fallida.

Los resultados pueden contener datos contables sensibles. Windows controla el acceso a esta carpeta; no hay cifrado adicional. No incluir credenciales en preguntas ni en archivos del proyecto. La redacción automática cubre patrones comunes de secretos y no reemplaza la revisión del usuario.

## Integración con Codex

Se comprobó localmente `codex exec --help` con Codex CLI 0.179.0. Antes de cada tarea se consultan ayuda, versión y estado de sesión. Se requieren `--json`, `--sandbox`, `--cd` y `--skip-git-repo-check`. Se inicia directamente `codex.exe` con `ProcessStartInfo.ArgumentList`, `UseShellExecute=false`, `CreateNoWindow=true`, stdout/stderr redirigidos y prompt UTF-8 por stdin. Nunca se construye un comando de shell con la pregunta. Se eliminan del entorno del subproceso `OPENAI_API_KEY` y `CODEX_API_KEY`.

Lecturas usan `read-only`, modificaciones usan `workspace-write`, siempre sobre una copia. Los eventos JSONL producen progreso y respuesta final. Un exit code cero sin mensaje final también se trata como error. Cancelar mata el árbol del proceso; no se aplican sus archivos al original. Abrir Codex inicia el login propio de la CLI y puede abrir una consola de autenticación; las tareas normales no abren terminal.

Documentación oficial consultada: [modo no interactivo de Codex](https://learn.chatgpt.com/docs/non-interactive-mode). La ayuda local es la referencia para los argumentos efectivamente utilizados.

## Seguridad y límites

Toda acción WRITE valida el PBIP, pide confirmación, exige que Desktop esté cerrado y crea backup antes de ejecutar. La aplicación no dispone de un Bridge directo que consulte `hasUnsavedChanges`: bloquea conservadoramente si detecta `PBIDesktop.exe`, incluso si tiene abierto otro proyecto. Los prompts también exigen detenerse ante esa señal si una herramienta la devuelve.

Codex trabaja en una copia local. El original no se actualiza hasta que el usuario revise el resultado y la lista de archivos y confirme explícitamente. La aplicación rechaza archivos eliminados y cambios concurrentes detectados por hashes. Los archivos existentes modificados pueden incluir cambios de esquema: el usuario debe revisar y autorizar el resumen. No hay un comparador semántico completo de TMDL ni un motor de autorización por objeto. Fuentes y credenciales están prohibidas en los prompts; las propuestas de Adaptar nuevos datos son solo lectura.

Se rechazan escapes de ruta, enlaces simbólicos, junctions, reparse tags desconocidos y referencias PBIP/PBIR externas al proyecto. Los archivos y carpetas OneDrive normales se permiten al verificar su reparse tag CLOUD..CLOUD_F; su lectura puede requerir descarga y conexión. Un proyecto debe estar en una carpeta propia: no se permite usar el Escritorio, Documentos o la carpeta de usuario completos como proyecto, porque los backups y copias abarcan la carpeta elegida. Las copias excluyen `node_modules`, `skills-for-fabric`, `.git`, `.pbi`, `Backups`, `bin`, `obj`, `.codex`, `.vs`, `auth.json` y archivos `.env`. Se copian PBIP, reporte, modelo y archivos auxiliares, no las cachés locales.

El directorio de trabajo y el sandbox no aíslan servidores MCP externos. Un MCP configurado por el administrador puede tener acceso a modelos vivos o a otras ubicaciones: los prompts prohíben escrituras MCP, pero no es una barrera técnica del servidor. Para datos sensibles, el administrador debe configurar servidores con permisos de solo lectura y revisar sus herramientas. La app no modifica configuración global, no persiste confianza de proyectos ni habilita bypass del sandbox. Puede fallar una tarea si la configuración de seguridad local requiere interacción; se muestra como error.

La validación propia verifica JSON, referencias y rutas; validar DAX, esquema PBIR, datos vivos y capturas depende de las skills/herramientas disponibles para Codex. No se presenta una comprobación sintáctica como validación completa del reporte. Las versiones de Codex pueden variar en permisos y configuración; esta app falla de manera visible si no puede ejecutar.

Restaurar requiere confirmación y Desktop cerrado. Hace otro backup y repone archivos existentes; conserva archivos adicionales para evitar eliminaciones silenciosas. No es una restauración exacta del árbol si se agregaron archivos después del backup. Aplicar cambios prepara copias de recuperación e intenta revertir los archivos si ocurre una excepción; la restauración y la aplicación de múltiples archivos no son transacciones atómicas del sistema de archivos. Ante un corte de energía o un fallo de disco que también impida revertir, recuperar desde el backup. Las copias de trabajo/backups no se purgan automáticamente.

## Plantillas y skills

Crear y guardar un proyecto PBIP real en Desktop. La carpeta maestra debe contener exactamente un `.pbip` en su raíz y sus directorios `.Report` y `.SemanticModel`; todas las referencias locales deben quedar dentro de esa carpeta. Probarla en Desktop antes de usarla. Nunca se modifica al crear clientes. Se copia a `Clientes/<Nombre>/`, se crea `Datos_entrada` y se agregan reglas a `AGENTS.md` sin borrar instrucciones existentes. Los nombres inválidos o reservados de Windows se rechazan.

Guardar Skills for Fabric en una ubicación compartida y configurar esa carpeta; no se duplica por cliente. El prompt informa su ubicación. Un administrador debe preparar los MCP/skills necesarios de antemano. Verificar sistema detecta archivos y referencias; no certifica conexión MCP ni instala/configura herramientas. No hay plantilla de datos ficticios distribuida como si fuera un informe contable funcional.

## Agregar o modificar prompts

El flujo Excel usa `PlanExcelReport.txt` en una ejecución de lectura y `BuildExcelReport.txt` solamente después de que el usuario apruebe el plan en otra interacción. La propuesta se conserva en la configuración local y se escribe como `_brief/report-spec.md` en la copia de construcción. La vista previa inspecciona un máximo de 100 filas, 100 columnas y 25 hojas y muestra hasta 5 filas de ejemplo. Antes de ejecutar Codex, `ExcelDataExporter` lee el libro completo dentro del proceso .NET de la app y genera CSV por hoja y `profile.json` en `.powerbi-ia/excel-data/` de la copia de trabajo. Codex puede leerlos con comandos normales de texto; no necesita Python, Office ni acceso a las APIs .NET desde PowerShell. La extracción conserva valores guardados de fórmulas sin ejecutarlas, informa fechas/estilos y marca cobertura completa solo si termina con el mismo hash de origen. Límites: libro100MB, ZIP512MB, XML100MB, 250000 filas, 256 columnas, 100 hojas y salida64MB; si se exceden, falla claramente, sin presentar datos truncados como completos. Los auxiliares internos se excluyen de backups, diferencias y aplicación de cambios. `.xls` debe convertirse a `.xlsx`.

Una propuesta bloqueada conserva su texto en `LastPlan`, explica por qué Crear informe no está habilitado y permite Reintentar lectura. Solo una respuesta final explícita LISTO con propuesta visible habilita la aprobación; no se infiere desde la prosa. El texto puede revisarse o cambiarse sin crear otro cliente. `ApprovedPlan` se asigna al pulsar Crear informe, no al recibir una propuesta bloqueada. Los proyectos se guardan como `.pbip` junto a `.Report` y `.SemanticModel`, y deben abrirse/revisarse en Power BI Desktop.

Desde la versión1.1.2, `ExcelReportBuildService` construye el modelo, las páginas y la revisión final en ejecuciones separadas. Comprueba cambios reales de TMDL, fuente final, páginas y visuales antes de avanzar; la plantilla intacta no cuenta como generación. Una etapa puede solicitar CONTINUAR cuando guardó progreso, con una sola continuación automática (máximo dos rondas); un bloqueo explícito, un error CLI, falta de progreso o cancelación detienen la secuencia. El libro y AGENTS se comprueban después de cada ejecución. Las herramientas de escritura usan Node/editores instalados, sin depender de Python; el wrapper Windows `.cmd` evita cambiar políticas de PowerShell.

Las ejecuciones de escritura usan un override local de proceso `--config model_reasoning_effort="high"`, conservando el modelo seleccionado y sin modificar `config.toml`; las consultas de lectura conservan el esfuerzo configurado del usuario. El argumento se contrastó con la ayuda instalada y el patrón de la [documentación oficial de reparación con Codex](https://developers.openai.com/cookbook/examples/codex/build_iterative_repair_loops_with_codex). La generación de archivos offline y la revisión visual posterior se distinguen: la ausencia de un Desktop abierto no interrumpe cada edición pequeña y nunca se declara una captura que no ocurrió.

Los errores conservan la respuesta de Codex y las limitaciones del manifest mediante `BuildFailureDetails`, en lugar de reemplazarlas por una frase genérica. El último directorio de construcción se guarda en `LastBuildWorkFolder`. La aplicación recuerda el cliente seleccionado. Un plan ya aprobado puede retomarse con Continuar creación sin pedir de nuevo la misma aprobación.

La construcción de un cliente nuevo permite retirar artefactos de ejemplo copiados de `.Report` y `.SemanticModel` bajo la autorización de Crear informe. Se conserva backup. La aplicación bloquea cambios a AGENTS, archivos de entrada y otros archivos ajenos al informe. El manifest `_brief/excel-build-result.json` debe declarar estado, hash y ruta final del Excel, páginas, comprobaciones y limitaciones. El validador confirma los archivos y la conexión directa al Excel final, evita fuentes temporales/externas y rechaza validaciones fallidas. Las declaraciones de Codex no sustituyen verificar el modelo y los datos en Desktop; no se afirma que una revisión estructural sea una prueba semántica. Duplicar o restaurar un cliente Excel vuelve a exigir preparación para no mostrar los ejemplos de plantilla como resultado final.

Editar `Prompts/*.txt` junto al ejecutable sin recompilar. Variables: `{{CLIENT_NAME}}`, `{{PROJECT_PATH}}`, `{{SKILLS_PATH}}`, `{{USER_REQUEST}}`. Excel agrega `{{DATA_FILE_PATH}}`, `{{STAGED_DATA_FILE_PATH}}`, `{{WORKBOOK_SUMMARY}}`, `{{APPROVED_PLAN}}`, `{{DATA_FILE_SHA256}}`. La sustitución usa un único paso y no reinterpreta marcadores dentro de textos del usuario o de celdas. Para agregar una acción nueva, agregar una entrada en `Models/Domain.cs` y el archivo con el mismo `Key`. Elegir explícitamente modo lectura o escritura. Las preguntas nunca se ejecutan como comandos de Windows.

## Verificación visual

```powershell
src/PowerBI.IA/bin/Release/net8.0-windows/PowerBI.IA.exe --smoke artifacts/smoke
```

Abre realmente la ventana con estado aislado, guarda `inicio.png` y `smoke.txt` y se cierra. No usa la configuración del usuario. La suite incluye detección PBIP, copia, exclusiones, backups, prompts, persistencia, nombres, parsing, conflictos, aplicación, stdin literal y cancelación. Ver `artifacts` para resultados de la ejecución realizada durante el desarrollo.
