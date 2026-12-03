Attribute VB_Name = "UpstreamRunner"
' Imported by tests/macros/upstream/run.ps1 into the copy of Examples.xlsm.
' Runs one of the workbook's procedures and returns PASS, or FAIL with the
' error it raised, so that an error does not leave Excel in a dialog.
Option Explicit

Public Function RunOne(ByVal procedure As String) As String
    On Error GoTo Failed
    ThisWorkbook.Worksheets(1).Activate
    Application.Run "'" & ThisWorkbook.Name & "'!" & procedure
    RunOne = "PASS"
    Exit Function
Failed:
    RunOne = "FAIL " & Err.Number & " " & Replace(Replace(Err.Description, vbCr, " "), vbLf, " ")
End Function
