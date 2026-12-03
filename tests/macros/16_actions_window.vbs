' Window size, mouse and keyboard actions, script timeouts and a table read in one go.
' Uses: Window.SetSize/Size/Maximize, Actions (Click, ClickDouble, ClickContext, DragAndDrop,
'       KeyDown/SendKeys/KeyUp), Keyboard.SendKeys, Timeouts.Script, ExecuteAsyncScript, AsTable.Data
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Dim driver : Set driver = NewDriver()
driver.Start BrowserName(), BaseUrl()

driver.Window.SetSize 1000, 700
Check "window width", driver.Window.Size.Width, 1000
Check "window height", driver.Window.Size.Height, 700
driver.Window.Maximize

driver.Get "/actions.html"
Dim target : Set target = driver.FindElementById("target")
driver.Actions.MoveToElement(target).Click.Perform
Check "mouse click", driver.FindElementById("clicks").Text, "1"
driver.Actions.ClickDouble(target).Perform
Check "double click", driver.FindElementById("doubles").Text, "1"
driver.Actions.ClickContext(target).Perform
Check "right click", driver.FindElementById("contexts").Text, "1"
driver.Actions.DragAndDrop(driver.FindElementById("source"), driver.FindElementById("drop")).Perform
Check "drag and drop", driver.FindElementById("dropped").Text, "置いた"

Dim keys : Set keys = driver.Keys
driver.FindElementById("box").Click
driver.Actions.KeyDown(keys.Shift).SendKeys("abc").KeyUp(keys.Shift).Perform
driver.Keyboard.SendKeys "d"
Check "shifted keys then plain", driver.FindElementById("box").Value, "ABCd"

driver.Timeouts.Script = 2000
Check "async script", driver.ExecuteAsyncScript("setTimeout(function() { callback(5); }, 100);"), 5
On Error Resume Next
driver.ExecuteAsyncScript "/* never calls back */"
Dim timeoutNumber : timeoutNumber = Err.Number
Dim timeoutText : timeoutText = Err.Description
On Error GoTo 0
CheckTrue "async script that never answers raises", timeoutNumber <> 0
Note "async script timeout Err.Description", timeoutText

driver.Get "/table.html"
Dim data : data = driver.FindElementById("prices").AsTable.Data
Check "table header", data(LBound(data, 1), LBound(data, 2)), "品名"
Check "table rows", UBound(data, 1) - LBound(data, 1) + 1, 4

Finish driver
