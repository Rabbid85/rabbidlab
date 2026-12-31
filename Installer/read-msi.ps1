# prints what build.ps1 checks in the client's MSI, as json
param([Parameter(Mandatory)] [string] $Msi)
$ErrorActionPreference = 'Stop'

# there's no .NET api for this, and powershell can't call these by name
function Invoke-Com($on, [string] $name, [object[]] $with, [string] $as = 'InvokeMethod') {
    $on.GetType().InvokeMember($name, $as, $null, $on, $with)
}

$installer = New-Object -ComObject WindowsInstaller.Installer
$database = Invoke-Com $installer 'OpenDatabase' @($Msi, 0)

function Read-Value([string] $table, [string] $column, [string] $key, [string] $value) {
    $view = Invoke-Com $database 'OpenView' @("SELECT ``$column`` FROM ``$table`` WHERE ``$key`` = '$value'")
    $null = Invoke-Com $view 'Execute' $null
    $row = Invoke-Com $view 'Fetch' $null
    if ($row) {
        Invoke-Com $row 'StringData' @(1) 'GetProperty'
    }
}

function Read-Step([string] $action) {
    [int] (Read-Value 'InstallExecuteSequence' 'Sequence' 'Action' $action)
}

@{
    Exe = Read-Value 'File' 'Version' 'File' 'ClientExe'
    GuardExe = Read-Value 'File' 'Version' 'File' 'GuardExe'
    Product = Read-Value 'Property' 'Value' 'Property' 'ProductVersion'
    Program = Read-Value 'Component' 'ComponentId' 'Component' 'Program'
    Guard = Read-Value 'Component' 'ComponentId' 'Component' 'Guard'
    GuardService = Read-Value 'ServiceInstall' 'Component_' 'Name' 'RabbidLabClientGuard'
    Execute = Read-Step 'InstallExecute'
    RemoveOld = Read-Step 'RemoveExistingProducts'
    Finalize = Read-Step 'InstallFinalize'
} | ConvertTo-Json
