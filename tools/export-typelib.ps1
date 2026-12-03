<#
.SYNOPSIS
  Exports the type library of Selenium.dll for 32-bit and 64-bit hosts:
  Selenium32.tlb and Selenium64.tlb next to the DLL, as "tlbexp /win32" and
  "tlbexp /win64" made them for the 2.0.9.0 installer.

.DESCRIPTION
  This calls the converter tlbexp itself uses
  (System.Runtime.InteropServices.TypeLibConverter), so it needs no Windows SDK.
  Each export runs in its own process: an assembly stays loaded once read.

.EXAMPLE
  powershell -File tools\export-typelib.ps1 -Dll Selenium\bin\Release\Selenium.dll
#>
# Copyright (c) 2026, the SeleniumBasic fork contributors. BSD-3-Clause (see LICENSE.txt).
param(
    [Parameter(Mandatory = $true)][string]$Dll,
    [ValidateSet('', '32', '64')][string]$Bits = ''
)
$ErrorActionPreference = 'Stop'
$Dll = (Resolve-Path $Dll).Path

if ($Bits -eq '') {
    foreach ($b in '32', '64') {
        powershell -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath -Dll $Dll -Bits $b
        if ($LASTEXITCODE -ne 0) { throw "the $b-bit export failed: $LASTEXITCODE" }
    }
    return
}

Add-Type -TypeDefinition @'
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

[ComImport, Guid("00020406-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ICreateTypeLib {
    void CreateTypeInfo();
    void SetName();
    void SetVersion();
    void SetGuid();
    void SetDocString();
    void SetHelpFileName();
    void SetHelpContext();
    void SetLcid();
    void SetLibFlags();
    void SaveAllChanges();
}

public class SbTlbExport : ITypeLibExporterNotifySink {
    [DllImport("oleaut32.dll", PreserveSig = false)]
    static extern void LoadRegTypeLib(ref Guid id, short major, short minor, int lcid, [MarshalAs(UnmanagedType.Interface)] out object lib);

    public void ReportEvent(ExporterEventKind kind, int code, string message) {
        if (kind != ExporterEventKind.NOTIF_TYPECONVERTED)
            Console.WriteLine("tlbexp: " + message);
    }

    // A type from another assembly (mscorlib): use its registered type library.
    public object ResolveRef(Assembly asm) {
        Guid id = Marshal.GetTypeLibGuidForAssembly(asm);
        int major, minor;
        Marshal.GetTypeLibVersionForAssembly(asm, out major, out minor);
        object lib;
        LoadRegTypeLib(ref id, (short)major, (short)minor, 0, out lib);
        return lib;
    }

    public static void Export(string dll, string tlb, bool win64) {
        Assembly asm = Assembly.LoadFrom(dll);
        var flags = win64 ? TypeLibExporterFlags.ExportAs64Bit : TypeLibExporterFlags.ExportAs32Bit;
        object lib = new TypeLibConverter().ConvertAssemblyToTypeLib(asm, tlb, flags, new SbTlbExport());
        ((ICreateTypeLib)lib).SaveAllChanges();
    }
}
'@

$tlb = Join-Path (Split-Path $Dll) "Selenium$Bits.tlb"
if (Test-Path $tlb) { Remove-Item $tlb }
[SbTlbExport]::Export($Dll, $tlb, $Bits -eq '64')
Write-Host "$tlb $((Get-Item $tlb).Length) bytes"
