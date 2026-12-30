# Power BI + IA 1.3.0 — Instalación para el cliente

## Archivos para entregar

Entregá la carpeta completa `Entrega-1.3.0` (o su ZIP). Contiene:

- `PowerBI-IA-Setup-1.3.0.exe`: instalador de la aplicación para Windows x64.
- `Instalar-requisitos.bat` y `Instalar-requisitos.ps1`: preparación de herramientas. Ambos archivos deben estar juntos.
- `README.md`: esta guía.
- `SHA256SUMS.txt`: hashes de los archivos de la entrega.
- `TESTEO_FINAL.md`: resultados y límites de las pruebas realizadas.

## Instalación en la PC del cliente

1. Extraé el ZIP completo en una carpeta local. Cerrá la app si ya está abierta.
2. Abrí `PowerBI-IA-Setup-1.3.0.exe`. Instala para el usuario actual en `%LOCALAPPDATA%\Programs\PowerBI-IA`, crea accesos directos y agrega la opción de desinstalar en Windows. No necesita Visual Studio ni instalar .NET por separado.
3. Abrí **Power BI + IA** desde el escritorio o Inicio. En el asistente de bienvenida, pulsá **Preparar mi equipo**. La app busca las herramientas y prepara lo que falte; no tenés que localizar Codex ni ejecutar el BAT por separado. Si Windows pide permiso para instalar Node.js, Git o Power BI Desktop, aceptalo con una cuenta autorizada.
4. Pulsá **Iniciar sesión con ChatGPT** y completá el acceso en tu navegador con la cuenta del usuario. Si ya había una sesión, se comprueba automáticamente; también podés pulsar **Ya inicié sesión: comprobar**. No hace falta una clave API. El acceso y la cuota dependen de esa cuenta.
5. La app configura automáticamente una **base PBIP limpia incluida**: una página vacía, sin tablas, medidas, conexiones ni datos privados. Cada informe nuevo se crea a partir de una copia; su diseño y sus datos se construyen después de aprobar el plan. Si ya hay una plantilla personalizada válida, se conserva.
6. Confirmá la carpeta propuesta para los informes, o pulsá **Cambiar carpeta**. Luego elegí **Comprobar y continuar**. La app solo muestra **Tu equipo está listo** cuando las herramientas, la cuenta, la plantilla y las carpetas se comprobaron. Pulsá **Crear mi primer informe**.
7. Cargá un Excel del cliente, elegí tema y colores, revisá la propuesta escrita, aprobala y comprobá el resultado en Power BI Desktop.

Si no podés terminar ahora, elegí **Configurar más tarde** y retomá desde **Configuración → Preparar mi equipo**. Si falla un paso, podés reintentarlo y consultar **Ver detalles**. Las rutas manuales y las plantillas personalizadas quedan en **Configuración → Configuración avanzada**. Revisar un equipo ya configurado conserva las carpetas existentes salvo que el usuario elija cambiarlas.

**El script instala Power BI Desktop de 64 bits mediante WinGet si no detecta una instalación existente.** Necesita Internet, App Installer (WinGet) y puede pedir permisos de administrador. Si ya está instalado, conserva esa instalación. `-CheckOnly` solo comprueba los requisitos. No se instalan Office, Python, Visual Studio, VS Code ni el SDK de .NET.

## Qué prepara el BAT

- Node.js LTS y Git mediante WinGet, si no están disponibles. Se requiere Node.js 20 o superior; si hay una versión anterior, el script intenta actualizarla.
- Codex CLI oficial `0.179.0`, puente local Power BI `1.1.0` y editor de informes `0.5.0`, mediante npm para el usuario actual.
- Plugin `powerbi-authoring` desde el repositorio público de Microsoft `microsoft/skills-for-fabric`. Para un marketplace nuevo utiliza la revisión `25648a4efe364a302bf07940c8792ea98aab4047`. Si ya existe uno, respeta su registro.
- Skills y MCP locales incluidos en ese plugin. En su primer uso el servidor MCP puede descargar componentes adicionales mediante npm; requiere conexión.
- Rutas de Codex, skills y Power BI en la configuración de la app. Conserva los otros campos y crea una copia de `settings.json` antes de actualizarlo.

