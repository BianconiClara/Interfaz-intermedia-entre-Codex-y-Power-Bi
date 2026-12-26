# Validación de la entrega

## Corrección 1.1.4: actualizar y guardar al abrir desde la app

El usuario solo pulsa **Abrir informe**. La app identifica la ventana y el modelo exactos del PBIP, lee el Excel guardado con el cliente, crea un backup y ejecuta una actualización completa de datos local. Comprueba las filas de todas las tablas M importadas y evalúa las medidas existentes, guarda desde Desktop y confirma que existe una caché de datos no vacía. Después recarga únicamente la vista del reporte, con `reloadModelDefinition: false` y comprobación previa de ausencia de cambios sin guardar, para mostrar los datos actualizados. No cambia definiciones de modelo, fuentes, credenciales ni seguridad.

La creación de archivos termina en `FilesReady`; no se confunde con datos cargados. `Ready` requiere una verificación de carga y guardado. Los registros anteriores sin esa verificación también pasan por la carga al abrir, sin regenerar el informe. Los fallos o la cancelación dejan disponible **Reintentar carga**. Cada apertura solicitada actualiza los datos, incluso si había caché previa. Si el Excel del informe cambió, se valida y se captura su hash actual antes de actualizar; se comprueba de nuevo al terminar. No se modifica el Excel.

Componentes: C# / .NET 8 WinForms, Power BI Desktop instalado, Desktop Bridge y Node locales, PowerShell del sistema y ADOMD suministrado con Desktop. No se instaló software, no se agregaron claves API ni se alteraron políticas de ejecución o configuración global. Los auxiliares se incorporan como recursos de la aplicación; los argumentos variables viajan como JSON por stdin. El procesamiento usa exclusivamente `refresh` de datos sobre la base local identificada, sin comandos de creación, reemplazo, eliminación ni cambios de definición. Las consultas de comprobación son de solo lectura. La app espera respuestas estructuradas de Desktop ocupado, sin confundirlas con otra ventana.

Comprobaciones:

- Build Release: **cero errores, cero advertencias** (`artifacts/automatic-open-build-final.txt`).
- Suite completa: **156 aprobadas, cero fallidas** (`artifacts/automatic-open-tests-final.txt`). Incluye 16 casos de carga: NoData, apertura que fuerza actualización, caché conservada, Excel/modelo/caché cambiados, ventana equivocada, cambios sin guardar, fuente distinta, tablas vacías, error de permisos, tiempo agotado, actualización vieja, falta de caché, cancelación, Excel modificado durante la carga y Desktop ocupado.
- Prueba real en copia nueva aislada, sin caché: carga y guardado, cierre y apertura nueva; **420 ventas, 30 clientes, 12 productos, 730 fechas y 8 medidas comprobadas**. La apertura nueva devolvió `COLD_REOPEN_PASSED`; Excel con hash conservado. Evidencia: `artifacts/automatic-data-cold-reopen.txt`.
- Actualización al abrir sobre una copia ya cargada y recarga de la vista: `artifacts/automatic-refresh-on-open-real-final.txt`. Las pruebas no cambian los clientes registrados ni los informes reales.

La prueba real utilizó el Excel de demostración existente. No certifica resultados contables de otros libros ni reemplaza la revisión de negocio o presentación. Los errores de permisos o credenciales, las ventanas equivocadas y los cambios sin guardar bloquean la carga; no se omiten para producir una confirmación falsa. La distribución del Escritorio se conserva por versión y el acceso directo se actualiza a 1.1.4, manteniendo las versiones anteriores.

## Corrección 1.1.3: avanzar desde Estilo con el escalado de Windows

Se reprodujo el recorte de «Siguiente» en Estilo usando DPI nativo de 120 (125%) y eventos de mouse. El contenedor principal del asistente tenía una columna de tamaño automático; al escalar una página nueva, el ancho de sus hijos superaba el espacio disponible y desplazaba el botón fuera de la ventana. Las pruebas anteriores usaban un proceso sin el mismo modo DPI que la aplicación y no detectaban ese caso.

