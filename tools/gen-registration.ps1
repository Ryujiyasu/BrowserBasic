<#
.SYNOPSIS
  Writes SeleniumBasicSetup.pas, the COM registration code the installer
  includes, from the classes, interfaces and records of a built Selenium.dll.

.DESCRIPTION
  A PowerShell port of gen-registration.ipy (which needed IronPython), with the
  same output: one RegClass per creatable class, one RegInterface per
  interface, one RegRecord per value type, sorted. The assembly is read in a
  separate process, so that it is not left loaded here.

.EXAMPLE
  powershell -File tools\gen-registration.ps1 -Dll Selenium\bin\Release\Selenium.dll -Out SeleniumBasicSetup.pas
#>
# Copyright (c) 2026, the SeleniumBasic fork contributors. BSD-3-Clause (see LICENSE.txt).
param(
    [Parameter(Mandatory = $true)][string]$Dll,
    [Parameter(Mandatory = $true)][string]$Out
)
$ErrorActionPreference = 'Stop'
$Dll = (Resolve-Path $Dll).Path

$lines = powershell -NoProfile -Command {
    param($dll)
    $ErrorActionPreference = 'Stop'
    $ri = [Runtime.InteropServices.Marshal]
    function AttrOf($member, [Type]$type) {
        $found = $member.GetCustomAttributes($type, $false)
        if ($found.Length -gt 0) { return $found[0] } else { return $null }
    }
    # InterfaceIsDual, InterfaceIsIUnknown: PSOAInterface; InterfaceIsIDispatch: PSDispatch
    $proxyStubs = '{00020424-0000-0000-C000-000000000046}', '{00020424-0000-0000-C000-000000000046}', '{00020420-0000-0000-C000-000000000046}'

    $asm = [Reflection.Assembly]::LoadFile($dll)
    $ver = AttrOf $asm ([Runtime.InteropServices.TypeLibVersionAttribute])
    $name = [IO.Path]::GetFileNameWithoutExtension($dll)
    "lib.Guid := '{$((AttrOf $asm ([Runtime.InteropServices.GuidAttribute])).Value.ToUpper())}';"
    "lib.FullName := '$($asm.FullName)';"
    "lib.Description := '$((AttrOf $asm ([Reflection.AssemblyDescriptionAttribute])).Description)';"
    "lib.TypeVersion := '$($ver.MajorVersion).$($ver.MinorVersion)';"
    "lib.PathDll := ExpandConstant('{app}\$name.dll');"
    "lib.PathTlb32 := ExpandConstant('{app}\${name}32.tlb');"
    "lib.PathTlb64 := ExpandConstant('{app}\${name}64.tlb');"
    "lib.Runtime := '$($asm.ImageRuntimeVersion)';"
    ''
    'RegTypeLib(lib);'

    $classes = @(); $interfaces = @(); $records = @()
    foreach ($t in $asm.GetExportedTypes()) {
        $visible = AttrOf $t ([Runtime.InteropServices.ComVisibleAttribute])
        if (-not $visible -or -not $visible.Value) { continue }
        $guid = '{' + (AttrOf $t ([Runtime.InteropServices.GuidAttribute])).Value.ToUpper() + '}'
        if ($t.IsClass) {
            if ($t.GetConstructor([Type]::EmptyTypes) -ne $null) {
                $progId = (AttrOf $t ([Runtime.InteropServices.ProgIdAttribute])).Value
                $classes += "RegClass(lib, '$guid', '$progId', '$($t.FullName)');"
            }
        } elseif ($t.IsValueType) {
            $records += "RegRecord(lib, '$guid', '$($t.FullName)');"
        } elseif ($t.IsInterface) {
            $kind = [int](AttrOf $t ([Runtime.InteropServices.InterfaceTypeAttribute])).Value
            $interfaces += "RegInterface(lib, '$guid', '$($t.Name)', '$($proxyStubs[$kind])');"
        }
    }
    foreach ($group in $classes, $interfaces, $records) {
        ''
        [string[]]$sorted = $group
        [Array]::Sort($sorted, [StringComparer]::Ordinal)
        $sorted
    }
} -args $Dll
if ($LASTEXITCODE -ne 0 -or -not $lines) { throw "could not read $Dll" }

$text = @('{', ' Code generated at each build by tools\gen-registration.ps1', ' This is a subset of SeleniumBasicSetup.iss', '}', '') + $lines
[IO.File]::WriteAllText($Out, (($text -join "`r`n") + "`r`n"))
Write-Host "$Out written: $(@($lines | Where-Object { $_ -like 'Reg*' }).Count) registrations"
