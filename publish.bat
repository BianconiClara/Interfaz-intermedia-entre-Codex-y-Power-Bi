@echo off
setlocal
cd /d "%~dp0"
dotnet publish src\PowerBI.IA\PowerBI.IA.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o dist\PowerBI-IA
if errorlevel 1 exit /b 1
copy /y README_USUARIO.md dist\PowerBI-IA\ >nul
copy /y README_INSTALACION.md dist\PowerBI-IA\ >nul
copy /y README.md dist\PowerBI-IA\ >nul
if exist VALIDACION.md copy /y VALIDACION.md dist\PowerBI-IA\ >nul
echo Publicacion lista: dist\PowerBI-IA\PowerBI.IA.exe