Se fija la columna al 100% del espacio disponible y se completa el layout después de escalar. También se ajusta la ventana al área útil del monitor al abrir, terminar un redimensionamiento o cambiar DPI. El contenido mantiene desplazamiento; el pie con Atrás/Siguiente permanece accesible. No se cambia la validación de entrada ni el consentimiento.

La prueba de regresión inicia con PerMonitorV2, como la aplicación, y verifica que el botón quede dentro de la ventana y del área útil del monitor. Recorre las nueve combinaciones de tipo y diseño, deja el foco en el campo opcional y comprueba que Siguiente muestre el resumen con la selección correcta y Crear informe siga bloqueado sin consentimiento. En el DPI nativo se ejercitan eventos de mouse; a 125%/150% simulados se comprueba navegación y geometría con clics programáticos. Evidencia: `artifacts/wizard-mouse-regression.txt` y `artifacts/wizard-smoke/native-dpi120-*.png`. El DPI nativo de 150% y el movimiento entre monitores distintos siguen pendientes de prueba.

La versión corregida se publica en una carpeta nueva del Escritorio y el mismo acceso directo «Power BI + IA» pasa a abrirla. Se conserva la distribución anterior. La configuración, los clientes, los Excel y los informes existentes no se migran ni se borran.

Build Release: cero errores y cero advertencias (`artifacts/style-navigation-build.txt`). Suite completa: **140 aprobadas, cero fallidas** (`artifacts/style-navigation-tests.txt`), con las nueve combinaciones en cada recorrido de interfaz. El arranque de la publicación corregida se verifica en estado aislado con `--smoke`, en `artifacts/style-navigation-published-smoke/`.

## Asistente de tres pasos — 22/12/2026

Se conservan C# / .NET 8 WinForms, la autenticación habitual de Codex, sandbox, backups, copia de trabajo, validadores y revisión de la propuesta antes de construir. El asistente usa área de cliente de 960×640, lateral de 200 px, botones de 52 px como mínimo y contenido desplazable cuando falta espacio. La navegación Datos → Estilo → Crear conserva lo ingresado. El consentimiento es obligatorio antes de preparar el cliente o enviar datos a la IA.

Los nombres se comparan sin distinguir mayúsculas, marcas diacríticas ni espacios repetidos. Las sugerencias requieren selección explícita. Cada informe nuevo recibe una carpeta y un identificador propios dentro del cliente; los registros y rutas anteriores se conservan. Se usa el contenedor ya excluido `.powerbi-ia` para mantener los informes hermanos y los documentos nuevos fuera del alcance de las copias y aplicaciones de cambios del informe anterior. Las bibliotecas anteriores no se trasladan. El historial nuevo identifica el informe; la restauración de registros anteriores resuelve el informe por la carpeta de su backup.

La validación de entrada arroja `ArchivoInvalidoException`, muestra un mensaje rojo con solución y no crea carpetas de cliente con una entrada inválida. Comprueba extensión, firma y XML completo del paquete, incluso después de las primeras cien filas de la muestra. Se conservan los límites de tamaño, protección contra DTD/enlaces y cancelación. No se ejecutan fórmulas ni se modifica el Excel original.

Evidencia de esta entrega:

- `dotnet build PowerBI.IA.sln -c Release`: cero errores y cero advertencias. Salida: `artifacts/wizard-build.txt`.
- Suite completa: **140 pruebas aprobadas, cero fallidas**. Salida: `artifacts/wizard-tests.txt`. Incluye 17 casos nuevos, entre ellos cliente nuevo/existente, escritura distinta, biblioteca anterior, múltiples informes sin sobrescritura y hashes del Excel/plantilla conservados.
- Entradas inválidas: PDF, PDF renombrado a XLSX, ZIP truncado, XML dañado después de cien filas, cero bytes, libro sin datos, firma de contenedor de contraseña/formato antiguo, selección vacía/múltiple, archivo ausente y bloqueo exclusivo real mediante `FileShare.None`. La recuperación después del bloqueo y de un rechazo también se verifica.
- Interfaz real WinForms en un estado temporal aislado: navegación de los tres pasos, arrastre mediante eventos, aviso de error y recuperación, selecciones, consentimiento, conservación de campos al retroceder y ausencia de creación anticipada de cliente. Capturas y geometría: `artifacts/wizard-smoke/`.
- Se ejercitó escalado **simulado** al 100%, 125% y 150%, comprobando que el botón principal permanezca dentro de la ventana y que el área de archivo y las tarjetas no colapsen. No equivale a validar DPI nativo ni movimiento entre monitores con escalas diferentes.
- Arranque del ejecutable con `--smoke` en estado aislado: navegación y actualización automática de la biblioteca al agregar un archivo externo. Resultado: `artifacts/wizard-app-smoke-final/smoke.txt`.

