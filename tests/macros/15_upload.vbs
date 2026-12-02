' Pick a file for an upload box by typing its path into it.
' Uses: SendKeys of a path into input[type=file]
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Dim driver : Set driver = NewDriver()
driver.Start BrowserName(), BaseUrl()
driver.Get "/upload.html"
Dim fso : Set fso = CreateObject("Scripting.FileSystemObject")
Dim path : path = OutDir() & "\corpus-upload.txt"
fso.CreateTextFile(path, True).WriteLine "upload"
driver.FindElementById("file").SendKeys path
Check "file picked", driver.FindElementById("picked").Text, "corpus-upload.txt"
Finish driver
