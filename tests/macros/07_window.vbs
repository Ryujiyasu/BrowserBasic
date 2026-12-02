' A link opens a second window: switch to it, read it, close it, go back.
' Uses: Click on target=_blank, Windows.Count, SwitchToNextWindow, Window.Title, Close, SwitchToPreviousWindow
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Dim driver : Set driver = NewDriver()
driver.Start BrowserName(), BaseUrl()
driver.Get "/window.html"
driver.FindElementById("open").Click
driver.SwitchToNextWindow 5000
Check "new window title", driver.Title, "詳細"
Check "window count", driver.Windows.Count, 2
Check "detail text", driver.FindElementById("detail").Text, "詳細ページ"
driver.Close
driver.SwitchToPreviousWindow
Check "back to first", driver.Title, "一覧"
Finish driver
