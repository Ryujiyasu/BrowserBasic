' Shared helpers for the macro corpus. Each macro pulls this in with
'   ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(..., 1, False, -1).ReadAll
' run.ps1 hands cscript UTF-16 copies of these files, so the sources can stay
' UTF-8 with Japanese in them.
'
' Settings come from the environment:
'   MACRO_BASE      base URL of tests/macros/pages (default http://localhost:8765/)
'   MACRO_BROWSER   chrome (default) or edge
'   MACRO_HEADLESS  1 to add --headless=new before Start
'   MACRO_OUT       folder for files a macro writes (default the temp folder)
'   MACRO_BINARY    browser executable to start instead of the installed one


Dim Failures : Failures = 0
Dim Shell : Set Shell = CreateObject("WScript.Shell")

Function Env(name, fallback)
    Dim value : value = Shell.ExpandEnvironmentStrings("%" & name & "%")
    If value = "%" & name & "%" Or value = "" Then Env = fallback Else Env = value
End Function

Function BaseUrl()
    BaseUrl = Env("MACRO_BASE", "http://localhost:8765/")
End Function

Function BrowserName()
    BrowserName = LCase(Env("MACRO_BROWSER", "chrome"))
End Function

' The way most macros begin: make the driver, set it up, then Start it.
' Headless is the only setting the corpus adds on its own.
Function NewDriver()
    Dim driver
    If BrowserName() = "edge" Then
        Set driver = CreateObject("Selenium.EdgeDriver")
    Else
        Set driver = CreateObject("Selenium.ChromeDriver")
    End If
    If Env("MACRO_HEADLESS", "") = "1" Then driver.AddArgument "--headless=new"
    If Env("MACRO_BINARY", "") <> "" Then driver.SetBinary Env("MACRO_BINARY", "")
    Set NewDriver = driver
End Function

Function OutDir()
    OutDir = Env("MACRO_OUT", Shell.ExpandEnvironmentStrings("%TEMP%"))
End Function

Sub Check(label, actual, expected)
    If CStr(actual) = CStr(expected) Then
        WScript.Echo "PASS " & label
    Else
        WScript.Echo "FAIL " & label & ": got [" & actual & "] want [" & expected & "]"
        Failures = Failures + 1
    End If
End Sub

Sub CheckTrue(label, condition)
    If condition Then Check label, "True", "True" Else Check label, "False", "True"
End Sub

' Report an error number the way a macro that branches on Err.Number sees it.
' The number is printed so the chromedriver baseline records what 2.0.9.0
' raised, and a later build can be held to the same.
Sub Note(label, value)
    WScript.Echo "NOTE " & label & ": " & value
End Sub

Sub Finish(driver)
    On Error Resume Next
    driver.Quit
    On Error GoTo 0
    ' cscript exits 0 even when a script error kills the macro, so the runner
    ' counts a macro as finished only if it reaches this line.
    WScript.Echo "DONE"
    If Failures > 0 Then WScript.Quit 1 Else WScript.Quit 0
End Sub
