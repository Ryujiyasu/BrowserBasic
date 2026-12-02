' Wait for something that appears late: the built-in wait on Find, a plain
' Wait used as a sleep, IsElementPresent with a By, and WaitDisplayed.
' Uses: FindElementById with timeout, Wait, IsElementPresent, By, WaitDisplayed, IsDisplayed
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Dim driver : Set driver = NewDriver()
Dim by : Set by = CreateObject("Selenium.By")
driver.Start BrowserName(), BaseUrl()
driver.Get "/delayed.html"
CheckTrue "not there yet", Not driver.IsElementPresent(by.Id("late"))
Check "found after waiting", driver.FindElementById("late", 5000).Text, "集計が完了しました"
CheckTrue "present now", driver.IsElementPresent(by.Id("late"))
driver.Get "/delayed.html"
driver.Wait 2500
CheckTrue "status hidden after the sleep", Not driver.FindElementById("status").IsDisplayed
driver.Get "/delayed.html"
driver.FindElementById("late", 5000).WaitDisplayed True, 3000
CheckTrue "WaitDisplayed returned", driver.FindElementById("late").IsDisplayed
Finish driver