La compilación inicial detectó una referencia existente a `PowerBiIntegrationService` sin su implementación en los archivos del proyecto. Se agregó una comprobación local que verifica el archivo y solicita abrirlo, devolviendo explícitamente operaciones pendientes. No afirma haber actualizado datos ni validado DAX o apariencia visual.

No se ejecutó una generación nueva con datos reales ni se certificaron carga de datos, DAX o revisión visual en Power BI Desktop para este cambio. La contraseña se probó con un fixture de firma de contenedor, no con un libro real cifrado por Office. El bloqueo sí se ejercitó con un archivo abierto exclusivamente. Tampoco se certificó DPI nativo a 125%/150%. No se publicó una distribución nueva en `dist`; el ejecutable compilado está en `src/PowerBI.IA/bin/Release/net8.0-windows/PowerBI.IA.exe` y requiere el runtime de escritorio .NET 8.

## Corrección 1.1.2: construcción por etapas y errores concretos

### Resultado real del informe solicitado

El proyecto se generó y aplicó en `C:\Users\clara\OneDrive\Documentos\PowerBI_IA\Clientes\Cliente1_ej - Informe 2\ej.pbip`, con las páginas Resumen ejecutivo y Qué explica el resultado, identificadas como DATOS DEMO. La deserialización del modelo final mediante MCP offline pasó: seis tablas, 30 medidas y cuatro relaciones. El Excel conserva su hash original.

La comprobación posterior a aplicar detectó directorios vacíos de visuales retirados de la plantilla. Se corrigió el aplicador para limpiar solamente los ancestros vacíos de archivos cuya eliminación fue autorizada, sin borrar carpetas vacías ajenas; el rollback también repone padres y retira directorios nuevos vacíos. La reparación del proyecto existente retiró72 directorios vacíos, con otro backup previo. La CLI final devolvió cero errores y dos advertencias PBIR_SCHEMA_UNREACHABLE (no pudo obtener report3.5.0/page2.2.0); los esquemas completos, DAX en motor, datos cargados y revisión visual no se declaran aprobados.

Suite final: **123 pruebas aprobadas, cero fallidas** en `artifacts/phased-build-tests-final.txt`. Evidencia del resultado real: `artifacts/excel-build-offline-complete.txt`; comprobación final de PBIR: `artifacts/final-pbir-validation.json`.

Se detuvieron los intentos redundantes de generación. La app ahora permite una sola continuación automática por fase, exclusivamente si se guardó progreso. La versión corregida usa esfuerzo alto solo en procesos de escritura, conserva el modelo de Codex configurado y no modifica su configuración global. Una generación offline terminada no equivale a una revisión visual o contable final.

La ejecución original de Cliente1_ej - Informe2 terminó con manifest blocked después de inspeccionar la plantilla; no había creado archivos nuevos. La herramienta de reportes estaba instalada: el wrapper `.ps1` estaba bloqueado por la política de ejecución, pero `.cmd` funcionaba. La carpeta `.pbi` ausente era una caché opcional, excluida deliberadamente de las copias.

Se separó la creación en modelo, páginas y comprobación final, con verificación de archivos reales entre etapas y continuaciones acotadas cuando se guardó progreso. Se quitó la dependencia accidental de Python para escribir los archivos del reporte. El error ahora conserva las limitaciones del manifest y la respuesta de Codex. No se cambió la política de ejecución ni se instaló software.

