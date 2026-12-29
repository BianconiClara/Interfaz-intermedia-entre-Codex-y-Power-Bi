[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$tokens = $null; $parseErrors = $null
$source = Join-Path $PSScriptRoot 'Instalar-requisitos.ps1'
$ast = [System.Management.Automation.Language.Parser]::ParseFile($source, [ref]$tokens, [ref]$parseErrors)
if ($parseErrors.Count) { throw ($parseErrors | Out-String) }
# Load only the installation function; all system access is simulated below.
$definition = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Ensure-PowerBi' }, $false)
. ([scriptblock]::Create($definition.Extent.Text))
function Find-PowerBi { return $script:installed }
function Get-Command { param($Name, $ErrorAction) if ($script:hasWinget) { return [pscustomobject]@{ Source = 'winget.exe' } } }
function Invoke-Checked {
    param($Command, $Arguments)
    $script:calls += ,@{ Command = $Command; Arguments = $Arguments }
    if ($script:installFails) { throw 'Simulated installer failure' }
    $script:installed = $script:installedAfter
}
function Assert($Condition, $Message) { if (!$Condition) { throw $Message } }
function Reset-Scenario {
    $script:installed = $null; $script:installedAfter = 'C:\Program Files\Microsoft Power BI Desktop\bin\PBIDesktop.exe'
    $script:hasWinget = $true; $script:installFails = $false; $script:calls = @()
}
function Expect-Failure($Message) {
    $caught = $null
    try { Ensure-PowerBi | Out-Null } catch { $caught = $_.Exception.Message }
    Assert ($caught -and $caught.Contains($Message)) "Expected failure: $Message; actual: $caught"
}
Reset-Scenario
$script:installed = 'C:\Existing Store installation\PBIDesktop.exe'
$result = Ensure-PowerBi
Assert ($result -eq $script:installed -and $script:calls.Count -eq 0) 'Existing installation was modified'
Write-Output 'PASS Existing installation is preserved without invoking WinGet'
Reset-Scenario
$result = Ensure-PowerBi
Assert ($result -eq $script:installedAfter -and $script:calls.Count -eq 1) 'Missing installation was not installed and detected'
$call = $script:calls[0]
Assert ($call.Command -eq 'winget.exe') 'Wrong installer command'
foreach ($argument in @('Microsoft.PowerBI', '--exact', 'winget', '--architecture', 'x64', '--no-upgrade', '--silent')) {
    Assert ($call.Arguments -contains $argument) "Missing argument: $argument"
}
Write-Output 'PASS Missing Power BI installs exact x64 package and verifies executable'
Reset-Scenario
$script:hasWinget = $false
Expect-Failure 'Falta winget'
Assert ($script:calls.Count -eq 0) 'Installer invoked without WinGet'
Write-Output 'PASS Missing WinGet gives actionable error without installation'
Reset-Scenario
$script:installFails = $true
Expect-Failure 'Simulated installer failure'
Write-Output 'PASS Installer failure propagates instead of claiming success'
Reset-Scenario
$script:installedAfter = $null
Expect-Failure 'No se encontro Power BI Desktop despues'
Write-Output 'PASS Missing executable after installation is rejected'
$checkOnly = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.IfStatementAst] -and $node.Clauses[0].Item1.Extent.Text -eq '$CheckOnly' }, $true)
Assert ($null -ne $checkOnly -and $checkOnly.Extent.EndOffset -lt $ast.Extent.Text.IndexOf('$powerBi = Ensure-PowerBi')) 'CheckOnly must exit before installation'
Assert ($checkOnly.Extent.Text -match 'exit 0' -and $checkOnly.Extent.Text -match 'exit 2' -and $checkOnly.Extent.Text -notmatch 'Ensure-PowerBi') 'CheckOnly must remain read-only'
Write-Output 'PASS CheckOnly exits before installation'
Write-Output 'RESULT: 6 passed, 0 failed. No software was installed.'
