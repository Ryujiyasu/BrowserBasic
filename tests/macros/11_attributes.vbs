' Read attributes and states, and find by link text and class.
' Uses: Attribute, Value, IsDisplayed, IsEnabled, FindElementByLinkText, FindElementByPartialLinkText, FindElementByClass, TagName
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Dim driver : Set driver = NewDriver()
driver.Start BrowserName(), BaseUrl()
driver.Get "/attrs.html"
CheckTrue "href attribute", InStr(driver.FindElementById("report").Attribute("href"), "reports/2026-11.pdf") > 0
Check "value of an input", driver.FindElementById("code").Value, "A-0042"
CheckTrue "hidden element", Not driver.FindElementById("hidden").IsDisplayed
CheckTrue "disabled button", Not driver.FindElementById("locked").IsEnabled
Check "by link text", driver.FindElementByLinkText("11月の月報をダウンロード").Attribute("id"), "report"
Check "by partial link text", driver.FindElementByPartialLinkText("月報").Attribute("id"), "report"
Check "by class", driver.FindElementByClass("price").Text, "1,980"
Check "tag name", driver.FindElementByClass("monthly").TagName, "a"
Finish driver
