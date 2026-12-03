# Copyright (c) 2026, the SeleniumBasic fork contributors. BSD-3-Clause (see LICENSE.txt).
#
# Runs CorpusExcel.bas in Excel without opening the VBE by hand: a new Excel
# instance, a new workbook, a reference to "Selenium Type Library", the module
# imported, then RunAllText. The lines it returns are printed and written to
# -Out. Needs Excel and a registered Selenium.dll (installer or
# tools\register-user.ps1); CI has no Excel, so this runs on a PC.
#
#   powershell -File tests\macros\excel\run.ps1 [-Out excel.log] [-Port 8765] [-TimeoutSec 300]
#
# Importing a module from a script needs "Trust access to the VBA project
# object model": it is turned on for the current user for the run, then set
# back to what it was.

param(
    [string]$Out = (Join-Path $PSScriptRoot 'excel.log'),
    [int]$Port = 8765,
    [int]$TimeoutSec = 300
)
$ErrorActionPreference = 'Stop'
$module = Join-Path $PSScriptRoot 'CorpusExcel.bas'
$libGuid = '{0277FC34-FD1B-4616-BB19-A9AABCAF2A70}'

Add-Type -Namespace SbExcel -Name Win -MemberDefinition @'
[DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(IntPtr hWnd, out int pid);
'@

$server = Start-Process python -ArgumentList '-m', 'http.server', $Port, '--bind', '127.0.0.1' `
    -WorkingDirectory (Join-Path (Split-Path $PSScriptRoot) 'pages') -PassThru -WindowStyle Hidden
$xl = $null; $excelPid = 0; $watchdog = $null; $security = $null; $oldVbom = $null
try {
    for ($i = 0; $i -lt 50; $i++) {
        try { Invoke-WebRequest "http://localhost:$Port/login.html" -UseBasicParsing | Out-Null; break }
        catch { Start-Sleep -Milliseconds 200 }
    }

    $xl = New-Object -ComObject Excel.Application
    $xl.DisplayAlerts = $false
    [void][SbExcel.Win]::GetWindowThreadProcessId([IntPtr]$xl.Hwnd, [ref]$excelPid)
    Write-Host "Excel $($xl.Version) ($(if ([Environment]::Is64BitOperatingSystem -and (Get-Process -Id $excelPid).Path -notmatch 'x86') { '64' } else { '32' })-bit), pid $excelPid"

    # A macro that never returns would hold this script forever.
    $watchdog = Start-Job -ScriptBlock { param($id, $sec) Start-Sleep $sec; Stop-Process -Id $id -Force -ErrorAction SilentlyContinue } `
        -ArgumentList $excelPid, $TimeoutSec

    $security = "HKCU:\Software\Microsoft\Office\$($xl.Version)\Excel\Security"
    New-Item -Force $security -ErrorAction SilentlyContinue | Out-Null
    $oldVbom = (Get-ItemProperty $security -ErrorAction SilentlyContinue).AccessVBOM
    Set-ItemProperty $security AccessVBOM 1 -Type DWord

    $wb = $xl.Workbooks.Add()
    $ref = $wb.VBProject.References.AddFromGuid($libGuid, 2, 0)
    Write-Host "Reference: $($ref.Description) -> $($ref.FullPath)"
    [void]$wb.VBProject.VBComponents.Import($module)
    $text = [string]$xl.Run('RunAllText')
    $lines = $text.TrimEnd("`n") -split "`n"
    $lines | ForEach-Object { Write-Host $_ }
    $lines | Set-Content -Encoding UTF8 $Out
    $wb.Close($false)
} finally {
    if ($security) {
        if ($oldVbom -eq $null) { Remove-ItemProperty $security AccessVBOM -ErrorAction SilentlyContinue }
        else { Set-ItemProperty $security AccessVBOM $oldVbom -Type DWord }
    }
    if ($xl) { try { $xl.Quit() } catch { }; [void][Runtime.InteropServices.Marshal]::ReleaseComObject($xl) }
    if ($watchdog) { Stop-Job $watchdog; Remove-Job $watchdog -Force }
    if ($excelPid) { Start-Sleep 2; Stop-Process -Id $excelPid -Force -ErrorAction SilentlyContinue }
    Stop-Process -Id $server.Id -Force -ErrorAction SilentlyContinue
}
if (-not ($lines -contains 'ALL PASS')) { exit 1 }
