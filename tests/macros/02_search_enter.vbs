' Type a word, press Enter, and read every result.
' Uses: Keys.Enter through SendKeys, FindElementsByXPath, FindElementsByCss, WebElements.Count/Item/Text, Url
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Dim driver : Set driver = NewDriver()
driver.Start BrowserName(), BaseUrl()
driver.Get "/search.html"
driver.FindElementById("q").SendKeys "りんご" & driver.Keys.Enter
driver.Wait 500
CheckTrue "url carries the query", InStr(driver.Url, "q=") > 0
Dim results : Set results = driver.FindElementsByXPath("//li[@class='result']")
Check "result count", results.Count, 3
Check "first result", results(1).Text, "りんご ジュース"
Dim names, item
names = ""
For Each item In driver.FindElementsByCss("#results a")
    names = names & item.Text & "/"
Next
Check "all results", names, "りんご ジュース/りんご ジャム/りんご 酢/"
Finish driver
