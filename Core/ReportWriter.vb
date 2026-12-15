Imports System.IO
Imports System.Text

' 点検レポートのテキスト/CSV生成。秘密らしき値は点検時点で
' マスク済みのため、ここでも生の値は扱わない。
Public Module ReportWriter

Public Function BuildTextReport(result As InspectionResult) As String
Dim sb As New StringBuilder()
sb.AppendLine("BOOTH出品ZIP点検レポート (" & EditionGate.DisplayName & ")")
sb.AppendLine("対象: " & result.ZipFileName)
sb.AppendLine("点検日時: " & result.InspectedAt.ToString("yyyy-MM-dd HH:mm:ss"))
sb.AppendLine("同梱ファイル: " & result.FileCount & "件 / 合計 " &
FormatBytes(result.TotalBytes))
sb.AppendLine("結果: エラー " & result.ErrorCount & "件 / 警告 " &
result.WarningCount & "件 / 情報 " & result.InfoCount & "件")
sb.AppendLine()

If result.Versions.Count > 0 Then
sb.AppendLine("")
For Each v In result.Versions
sb.AppendLine("- " & v.Source & ": " & v.Version)
Next
sb.AppendLine()
End If

If result.Findings.Count = 0 Then
sb.AppendLine("指摘はありませんでした。出品前の最終確認として、" &
"展開して起動できるかも一度お試しください。")
Else
sb.AppendLine("")
For Each f In result.Findings.
OrderByDescending(Function(x) CInt(x.Severity)).
ThenBy(Function(x) x.Category)
sb.AppendLine("[" & f.SeverityLabel & "] " & f.Category & " - " & f.Target)
sb.AppendLine(" " & f.Message)
If f.Suggestion <> "" Then
sb.AppendLine(" 直し方候補: " & f.Suggestion)
End If
Next
End If
sb.AppendLine()
sb.AppendLine("※ 本ツールは読み取り専用点検です。ZIPの修正・再圧縮は行いません。")
Return sb.ToString()
End Function

Public Function BuildCsvReport(result As InspectionResult) As String
Dim sb As New StringBuilder()
sb.AppendLine("対象ZIP,点検日時,重要度,分類,対象,内容,直し方候補")
For Each f In result.Findings
sb.AppendLine(String.Join(",", {
Csv(result.ZipFileName),
Csv(result.InspectedAt.ToString("yyyy-MM-dd HH:mm:ss")),
Csv(f.SeverityLabel), Csv(f.Category), Csv(f.Target),
Csv(f.Message), Csv(f.Suggestion)}))
Next
Return sb.ToString()
End Function

Public Function Csv(value As String) As String
Dim v = If(value, "")
If v.Contains(",") OrElse v.Contains("""") OrElse
v.Contains(vbLf) OrElse v.Contains(vbCr) Then
Return """" & v.Replace("""", """""") & """"
End If
Return v
End Function

Public Sub SaveText(path As String, content As String)
File.WriteAllText(path, content, New UTF8Encoding(True))
End Sub

Public Function FormatBytes(bytes As Long) As String
If bytes < 1024 Then Return bytes & " B"
If bytes < 1024 * 1024 Then Return (bytes / 1024.0).ToString("0.0") & " KB"
If bytes < 1024L * 1024 * 1024 Then Return (bytes / 1024.0 / 1024).ToString("0.0") & " MB"
Return (bytes / 1024.0 / 1024 / 1024).ToString("0.00") & " GB"
End Function
End Module
