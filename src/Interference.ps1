$ErrorActionPreference = 'Stop'
$directory = $env:PCONNECT_STATE
$services = Join-Path $directory 'saved-services.json'
$processes = Join-Path $directory 'saved-processes.json'

function Read-Entries($path) {
    if (Test-Path -LiteralPath $path) {
        $json = Get-Content -LiteralPath $path -Raw -Encoding UTF8
        if ([string]::IsNullOrWhiteSpace($json)) { throw "Empty recovery file: $path" }
        $entries = $json | ConvertFrom-Json
        if ($null -eq $entries -and $json.Trim() -ne '[]') { throw "Invalid recovery file: $path" }
        foreach ($entry in $entries) { $entry }
    }
}

function Save-Entries($path, $items) {
    if ($items.Count -eq 0) {
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
        return
    }
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    $temporary = Join-Path $directory ([guid]::NewGuid().ToString() + '.tmp')
    try {
        [IO.File]::WriteAllText($temporary, (ConvertTo-Json -InputObject @($items) -Depth 4))
        if ([IO.File]::Exists($path)) { [IO.File]::Replace($temporary, $path, $nullBackup) }
        else { [IO.File]::Move($temporary, $path) }
    } finally {
        if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
    }
}

function Restore-Entries($path, $restore) {
    try {
        $entries = @(Read-Entries $path)
        if (!$entries.Count) { Save-Entries $path $entries }
        foreach ($entry in $entries) {
            try { & $restore $entry }
            catch {
                [Console]::Error.WriteLine(('{0}: {1}' -f $entry.Name, $_.Exception.Message))
                $script:failed = $true
                continue
            }
            $entries = @($entries | Where-Object { $_ -ne $entry })
            Save-Entries $path $entries
        }
    } catch {
        # A damaged journal must not prevent restoration of the other one.
        [Console]::Error.WriteLine($_.Exception.Message)
        $script:failed = $true
    }
}

function Read-ServiceSettings($name) {
    Get-ItemProperty -LiteralPath ('HKLM:\SYSTEM\CurrentControlSet\Services\' + $name)
}

$nullBackup = [System.Management.Automation.Language.NullString]::Value
if ($env:PCONNECT_MODE -eq 'restore') {
    $failed = $false
    Restore-Entries $services {
        param($entry)
        if (!$entry.Name -or $entry.Running -isnot [bool]) { throw 'Invalid service record' }
        $type = switch ([int]$entry.Start) {
            2 { 'Automatic' } 3 { 'Manual' } 4 { 'Disabled' }
            default { throw "Unsupported startup type: $($entry.Start)" }
        }
        if ($entry.Running -and $entry.Start -eq 4) {
            # A service may have been disabled while it was running.
            Set-Service -Name $entry.Name -StartupType Manual
            try { Start-Service -Name $entry.Name }
            finally { Set-Service -Name $entry.Name -StartupType Disabled }
        } else {
            Set-Service -Name $entry.Name -StartupType $type
            if ($entry.Running) { Start-Service -Name $entry.Name }
        }
        if ($entry.Delayed -and $entry.Start -eq 2) {
            & sc.exe config $entry.Name 'start=' 'delayed-auto' | Out-Null
            if ($LASTEXITCODE -ne 0) { throw 'Delayed start configuration failed' }
        }
        $actual = Read-ServiceSettings $entry.Name
        if ($actual.Start -ne $entry.Start -or
            ($entry.Delayed -and $entry.Start -eq 2 -and $actual.DelayedAutoStart -ne 1)) {
            throw 'Service startup mode was not restored'
        }
        $expected = if ($entry.Running) { 'Running' } else { 'Stopped' }
        if ((Get-Service -Name $entry.Name).Status -ne $expected) {
            throw "Service did not reach expected state: $expected"
        }
    }
    Restore-Entries $processes {
        param($entry)
        if (!$entry.Path -or !$entry.CmdLine) { throw 'Incomplete process record' }
        $matching = Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -eq $entry.Path -and $_.CommandLine -eq $entry.CmdLine }
        if ($matching) { return }
        $command = $entry.CmdLine.TrimStart()
        $quoted = '"' + $entry.Path + '"'
        if ($command.StartsWith($quoted, [StringComparison]::OrdinalIgnoreCase)) { $argsText = $command.Substring($quoted.Length) }
        elseif ($command.StartsWith($entry.Path, [StringComparison]::OrdinalIgnoreCase)) { $argsText = $command.Substring($entry.Path.Length) }
        elseif ($command -match '^(?:"([^"]+)"|(\S+))(.*)$') {
            # Some clients record a relative program name in their command line.
            $program = $Matches[1] + $Matches[2]
            if ([IO.Path]::GetFileName($program) -ne [IO.Path]::GetFileName($entry.Path)) {
                throw 'Cannot identify original process arguments'
            }
            $argsText = $Matches[3]
        }
        else { throw 'Cannot identify original process arguments' }
        $info = New-Object Diagnostics.ProcessStartInfo
        $info.FileName = $entry.Path
        $info.Arguments = $argsText.TrimStart()
        $info.WorkingDirectory = Split-Path $entry.Path -Parent
        $info.UseShellExecute = $false
        [Diagnostics.Process]::Start($info).Dispose()
    }
    if ($failed) { exit 1 }
    return
}

