' Move between pages: back, forward, refresh, read the URL.
' Uses: Get, GoBack, GoForward, Refresh, Url
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Dim driver : Set driver = NewDriver()
driver.Start BrowserName(), BaseUrl()
driver.Get "/login.html"
driver.Get "/page2.html"
Check "on page 2", driver.FindElementById("n").Text, "2"
driver.GoBack
CheckTrue "back on login", InStr(driver.Url, "login.html") > 0
driver.GoForward
CheckTrue "forward to page 2", InStr(driver.Url, "page2.html") > 0
driver.Refresh
Check "still page 2", driver.Title, "2ページ目"
Finish driver