**121 pruebas aprobadas, cero fallidas**, registradas en `artifacts/phased-build-tests-final.txt`. Build Release correcto, cero advertencias/errores. Se incluyen protecciones de Excel/AGENTS, corte por falta de progreso, errores de cada fase, continuación de trabajo parcial, reanudación del modelo y diagnóstico limitado/redactado.

En la prueba real, el modelo nuevo se cargó correctamente mediante MCP offline: cinco tablas, 28 medidas y cuatro relaciones. Esto prueba deserialización de metadatos, no ejecución de DAX ni carga de datos. La construcción y la revisión de las páginas todavía se verifican por separado; los resultados reales de las reanudaciones se conservan en `artifacts/excel-build-real-*.txt`. Se crearon backups antes de cada intento y no se aplican archivos que no superen las comprobaciones finales.

## Corrección 1.1.1: botón Crear informe y lectura completa

El diagnóstico real del cliente Cliente1_ej devolvía DATOS_INSUFICIENTES porque la CLI no tenía Python y la shell restringida impedía leer Open XML con .NET. Se agregó un exportador C# dentro de la aplicación, que lee el libro completo y prepara CSV/perfil antes de llamar a Codex. No se alteró el sandbox, la autenticación ni la configuración de seguridad de Codex.

Prueba real de lectura con el Excel importado del usuario: siete hojas completas (README14 filas de datos, Clientes30, Productos12, Ventas420, Gastos180, Calendario730 y Resumen7). Las 2520 fórmulas de Ventas tenían valores guardados; no se ejecutaron fórmulas. Hash de origen conservado. Una nueva ejecución real de Codex en modo solo lectura terminó en 73 segundos con estado LISTO y exit code0; se guardó la propuesta para revisión, sin aprobarla ni construir el reporte. Evidencia de ejecución: `artifacts/excel-plan-real-recheck.txt`. La propuesta y la extracción quedan en la carpeta Work del usuario.

Suite completa: **94 pruebas aprobadas, cero fallidas**, en `artifacts/excel-full-read-tests.txt`. Incluye nueve casos de exportación completa, once de parsing y tres pruebas de la ventana real que verifican/pulsan Crear informe y Reintentar lectura según el estado. Build Release correcto, cero advertencias/errores. Nueva publicación autónoma: `dist/PowerBI-IA-1.1.1/PowerBI.IA.exe`; se mantiene aparte de la versión anterior para poder actualizar sin cerrar por la fuerza la aplicación abierta.

La generación efectiva del modelo/reporte sigue requiriendo que el usuario revise la nueva propuesta y pulse Crear informe. No se presenta la lectura y la planificación como si ya se hubiera construido o validado el reporte en Desktop.

## Actualización 1.1: Excel y archivos por cliente

Se agregaron el flujo guiado Excel → pedido → propuesta → construcción y la biblioteca de archivos físicos por cliente. La biblioteca admite clientes sin PBIP, carga múltiple sin sobreescritura, subcarpetas, selección de Excel y actualización por FileSystemWatcher de cambios externos.

Compilación Release de la actualización: cero advertencias/errores. Suite actual: **71 pruebas aprobadas, cero fallidas**, registradas en `artifacts/excel-files-tests-final.txt`. Incluye las pruebas previas, 11 de importación XLSX, 16 de prompts/validación de resultados, 12 del servicio de archivos y casos de integración de planes, renderizado y eliminación de artefactos autorizada. Las dos pruebas de Codex real de la entrega inicial siguen documentadas abajo; no se cuentan otra vez como ejecutadas para esta actualización.

Smoke de la actualización: seis pantallas abiertas y capturadas; creación externa de archivo detectada automáticamente en la tabla. Evidencias en `artifacts/files-smoke/`. Las pruebas no modifican informes reales. La generación completa de un reporte contable desde un Excel real, su procesamiento y su revisión visual en Desktop todavía requiere prueba con el archivo del usuario y las herramientas Power BI disponibles. La app distingue comprobaciones no disponibles de comprobaciones satisfactorias.