if ($env:PCONNECT_MODE -ne 'stop') { throw 'Unknown operation' }
if ((Test-Path -LiteralPath $services) -or (Test-Path -LiteralPath $processes)) {
    throw 'Restore pending programs before starting another session'
}
$targets = $env:PCONNECT_TARGETS | ConvertFrom-Json
$pattern = ($targets.keywords | ForEach-Object { [regex]::Escape($_) }) -join '|'
$oldServices = @()
$oldProcesses = @()
$selectedServices = @()
$selectedProcesses = @()
if ($targets.services.Count -or $pattern) {
    $selectedServices = @(Get-Service | Where-Object {
        $_.Name -in $targets.services -or ($pattern -and ($_.Name -match $pattern -or $_.DisplayName -match $pattern))
    })
}
if ($targets.processes.Count -or $pattern) {
    $selectedProcesses = @(Get-CimInstance Win32_Process | Where-Object {
        [IO.Path]::GetFileNameWithoutExtension($_.Name) -in $targets.processes -or ($pattern -and $_.Name -match $pattern)
    })
}
foreach ($service in $selectedServices) {
    if ($service.Status -notin 'Running','Stopped') { throw "Service is changing state: $($service.Name)" }
    $settings = Read-ServiceSettings $service.Name
    if ($settings.Start -notin 2,3,4) { throw "Unsupported startup type: $($service.Name)" }
    $oldServices += [pscustomobject]@{ Name=$service.Name; Start=$settings.Start; Running=($service.Status -eq 'Running'); Delayed=($settings.DelayedAutoStart -eq 1) }
}
foreach ($process in $selectedProcesses) {
    if (!$process.ExecutablePath -or !$process.CommandLine) { throw "Cannot save process: $($process.Name)" }
    $oldProcesses += [pscustomobject]@{ Name=$process.Name; Path=$process.ExecutablePath; CmdLine=$process.CommandLine; Id=$process.ProcessId }
}
if ($selectedServices.Count) { Save-Entries $services $oldServices }
if ($selectedProcesses.Count) { Save-Entries $processes $oldProcesses }
foreach ($service in $selectedServices) {
    if ($service.Status -eq 'Running') { Stop-Service -InputObject $service }
    Set-Service -Name $service.Name -StartupType Disabled
    if ((Read-ServiceSettings $service.Name).Start -ne 4 -or (Get-Service -Name $service.Name).Status -ne 'Stopped') {
        throw "Service was not disabled: $($service.Name)"
    }
}
foreach ($process in $selectedProcesses) {
    $live = Get-CimInstance Win32_Process -Filter ('ProcessId = ' + [int]$process.ProcessId)
    if ($live -and $live.CreationDate -eq $process.CreationDate -and $live.ExecutablePath -eq $process.ExecutablePath) {
        Stop-Process -Id $process.ProcessId -Force
    }
}
