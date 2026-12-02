' Fill a form: clear a box, pick from drop-downs three ways, tick a box, send.
' Uses: Clear, SendKeys, AsSelect.SelectByText/SelectByValue/SelectByIndex, SelectedOption, Click, IsSelected, Submit
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Dim driver : Set driver = NewDriver()
driver.Start BrowserName(), BaseUrl()
driver.Get "/form.html"
driver.FindElementById("name").Clear
driver.FindElementById("name").SendKeys "佐藤"
driver.FindElementById("dept").AsSelect.SelectByText "開発部"
Check "selected by text", driver.FindElementById("dept").AsSelect.SelectedOption.Text, "開発部"
driver.FindElementById("dept").AsSelect.SelectByValue "hr"
Check "selected by value", driver.FindElementById("dept").AsSelect.SelectedOption.Text, "人事部"
driver.FindElementById("kind").AsSelect.SelectByIndex 1
driver.FindElementById("agree").Click
CheckTrue "checkbox ticked", driver.FindElementById("agree").IsSelected
driver.FindElementById("apply").Submit
driver.Wait 500
Check "submitted values", driver.FindElementById("echo").Text, "name=佐藤;dept=hr;kind=b;agree=yes"
Finish driver
