Attribute VB_Name = "CorpusExcel"
' Macro corpus: the parts only Excel can show. Needs a reference to
' "Selenium Type Library" and the pages served on http://localhost:8765/
' (see tests/macros/README.md). Run RunAll; results go to the Immediate window.
Option Explicit

Private Const BASE_URL As String = "http://localhost:8765/"
Private failures As Long

Public Sub RunAll()
    failures = 0
    TableToExcel
    TextListToExcel
    EarlyBoundLogin
    Debug.Print IIf(failures = 0, "ALL PASS", failures & " FAILED")
End Sub

Private Sub Check(label As String, actual As Variant, expected As Variant)
    If CStr(actual) = CStr(expected) Then
        Debug.Print "PASS " & label
    Else
        Debug.Print "FAIL " & label & ": got [" & actual & "] want [" & expected & "]"
        failures = failures + 1
    End If
End Sub

' The early-bound style most macros use: Dim ... As New, no CreateObject.
Private Sub EarlyBoundLogin()
    Dim driver As New Selenium.ChromeDriver
    driver.Start "chrome", BASE_URL
    driver.Get "/login.html"
    driver.FindElementById("userid").SendKeys "yamada"
    driver.FindElementById("password").SendKeys "secret"
    driver.FindElementById("submit").Click
    driver.Wait 500
    Check "early-bound login", driver.FindElementById("message").Text, "ようこそ yamada さん"
    driver.Quit
End Sub

' A web table straight into a sheet.
Private Sub TableToExcel()
    Dim driver As New Selenium.ChromeDriver
    Dim sheet As Worksheet
    Set sheet = ThisWorkbook.Worksheets.Add
    driver.Start "chrome", BASE_URL
    driver.Get "/table.html"
    driver.FindElementById("prices").AsTable.ToExcel sheet.Range("A1")
    Check "table header", sheet.Range("A1").Value, "品名"
    Check "table first item", sheet.Range("A2").Value, "ボルト M6"
    Check "table last stock", sheet.Range("C4").Text, "9,800"
    driver.Quit
    Application.DisplayAlerts = False
    sheet.Delete
    Application.DisplayAlerts = True
End Sub

' The text of many elements as a list, then into a column.
Private Sub TextListToExcel()
    Dim driver As New Selenium.ChromeDriver
    Dim sheet As Worksheet
    Set sheet = ThisWorkbook.Worksheets.Add
    driver.Start "chrome", BASE_URL
    driver.Get "/search.html?q=" & WorksheetFunction.EncodeURL("りんご")
    driver.FindElementsByCss("#results a").Text.ToExcel sheet.Range("A1")
    Check "list first", sheet.Range("A1").Value, "りんご ジュース"
    Check "list third", sheet.Range("A3").Value, "りんご 酢"
    driver.Quit
    Application.DisplayAlerts = False
    sheet.Delete
    Application.DisplayAlerts = True
End Sub