Se corrigió OneDrive: se permiten exclusivamente reparse tags CLOUD..CLOUD_F, sin permitir symlinks/junctions ni redirecciones desconocidas. No se permite registrar el Escritorio completo como carpeta de proyecto. La plantilla del usuario se preparó en una carpeta propia copiando PBIP, Report y SemanticModel, conservando los originales.

Las eliminaciones de archivos siguen bloqueadas para acciones normales. Solo al crear un proyecto nuevo desde Excel, después de aprobar el plan, pueden retirarse artefactos copiados de Report/SemanticModel. El Excel y AGENTS quedan protegidos. Duplicar o restaurar un cliente Excel lo vuelve a marcar pendiente de preparación para no presentar datos de plantilla como informe listo.

## Entrega inicial

Fecha local: 22/12/2026, America/Buenos_Aires.

- Windows x64; SDK .NET 10.0.402 compilando destino .NET 8 WinForms.
- `dotnet build PowerBI.IA.sln -c Release`: correcto, cero errores y cero advertencias.
- `publish.bat`: correcto; distribución self-contained `win-x64`, runtime incluido .NET 8.0.32.
- Ejecutable: `dist/PowerBI-IA/PowerBI.IA.exe`.
- Carpeta de distribución: aproximadamente 160 MiB; debe copiarse completa.
- Smoke test ejecutado contra el ejecutable publicado: ventana real abierta, bucle de mensajes activo, navegación por Inicio, Clientes, Automatizaciones, Historial y Configuración. Capturas: `artifacts/published-smoke/`.
- Suite final: **28 pruebas aprobadas, 0 fallidas**. Salida completa: `test-results-final.txt`.
- Se probó realmente Codex con autenticación ChatGPT: respuesta `INTEGRACION_OK`, parsing JSON y cancelación después del inicio de una ejecución real.
- Se verificó ayuda local de Codex CLI 0.179.0 antes de implementar los argumentos. La aplicación además verifica la ayuda de su ejecutable detectado en cada tarea.

Cobertura: PBIP único, ausente y ambiguo; nombres válidos y reservados; escapes de ruta; copia de plantilla sin alterar original; exclusiones; AGENTS.md y Datos_entrada; backups de reporte/modelo; configuración e historial JSON; variables de prompts; parsing de respuestas y errores; redacción básica; referencias PBIP externas; conflictos concurrentes; aplicación de cambios; rechazo de eliminaciones; rollback ante fallo; stdin literal con caracteres de shell; stdout/stderr; cancelación simulada y real; respuesta de Codex real.

## Alcance que todavía requiere validación

No se suministró una plantilla PBIP contable real ni un conjunto de datos del cliente. No se ejecutaron modificaciones de informes reales ni se certificaron medidas DAX, PBIR o capturas de páginas Power BI. Las pruebas de proyecto utilizan fixtures temporales mínimos; no constituyen una plantilla de producción.

La detección automática de Power BI Desktop no encontró una ruta disponible en el smoke test. La aplicación admite configurar su ejecutable manualmente; no se instaló software ni se modificó configuración global. No se certificó una conexión MCP activa.

La aplicación no integra directamente Desktop Bridge: exige cerrar Desktop antes de modificaciones. La validación avanzada y revisión visual se delegan a las herramientas que Codex tenga disponibles y deben revisarse en su respuesta.

Los permisos de servidores MCP externos no están técnicamente confinados por el sandbox de archivos. Configurarlos con permisos apropiados antes de usar datos sensibles. La restauración conserva archivos adicionales. El rollback es de mejor esfuerzo ante fallos de disco; conservar los backups. La distribución no tiene firma digital ni instalador MSI.

## Prueba manual recomendada con un proyecto real

1. Abrir `dist/PowerBI-IA/PowerBI.IA.exe` y completar el asistente.
2. Elegir el Codex nativo, Power BI Desktop y una plantilla PBIP autocontenida, previamente verificada en Desktop.
3. Crear un cliente desde plantilla y confirmar que la maestra conserva su contenido.
4. Abrir su Power BI y ejecutar una pregunta de lectura. Revisar que use datos reales o explique su falta de acceso.
5. Guardar y cerrar Desktop, ejecutar Actualizar informe, revisar resumen y contenido anterior/propuesto, y aplicar solamente los cambios autorizados.
6. Abrir el informe resultante en Desktop y verificar medidas y visualizaciones.
7. Revisar Historial y probar Restaurar backup con Desktop cerrado y el cliente correcto seleccionado.

