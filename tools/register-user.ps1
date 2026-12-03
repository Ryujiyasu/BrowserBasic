<#
.SYNOPSIS
  Registers (or unregisters) a Selenium.dll for COM for the current user only,
  without administrator rights: what "regasm /codebase /tlb" writes, but under
  HKCU\Software\Classes, in both the 64-bit and the 32-bit registry views.

.DESCRIPTION
  The original installer also registered per user (PrivilegesRequired=lowest).
  The same CLSIDs serve every build, so registering one build replaces the
  registration of another (for example the original 2.0.9.0): use -Export to
  keep a copy first.

.EXAMPLE
  powershell -File tools\register-user.ps1 -Dll Selenium\bin\Release\Selenium.dll
  powershell -File tools\register-user.ps1 -Dll Selenium\bin\Release\Selenium.dll -Unregister
  powershell -File tools\register-user.ps1 -Export saved.reg     # copy of the current registration
#>
# Copyright (c) 2026, the SeleniumBasic fork contributors. BSD-3-Clause (see LICENSE.txt).
param(
    [string]$Dll,
    [switch]$Unregister,
    [string]$Export
)
$ErrorActionPreference = 'Stop'

$libGuid = '{0277FC34-FD1B-4616-BB19-A9AABCAF2A70}'
$classesRoot = 'Software\Classes'

