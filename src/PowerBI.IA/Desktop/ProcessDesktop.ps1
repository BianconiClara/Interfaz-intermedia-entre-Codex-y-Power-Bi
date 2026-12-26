$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
[Console]::InputEncoding = [Text.UTF8Encoding]::new($false)
try {
    $request = ([Console]::In.ReadToEnd()).TrimStart([char]0xFEFF) | ConvertFrom-Json
    $statusText = & $request.node $request.bridge status --pid $request.processId
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo comprobar el informe.' }
    $status = ($statusText -join "`n") | ConvertFrom-Json
    $target = @($status.instances | Where-Object { $_.pid -eq $request.processId -and $_.currentFilePath -ieq $request.report -and $_.serverName -eq $request.server -and $_.databaseName -eq $request.database })
    if ($target.Count -ne 1) { throw 'Cambió la ventana.' }
    # Use Desktop's own refresh so its visuals, dirty state and saved cache agree.
    # The caller already rejects edits present before preparation begins.
    Add-Type -AssemblyName UIAutomationClient
    $process = Get-Process -Id $request.processId
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    $dialogs = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Window))
    if (@($dialogs | Where-Object { $_.Current.Name -in @('Cargar','Load','Actualizar','Refresh') }).Count -gt 0) {
        @{ ok = $true; alreadyLoading = $true } | ConvertTo-Json -Compress
        exit 0
    }
    $buttons = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Button))
    $button = $buttons | Where-Object { $_.Current.IsEnabled -and $_.Current.Name -in @('Actualizar ahora','Refresh now') -and $_.GetCurrentPropertyValue([System.Windows.Automation.AutomationElement]::IsInvokePatternAvailableProperty) } | Select-Object -First 1
    if ($null -eq $button) {
        # Restrict the fallback to the Home ribbon, excluding menus and report visuals.
        $ribbon = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'queriesGroup-group'))
        if ($null -ne $ribbon) {
            $button = $ribbon.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Button)) |
                Where-Object { $_.Current.IsEnabled -and $_.Current.Name -in @('Actualizar','Refresh') -and $_.GetCurrentPropertyValue([System.Windows.Automation.AutomationElement]::IsInvokePatternAvailableProperty) } | Select-Object -First 1
        }
    }
    if ($null -eq $button) { throw 'Actualizar no está disponible en Inicio.' }
    $button.SetFocus()
    Start-Sleep -Milliseconds 350
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    # Completion is verified separately through partition timestamps and row counts.
    @{ ok = $true } | ConvertTo-Json -Compress
} catch {
    @{ ok = $false; error = 'No se pudo actualizar el Excel en Power BI. Revisá permisos, archivo y columnas; el informe se conserva para reintentar.' } | ConvertTo-Json -Compress
    exit 1
}
