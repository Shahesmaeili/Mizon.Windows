#Requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory, ParameterSetName = 'Install')][string] $PublishedExecutable,
    [Parameter(Mandatory, ParameterSetName = 'Install')][ValidatePattern('^S-1-5-21-(?:[0-9]+-){3}[0-9]+$')][string] $OwnerSid,
    [Parameter(Mandatory, ParameterSetName = 'Install')][ValidatePattern('^USB\\VID_8087&PID_0026\\[a-zA-Z0-9&]+$')][string] $AdapterInstance,
    [Parameter(Mandatory, ParameterSetName = 'Install')][ValidatePattern('^[0-9a-fA-F]{12}$')][string] $AirPodsAddress,
    [Parameter(Mandatory, ParameterSetName = 'Remove')][switch] $Remove
)

$ErrorActionPreference = 'Stop'
$serviceName = 'Mizon.AirPods'
$programFiles = [Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFiles)
$installDirectory = Join-Path $programFiles 'Mizon AirPods Service'
$installedExecutable = Join-Path $installDirectory 'Mizon.AirPods.Service.exe'
$service = Get-CimInstance Win32_Service -Filter "Name='$serviceName'"

if ($Remove) {
    if (!$service) { return }
    if (!$service.PathName.StartsWith(('"' + $installedExecutable + '" --serve '), [StringComparison]::OrdinalIgnoreCase)) {
        throw 'The registered service belongs to another installation.'
    }
    if ($PSCmdlet.ShouldProcess($serviceName, 'Stop, restore Bluetooth, and unregister')) {
        $controller = Get-Service -Name $serviceName
        if ($controller.Status -ne 'Stopped') { Stop-Service -Name $serviceName }
        $controller.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60))
        $current = Get-CimInstance Win32_Service -Filter "Name='$serviceName'"
        if ($current.ExitCode -ne 0) { throw 'The service did not confirm clean shutdown. Its registration has been preserved.' }
        & (Join-Path ([Environment]::SystemDirectory) 'sc.exe') delete $serviceName
        if ($LASTEXITCODE -ne 0) { throw 'Windows did not unregister the service.' }
        [IO.File]::Delete($installedExecutable)
        [IO.Directory]::Delete($installDirectory)
    }
    return
}

if ($service -or (Test-Path -LiteralPath $installDirectory)) { throw 'A Mizon service installation already exists.' }
$wpods = Get-CimInstance Win32_Service -Filter "Name='WPodsService'"
if ($wpods -and ($wpods.State -ne 'Stopped' -or $wpods.StartMode -ne 'Disabled')) {
    throw 'Disable and stop the WPods radio service before installing Mizon AirPods.'
}
if ($AirPodsAddress -eq '000000000000') { throw 'The selected paired AirPods identity is invalid.' }
$physical = Get-PnpDevice -PresentOnly -InstanceId $AdapterInstance
$binding = (Get-PnpDeviceProperty -InstanceId $AdapterInstance -KeyName DEVPKEY_Device_Service).Data
if ($physical.Status -ne 'OK' -or $binding -ne 'BTHUSB') { throw 'The selected physical Bluetooth adapter must be healthy on its original driver.' }
$binary = Get-Item -LiteralPath $PublishedExecutable
if ($binary.Name -ne 'Mizon.AirPods.Service.exe' -or $binary.PSIsContainer) { throw 'Select the published Mizon service executable.' }
$architecture = $env:PROCESSOR_ARCHITEW6432
if (!$architecture) { $architecture = $env:PROCESSOR_ARCHITECTURE }
$expectedMachine = switch ($architecture) {
    'AMD64' { 0x8664 }
    'ARM64' { 0xAA64 }
    default { throw 'The AirPods service requires x64 or ARM64 Windows.' }
}
$reader = [IO.BinaryReader]::new([IO.File]::OpenRead($binary.FullName))
try {
    if ($reader.BaseStream.Length -lt 64 -or $reader.ReadUInt16() -ne 0x5A4D) {
        throw 'The selected executable is not a Windows PE file.'
    }
    $reader.BaseStream.Position = 60
    $header = $reader.ReadInt32()
    if ($header -lt 64 -or $header -gt $reader.BaseStream.Length - 6) {
        throw 'The selected executable has an invalid PE header.'
    }
    $reader.BaseStream.Position = $header
    if ($reader.ReadUInt32() -ne 0x00004550 -or $reader.ReadUInt16() -ne $expectedMachine) {
        throw "Publish the AirPods service for the native $architecture architecture of this installation."
    }
} finally {
    $reader.Dispose()
}
if (!$PSCmdlet.ShouldProcess($serviceName, 'Install the Mizon Bluetooth service and configure automatic startup')) { return }

[IO.Directory]::CreateDirectory($installDirectory) | Out-Null
try {
    [IO.File]::Copy($binary.FullName, $installedExecutable, $false)
    if ((Get-FileHash -LiteralPath $installedExecutable).Hash -ne (Get-FileHash -LiteralPath $binary.FullName).Hash) {
        throw 'The protected service copy failed integrity verification.'
    }
    & $installedExecutable --supports-radio
    if ($LASTEXITCODE -ne 0) { throw 'This build does not contain the supported USB/IP transport.' }
    $command = '"' + $installedExecutable + '" --serve ' + $OwnerSid + ' "' + $AdapterInstance + '" ' + $AirPodsAddress
    New-Service -Name $serviceName -BinaryPathName $command -DisplayName 'Mizon AirPods' -StartupType Automatic | Out-Null
} catch {
    if (!(Get-Service -Name $serviceName -ErrorAction SilentlyContinue)) {
        if (Test-Path -LiteralPath $installedExecutable) { [IO.File]::Delete($installedExecutable) }
        [IO.Directory]::Delete($installDirectory)
    }
    throw
}
Write-Output 'Mizon AirPods is registered. It will start at next boot or when started by an administrator.'
