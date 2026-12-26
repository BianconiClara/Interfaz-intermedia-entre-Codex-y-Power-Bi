$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
[Console]::InputEncoding = [Text.UTF8Encoding]::new($false)
try {
    $request = ([Console]::In.ReadToEnd()).TrimStart([char]0xFEFF) | ConvertFrom-Json
    if ($request.action -ne 'Save') { throw 'Acción no permitida.' }
    $statusText = & $request.node $request.bridge status --pid $request.processId
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo comprobar la ventana.' }
    $status = ($statusText -join "`n") | ConvertFrom-Json
    $instance = @($status.instances | Where-Object { $_.pid -eq $request.processId -and $_.currentFilePath -ieq $request.report })
    if ($instance.Count -ne 1) { throw 'La ventana cambió de informe.' }
    Add-Type -AssemblyName UIAutomationClient
    $process = Get-Process -Id $request.processId
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'save')
    $button = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants,$condition) | Where-Object { $_.Current.IsEnabled } | Select-Object -First 1
    if ($null -eq $button) { throw 'Guardar no está disponible.' }
    $button.SetFocus()
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    @{ ok = $true } | ConvertTo-Json -Compress
} catch {
    @{ ok = $false; error = 'Power BI no pudo guardar el informe. Revisá si muestra un aviso y reintentá desde la app.' } | ConvertTo-Json -Compress
    exit 1
}
