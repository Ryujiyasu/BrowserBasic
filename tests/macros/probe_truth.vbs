' Not a corpus macro (run.ps1 runs only the numbered ones). It prints what the
' library returns in the cases the DevTools translation could not settle from
' documentation alone (the TODO(truth) notes in Selenium\Core\Cdp). Run it on
' the released 2.0.9.0 with chromedriver and on this build, then compare the
' VALUE lines (run.ps1 -Pattern '^probe', see README.md).
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Dim driver, keys, el, v
Set keys = CreateObject("Selenium.Keys")
Set driver = NewDriver()
driver.Start BrowserName(), BaseUrl()
driver.Window.SetSize 800, 600
driver.Get "/probe.html"

Sub Value(label, text)
    WScript.Echo "VALUE " & label & ": [" & text & "]"
End Sub

Sub Failed(label)
    WScript.Echo "VALUE " & label & ": error " & Err.Number & " " & Err.Description
    Err.Clear
End Sub

' Escapes control characters so that every value stays on one line.
Function Show(s)
    s = Replace(s, vbCr, "\r") : s = Replace(s, vbLf, "\n") : s = Replace(s, vbTab, "\t")
    Show = Replace(s, ChrW(160), " ")
End Function

On Error Resume Next

' Where an element is: the rounding of fractional CSS pixels.
Dim id
For Each id In Array("frac", "frac2", "r1", "r2")
    Set el = driver.FindElementById(id)
    Value "location " & id, el.Location.X & "," & el.Location.Y
    Value "size " & id, el.Size.Width & "," & el.Size.Height
Next
Set el = driver.FindElementById("low")
Value "location low", el.Location.X & "," & el.Location.Y
Value "location in view low", el.LocationInView.X & "," & el.LocationInView.Y
If Err.Number <> 0 Then Failed "location in view low"
Value "scroll after", driver.ExecuteScript("return window.pageXOffset + ',' + window.pageYOffset")
driver.ExecuteScript "window.scrollTo(0, 0)"

' Displayed or not.
For Each id In Array("plain", "clipped", "inzero", "opaque", "vis")
    v = driver.FindElementById(id).IsDisplayed
    If Err.Number <> 0 Then Failed "displayed " & id Else Value "displayed " & id, v
Next

' Selected, on elements that cannot be selected.
For Each id In Array("check", "text", "plain")
    v = driver.FindElementById(id).IsSelected
    If Err.Number <> 0 Then Failed "selected " & id Else Value "selected " & id, v
Next

' Text: whitespace, hidden children, pre, hidden elements.
For Each id In Array("spaces", "pre", "clipped", "inzero", "opaque", "vis")
    v = driver.FindElementById(id).Text
    If Err.Number <> 0 Then Failed "text " & id Else Value "text " & id, Show(v)
Next

' Script errors.
v = driver.ExecuteScript("throw new Error('boom');")
Failed "script throw"
v = driver.ExecuteScript("return undefinedName.x;")
Failed "script reference"
v = driver.ExecuteScript("return (;")
Failed "script syntax"
v = driver.ExecuteAsyncScript("throw new Error('async boom');")
Failed "async throw"

' Shift with digits and punctuation.
Set el = driver.FindElementById("text")
el.Clear
el.SendKeys keys.Shift & "a1;/-"
Value "shift keys", el.Value
el.Clear
driver.Keyboard.KeyDown keys.Shift
driver.Keyboard.SendKeys "b2="
driver.Keyboard.KeyUp keys.Shift
Value "keyboard shift keys", driver.ExecuteScript("return document.activeElement.value")
Err.Clear

' The page source.
driver.Get "/page2.html"
v = driver.PageSource
Value "page source head", Show(Left(v, 80))
Value "page source tail", Show(Right(v, 40))

' A command while an alert is open.
driver.ExecuteScript "setTimeout(function() { alert('open'); }, 10);"
driver.Wait 500
v = driver.Title
If Err.Number <> 0 Then Failed "title with alert" Else Value "title with alert", v
v = driver.FindElementByTag("body").Text
If Err.Number <> 0 Then Failed "find with alert" Else Value "find with alert", Show(v)
driver.SwitchToAlert.Accept
If Err.Number <> 0 Then Failed "accept after"
v = driver.Title
If Err.Number <> 0 Then Failed "title after" Else Value "title after", v

' A page the server answers with 404.
driver.Get BaseUrl() & "missing-page.html"
If Err.Number <> 0 Then Failed "get 404" Else Value "get 404", driver.Url & " " & driver.Title

' A page that cannot be reached.
driver.Get "http://127.0.0.1:65001/"
If Err.Number <> 0 Then Failed "get unreachable" Else Value "get unreachable", driver.Url

' The last window closed.
' (A relative URL would be resolved against the unreachable page.)
driver.Get BaseUrl() & "page2.html"
Value "before close", driver.Title & " " & driver.Windows.Count
driver.Close
If Err.Number <> 0 Then Failed "close last"
v = driver.Title
If Err.Number <> 0 Then Failed "title after close" Else Value "title after close", v
v = driver.Window.Title
If Err.Number <> 0 Then Failed "windows after close" Else Value "windows after close", v

On Error GoTo 0
Finish driver
