' Work inside an iframe and come back out.
' Uses: SwitchToFrame by name and by index, SwitchToDefaultContent, SendKeys/Attribute inside a frame
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Dim driver : Set driver = NewDriver()
driver.Start BrowserName(), BaseUrl()
driver.Get "/frame.html"
driver.SwitchToFrame "inner"
Check "text in frame", driver.FindElementById("innerText").Text, "フレームの中の文字"
driver.FindElementById("innerInput").SendKeys "abc"
Check "typed in frame", driver.FindElementById("innerInput").Attribute("value"), "abc"
driver.SwitchToDefaultContent
Check "back outside", driver.FindElementById("outer").Text, "外側のページ"
driver.SwitchToFrame 0
Check "frame by index", driver.FindElementById("innerText").Text, "フレームの中の文字"
Finish driver
