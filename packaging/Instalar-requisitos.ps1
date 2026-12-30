[CmdletBinding()]
param(
    [switch]$CheckOnly,
    [switch]$FromApp,
    [string]$TemplateFolder = '',
    [string]$AppFolder = '',
    [string]$StateFolder = ''
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
if (!$StateFolder) { $StateFolder = Join-Path $env:LOCALAPPDATA 'PowerBI_IA' }
if (!$AppFolder) {
    $AppFolder = if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'PowerBI.IA.exe')) { $PSScriptRoot } else { Join-Path $env:LOCALAPPDATA 'Programs\PowerBI-IA' }
}

function Refresh-Path {
    $env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User') + ';' + (Join-Path $env:APPDATA 'npm')
}
function Invoke-Checked([string]$Command, [string[]]$Arguments) {
    & $Command @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Fallo $Command (codigo $LASTEXITCODE)." }
}
function Find-Codex {
    $root = Join-Path $env:APPDATA 'npm\node_modules\@openai'
    if (Test-Path -LiteralPath $root) {
        $packaged = Get-ChildItem -LiteralPath $root -Filter codex.exe -Recurse -File | Select-Object -First 1 -ExpandProperty FullName
        if ($packaged) { return $packaged }
    }
    $native = Get-Command codex.exe -ErrorAction SilentlyContinue
    if ($native) { return $native.Source }
    return $null
}
function Find-PowerBi {
    $candidates = @((Join-Path $env:ProgramFiles 'Microsoft Power BI Desktop\bin\PBIDesktop.exe'))
    foreach ($key in @('HKCU:\Software\Microsoft\Windows\CurrentVersion\App Paths\PBIDesktop.exe', 'HKLM:\Software\Microsoft\Windows\CurrentVersion\App Paths\PBIDesktop.exe')) {
        if (Test-Path $key) { $candidates += (Get-Item $key).GetValue('') }
    }
    if (Get-Command Get-AppxPackage -ErrorAction SilentlyContinue) {
        $candidates += @(Get-AppxPackage -Name Microsoft.MicrosoftPowerBIDesktop -ErrorAction SilentlyContinue | ForEach-Object { Join-Path $_.InstallLocation 'bin\PBIDesktop.exe' })
    }
    $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
}
function Ensure-Winget([string]$Command, [string]$Package) {
    if (Get-Command $Command -ErrorAction SilentlyContinue) { Write-Host "OK: $Command"; return }
    if (!(Get-Command winget.exe -ErrorAction SilentlyContinue)) { throw 'Falta winget. Instala o actualiza App Installer desde Microsoft Store y vuelve a ejecutar este archivo.' }
    Invoke-Checked 'winget.exe' @('install', '--id', $Package, '--exact', '--source', 'winget', '--silent', '--accept-package-agreements', '--accept-source-agreements', '--disable-interactivity')
    Refresh-Path
    if (!(Get-Command $Command -ErrorAction SilentlyContinue)) { throw "No se encontro $Command despues de instalarlo. Reinicia Windows y repeti este script." }
}
function Ensure-PowerBi {
    $installed = Find-PowerBi
    if ($installed) { Write-Host "OK: Power BI Desktop ($installed)"; return $installed }
    if (!(Get-Command winget.exe -ErrorAction SilentlyContinue)) { throw 'Falta winget para instalar Power BI Desktop. Instala o actualiza App Installer desde Microsoft Store y vuelve a ejecutar este archivo.' }
    Write-Host 'Instalando Power BI Desktop. Windows puede pedir permisos de administrador.'
    Invoke-Checked 'winget.exe' @('install', '--id', 'Microsoft.PowerBI', '--exact', '--source', 'winget', '--architecture', 'x64', '--silent', '--no-upgrade', '--accept-package-agreements', '--accept-source-agreements', '--disable-interactivity')
    $installed = Find-PowerBi
    if (!$installed) { throw 'No se encontro Power BI Desktop despues de instalarlo. Si Windows pide reiniciar, reinicia y repeti este script; si ya esta instalado en otra carpeta, revisa su instalacion.' }
    Write-Host "OK: Power BI Desktop ($installed)"
    return $installed
}
function Get-Checks {
    $codex = Find-Codex
    $prefix = Join-Path $env:APPDATA 'npm\node_modules'
    $configHome = if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $env:USERPROFILE '.codex' }
    $skillRoot = Join-Path $configHome 'plugins\cache\fabric-collection\powerbi-authoring'
    $skills = if (Test-Path -LiteralPath $skillRoot) { Get-ChildItem -LiteralPath $skillRoot -Directory | Where-Object { Test-Path (Join-Path $_.FullName 'skills\powerbi-report-cli\SKILL.md') } | Sort-Object LastWriteTime -Descending | Select-Object -First 1 } else { $null }
    $config = Join-Path $configHome 'config.toml'
    $mcp = (Test-Path -LiteralPath $config) -and ((Get-Content -LiteralPath $config -Raw) -match 'powerbi-authoring|powerbi-modeling')
    [ordered]@{
        'Windows de 64 bits' = [Environment]::Is64BitOperatingSystem
        'Aplicacion instalada' = (Test-Path -LiteralPath (Join-Path $AppFolder 'PowerBI.IA.exe'))
        'Node.js' = [bool](Get-Command node.exe -ErrorAction SilentlyContinue)
        'npm' = [bool](Get-Command npm.cmd -ErrorAction SilentlyContinue)
        'Git' = [bool](Get-Command git.exe -ErrorAction SilentlyContinue)
        'Codex nativo' = [bool]$codex
        'Puente Power BI' = (Test-Path -LiteralPath (Join-Path $prefix '@microsoft\powerbi-desktop-bridge-cli\dist\cli.js'))
        'Editor de informes' = (Test-Path -LiteralPath (Join-Path $prefix '@microsoft\powerbi-report-authoring-cli\package.json'))
        'Power BI Desktop' = [bool](Find-PowerBi)
        'Skills de Power BI' = [bool]$skills
        'Registro de herramientas Codex' = [bool]$mcp
    }
}

