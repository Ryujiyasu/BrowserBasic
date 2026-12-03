# Copyright (c) 2026, the SeleniumBasic fork contributors. BSD-3-Clause (see LICENSE.txt).
#
# Runs every tests/macros/*.vbs through cscript against the local test pages
# and writes a summary. Each macro is a self-authored stand-in for a pattern
# that real SeleniumBasic macros use (see README.md here).
#
#   powershell -File tests\macros\run.ps1 [-Browser chrome|edge] [-Headless] [-Out results] [-Require regex]
#       [-Binary path\to\chrome.exe] [-Cscript path\to\cscript.exe] [-Pattern regex]
#
# -Require: only the macros whose name matches must pass for the exit code to
# be 0 (the others still run and are reported). Without it, all must pass.
#
# -Binary: the browser executable to start (SetBinary before Start).
# -Cscript: the cscript to run the macros with. The released 2.0.9.0 is a
# .NET 2.0 assembly; on a PC with only .NET 4 it loads in a copy of cscript.exe
# next to a cscript.exe.config that names the v4.0 runtime (see README.md).
# -Pattern: which macros to run (default the numbered corpus; '^probe' runs
# probe_truth.vbs).
#
# Selenium.dll must already be registered for COM (regasm /codebase /tlb, or
# the installer). The pages are served from tests\macros\pages on port 8765
# with Python's http.server.

param(
    [string]$Browser = 'chrome',
    [switch]$Headless,
    [string]$Out = (Join-Path $PSScriptRoot 'results'),
    [int]$Port = 8765,
    [string]$Require = '',
    [string]$Binary = '',
    [string]$Cscript = 'cscript',
    [string]$Pattern = '^\d'
)
$ErrorActionPreference = 'Stop'

New-Item -ItemType Directory -Force -Path $Out | Out-Null
# Macros write files there and hand the paths to the browser, which wants them absolute.
$Out = (Resolve-Path $Out).Path
$work = Join-Path $Out 'utf16'
New-Item -ItemType Directory -Force -Path $work | Out-Null

# cscript reads UTF-16 or the ANSI code page, not UTF-8, so each source is
# handed over as a UTF-16 copy with CRLF line ends. The sources stay UTF-8 in git.
Get-ChildItem $PSScriptRoot -Filter *.vbs | ForEach-Object {
    $text = [IO.File]::ReadAllText($_.FullName, [Text.Encoding]::UTF8) -replace "`r?`n", "`r`n"
    [IO.File]::WriteAllText((Join-Path $work $_.Name), $text, [Text.Encoding]::Unicode)
}

$env:MACRO_BASE = "http://localhost:$Port/"
$env:MACRO_BROWSER = $Browser
$env:MACRO_HEADLESS = if ($Headless) { '1' } else { '' }
$env:MACRO_OUT = $Out
$env:MACRO_BINARY = $Binary

$server = Start-Process python -ArgumentList '-m', 'http.server', $Port, '--bind', '127.0.0.1' `
    -WorkingDirectory (Join-Path $PSScriptRoot 'pages') -PassThru -WindowStyle Hidden
try {
    $ready = $false
    for ($i = 0; $i -lt 50 -and -not $ready; $i++) {
        try { Invoke-WebRequest "http://localhost:$Port/login.html" -UseBasicParsing | Out-Null; $ready = $true }
        catch { Start-Sleep -Milliseconds 200 }
    }
    if (-not $ready) { throw "the page server did not start on port $Port" }

    $rows = @()
    foreach ($macro in Get-ChildItem $work -Filter *.vbs | Where-Object Name -match $Pattern | Sort-Object Name) {
        $started = Get-Date
        # cscript reports a script error on stderr; Windows PowerShell turns
        # that into an error record, which must not stop the run.
        $ErrorActionPreference = 'Continue'
        $output = & $Cscript //nologo //T:120 $macro.FullName 2>&1 | ForEach-Object { "$_" } | Out-String
        $code = $LASTEXITCODE
        $ErrorActionPreference = 'Stop'
        $seconds = [math]::Round(((Get-Date) - $started).TotalSeconds, 1)
        $pass = ([regex]::Matches($output, '(?m)^PASS ')).Count
        $fail = ([regex]::Matches($output, '(?m)^FAIL ')).Count
        $done = $output -match '(?m)^DONE\s*$'
        $status = if ($done -and $code -eq 0 -and $fail -eq 0) { 'pass' } elseif ($done) { 'fail' } else { 'error' }
        Write-Host "== $($macro.BaseName): $status (exit $code, $pass passed, $fail failed, ${seconds}s)"
        Write-Host $output.TrimEnd()
        $output | Set-Content -Encoding UTF8 (Join-Path $Out "$($macro.BaseName).log")
        $rows += [pscustomobject]@{ Macro = $macro.BaseName; Status = $status; Exit = $code
                                    Passed = $pass; Failed = $fail; Seconds = $seconds }
        # A macro that died before Quit leaves its browser and driver behind.
        Get-Process chromedriver, edgedriver, msedgedriver -ErrorAction SilentlyContinue | Stop-Process -Force
        # ... or, without a driver, the browser it started on a temporary profile.
        Get-CimInstance Win32_Process -Filter "Name='chrome.exe' or Name='msedge.exe'" |
            Where-Object { $_.CommandLine -match '\\Selenium\\cdp_[0-9a-f]{32}' } |
            ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    }
} finally {
    Stop-Process -Id $server.Id -Force -ErrorAction SilentlyContinue
}

$lines = @("| Macro | Status | Exit | Passed | Failed | Seconds |", "|---|---|---|---|---|---|")
$lines += $rows | ForEach-Object { "| $($_.Macro) | $($_.Status) | $($_.Exit) | $($_.Passed) | $($_.Failed) | $($_.Seconds) |" }
$summary = $lines -join "`n"
$summary | Set-Content -Encoding UTF8 (Join-Path $Out 'summary.md')
if ($env:GITHUB_STEP_SUMMARY) { "### Macro corpus ($Browser)`n`n$summary" | Add-Content $env:GITHUB_STEP_SUMMARY }
Write-Host $summary

$failed = @($rows | Where-Object Status -ne 'pass').Count
Write-Host "$($rows.Count - $failed) of $($rows.Count) macros passed"
if ($Require) {
    $required = @($rows | Where-Object { $_.Macro -match $Require })
    $missed = @($required | Where-Object Status -ne 'pass')
    Write-Host "$($required.Count - $missed.Count) of $($required.Count) required macros passed ($Require)"
    if ($required.Count -eq 0 -or $missed.Count -gt 0) { exit 1 }
    exit 0
}
if ($failed -gt 0) { exit 1 }