## Verificación 1.1.5 — 23/12/2026

- Carga: 17 pruebas aprobadas, cero fallidas. Incluye apertura nueva con estado interno sin guardar, refresco forzado, protección de cambios anteriores, comprobación de fuentes, caché, cancelación y timeout.
- Cuota: cuatro pruebas aprobadas en la suite completa; incluye ChatGPT Free, ventanas renovadas, cuenta diferente, agotamiento, respuesta JSON-RPC y ausencia de historial. La consulta real de account/read y account/rateLimits/read devolvió la cuota de la cuenta Plus local. No se dispone de una cuenta Free real para comprobar su acceso al servicio; no se ejecutaron tareas de IA para consultar saldo.
- Desktop real: copia aislada del último Mariana Joyas; carga nativa, guardado, cierre y reapertura desde cero correctos. Resultado: Clientes 30, Productos 12, Ventas 420, Calendario 730; 10 medidas comprobadas. También pasó actualizar al abrir con caché ya existente. Excel conservó SHA256 DAF8ABB177C7C2F61F75E554F12E4D05794C21D275B363730BB9A0D7C180543A. Copia verificada: %LOCALAPPDATA%/PowerBI_IA/DataLoadChecks/b566da0c4acc4ea4b5789677c95767e7/Informe/ej.pbip.
- Suite completa: 160 aprobadas, una fallida (artifacts/release-1.1.5-tests.txt). La prueba de clics nativos no consiguió accionar Siguiente; el diagnóstico de hit testing encontró una ventana ajena al proceso de pruebas en la posición del cursor. No se presenta como aprobada. Pasaron las pruebas UI con escalas simuladas 125 % y 150 % y el smoke del ejecutable publicado (seis pantallas y detección de archivos).
- Compilación y publicación self-contained win-x64 correctas, sin advertencias ni errores. Versión 1.1.5. El cartel se verificó en la app publicada: cuota restante, estimación sin historial, Actualizar cuota y Ver uso.
- No se editaron definiciones del modelo ni visuales. No se regeneró el informe con Codex. La ventana original tiene cambios pendientes y no se guardó ni recargó automáticamente; su comprobación queda pendiente de que el usuario guarde manualmente.
- Revisión visual final: capturadas y revisadas las dos páginas de la copia con powerbi-report-author preview --host desktop --screenshot --all-pages. Resumen: ventas netas 91.211.955,89; cantidad 698; operaciones 420; promedio 217.171,32. Gráficos con datos y tabla de detalle con filas. La revisión automática de ejecución bloqueó la limpieza de las capturas (blocked by policy). Permanecen únicamente las dos capturas en C:\Users\clara\AppData\Local\Power BI Report Authoring\Screenshots\validation-data-load-bf9f4480-a548-4a43-8f36-805c480060f7. No se declara limpieza completada.
- Verificación posterior en el informe ORIGINAL, después de confirmación del guardado manual: carga ejecutada desde Reintentar carga en la app 1.1.5, estado Ready persistido a las 14:49 del 23/12/2026, DataLoadError eliminado, caché guardada, Clientes 30, Productos 12, Ventas 420, Calendario 730 y 10 medidas comprobadas. Se conservó el hash del Excel. Esta verificación reemplaza la condición pendiente de la ventana original indicada arriba.

## Verificación 1.1.7 — 24/12/2026

- Corregido el rechazo de _brief/phase1-engine-checks.dax y del CSV de referencia, compartiendo ExcelBuildScope entre construcción, recuperación y diagnóstico.
- Siete pruebas de alcance/recuperación aprobadas: evidencias permitidas, recuperación sin Codex, backup adicional, Excel conservado y rechazo de cambios concurrentes, plan diferente, Excel alterado, scripts y backup ajeno.
- Recuperada la creación 89de4da8-7c41-4e05-a85c-416fc5940674 a partir de Work/c6a38ce8c81747c0a185bc0adca219f7. Plan aprobado y estado original contrastados con el backup anterior. Aplicación correcta sin regenerar con Codex. Estado FilesReady hasta la verificación en Desktop.
- Las validaciones offline y el manifiesto conservan sus limitaciones; no se equiparan con ejecución DAX o revisión visual.

