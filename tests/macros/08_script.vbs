' Run JavaScript: return a value, pass arguments, click through script.
' Uses: ExecuteScript with and without arguments, an element as an argument
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Dim driver : Set driver = NewDriver()
driver.Start BrowserName(), BaseUrl()
driver.Get "/table.html"
Check "return a string", driver.ExecuteScript("return document.title;"), "価格表"
Check "return a number", driver.ExecuteScript("return 6 * 7;"), 42
Check "pass an argument", driver.ExecuteScript("return arguments[0] + 1;", 41), 42
Dim cell : Set cell = driver.FindElementByXPath("//tbody/tr[2]/td[1]")
Check "element as argument", driver.ExecuteScript("return arguments[0].textContent;", cell), "ナット M6"
driver.ExecuteScript "window.scrollTo(0, document.body.scrollHeight);"
Finish driver
