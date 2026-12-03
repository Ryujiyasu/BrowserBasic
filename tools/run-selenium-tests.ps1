<#
.SYNOPSIS
  Builds the existing NUnit suite (Selenium.Tests) and runs its fixtures for
  one browser over the DevTools Protocol (no driver next to the DLL).

.DESCRIPTION
  NUnit 2.6.4 and its console runner come from nuget.org into References\nunit
  (gitignored), as the project expects. The runner is a .NET 2.0 program: its
  config is given the v4.0 runtime, or it waits on a prompt to install .NET 3.5.
  The suite is built in the Test configuration, which makes the library's
  internals visible to it, into Selenium.Tests\bin\Test, so that the test web
  server finds ..\..\Pages.

  -Known lists tests that fail for a reason outside this library (see
  Selenium.Tests\KNOWN_FAILURES.md). Any other failure makes the exit code 1.

.EXAMPLE
  powershell -File tools\run-selenium-tests.ps1
  powershell -File tools\run-selenium-tests.ps1 -Browser Chrome -Out nunit-chrome.xml
#>
# Copyright (c) 2026, the SeleniumBasic fork contributors. BSD-3-Clause (see LICENSE.txt).
param(
    [string]$Browser = 'Chrome',
    [string]$Out = 'nunit-result.xml',
    [string[]]$Known = @('Selenium.Tests.TS_Manage(*).ShouldAddAndDeleteCookies')
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$refs = Join-Path $repo 'References\nunit'
$tools = Join-Path $repo 'References\nunit-runners'

# NUnit 2.6.4, framework and console runner.
if (-not (Test-Path (Join-Path $refs 'nunit.framework.dll')) -or -not (Test-Path (Join-Path $tools 'nunit-console-x86.exe'))) {
    $tmp = Join-Path $env:TEMP "nunit-$PID"
    New-Item -ItemType Directory -Force $tmp, $refs | Out-Null
    foreach ($p in 'nunit/2.6.4', 'nunit.runners/2.6.4') {
        $zip = Join-Path $tmp (($p -replace '/', '-') + '.zip')
        Invoke-WebRequest "https://www.nuget.org/api/v2/package/$p" -OutFile $zip -UseBasicParsing
        Expand-Archive $zip (Join-Path $tmp ($p -replace '/', '-')) -Force
    }
    Copy-Item (Join-Path $tmp 'nunit-2.6.4\lib\nunit.framework.dll') $refs
    Copy-Item (Join-Path $tmp 'nunit.runners-2.6.4\tools\lib\*.dll') $refs
    if (Test-Path $tools) { Remove-Item $tools -Recurse -Force }
    Copy-Item (Join-Path $tmp 'nunit.runners-2.6.4\tools') $tools -Recurse
    Remove-Item $tmp -Recurse -Force
}
$config = Join-Path $tools 'nunit-console-x86.exe.config'
$text = [IO.File]::ReadAllText($config)
if ($text -notmatch 'supportedRuntime version="v4.0"') {
    $text = $text -replace '<startup useLegacyV2RuntimeActivationPolicy="true">',
        "<startup useLegacyV2RuntimeActivationPolicy=`"true`">`r`n`t`t<supportedRuntime version=`"v4.0`"/>"
    [IO.File]::WriteAllText($config, $text)
}

# Build in the Test configuration.
$msbuild = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * `
    -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
$bin = Join-Path $repo 'Selenium.Tests\bin\Test\'
$build = @("$repo\Selenium.Tests\Selenium.Tests.csproj", '/p:Configuration=Test', '/p:Platform=AnyCPU',
           "/p:OutputPath=$bin", '/v:minimal', '/nologo')
# Without the .NET 4.8 targeting pack, compile against the installed framework.
if (-not (Test-Path "${env:ProgramFiles(x86)}\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8")) {
    $build += "/p:FrameworkPathOverride=$env:WINDIR\Microsoft.NET\Framework\v4.0.30319"
}
& $msbuild @build
if ($LASTEXITCODE -ne 0) { throw "the build of Selenium.Tests failed: $LASTEXITCODE" }
Copy-Item (Join-Path $refs '*.dll') $bin
if (Get-ChildItem $bin -Filter '*driver*.exe') { throw "a driver is next to the DLL in $bin" }

# Run the fixtures of the browser.
$fixtures = Select-String -Path "$repo\Selenium.Tests\TS_*.cs" -Pattern "^\s*\[TestFixture\(Browser\.$Browser\)\]" |
    ForEach-Object { 'Selenium.Tests.' + [IO.Path]::GetFileNameWithoutExtension($_.Path) + "($Browser)" }
$Out = [IO.Path]::GetFullPath($Out)
Push-Location $bin
try {
    & (Join-Path $tools 'nunit-console-x86.exe') (Join-Path $bin 'Selenium.Tests.dll') "/run:$($fixtures -join ',')" `
        /nologo /noshadow "/xml=$Out" | Select-String '^Tests run|^\d+\) ' | ForEach-Object Line
} finally {
    Pop-Location
}

# Failures other than the known ones.
[xml]$result = Get-Content $Out -Encoding UTF8
$failed = @($result.SelectNodes("//test-case[@executed='True' and @success='False']") | ForEach-Object name)
$unexpected = @($failed | Where-Object { $name = $_; -not ($Known | Where-Object { $name -like "$_*" }) })
$total = @($result.SelectNodes("//test-case[@executed='True']")).Count
Write-Host "$($total - $failed.Count) of $total passed; known failures: $($failed.Count - $unexpected.Count); unexpected: $($unexpected.Count)"
$unexpected | ForEach-Object { Write-Host "UNEXPECTED $_" }
if ($env:GITHUB_STEP_SUMMARY) {
    "### Selenium.Tests ($Browser, no driver)`n`n$($total - $failed.Count) of $total passed; known failures: $($failed.Count - $unexpected.Count); unexpected: $($unexpected.Count)" |
        Add-Content $env:GITHUB_STEP_SUMMARY
}
if ($unexpected.Count -gt 0) { exit 1 }
