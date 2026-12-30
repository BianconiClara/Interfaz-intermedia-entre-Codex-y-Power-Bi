# De tu Excel a un informe

La primera vez, pulsá **Preparar mi equipo** en la bienvenida. La app detecta e instala las herramientas que falten, incluye una base limpia para tus informes y te guía para **Iniciar sesión con ChatGPT** en el navegador. Elegí dónde guardar tu trabajo y pulsá **Comprobar y continuar → Crear mi primer informe**. No necesitás buscar Codex, elegir una plantilla ni ejecutar comandos. Podés retomar desde **Configuración** y consultar las rutas solo en **Configuración avanzada**.

1. En **Mis clientes → Crear informe nuevo → Cliente y datos**, escribí el nombre del cliente. Si ya existe, se usará su carpeta aunque escribas el nombre con distintas mayúsculas, tildes o espacios. Los nombres parecidos se ofrecen como sugerencias: elegí la sugerencia solo si corresponde.
2. Arrastrá un único **Excel .xlsx** o pulsá **Buscar el archivo en mi compu**. La aplicación comprueba su contenido. Si aparece un aviso rojo, seguí sus indicaciones; desaparecerá al elegir un archivo válido. **Ver mis datos** permite consultar la muestra leída.
3. En **Qué mostrar**, elegí Ventas, Gastos y resultados o Cobros pendientes, y un diseño Sobrio, Moderno o Colorido. Podés agregar un pedido opcional. **Atrás** conserva lo ingresado.
4. En **Revisar**, revisá el resumen y el aviso de envío de datos a la IA. Marcá **Estoy de acuerdo** para habilitar **Crear informe**. Recién al confirmar se prepara la carpeta del cliente y un informe nuevo; los anteriores se conservan.
5. Revisá la propuesta de la IA antes de autorizar su construcción. Se mantienen las verificaciones y copias de seguridad. Durante el trabajo verás el progreso y **Cancelar**.
6. Al terminar, pulsá **Abrir informe**. La app abre Power BI, actualiza los datos del Excel guardado con el cliente, comprueba las tablas y medidas y guarda el informe con sus datos. No necesitás pulsar Actualizar dentro de Power BI. La apertura puede tardar unos momentos; verás el progreso y podrás cancelar.

Si la carga falla, aparece **Reintentar carga**. Se conserva el informe creado: no hace falta volver a pedirlo a la IA. Si Power BI ya tenía cambios sin guardar, la app te pedirá guardarlos antes de actualizar. Los permisos y errores de origen no se omiten ni se presentan como una carga satisfactoria.

Si **Crear informe** está deshabilitado, el aviso indica qué falta verificar. Pulsá **Reintentar lectura** para volver a leer el Excel; no hace falta crear el cliente otra vez. El proyecto resultante es un archivo `.pbip` con sus carpetas de reporte y modelo, que deben conservarse juntas.

La creación tiene tres etapas: preparar datos y medidas, diseñar páginas y revisar el informe. Puede tardar varios minutos y podés cancelarla. Si falla, el resultado y el Historial muestran el motivo concreto. Para retomar un pedido ya aprobado, usá Continuar creación; no hace falta cargar otro cliente ni instalar Python.

No necesitás escribir comandos ni conocer los archivos técnicos de Power BI. La aplicación prepara su base incluida durante el inicio guiado. Si el Excel es antiguo `.xls`, guardá una copia como `.xlsx` antes de elegirlo.

## Archivos de cada cliente

- Entrá en **Mis clientes**, elegí el cliente y pulsá **Archivos**. Desde el mismo cliente podés consultar sus informes y su **Historial**.
- Con **Subir archivo** elegís uno o varios documentos de tu PC. Se copian a la carpeta del cliente; los originales se conservan.
- Con **Abrir carpeta** podés agregar archivos desde el Explorador de Windows. La lista de la aplicación se actualiza automáticamente.
- Seleccioná un Excel y pulsá **Usar Excel para crear informe** para continuar con tu pedido.
- Si subís un archivo que ya existe, se guarda otra copia con un número en el nombre; no se sobrescribe el anterior.

Agregar archivos no cambia automáticamente las conexiones o datos de un informe existente.

Los documentos nuevos se guardan dentro de la carpeta del cliente. Las bibliotecas y proyectos de versiones anteriores conservan su ubicación; no se trasladan ni se borran. Cada informe nuevo tiene su propia carpeta para evitar sobrescrituras. Los nombres parecidos no se fusionan automáticamente.

Para modificar un informe existente, primero guardá y cerrá Power BI. La aplicación hace una copia de seguridad. Al finalizar, revisá los cambios y decidí si querés aplicarlos. Al crear un informe nuevo desde Excel, el botón Crear informe autoriza construir el plan aprobado y reemplazar los ejemplos del diseño base solamente en ese proyecto nuevo.

Podés pulsar **Cancelar** mientras trabaja. Si ya se preparó una copia del archivo, se conserva como borrador y podés retomarlo desde Inicio. Las preguntas normales no modifican el informe.

En **Mis clientes → tu cliente → Historial** podés leer respuestas anteriores o restaurar un backup del informe correspondiente. La restauración conserva archivos adicionales que se hayan agregado después.

Para tareas sobre informes existentes, entrá en **Mis clientes**, elegí el cliente y pulsá **Otras tareas** en el informe que corresponda. Los borradores pendientes ofrecen **Continuar creación**.

