# Runs locally with synthetic service and socket records.
$ErrorActionPreference = 'Stop'
$scriptPath = Join-Path (Split-Path -Parent $PSScriptRoot) 'Show-RunningServices.ps1'
$parseErrors = $null
$null = [System.Management.Automation.Language.Parser]::ParseFile($scriptPath, [ref]$null, [ref]$parseErrors)
if ($parseErrors) { throw ($parseErrors -join [Environment]::NewLine) }

function Get-CimInstance {
    param($ClassName, $Filter, $ErrorAction)
    switch ($ClassName) {
        Win32_OperatingSystem { [pscustomobject]@{ Caption = 'Example Windows' } }
        Win32_Service {
            [pscustomobject]@{ Name = 'ExampleWorker'; DisplayName = 'Example Worker'; ProcessId = 10001; PathName = 'C:\Example\worker.exe' }
            [pscustomobject]@{ Name = 'UnrelatedService'; DisplayName = 'Unrelated'; ProcessId = 10002; PathName = 'C:\Example\unrelated.exe' }
        }
    }
}

$simulatePortError = $false
function Get-NetTCPConnection {
    param($State, $ErrorAction)
    if ($simulatePortError) { throw 'Synthetic socket read failure' }
    foreach ($port in 9182,9180,9180) {
        [pscustomobject]@{ OwningProcess = 10001; LocalPort = $port }
    }
    [pscustomobject]@{ OwningProcess = 10002; LocalPort = 11111 }
}
function Get-ItemProperty { param($Path,$ErrorAction) }

$report = & $scriptPath
if (!$report -or $report -match 'ExampleWorker|UnrelatedService') { throw 'Default output unexpectedly included unknown services.' }
$report = & $scriptPath -AdditionalServiceNames 'ExampleWork*'
if ($report -notmatch 'ExampleWorker版本：未知 端口：9180, 9182' -or $report -match 'UnrelatedService|11111') {
    throw 'Expected a wildcard match and sorted, unique TCP ports from its PID.'
}
$simulatePortError = $true
$report = & $scriptPath -AdditionalServiceNames 'ExampleWorker'
if ($report -notmatch 'ExampleWorker版本：未知 端口：采集失败') { throw 'Port collection failure was lost in the summary.' }
'PASS Windows inventory script, service matching and TCP ports'
