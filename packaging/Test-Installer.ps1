[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$setup = Join-Path $root 'dist\Entrega-1.3.0\PowerBI-IA-Setup-1.3.0.exe'
$testRoot = Join-Path $root ('artifacts\installer-test-' + [guid]::NewGuid().ToString('N'))
$target = Join-Path $testRoot 'Aplicacion con espacios'
$registryKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{55F3160C-A531-4335-B629-1869B12635DB}_is1'
if (Test-Path $registryKey) { throw 'Ya hay una instalacion registrada. No se reemplazara para hacer la prueba.' }
New-Item -Path $testRoot -ItemType Directory -Force | Out-Null
function Check([bool]$Condition, [string]$Message) {
    if (!$Condition) { throw "FAIL: $Message" }
    Write-Output "PASS: $Message"
}
function Run-Process([string]$File, [string[]]$Arguments) {
    $process = Start-Process -FilePath $File -ArgumentList $Arguments -WindowStyle Hidden -PassThru -Wait
    Check ($process.ExitCode -eq 0) ("Proceso finalizo correctamente: " + [IO.Path]::GetFileName($File))
}
$state = Join-Path $env:LOCALAPPDATA 'PowerBI_IA'
$stateHashes = @{}
foreach ($name in @('settings.json', 'clients.json', 'history.json', 'excel-reports.json')) {
    $path = Join-Path $state $name
    if (Test-Path -LiteralPath $path) { $stateHashes[$path] = (Get-FileHash -LiteralPath $path).Hash }
}
$installed = $false
try {
    Run-Process $setup @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/NOICONS', '/TASKS=""', ('/DIR="' + $target + '"'), ('/LOG="' + (Join-Path $testRoot 'install.log') + '"'))
    $installed = $true
    Check (Test-Path -LiteralPath (Join-Path $target 'PowerBI.IA.exe')) 'Instala en una ruta con espacios'
    Check (Test-Path -LiteralPath (Join-Path $target 'Setup\Instalar-requisitos.ps1')) 'Incluye el preparador integrado para el inicio guiado'
    Check (Test-Path -LiteralPath (Join-Path $target 'Templates\Base\Base.pbip')) 'Incluye la base PBIP limpia'
    Check (Test-Path -LiteralPath (Join-Path $target 'Templates\Base\Base.SemanticModel\definition\model.tmdl')) 'Incluye el modelo vacío de la base'
    Check (Test-Path $registryKey) 'Registra la desinstalacion en Windows para el usuario actual'
    $source = Join-Path $root 'dist\PowerBI-IA'
    $files = @(Get-ChildItem -LiteralPath $source -File -Recurse | Where-Object { $_.Extension -ne '.pdb' -and $_.Name -ne 'VALIDACION.md' })
    foreach ($file in $files) {
        $relative = $file.FullName.Substring($source.Length + 1)
        $destination = Join-Path $target $relative
        if (!(Test-Path -LiteralPath $destination) -or (Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $destination).Hash) { throw "Payload diferente: $relative" }
    }
    Check $true ("Integridad del payload: " + $files.Count + ' archivos coinciden por SHA256')
    foreach ($script in @('Instalar-requisitos.bat', 'Instalar-requisitos.ps1')) {
        Check ((Get-FileHash -LiteralPath (Join-Path $target $script)).Hash -eq (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $script)).Hash) ("Script instalado coincide: " + $script)
    }
    Check (!(Test-Path -LiteralPath (Join-Path $target 'VALIDACION.md'))) 'Excluye el historial de validaciones de desarrollo'
    Run-Process (Join-Path $target 'PowerBI.IA.exe') @('--smoke', ('"' + (Join-Path $testRoot 'smoke') + '"'))
    $smoke = Get-Content -LiteralPath (Join-Path $testRoot 'smoke\smoke.txt') -Raw
    Check ($smoke -notmatch 'FAIL' -and $smoke -match 'automatically appeared') 'La app instalada abre sus pantallas y actualiza archivos externos'
    $note = Join-Path $target 'nota-del-usuario.txt'
    Set-Content -LiteralPath $note -Value 'Conservar despues de actualizar y desinstalar.'
    Add-Content -LiteralPath (Join-Path $target 'README_USUARIO.md') -Value 'Marca temporal de prueba de actualizacion'
    Run-Process $setup @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/NOICONS', '/TASKS=""', ('/DIR="' + $target + '"'), ('/LOG="' + (Join-Path $testRoot 'upgrade.log') + '"'))
    Check ((Get-FileHash -LiteralPath (Join-Path $target 'README_USUARIO.md')).Hash -eq (Get-FileHash -LiteralPath (Join-Path $source 'README_USUARIO.md')).Hash) 'Reinstalacion reemplaza los archivos de programa'
    Check (Test-Path -LiteralPath $note) 'La actualizacion conserva archivos ajenos al instalador'
    Run-Process (Join-Path $target 'unins000.exe') @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', ('/LOG="' + (Join-Path $testRoot 'uninstall.log') + '"'))
    $installed = $false
    Check (!(Test-Path -LiteralPath (Join-Path $target 'PowerBI.IA.exe'))) 'La desinstalacion elimina el ejecutable'
    Check (!(Test-Path $registryKey)) 'La desinstalacion elimina el registro de Windows'
    Check (Test-Path -LiteralPath $note) 'La desinstalacion conserva archivos ajenos al instalador'
    foreach ($path in $stateHashes.Keys) { Check ((Get-FileHash -LiteralPath $path).Hash -eq $stateHashes[$path]) ("Conserva sin cambios " + [IO.Path]::GetFileName($path)) }
    Write-Output "RESULT: instalacion, actualizacion, apertura y desinstalacion verificadas. Evidencia: $testRoot"
} finally {
    if ($installed -and (Test-Path -LiteralPath (Join-Path $target 'unins000.exe'))) {
        Run-Process (Join-Path $target 'unins000.exe') @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART')
    }
}