Para los informes creados desde Excel, **Abrir informe** y **Actualizar y revisar** realizan la actualización y el guardado automáticos. Se comprueba que todas las tablas importadas tengan filas, que las medidas se puedan evaluar y que los datos queden guardados para próximas aperturas. Revisá igualmente los resultados contables y la presentación antes de entregarlos. Para informes agregados manualmente, la app conserva la apertura habitual y distingue las verificaciones no disponibles.

La carga automática utiliza componentes locales de Power BI Desktop y Desktop Bridge, Node y PowerShell. La persona que instaló la aplicación puede comprobar su disponibilidad en **Configuración → Verificar sistema**. No usa claves API ni cambia la configuración global del equipo.

Si algo falta, abrí **Configuración → Verificar sistema**. Si pide iniciar sesión, usá **Abrir Codex** y seguí su inicio de sesión normal. Nunca se te pedirá una clave API en esta aplicación.

## Versión 1.1.5: carga al abrir y cuota de Codex

La carga usa Actualizar de Power BI Desktop, espera las tablas y las marcas de actualización, comprueba las medidas y guarda la caché con Desktop. Evita el falso bloqueo por cambios internos durante la primera apertura. Los cambios que ya estaban sin guardar en una ventana existente requieren guardado manual antes de reintentar.

El cartel superior consulta la cuota real de la cuenta ChatGPT conectada, incluido Free cuando la cuenta dispone de acceso a Codex. Ofrece Actualizar cuota y Ver uso y se actualiza cada tres minutos sin ejecutar tareas de IA. Pasar el mouse muestra los detalles. No convierte tokens en créditos ni presupone un cupo fijo para Free.

La estimación de informes usa el mayor consumo porcentual medido de los últimos cinco informes completos por ventana y por cuenta; toma la ventana más limitada. La medición abarca desde la lectura del plan hasta finalizar la construcción. Sin historial, ante una renovación durante la medición o si el servidor no informa límites, muestra que no hay estimación. El uso en otras sesiones puede influir; no garantiza que una creación termine antes de agotar la cuota. Los créditos adicionales quedan fuera de la estimación de cuota incluida.

Referencias oficiales: https://learn.chatgpt.com/docs/app-server y https://learn.chatgpt.com/docs/pricing.

## Versión 1.1.6: preparación integrada

Crear informe completa también la carga, la comprobación y el guardado de datos. Durante esa etapa se muestra Preparando tu informe y la ventana nueva de Desktop se mantiene fuera de la pantalla. Informe listo y Abrir informe se habilitan al finalizar la verificación; no hace falta abrir primero un informe vacío ni pedir asistencia por chat para cargarlo.

Abrir informe reutiliza los datos guardados si el Excel, el modelo y la caché conservan la verificación vigente. Si cambiaron, prepara los datos antes de mostrar el informe. Si la preparación falla o se cancela, se conserva el proyecto y se ofrece Reintentar carga, sin anunciar el informe como listo.

## Versión 1.1.7: recuperación de informes terminados

La app permite evidencias de texto .dax y .csv dentro de _brief, además de .md y .json. Se conservan como archivos; no se ejecutan como scripts ni se usan como fuente del modelo. Se mantienen los bloqueos sobre el Excel, AGENTS.md, ejecutables y archivos ajenos al informe.

Si una construcción quedó completa en la copia de trabajo pero falló al aplicar, Continuar creación intenta recuperar esa copia sin ejecutar Codex otra vez. Antes comprueba el plan aprobado, el Excel, el manifiesto, el alcance de cambios y que el proyecto original coincida con el backup previo. Crea otro backup y aplica los archivos; la carga y verificación de datos se realizan después. Una copia offline no se presenta como datos ya cargados.

## Versión 1.1.8

La comprobación de carga reconoce tablas auxiliares literales #table utilizadas para etiquetas o pasos de cascada. Se siguen exigiendo tablas del Excel autorizado y no se aceptan funciones, referencias ni expresiones dinámicas como tablas literales. Se corrigió también la liberación del proceso de preparación para evitar bloquear la interfaz al finalizar una operación con error.

## Versión 1.1.9: carga visible en Power BI

Al terminar la construcción con Codex, la aplicación abre Power BI visible para actualizar el Excel, verificar los datos y guardar el informe. Durante la actualización pueden verse gráficos vacíos o avisos de Desktop. La aplicación anuncia Informe listo únicamente después de la comprobación y el guardado. Si hay un error o un pedido de permisos, Power BI permanece visible para revisarlo y la app conserva el informe pendiente de preparación.

Se retiró el mecanismo que mantenía la ventana fuera de pantalla. Al preparar o abrir un informe, la app restaura la ventana y recupera posiciones fuera de los monitores. No vuelve a ejecutar Codex para cargar los datos.

## Versión 1.1.10: archivos completos del cliente

Archivos reúne los documentos subidos y los Excel y proyectos Power BI registrados para el cliente. La columna Informe / ubicación diferencia los archivos de cada informe, incluso cuando tienen el mismo nombre. Los archivos vinculados conservan sus ubicaciones y conexiones existentes.

Seleccioná una fila y pulsá Abrir archivo, o hacé doble clic. Los Excel se abren con la aplicación asociada; los Power BI registrados usan la apertura y verificación de la app. Abrir carpeta lleva a la ubicación del archivo vinculado seleccionado. Actualizar y los observadores de carpetas reflejan los cambios en disco.
