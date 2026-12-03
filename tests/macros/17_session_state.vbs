' What a macro reads from the page and the session besides text: cookies, local
' storage, the page source, the focused element, where an element is, and frames.
' Uses: Manage.AddCookie/Cookies/FindCookieByName/DeleteCookieByName/DeleteAllCookies,
'       Manage.StorageLocal, PageSource, ActiveElement, Location, Size, CssValue,
'       Equals, SwitchToFrame + SwitchToParentFrame
Option Explicit
ExecuteGlobal CreateObject("Scripting.FileSystemObject").OpenTextFile(CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.ScriptFullName) & "\lib.vbs", 1, False, -1).ReadAll

Dim driver : Set driver = NewDriver()
driver.Start BrowserName(), BaseUrl()
driver.Get "/actions.html"

driver.Manage.DeleteAllCookies
driver.Manage.AddCookie "corpus", "v1"
driver.Manage.AddCookie "other", "v2"
Check "cookie count", driver.Manage.Cookies.Count, 2
Check "cookie value", driver.Manage.FindCookieByName("corpus").Value, "v1"
driver.Manage.DeleteCookieByName "corpus"
Check "cookie deleted", driver.Manage.Cookies.Count, 1
driver.Manage.DeleteAllCookies
Check "all cookies deleted", driver.Manage.Cookies.Count, 0

Dim store : Set store = driver.Manage.StorageLocal
store.Clear
store("k") = "値"
Check "storage value", store("k"), "値"
Check "storage count", store.Count, 1
store.Remove "k"
Check "storage removed", store.Count, 0

CheckTrue "page source", InStr(driver.PageSource, "id=""dropped""") > 0
driver.FindElementById("box").Click
Check "active element", driver.ActiveElement.Attribute("id"), "box"
CheckTrue "same element", driver.FindElementById("box").Equals(driver.ActiveElement)

Dim target : Set target = driver.FindElementById("target")
CheckTrue "location", target.Location.X > 0 And target.Location.Y > 0
Check "size", target.Size.Width, 122
Check "css colour", target.CssValue("color"), "rgba(200, 0, 0, 1)"

driver.Get "/frame.html"
driver.SwitchToFrame "inner"
Check "in the frame", driver.FindElementById("innerText").Text, "フレームの中の文字"
driver.SwitchToParentFrame
Check "parent frame", driver.FindElementById("outer").Text, "外側のページ"

Finish driver
