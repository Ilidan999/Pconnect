# Executed in a fresh Windows PowerShell process with a private temporary directory.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$script:modes = @{ Alpha = 2; Beta = 3; Other = 3 }
$script:delayed = 0
$script:running = @{ Alpha = 'Running'; Beta = 'Stopped'; Other = 'Running' }
function Get-Service($Name) {
    foreach ($item in $script:modes.Keys) {
        if ($Name -and $Name -ne $item) { continue }
        [pscustomobject]@{ Name=$item; DisplayName=$item; Status=$script:running[$item] }
    }
}
function Get-ItemProperty($LiteralPath) {
    $item = Split-Path $LiteralPath -Leaf
    @{ Start=$script:modes[$item]; DelayedAutoStart=$script:delayed }
}
function Stop-Service($InputObject) {
    Add-Content -LiteralPath (Join-Path $env:PCONNECT_STATE 'stopped.txt') -Value $InputObject.Name
    $script:running[$InputObject.Name] = 'Stopped'
}
function Set-Service($Name, $StartupType) {
    if ($env:SIMULATE -eq 'access' -and $Name -eq 'Alpha') { throw 'Access denied' }
    if ($env:SIMULATE -eq 'wrong-mode' -and $Name -eq 'Alpha') {
        $script:modes[$Name] = 4
        return
    }
    $script:modes[$Name] = @{ Automatic=2; Manual=3; Disabled=4 }[$StartupType]
}
function Start-Service($Name) {
    if ($Name -ne 'Alpha') { throw 'Attempt to start a previously stopped service' }
    $script:running[$Name] = if ($env:SIMULATE -eq 'stopped') { 'Stopped' } else { 'Running' }
}
function Get-CimInstance {
    if ($env:PCONNECT_MODE -eq 'restore') {
        [pscustomobject]@{ ExecutablePath='test.exe'; CommandLine='test.exe -sample' }
    }
}
function Stop-Process { throw 'Unexpected process operation' }
function sc.exe {
    if (($args -join ' ') -ne 'config Alpha start= delayed-auto') { throw 'Unexpected service configuration' }
    $script:delayed = 1
    $global:LASTEXITCODE = 0
}
