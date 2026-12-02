' The commonest macro: open a login page, type the ID and password, press
' the button, read the message on the next page.
' Uses: Start, Get, FindElementById, FindElementByName, SendKeys, Click, Text, Title, Quit
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Dim driver : Set driver = NewDriver()
driver.Start BrowserName(), BaseUrl()
driver.Get "/login.html"
Check "title", driver.Title, "ログイン"
driver.FindElementById("userid").SendKeys "yamada"
driver.FindElementByName("password").SendKeys "secret"
driver.FindElementById("submit").Click
driver.Wait 500
Check "welcome message", driver.FindElementById("message").Text, "ようこそ yamada さん"
Finish driver
