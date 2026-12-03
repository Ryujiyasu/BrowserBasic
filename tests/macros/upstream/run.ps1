# Copyright (c) 2026, the BrowserBasic contributors. BSD-3-Clause (see LICENSE.txt).
#
# Runs the original author's example macros (Examples/Excel/Examples.xlsm) in
# Excel against local stand-ins of the sites they visit. The workbook is
# copied, and in the copy only the replacements in substitutions.tsv are made
# (URLs, the driver class, the author's Debug.Assert 0 stops); then every
# procedure marked "run" in procedures.tsv is called in turn.
#
#   powershell -File tests\macros\upstream\run.ps1 [-Browser chrome|edge] [-Out dir] [-TimeoutSec 90] [-Only regex]
#
# Needs Excel, Python (for serve.py) and a registered Selenium.dll (the
# installer, or tools\register-user.ps1). Run it once with the released
# 2.0.9.0 and chromedriver registered, and once with this build, and compare
# the two summary.md files.

param(
    [ValidateSet('chrome', 'edge')][string]$Browser = 'chrome',
    [string]$Out = (Join-Path $PSScriptRoot 'results'),
    [int]$TimeoutSec = 90,
    [string]$Only = '.',
    [string]$Workbook = (Join-Path $PSScriptRoot '..\..\..\Examples\Excel\Examples.xlsm')
)
$ErrorActionPreference = 'Stop'
$libGuid = '{0277FC34-FD1B-4616-BB19-A9AABCAF2A70}'
$driverClass = @{ chrome = 'ChromeDriver'; edge = 'EdgeDriver' }[$Browser]

