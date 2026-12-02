' What a macro sees when something is missing: raise:=False returning
' Nothing, and the error number when it does raise. Macros branch on both.
' Uses: FindElementById with raise False, On Error Resume Next with Err.Number
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Dim driver : Set driver = NewDriver()
driver.Start BrowserName(), BaseUrl()
driver.Get "/login.html"
CheckTrue "raise False gives Nothing", driver.FindElementById("nope", 0, False) Is Nothing
Dim number, description
On Error Resume Next
driver.FindElementById "nope", 0
number = Err.Number : description = Err.Description
On Error GoTo 0
CheckTrue "missing element raises", number <> 0
Note "missing element Err.Number", number
Note "missing element Err.Description", Replace(description, vbCrLf, " | ")
Finish driver
