$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
[Console]::InputEncoding = [Text.UTF8Encoding]::new($false)
try {
    $request = ([Console]::In.ReadToEnd()).TrimStart([char]0xFEFF) | ConvertFrom-Json
    $assembly = [Reflection.Assembly]::LoadFrom($request.adomdPath)
    $builder = New-Object System.Data.Common.DbConnectionStringBuilder
    $builder['Data Source'] = $request.server
    $builder['Initial Catalog'] = $request.database
    $builder['Application Name'] = 'PowerBI.IA.ReadOnly'
    $connection = New-Object Microsoft.AnalysisServices.AdomdClient.AdomdConnection($builder.ConnectionString)
    try {
        $connection.Open()
        $tables = $connection.GetSchemaDataSet('TMSCHEMA_TABLES', $null).Tables[0]
        $partitions = $connection.GetSchemaDataSet('TMSCHEMA_PARTITIONS', $null).Tables[0]
        $measures = $connection.GetSchemaDataSet('TMSCHEMA_MEASURES', $null).Tables[0]
        $rows = @(); $ready = $true; $sourcesMatch = $true; $excelPartitions = @()
        $required = @($partitions.Rows | Where-Object { $_.Type -eq 4 })
        if ($required.Count -eq 0) { throw 'No se encontraron tablas de Excel para comprobar.' }
        foreach ($partition in $required) {
            $literal = '"' + $request.source.Replace('"','""') + '"'
            $code = [string]$partition.QueryDefinition
            if ($code -match '\b(?:Sql\s*\.\s*Database|Web\s*\.\s*Contents|Odbc\s*\.|OleDb\s*\.|Python\s*\.\s*Execute|R\s*\.\s*Execute|OData\s*\.\s*Feed|SharePoint\s*\.|Folder\s*\.\s*(?:Files|Contents)|Expression\s*\.\s*Evaluate)') { $sourcesMatch = $false }
            $fileCalls = [regex]::Matches($code, 'File\s*\.\s*Contents\s*\(\s*("(?:[^"]|"")*")\s*\)', 'IgnoreCase')
            if ($fileCalls.Count -eq 0) {
                # A literal step/label table is not another data source. No functions,
                # references, let expressions or dynamic values are accepted here.
                if (-not [regex]::IsMatch($code, $request.inlineTablePattern, [Text.RegularExpressions.RegexOptions]::IgnoreCase, [TimeSpan]::FromSeconds(2))) { $sourcesMatch = $false }
            } else { $excelPartitions += $partition }
            foreach ($call in $fileCalls) { if ($call.Groups[1].Value -ine $literal) { $sourcesMatch = $false } }
            if ($partition.State -ne 1 -or -not [string]::IsNullOrEmpty([string]$partition.ErrorMessage)) { $ready = $false }
        }
        if ($excelPartitions.Count -eq 0) { $sourcesMatch = $false }
        if ($sourcesMatch -and $ready) {
            foreach ($tableId in @($excelPartitions | Select-Object -ExpandProperty TableID -Unique)) {
                $table = @($tables.Rows | Where-Object ID -eq $tableId)[0]
                $tableName = [string]$table.Name
                $command = $connection.CreateCommand(); $command.CommandTimeout = 25
                $command.CommandText = "EVALUATE ROW(""Rows"", COALESCE(COUNTROWS('" + $tableName.Replace("'","''") + "'),0))"
                $reader = $command.ExecuteReader()
                try { if (-not $reader.Read()) { throw 'Falta el resultado de la comprobación.' }; $count = [long]$reader.GetValue(0) }
                finally { $reader.Dispose(); $command.Dispose() }
                if ($count -le 0) { $ready = $false }
                $rows += @{ table = $tableName; rows = $count }
            }
            # Evaluate every existing measure without changing its definition or assuming a nonzero business result.
            foreach ($measure in $measures.Rows) {
                if ($measure.State -ne 1 -or -not [string]::IsNullOrEmpty([string]$measure.ErrorMessage)) { $ready = $false; continue }
                $table = @($tables.Rows | Where-Object ID -eq $measure.TableID)[0]
                $command = $connection.CreateCommand(); $command.CommandTimeout = 25
                $command.CommandText = "EVALUATE ROW(""Value"", '" + ([string]$table.Name).Replace("'","''") + "'[" + ([string]$measure.Name).Replace(']',']]') + "])"
                $reader = $command.ExecuteReader()
                try { if (-not $reader.Read()) { $ready = $false } } finally { $reader.Dispose(); $command.Dispose() }
            }
        }
        $lastRefresh = ($excelPartitions | Sort-Object RefreshedTime | Select-Object -First 1).RefreshedTime
        @{ ready = ($ready -and $sourcesMatch); sourcesMatch = $sourcesMatch; tables = @($rows); measureCount = $measures.Rows.Count; refreshedUtc = [DateTime]::SpecifyKind($lastRefresh,[DateTimeKind]::Utc).ToString('o') } | ConvertTo-Json -Depth 5 -Compress
    } finally { $connection.Dispose() }
} catch {
    # No credentials, M expressions, data rows or internal exceptions in the UI protocol.
    @{ ready = $false; sourcesMatch = $false; tables = @(); error = 'No se pudo comprobar la carga de datos en Power BI.' } | ConvertTo-Json -Compress
    exit 1
}
