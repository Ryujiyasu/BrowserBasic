' Read a table row by row into an array, the way macros fill a sheet.
' Uses: FindElementsByCss on rows, FindElementsByTag on a row, Text
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Dim driver : Set driver = NewDriver()
driver.Start BrowserName(), BaseUrl()
driver.Get "/table.html"
Dim rows : Set rows = driver.FindElementsByCss("#prices tbody tr")
Check "row count", rows.Count, 3
Dim data(2, 2), r, c, cells
For r = 1 To rows.Count
    Set cells = rows(r).FindElementsByTag("td")
    For c = 1 To cells.Count
        data(r - 1, c - 1) = cells(c).Text
    Next
Next
Check "cell 1,1", data(0, 0), "ボルト M6"
Check "cell 3,3", data(2, 2), "9,800"
Check "header via XPath", driver.FindElementByXPath("//table[@id='prices']//th[2]").Text, "単価"
Finish driver
