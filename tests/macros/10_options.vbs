' Set the browser up before Start: a window size argument and a download folder preference.
' Uses: AddArgument, SetPreference, Window.Size
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Dim driver : Set driver = NewDriver()
driver.AddArgument "--window-size=900,700"
driver.SetPreference "download.default_directory", OutDir()
driver.Start BrowserName(), BaseUrl()
driver.Get "/table.html"
Check "outer width from the argument", driver.ExecuteScript("return window.outerWidth;"), 900
Finish driver