$logging = $false
try {
    if (![Environment]::Is64BitOperatingSystem) { throw 'Se requiere Windows de 64 bits.' }
    Refresh-Path
    if ($CheckOnly) {
        $checks = Get-Checks
        foreach ($entry in $checks.GetEnumerator()) { Write-Host ((@('FALTA', 'OK')[[int][bool]$entry.Value]) + ': ' + $entry.Key) }
        Write-Host 'Esta comprobacion no instala nada. No valida la sesion, la plantilla ni un informe real.'
        if (@($checks.Values | Where-Object { !$_ }).Count) { exit 2 }
        exit 0
    }
    if (!$FromApp -and (Get-Process -Name 'PowerBI.IA' -ErrorAction SilentlyContinue)) { throw 'Cerra Power BI + IA antes de preparar los requisitos y volve a ejecutar este archivo.' }
    $logFolder = Join-Path $StateFolder 'Logs'
    New-Item -ItemType Directory -Path $logFolder -Force | Out-Null
    $logFile = Join-Path $logFolder ('instalacion-' + (Get-Date -Format yyyyMMdd-HHmmss) + '.txt')
    Start-Transcript -Path $logFile | Out-Null; $logging = $true
    Write-Host 'Se descargaran herramientas oficiales de Microsoft y OpenAI. Windows puede pedir permisos para Node.js, Git y Power BI Desktop.'
    $powerBi = Ensure-PowerBi
    Ensure-Winget 'node.exe' 'OpenJS.NodeJS.LTS'
    Ensure-Winget 'git.exe' 'Git.Git'
    if (!(Get-Command npm.cmd -ErrorAction SilentlyContinue)) { throw 'Node.js no incluye npm disponible. Repara su instalacion y repeti el script.' }
    $nodeMajor = [int]((& node.exe -p 'parseInt(process.versions.node)').Trim())
    if ($nodeMajor -lt 20) {
        Write-Host 'Actualizando Node.js LTS para preparar el equipo...'
        Invoke-Checked 'winget.exe' @('install', '--id', 'OpenJS.NodeJS.LTS', '--exact', '--source', 'winget', '--silent', '--accept-package-agreements', '--accept-source-agreements', '--disable-interactivity')
        Refresh-Path
        $nodeMajor = [int]((& node.exe -p 'parseInt(process.versions.node)').Trim())
        if ($nodeMajor -lt 20) { throw 'No se pudo activar Node.js 20 o superior. Reinicia Windows y reintenta la preparacion.' }
    }
    $npmPrefix = Join-Path $env:APPDATA 'npm'
    Invoke-Checked 'npm.cmd' @('install', '--global', '--prefix', $npmPrefix, '@openai/codex@0.179.0', '@microsoft/powerbi-desktop-bridge-cli@1.1.0', '@microsoft/powerbi-report-authoring-cli@0.5.0')
    $codex = Find-Codex
    if (!$codex) { throw 'No se encontro codex.exe despues de instalarlo.' }
    Invoke-Checked $codex @('--version')
    $marketplaces = & $codex plugin marketplace list
    if ($LASTEXITCODE -ne 0) { throw 'No se pudieron consultar los marketplaces de Codex.' }
    if (($marketplaces -join "`n") -notmatch '(?m)^fabric-collection\s') {
        Invoke-Checked $codex @('plugin', 'marketplace', 'add', 'https://github.com/microsoft/skills-for-fabric.git', '--ref', '25648a4efe364a302bf07940c8792ea98aab4047')
    }
    Invoke-Checked $codex @('plugin', 'add', 'powerbi-authoring@fabric-collection')
    $configHome = if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $env:USERPROFILE '.codex' }
    $skillRoot = Join-Path $configHome 'plugins\cache\fabric-collection\powerbi-authoring'
    $skillVersion = Get-ChildItem -LiteralPath $skillRoot -Directory | Where-Object { Test-Path (Join-Path $_.FullName 'skills\powerbi-report-cli\SKILL.md') } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (!$skillVersion) { throw 'No se encontraron las skills del plugin instalado.' }
    $settingsFile = Join-Path $StateFolder 'settings.json'
    $settings = if (Test-Path -LiteralPath $settingsFile) { Get-Content -LiteralPath $settingsFile -Raw | ConvertFrom-Json } else { [pscustomobject]@{} }
    $settings | Add-Member -NotePropertyName CodexPath -NotePropertyValue $codex -Force
    $settings | Add-Member -NotePropertyName SkillsFolder -NotePropertyValue (Join-Path $skillVersion.FullName 'skills') -Force
    if ($powerBi -and (!$settings.PSObject.Properties['PowerBiPath'] -or !$settings.PowerBiPath)) {
        $settings | Add-Member -NotePropertyName PowerBiPath -NotePropertyValue $powerBi -Force
    }
    if ($TemplateFolder) {
        $resolvedTemplate = (Resolve-Path -LiteralPath $TemplateFolder).Path
        $pbip = @(Get-ChildItem -LiteralPath $resolvedTemplate -Filter '*.pbip' -File)
        if ($pbip.Count -ne 1) { throw 'La plantilla debe contener exactamente un .pbip y sus carpetas de reporte y modelo.' }
        $settings | Add-Member -NotePropertyName TemplateFolder -NotePropertyValue $resolvedTemplate -Force
    }
    if (Test-Path -LiteralPath $settingsFile) { Copy-Item -LiteralPath $settingsFile -Destination ($settingsFile + '.' + (Get-Date -Format yyyyMMddHHmmssfff) + '.bak') }
    $json = $settings | ConvertTo-Json -Depth 20
    [IO.File]::WriteAllText($settingsFile + '.tmp', $json, [Text.UTF8Encoding]::new($false))
    Move-Item -LiteralPath ($settingsFile + '.tmp') -Destination $settingsFile -Force
    $checks = Get-Checks
    foreach ($entry in $checks.GetEnumerator()) { Write-Host ((@('FALTA', 'OK')[[int][bool]$entry.Value]) + ': ' + $entry.Key) }
    if (@($checks.Values | Where-Object { !$_ }).Count) { throw 'Quedaron componentes pendientes. Revisa los puntos FALTA, completa la instalacion indicada y repeti este script.' }
    Write-Host ''
    Write-Host 'Herramientas preparadas. Abri la app, completa el inicio de sesion de Codex con ChatGPT y elegi la plantilla PBIP aprobada.'
    Write-Host 'Power BI Desktop disponible. Registro:' $logFile
    if (!(Test-Path -LiteralPath (Join-Path $AppFolder 'PowerBI.IA.exe'))) { throw 'Las herramientas se prepararon, pero falta instalar la app con PowerBI-IA-Setup-1.3.0.exe.' }
    exit 0
} catch {
    Write-Host ('ERROR: ' + $_.Exception.Message) -ForegroundColor Red
    exit 1
} finally {
    if ($logging) { Stop-Transcript | Out-Null }
}
