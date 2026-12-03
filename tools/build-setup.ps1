<#
.SYNOPSIS
  Builds the installer (SeleniumBasicSetup.iss): the signed library, the console
  runner, the 32/64-bit type libraries, the registration code, then the setup.

.DESCRIPTION
  The library is signed with Selenium\key.snk, as the 2.0.9.0 release was, so
  its identity stays "Selenium, Version=2.0.9.0, ..., PublicKeyToken=d499ab7f7ba4d827".
  Inno Setup 6 is looked for in the usual places (winget installs it per user;
  CI with choco installs it for the machine).

.EXAMPLE
  powershell -File tools\build-setup.ps1
  powershell -File tools\build-setup.ps1 -AppVersion 2.1.0
#>
# Copyright (c) 2026, the SeleniumBasic fork contributors. BSD-3-Clause (see LICENSE.txt).
param(
    [string]$AppVersion,
    [string]$OutDir = '.'
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent

$msbuild = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * `
    -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
$common = @('/p:Configuration=Release', '/p:Platform=AnyCPU', '/v:minimal', '/nologo')
# Without the .NET 4.8 targeting pack, compile against the installed framework.
if (-not (Test-Path "${env:ProgramFiles(x86)}\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8")) {
    $common += "/p:FrameworkPathOverride=$env:WINDIR\Microsoft.NET\Framework\v4.0.30319"
}

# Rebuild: after an unsigned build (CI builds one first), msbuild sees nothing
# changed and would keep the unsigned DLL.
& $msbuild "$repo\Selenium\Selenium.csproj" /t:Rebuild @common /p:SignAssembly=true /p:AssemblyOriginatorKeyFile=key.snk
if ($LASTEXITCODE -ne 0) { throw "the build of Selenium failed: $LASTEXITCODE" }
& $msbuild "$repo\VbsConsole\VbsConsole.csproj" @common
if ($LASTEXITCODE -ne 0) { throw "the build of VbsConsole failed: $LASTEXITCODE" }

$dll = "$repo\Selenium\bin\Release\Selenium.dll"
$name = [Reflection.AssemblyName]::GetAssemblyName($dll).FullName
if ($name -notlike '*PublicKeyToken=d499ab7f7ba4d827') { throw "unexpected assembly identity: $name" }

powershell -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\export-typelib.ps1" -Dll $dll
if ($LASTEXITCODE -ne 0) { throw 'the type library export failed' }
powershell -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\gen-registration.ps1" -Dll $dll -Out "$repo\SeleniumBasicSetup.pas"
if ($LASTEXITCODE -ne 0) { throw 'the registration code failed' }

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
          "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'ISCC.exe (Inno Setup 6) not found: winget install JRSoftware.InnoSetup' }
$defines = @()
if ($AppVersion) { $defines += "/DAppVersion=$AppVersion" }
& $iscc /Q "/O$([IO.Path]::GetFullPath($OutDir))" @defines "$repo\SeleniumBasicSetup.iss"
if ($LASTEXITCODE -ne 0) { throw "ISCC failed: $LASTEXITCODE" }
Get-ChildItem $OutDir -Filter 'SeleniumBasic-driverless-*.exe' | Sort-Object LastWriteTime | Select-Object -Last 1 |
    ForEach-Object { Write-Host "$($_.FullName) $($_.Length) bytes" }
