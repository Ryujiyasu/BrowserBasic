' Answer alert and confirm dialogs.
' Uses: SwitchToAlert, Alert.Text, Accept, Dismiss
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Dim driver : Set driver = NewDriver()
driver.Start BrowserName(), BaseUrl()
driver.Get "/alert.html"
driver.FindElementById("notice").Click
Dim dialog : Set dialog = driver.SwitchToAlert(3000)
Check "alert text", dialog.Text, "保存しました"
dialog.Accept
driver.FindElementById("remove").Click
driver.SwitchToAlert(3000).Dismiss
Check "confirm dismissed", driver.FindElementById("answer").Text, "kept"
driver.FindElementById("remove").Click
driver.SwitchToAlert(3000).Accept
Check "confirm accepted", driver.FindElementById("answer").Text, "deleted"
Finish driver
