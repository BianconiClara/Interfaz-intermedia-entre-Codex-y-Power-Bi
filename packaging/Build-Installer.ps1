[CmdletBinding()]
param([string]$Compiler = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (!$Compiler) {
    $candidates = @((Join-Path $root 'artifacts\tooling\inno\ISCC.exe'), "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe")
    $Compiler = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
if (!$Compiler) { throw 'Instala Inno Setup 6 o indica -Compiler con la ruta de ISCC.exe.' }
Push-Location $root
try {
    & dotnet publish 'src\PowerBI.IA\PowerBI.IA.csproj' -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o 'dist\PowerBI-IA'
    if ($LASTEXITCODE -ne 0) { throw 'Fallo dotnet publish.' }
    foreach ($document in @('README.md', 'README_USUARIO.md', 'README_INSTALACION.md', 'VALIDACION.md')) {
        Copy-Item -LiteralPath (Join-Path $root $document) -Destination (Join-Path $root 'dist\PowerBI-IA') -Force
    }
    & $Compiler (Join-Path $PSScriptRoot 'PowerBI-IA.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Fallo el compilador del instalador.' }
    $delivery = Join-Path $root 'dist\Entrega-1.3.0'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Instalar-requisitos.bat'), (Join-Path $PSScriptRoot 'Instalar-requisitos.ps1') -Destination $delivery -Force
    Copy-Item -LiteralPath (Join-Path $root 'README_INSTALACION.md') -Destination (Join-Path $delivery 'README.md') -Force
    Copy-Item -LiteralPath (Join-Path $root 'TESTEO_FINAL.md') -Destination $delivery -Force
    Get-ChildItem -LiteralPath $delivery -File | Where-Object Name -ne 'SHA256SUMS.txt' | ForEach-Object { (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash + '  ' + $_.Name } | Set-Content -LiteralPath (Join-Path $delivery 'SHA256SUMS.txt') -Encoding ASCII
    Compress-Archive -Path (Join-Path $delivery '*') -DestinationPath (Join-Path $root 'dist\PowerBI-IA-1.3.0-Instalable.zip') -Force
    Write-Host "Entrega lista: $delivery"
} finally { Pop-Location }
