' Save a screenshot of the page to a file.
' Uses: TakeScreenshot, Image.SaveAs
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Dim driver : Set driver = NewDriver()
driver.Start BrowserName(), BaseUrl()
driver.Get "/table.html"
Dim path : path = OutDir() & "\corpus-screenshot.png"
Dim fso : Set fso = CreateObject("Scripting.FileSystemObject")
If fso.FileExists(path) Then fso.DeleteFile path
driver.TakeScreenshot.SaveAs path
CheckTrue "screenshot written", fso.FileExists(path)
If fso.FileExists(path) Then CheckTrue "screenshot not empty", fso.GetFile(path).Size > 1000
Finish driver