## Verificación 1.1.8 — 24/12/2026

- Ocho pruebas de recuperación, alcance y política de fuentes aprobadas, cero fallidas. La tabla auxiliar PasosResultado contiene etiquetas literales #table; su ausencia de File.Contents no representa otra conexión. Se mantiene la verificación estricta del Excel en las particiones importadas y se evalúan todas las medidas.
- Corregido StopBackgroundAsync para no capturar el contexto de la interfaz al liberar su tarea desde Dispose.
- Compilación/publicación win-x64 correcta. No se volvió a ejecutar Codex para recuperar el informe del cliente.
- Verificación real completada en el informe recuperado 89de4da8-7c41-4e05-a85c-416fc5940674: estado Ready persistido, DataLoadError nulo, caché guardada, Clientes 30, Productos 12, Ventas 420, Gastos 180, Calendario 730 y 10 medidas evaluadas. Excel conservó SHA256 DAF8ABB177C7C2F61F75E554F12E4D05794C21D275B363730BB9A0D7C180543A. Preparación desde la app 1.1.8 sin ejecutar otra generación Codex.
- Pruebas de carga de la versión: 17 aprobadas, cero fallidas (artifacts/data-tests-1.1.8.txt). Ocho pruebas adicionales de recuperación/alcance/fuentes aprobadas.

## Verificación 1.1.9 — 25/12/2026

- Eliminados el inicio minimizado y la tarea que desplazaba la ventana fuera de pantalla. La preparación muestra/restaura Desktop antes de inspeccionar y actualizar; conserva los controles de fuente, modificaciones pendientes, carga, medidas y caché.
- Pruebas de preparación: 17 aprobadas, cero fallidas (artifacts/visible-data-tests-1.1.9.txt). La apertura nueva debe mostrar Desktop antes del refresco; errores y cancelación no declaran Ready.
- Prueba real en copia sin caché inicial: VISIBLE_PREPARATION_PASSED con cinco comprobaciones de ventana visible durante la preparación y VERIFIED_AND_SAVED_PASSED. Clientes 30, Productos 12, Ventas 420, Gastos 180, Calendario 730; 10 medidas evaluadas. Excel conservado. Copia: %LOCALAPPDATA%/PowerBI_IA/DataLoadChecks/8c216edb816a43cab7e7ba1001761ea8/Informe/ej.pbip. No se modificó el informe original ni se regeneró con Codex.
- Evidencia de carga real: artifacts/visible-preparation-1.1.9.txt. El estado mostrado en Mis clientes se actualiza después de abrir y preparar.
- Recuperación de ventana antigua minimizada y fuera de pantalla: LEGACY_WINDOW_RECOVERY_PASSED (artifacts/visible-window-recovery-1.1.9.txt), usando únicamente la copia aislada.

## Verificación 1.1.10 — 25/12/2026

- Archivos incluye los archivos subidos y las referencias registradas a Excel y Power BI del cliente, conservando sus rutas. No se copian ni trasladan fuentes vinculadas.
- Cuatro pruebas aprobadas: aislamiento por cliente, Excel/PBIP/PBIX, nombres repetidos en distintas ubicaciones, deduplicación por ruta compartida, ausencia de modificaciones en los archivos, eliminación y exclusión de ejecutables.
- Compilación Release y publicación self-contained win-x64 correctas. Verificación de interfaz con Restaurante Clara pendiente de completar antes de cerrar esta entrega.
- Verificación de la tabla de Archivos en una instancia aislada de MainForm con las referencias reales de Restaurante Clara: LINKED_FILES_UI_PASSED files=4; excel=2; powerbi=2. Cada fila tiene su informe de origen. La comprobación fue de contenido de la tabla, sin abrir ni modificar los informes o sus Excel.
