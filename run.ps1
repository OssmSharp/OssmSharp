#Requires -Version 7.4
<#
.SYNOPSIS
Builds and runs the OssmSharp web application.
.DESCRIPTION
Starts the single-process web host on fixed IPv4 loopback ports for the user
controls (default 5002) and guest controls (default 5001). Press Ctrl+C to stop.
Use -WhatIf to preview without building or starting the application.
.PARAMETER AdminPort
The loopback port for the local user web application. The default is 5002.
.PARAMETER GuestPort
The loopback port for the guest web application. The default is 5001.
.PARAMETER DeviceIdentifier
The device identifier to select automatically. Leave empty to use discovery.
.EXAMPLE
pwsh -File ./run.ps1
.EXAMPLE
pwsh -File ./run.ps1 -AdminPort 5102 -GuestPort 5101 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidateRange(1024, 65535)]
    [int] $AdminPort = 5002,

    [ValidateRange(1024, 65535)]
    [int] $GuestPort = 5001,

    [string] $DeviceIdentifier = ''
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

if ($AdminPort -eq $GuestPort) {
    throw 'AdminPort and GuestPort must use different ports.'
}

$framework = if ($IsWindows) {
    'net11.0-windows10.0.19041.0'
}
elseif ($IsMacOS) {
    'net11.0-macos27.2'
}
else {
    throw 'OssmSharp.Web supports Windows and macOS only.'
}

$arguments = @(
    'run',
    '--project', (Join-Path $PSScriptRoot 'src/OssmSharp.Web/OssmSharp.Web.csproj'),
    '--framework', $framework,
    '-e', 'DOTNET_ENVIRONMENT=Development',
    '-e', 'ASPNETCORE_ENVIRONMENT=Development',
    '-e', "OSSM__Web__AdminPort=$AdminPort",
    '-e', "OSSM__Web__GuestPort=$GuestPort",
    '-e', "OSSM__Control__DeviceIdentifier=$DeviceIdentifier",
    '-e', "OSSM__FileLogging__Directory=$(Join-Path $PSScriptRoot 'logs')"
)

Write-Verbose "dotnet $($arguments -join ' ')"
if ($PSCmdlet.ShouldProcess("127.0.0.1:$AdminPort / 127.0.0.1:$GuestPort", 'Build and start OssmSharp.Web')) {
    Write-Information "==> Start OssmSharp web host (User: http://127.0.0.1:$AdminPort, Guest: http://127.0.0.1:$GuestPort)" -InformationAction Continue
    & dotnet @arguments
    exit $LASTEXITCODE
}
