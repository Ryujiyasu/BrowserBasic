' Attaching to a Chrome that is already open, the way macros reuse a logged-in
' browser: Chrome started by hand with --remote-debugging-port, then
'   driver.SetCapability "debuggerAddress", "127.0.0.1:<port>"
' before Start. Prints VALUE lines to compare 2.0.9.0 + chromedriver with
' this build (run.ps1 -Pattern '^probe_attach'). Chrome only: 2.0.9.0's
' EdgeDriver does not pass the capability on.
' The Check lines hold what 2.0.9.0 + chromedriver 158 did (2026-12-04): Quit
' leaves the browser and its page open; with nothing listening, Start raises
' 33 after 60 s ("cannot connect to chrome at ... from chrome not reachable").
' Uses: SetCapability "debuggerAddress", Start, Get, Windows, Quit
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Const PORT = 9333
Const NO_PORT = 9334
Dim profile : profile = OutDir() & "\attach-profile"

Sub Value(label, v)
    WScript.Echo "VALUE " & label & ": " & v
End Sub

Function ChromePath()
    ChromePath = Env("MACRO_BINARY", "")
    If ChromePath <> "" Then Exit Function
    On Error Resume Next
    ChromePath = Shell.RegRead("HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe\")
    On Error GoTo 0
    Dim fso : Set fso = CreateObject("Scripting.FileSystemObject")
    If ChromePath = "" Or Not fso.FileExists(ChromePath) Then ChromePath = Shell.ExpandEnvironmentStrings("%ProgramFiles%\Google\Chrome\Application\chrome.exe")
End Function

' GET http://127.0.0.1:<port>/json/<what>, "" when nothing answers.
Function DevTools(what)
    Dim http : Set http = CreateObject("MSXML2.ServerXMLHTTP")
    On Error Resume Next
    http.setTimeouts 2000, 2000, 2000, 2000
    http.open "GET", "http://127.0.0.1:" & PORT & "/json/" & what, False
    http.send
    If Err.Number = 0 Then DevTools = http.responseText Else DevTools = ""
    On Error GoTo 0
End Function

Function CountOf(text, part)
    CountOf = (Len(text) - Len(Replace(text, part, ""))) / Len(part)
End Function

Sub KillChrome()
    Dim p
    On Error Resume Next   ' a child process may end with its parent
    For Each p In GetObject("winmgmts:").ExecQuery("Select * from Win32_Process Where Name='chrome.exe'")
        If InStr(1, p.CommandLine & "", "attach-profile", 1) > 0 Then p.Terminate
    Next
End Sub

' The browser the user opened.
KillChrome
Dim headless : If Env("MACRO_HEADLESS", "") = "1" Then headless = " --headless=new" Else headless = ""
Shell.Run """" & ChromePath() & """ --remote-debugging-port=" & PORT & " --user-data-dir=""" & profile & """ --no-first-run --no-default-browser-check" & headless & " about:blank", 1, False
Dim i
For i = 1 To 50
    If DevTools("version") <> "" Then Exit For
    WScript.Sleep 200
Next
CheckTrue "browser listening", DevTools("version") <> ""

Dim driver : Set driver = CreateObject("Selenium.ChromeDriver")
driver.SetCapability "debuggerAddress", "127.0.0.1:" & PORT
driver.Start "chrome", BaseUrl()
driver.Get "/login.html"
Value "attached title", driver.Title
Check "attached windows", driver.Windows.Count, 1
driver.FindElementById("userid").SendKeys "yamada"
Check "typed", driver.FindElementById("userid").Attribute("value"), "yamada"
Value "pages before Quit", CountOf(DevTools("list"), """type"": ""page""")

Dim number
On Error Resume Next
driver.Quit
number = Err.Number
On Error GoTo 0
Check "Quit Err.Number", number, 0
WScript.Sleep 1000
Check "browser alive after Quit", CStr(DevTools("version") <> ""), "True"
Value "pages after Quit", CountOf(DevTools("list"), """type"": ""page""")
Check "login page still open after Quit", CStr(InStr(DevTools("list"), "login.html") > 0), "True"

' Nothing listening at the address.
Dim other : Set other = CreateObject("Selenium.ChromeDriver")
other.SetCapability "debuggerAddress", "127.0.0.1:" & NO_PORT
Dim started : started = Timer
On Error Resume Next
other.Start "chrome", BaseUrl()
number = Err.Number
Dim description : description = Err.Description
On Error GoTo 0
Check "no browser Err.Number", number, 33
Value "no browser Err.Description", Replace(Replace(description, vbCrLf, " | "), vbLf, " | ")
Value "no browser seconds", Int(Timer - started)
On Error Resume Next
other.Quit
On Error GoTo 0

KillChrome
WScript.Echo "DONE"
If Failures > 0 Then WScript.Quit 1 Else WScript.Quit 0