if ($Export) {
    # Every key under HKCU\Software\Classes that belongs to the library.
    $tmp = New-Item -ItemType Directory -Force (Join-Path $env:TEMP "sb-export-$PID")
    $parts = @()
    $i = 0
    $keys = @("HKCU\$classesRoot\TypeLib\$libGuid")
    foreach ($view in '', 'Wow6432Node\') {
        $clsidRoot = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey("$classesRoot\${view}CLSID")
        if ($clsidRoot) {
            $clsidRoot.GetSubKeyNames() | Where-Object { $_ -like '{0277FC34-FD1B-4616-BB19-*' } |
                ForEach-Object { $keys += "HKCU\$classesRoot\${view}CLSID\$_" }
        }
    }
    [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($classesRoot).GetSubKeyNames() |
        Where-Object { $_ -like 'Selenium.*' } | ForEach-Object { $keys += "HKCU\$classesRoot\$_" }
    foreach ($k in $keys) {
        $f = Join-Path $tmp "$i.reg"; $i++
        & reg.exe export $k $f /y 2>$null | Out-Null
        if (Test-Path $f) { $parts += $f }
    }
    $out = @('Windows Registry Editor Version 5.00', '')
    foreach ($f in $parts) { $out += (Get-Content $f | Select-Object -Skip 1) }
    [IO.File]::WriteAllLines($Export, [string[]]$out, [Text.Encoding]::Unicode)
    Remove-Item -Recurse -Force $tmp
    Write-Host "$($keys.Count) keys looked at, $($parts.Count) exported -> $Export"
    if (-not $Dll) { return }
}

if (-not $Dll) { throw 'give -Dll' }
$Dll = (Resolve-Path $Dll).Path
$dir = Split-Path $Dll

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class SbTypeLib {
    [DllImport("oleaut32.dll", CharSet = CharSet.Unicode)]
    static extern int LoadTypeLibEx(string file, int regkind, out IntPtr lib);
    [DllImport("oleaut32.dll", CharSet = CharSet.Unicode)]
    static extern int RegisterTypeLibForUser(IntPtr lib, string fullPath, string helpDir);
    [DllImport("oleaut32.dll")]
    static extern int UnRegisterTypeLibForUser(ref Guid libId, short major, short minor, int lcid, int syskind);
    public static void Register(string tlb) {
        IntPtr lib;
        Marshal.ThrowExceptionForHR(LoadTypeLibEx(tlb, 2 /*REGKIND_NONE*/, out lib));
        try { Marshal.ThrowExceptionForHR(RegisterTypeLibForUser(lib, tlb, null)); }
        finally { Marshal.Release(lib); }
    }
    public static void Unregister(Guid id, short major, short minor, int syskind) {
        UnRegisterTypeLibForUser(ref id, major, minor, 0, syskind);
    }
}
'@

# Read the classes in a separate process (the assembly stays loaded otherwise).
$classes = powershell -NoProfile -Command {
    param($dll)
    $asm = [Reflection.Assembly]::LoadFrom($dll)
    $name = $asm.FullName
    $runtime = $asm.ImageRuntimeVersion
    foreach ($t in $asm.GetExportedTypes()) {
        if (-not $t.IsClass -or $t.IsAbstract) { continue }
        if (-not [Runtime.InteropServices.Marshal]::IsTypeVisibleFromCom($t)) { continue }
        if ($t.GetConstructor([Type[]]@()) -eq $null) { continue }
        $progId = [Runtime.InteropServices.Marshal]::GenerateProgIdForType($t)
        "{0}|{1}|{2}|{3}|{4}" -f $t.GUID.ToString('B').ToUpper(), $progId, $t.FullName, $name, $runtime
    }
} -args $Dll

$codeBase = ([Uri]$Dll).AbsoluteUri
foreach ($view in [Microsoft.Win32.RegistryView]::Registry64, [Microsoft.Win32.RegistryView]::Registry32) {
    $hkcu = [Microsoft.Win32.RegistryKey]::OpenBaseKey('CurrentUser', $view)
    foreach ($line in $classes) {
        $clsid, $progId, $class, $assembly, $runtime = $line.Split('|')
        if ($Unregister) {
            $hkcu.DeleteSubKeyTree("$classesRoot\CLSID\$clsid", $false)
            $hkcu.DeleteSubKeyTree("$classesRoot\$progId", $false)
            continue
        }
        $k = $hkcu.CreateSubKey("$classesRoot\$progId"); $k.SetValue('', $class); $k.Close()
        $k = $hkcu.CreateSubKey("$classesRoot\$progId\CLSID"); $k.SetValue('', $clsid); $k.Close()
        $hkcu.DeleteSubKeyTree("$classesRoot\CLSID\$clsid", $false)
        $k = $hkcu.CreateSubKey("$classesRoot\CLSID\$clsid"); $k.SetValue('', $class); $k.Close()
        $k = $hkcu.CreateSubKey("$classesRoot\CLSID\$clsid\ProgId"); $k.SetValue('', $progId); $k.Close()
        $k = $hkcu.CreateSubKey("$classesRoot\CLSID\$clsid\Implemented Categories\{62C8FE65-4EBB-45e7-B440-6E39B2CDBF29}"); $k.Close()
        $k = $hkcu.CreateSubKey("$classesRoot\CLSID\$clsid\InprocServer32")
        $k.SetValue('', 'mscoree.dll')
        $k.SetValue('ThreadingModel', 'Both')
        $k.SetValue('Class', $class)
        $k.SetValue('Assembly', $assembly)
        $k.SetValue('RuntimeVersion', $runtime)
        $k.SetValue('CodeBase', $codeBase)
        $k.Close()
    }
    $hkcu.Close()
}

# Type libraries (for "Tools > References" in the VBE): Selenium32.tlb / Selenium64.tlb next to the DLL.
if ($Unregister) {
    [SbTypeLib]::Unregister([Guid]$libGuid, 2, 0, 1)   # SYS_WIN32
    [SbTypeLib]::Unregister([Guid]$libGuid, 2, 0, 3)   # SYS_WIN64
} else {
    foreach ($tlb in 'Selenium32.tlb', 'Selenium64.tlb') {
        $path = Join-Path $dir $tlb
        if (Test-Path $path) { [SbTypeLib]::Register($path) } else { Write-Warning "$tlb not found next to the DLL: early binding not registered" }
    }
}

$what = if ($Unregister) { 'unregistered' } else { 'registered' }
Write-Host "$($classes.Count) classes $what for the current user (64 and 32 bit): $Dll"
