@echo off
setlocal
echo Power BI + IA - Preparacion de requisitos
echo Ejecutar con el usuario que utilizara la aplicacion.
echo Power BI Desktop no se instala ni se actualiza.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Instalar-requisitos.ps1" %*
set "RESULTADO=%ERRORLEVEL%"
if not "%RESULTADO%"=="0" echo La preparacion no termino. Revisa el mensaje y el registro indicado.
if "%~1"=="" pause
exit /b %RESULTADO%