La preparación **no inicia sesión por vos**, no crea informes y no envía datos contables. El acceso se completa en el navegador. La app solicita consentimiento antes de usar datos con IA. Para instalar y usar IA necesitás Internet. Windows 10/11 x64; otros sistemas y ARM64 no se validaron. Si falta WinGet, instalá o actualizá **App Installer** desde Microsoft Store y reintentá **Preparar mi equipo**. El BAT sigue disponible como alternativa para soporte técnico, con la app cerrada.

Opcional, para soporte: podés indicar una plantilla personalizada al preparar requisitos mediante el BAT. Si no indicás una, el asistente de la app utiliza la base incluida:

```bat
Instalar-requisitos.bat -TemplateFolder "C:\Plantillas\Contable"
```

Comprobar herramientas sin instalar ni cambiar la configuración:

```bat
Instalar-requisitos.bat -CheckOnly
```

Esta comprobación devuelve `0` si detecta todos los componentes, `2` si falta alguno y `1` ante un error. No valida la sesión ChatGPT, la plantilla ni la generación real de un informe. La instalación devuelve `0` al completar las herramientas y `1` si falla; todavía deben completarse los pasos de sesión y plantilla. Los registros de preparación quedan en `%LOCALAPPDATA%\PowerBI_IA\Logs\instalacion-*.txt`.

## Uso habitual

En **Mis clientes**, pulsá **Crear informe nuevo**. Cargá un `.xlsx`, elegí tema y colores y revisá los datos y el consentimiento. Leé la propuesta escrita, pedí cambios si corresponde y aprobá la construcción. La app no muestra gráficos de ejemplo. Revisá los números y la carga de datos en Power BI antes de entregar el informe.

Guardá y cerrá Power BI Desktop cuando la app lo solicite para modificar archivos. Los archivos Excel originales se conservan. Los proyectos, backups, historial y copias de trabajo se guardan localmente.

## Actualizar y desinstalar

Para actualizar, cerrá la app y ejecutá el nuevo instalador con el mismo usuario y la misma carpeta. No borres la carpeta de datos. La instalación reemplaza los archivos de programa; los datos de usuario están separados en `%LOCALAPPDATA%\PowerBI_IA` y en la carpeta de clientes configurada.

Para desinstalar: **Configuración de Windows → Aplicaciones → Power BI + IA → Desinstalar**. Se conservan los informes, la configuración, el historial y los backups. Node.js, Git, Codex y las herramientas compartidas tampoco se desinstalan automáticamente.

## Si algo falla

- **Windows no reconoce el editor**: este instalador no está firmado digitalmente. Verificá su origen y el hash; si tu empresa bloquea ejecutables sin firma, pedí la validación del responsable de IT. No desactives el antivirus ni políticas corporativas.
- **Node.js/Git no aparecen después de instalar**: reiniciá Windows y volvé a ejecutar el BAT.
- **Codex sin sesión o sin cuota**: abrí Codex desde Configuración e iniciá sesión con la cuenta correcta.
- **No encuentra la base incluida**: reinstalá la aplicación. Si utilizás una plantilla personalizada, revisá su carpeta raíz en Configuración avanzada: debe incluir PBIP, Report y SemanticModel.
- **No detecta Power BI Desktop**: elegí su ejecutable desde Configuración; la versión Store puede requerir detección manual.
- **Falla la descarga de herramientas**: comprobá Internet, proxy y permisos de tu organización. El script muestra el error y registra el paso que falló; no lo presenta como instalación completada.

## Fuentes oficiales

- Codex CLI e instalación npm: https://learn.chatgpt.com/docs/codex/cli
- Herramientas Microsoft Power BI: https://github.com/microsoft/skills-for-fabric
- WinGet: https://learn.microsoft.com/windows/package-manager/winget/install

## Para quien mantiene la app

El código y la documentación técnica están en `README.md` del proyecto. Para reconstruir el instalador: SDK .NET compatible con `net8.0-windows`, Windows e Inno Setup 6. Ejecutá `build-installer.bat`; alternativamente, `packaging\Build-Installer.ps1 -Compiler "C:\ruta\ISCC.exe"`. El cliente no necesita estas herramientas de compilación.