Add-Type -Namespace SbUpstream -Name Win -MemberDefinition @'
[DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(IntPtr hWnd, out int pid);
'@

New-Item -ItemType Directory -Force -Path $Out | Out-Null
$Out = (Resolve-Path $Out).Path
$book = Join-Path $Out 'book'
Remove-Item -Recurse -Force $book -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $book | Out-Null
$bookPath = Join-Path $book 'Examples.xlsm'
Copy-Item $Workbook $bookPath
# Upload_File_FF uploads this file from the workbook's folder.
Copy-Item (Join-Path $PSScriptRoot 'sites\www.mozilla.org\media\irs-form-872-c.pdf') (Join-Path $book 'mozilla_privacypolicy.pdf')

$subs = Get-Content (Join-Path $PSScriptRoot 'substitutions.tsv') -Encoding UTF8 |
    Where-Object { $_ -and -not $_.StartsWith('#') } |
    ForEach-Object { $c = $_ -split "`t"; [pscustomobject]@{ From = $c[0]; To = $c[1].Replace('{Driver}', $driverClass) } }
function Substitute([string]$text) {
    foreach ($s in $subs) { $text = $text.Replace($s.From, $s.To) }
    return $text
}
$procedures = Get-Content (Join-Path $PSScriptRoot 'procedures.tsv') -Encoding UTF8 |
    Where-Object { $_ -and -not $_.StartsWith('#') } |
    ForEach-Object { $c = $_ -split "`t"; [pscustomobject]@{ Name = $c[0]; Mode = $c[1]; Note = $c[2] } }
$toRun = @($procedures | Where-Object { $_.Mode -eq 'run' -and $_.Name -match $Only })

$xl = $null; $wb = $null; $excelPid = 0; $security = $null; $oldVbom = $null
function Open-Book {
    $script:xl = New-Object -ComObject Excel.Application
    $xl.DisplayAlerts = $false
    $xl.EnableEvents = $false
    [int]$p = 0
    [void][SbUpstream.Win]::GetWindowThreadProcessId([IntPtr]$xl.Hwnd, [ref]$p)
    $script:excelPid = $p
    $script:security = "HKCU:\Software\Microsoft\Office\$($xl.Version)\Excel\Security"
    if ($script:oldVbom -eq $null) {
        New-Item -Force $security -ErrorAction SilentlyContinue | Out-Null
        $script:oldVbom = [string](Get-ItemProperty $security -ErrorAction SilentlyContinue).AccessVBOM
    }
    Set-ItemProperty $security AccessVBOM 1 -Type DWord

    $script:wb = $xl.Workbooks.Open($bookPath)
    $ref = @($wb.VBProject.References | Where-Object { $_.Guid -eq $libGuid })[0]
    if (-not $ref -or $ref.IsBroken) { throw "the workbook's reference to Selenium Type Library is missing or broken: is Selenium.dll registered?" }
    $changed = @()
    foreach ($component in $wb.VBProject.VBComponents) {
        $module = $component.CodeModule
        if ($module.CountOfLines -eq 0) { continue }
        $text = $module.Lines(1, $module.CountOfLines)
        $new = Substitute $text
        if ($new -ne $text) {
            $module.DeleteLines(1, $module.CountOfLines)
            $module.AddFromString($new)
            $changed += $component.Name
            $text | Set-Content -Encoding UTF8 (Join-Path $Out "modules\$($component.Name).orig.txt")
            $new | Set-Content -Encoding UTF8 (Join-Path $Out "modules\$($component.Name).run.txt")
        }
    }
    foreach ($sheet in $wb.Worksheets) {
        foreach ($cell in $sheet.UsedRange.Cells) {
            if ($cell.HasFormula -or -not ($cell.Value2 -is [string])) { continue }
            $new = Substitute $cell.Value2
            if ($new -ne $cell.Value2) { $cell.Value2 = $new }
        }
    }
    # Each module that holds procedures to run gets one function at its end
    # that calls them by name, directly. Not Application.Run: an error raised
    # in a procedure started by Application.Run is not caught by the caller's
    # On Error. VBA stops in it (a dialog, unseen in a hidden Excel) and the
    # run could only report a timeout. A direct call returns the error to the
    # handler. It also reaches Private procedures, from inside their module.
    # The macros' own lines are not touched.
    foreach ($group in ($toRun | Group-Object { ($_.Name -split '\.', 2)[0] })) {
        $cases = ($group.Group | ForEach-Object {
            $sub = ($_.Name -split '\.', 2)[1]
            "        Case ""$sub"": $sub"
        }) -join "`r`n"
        $module = $wb.VBProject.VBComponents.Item($group.Name).CodeModule
        $module.InsertLines($module.CountOfLines + 1, @"

Public Function UpstreamRunOne(ByVal procedure As String) As String
    On Error GoTo Failed
    ThisWorkbook.Worksheets(1).Activate
    Select Case procedure
$cases
        Case Else: Err.Raise 5, , "UpstreamRunOne: unknown procedure " & procedure
    End Select
    UpstreamRunOne = "PASS"
    Exit Function
Failed:
    UpstreamRunOne = "FAIL " & Err.Number & " " & Replace(Replace(Err.Description, vbCr, " "), vbLf, " ")
End Function
"@)
    }
    return @{ Reference = $ref.FullPath; Changed = $changed }
}
function Close-Book {
    if ($script:wb) { try { $wb.Close($false) } catch { } }
    if ($script:xl) { try { $xl.Quit() } catch { }; try { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($xl) } catch { } }
    $script:wb = $null; $script:xl = $null
    if ($script:excelPid) { Start-Sleep 1; Stop-Process -Id $excelPid -Force -ErrorAction SilentlyContinue }
    $script:excelPid = 0
}

# Browsers and drivers already running before this script belong to the user.
$browserNames = 'chrome', 'msedge', 'chromedriver', 'msedgedriver', 'edgedriver'
$before = @(Get-Process $browserNames -ErrorAction SilentlyContinue | ForEach-Object Id)
function Stop-NewBrowsers {
    Get-Process $browserNames -ErrorAction SilentlyContinue | Where-Object { $before -notcontains $_.Id } |
        Stop-Process -Force -ErrorAction SilentlyContinue
}
function Find-Browser {
    $exe = @{ chrome = 'Google\Chrome\Application\chrome.exe'; edge = 'Microsoft\Edge\Application\msedge.exe' }[$Browser]
    foreach ($root in $env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:LOCALAPPDATA) {
        if ($root -and (Test-Path (Join-Path $root $exe))) { return (Join-Path $root $exe) }
    }
    throw "$Browser was not found"
}

New-Item -ItemType Directory -Force -Path (Join-Path $Out 'modules') | Out-Null
$server = Start-Process python -ArgumentList ('"' + (Join-Path $PSScriptRoot 'serve.py') + '"') -PassThru -WindowStyle Hidden
$rows = @()
try {
    $ready = $false
    for ($i = 0; $i -lt 50 -and -not $ready; $i++) {
        try { Invoke-WebRequest 'http://localhost:8802/wiki/Main_Page' -UseBasicParsing | Out-Null; $ready = $true }
        catch { Start-Sleep -Milliseconds 200 }
    }
    if (-not $ready) { throw 'the stand-in sites did not start (serve.py)' }

    $opened = Open-Book
    Write-Host "Excel $($xl.Version), Selenium Type Library -> $($opened.Reference)"
    Write-Host "Modules with replacements: $($opened.Changed -join ', ')"

    for ($i = 0; $i -lt $toRun.Count; $i++) {
        $proc = $toRun[$i]
        if (-not $xl) { [void](Open-Book) }
        $debugBrowser = $null
        if ($proc.Name -eq 'browsers_debug.Connect_To_Chrome') {
            $profile = Join-Path $Out 'debug-profile'
            $debugBrowser = Start-Process (Find-Browser) -PassThru -ArgumentList '--remote-debugging-port=9222',
                "--user-data-dir=$profile", '--no-first-run', '--no-default-browser-check', 'about:blank'
            Start-Sleep 3
        }
        # A procedure that never returns (a wait that is never met, a
        # Debug.Assert that fails) is ended by closing Excel.
        $watchdog = Start-Job -ScriptBlock { param($id, $sec) Start-Sleep $sec; Stop-Process -Id $id -Force -ErrorAction SilentlyContinue } `
            -ArgumentList $excelPid, $TimeoutSec
        $started = Get-Date
        try {
            $result = [string]$xl.Run(($proc.Name -split '\.', 2)[0] + '.UpstreamRunOne', ($proc.Name -split '\.', 2)[1])
        } catch {
            $result = if ((Get-Job -Id $watchdog.Id).State -eq 'Completed') { "TIMEOUT after ${TimeoutSec}s" } else { "ERROR $($_.Exception.Message)" }
            Close-Book
        }
        Stop-Job $watchdog -ErrorAction SilentlyContinue; Remove-Job $watchdog -Force -ErrorAction SilentlyContinue
        $seconds = [math]::Round(((Get-Date) - $started).TotalSeconds, 1)
        if ($debugBrowser) { Stop-Process -Id $debugBrowser.Id -Force -ErrorAction SilentlyContinue }
        # Browsers stay open while the next procedure is in the same module:
        # a module may keep one driver for several procedures (browsers_static).
        # Local drivers are released, and their browsers closed, when the
        # procedure returns.
        $module = ($proc.Name -split '\.', 2)[0]
        $next = if ($i + 1 -lt $toRun.Count) { ($toRun[$i + 1].Name -split '\.', 2)[0] } else { '' }
        if (-not $xl -or $next -ne $module) { Stop-NewBrowsers }
        $status = ($result -split ' ', 2)[0].ToLower()
        $detail = if ($result -match ' ') { ($result -split ' ', 2)[1] } else { '' }
        Write-Host ("{0,-55} {1,-7} {2,6}s {3}" -f $proc.Name, $status, $seconds, $detail)
        $rows += [pscustomobject]@{ Procedure = $proc.Name; Status = $status; Seconds = $seconds; Detail = $detail }
    }
} finally {
    Close-Book
    if ($security) {
        if ($oldVbom -eq '') { Remove-ItemProperty $security AccessVBOM -ErrorAction SilentlyContinue }
        elseif ($oldVbom -ne $null) { Set-ItemProperty $security AccessVBOM ([int]$oldVbom) -Type DWord }
    }
    Stop-NewBrowsers
    Stop-Process -Id $server.Id -Force -ErrorAction SilentlyContinue
}

$lines = @("| Procedure | Status | Seconds | Detail |", "|---|---|---|---|")
$lines += $rows | ForEach-Object { "| $($_.Procedure) | $($_.Status) | $($_.Seconds) | $($_.Detail.Replace('|', '\|')) |" }
$passed = @($rows | Where-Object Status -eq 'pass').Count
$lines += '', "$passed of $($rows.Count) procedures passed ($Browser, $($driverClass))."
$summary = $lines -join "`n"
$summary | Set-Content -Encoding UTF8 (Join-Path $Out 'summary.md')
Write-Host $summary
if ($passed -ne $rows.Count) { exit 1 }
