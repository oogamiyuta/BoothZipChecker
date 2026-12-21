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
If result.ReadTest IsNot Nothing Then
If result.ReadTest.FatalError <> "" Then
sb.AppendLine("展開テスト(読み取りテスト): 実施できませんでした(" &
result.ReadTest.FatalError & ")")
Else
sb.AppendLine("展開テスト(読み取りテスト): " & result.ReadTest.TotalCount &
"件中 " & result.ReadTest.PassedCount & "件合格 / " &
result.ReadTest.FailedCount & "件失敗" &
If(result.ReadTest.TotalCount = 0, "(対象ファイルなし)", ""))
End If
End If
sb.AppendLine()
If result.TreePreview IsNot Nothing Then
sb.AppendLine("フォルダ階層ツリー (最大階層 " & result.TreePreview.MaxDepth &
" / フォルダ " & result.TreePreview.FolderCount & "件 / ファイル " &
result.TreePreview.FileCount & "件):")
sb.AppendLine(result.TreePreview.TreeText)
sb.AppendLine()
End If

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

' ---------- 版違い点検(2つのZIPの比較)レポート ----------

Public Function BuildCompareTextReport(result As ZipCompareResult) As String
    Dim sb As New StringBuilder()
    sb.AppendLine("BOOTH出品ZIP 版違い点検レポート (" & EditionGate.DisplayName & ")")
    sb.AppendLine("左: " & result.LeftZipFileName & " (ファイル" & result.LeftFileCount & "件)")
    sb.AppendLine("右: " & result.RightZipFileName & " (ファイル" & result.RightFileCount & "件)")
    sb.AppendLine("比較日時: " & result.ComparedAt.ToString("yyyy-MM-dd HH:mm:ss"))
    If result.StripTopFolder Then
        sb.AppendLine("最上位フォルダ名の除去: 有効" &
                      If(result.LeftStrippedPrefix <> "" OrElse result.RightStrippedPrefix <> "",
                         " (左「" & result.LeftStrippedPrefix & "」/ 右「" &
                         result.RightStrippedPrefix & "」を取り除いて比較)", " (対象なし)"))
    Else
        sb.AppendLine("最上位フォルダ名の除去: 無効(パスそのままで比較)")
    End If
    If result.FatalError <> "" Then
        sb.AppendLine("エラー: " & result.FatalError)
        Return sb.ToString()
    End If
    sb.AppendLine("結果: 左だけ " & result.OnlyInLeftCount & "件 / 右だけ " &
                  result.OnlyInRightCount & "件 / サイズ変更 " & result.SizeChangedCount &
                  "件 / サイズ同じ・内容変更 " & result.ContentChangedSameSizeCount &
                  "件 / 同じ " & result.SameCount & "件")
    If result.LeftDuplicateCount > 0 OrElse result.RightDuplicateCount > 0 Then
        sb.AppendLine("注意: 同じパスが複数回収録されています(左" & result.LeftDuplicateCount &
                      "件 / 右" & result.RightDuplicateCount & "件)。最後の1件で比較しました。")
    End If
    sb.AppendLine()
    If result.Diffs.Count = 0 Then
        sb.AppendLine("差分はありませんでした。2つのZIPの中身は同じ構成です。")
    Else
        For Each d In result.Diffs
            sb.AppendLine("[" & d.KindLabel & "] " & d.RelativePath)
            sb.AppendLine(" " & CompareSizeText(d))
        Next
    End If
    sb.AppendLine()
    sb.AppendLine("※ ZIPは展開せず、中央ディレクトリ(パス・サイズ・CRC32)だけで比較しています。" &
                  "サイズとCRC32が同じファイルは「同じ」と判定します。")
    Return sb.ToString()
End Function

Public Function BuildCompareCsvReport(result As ZipCompareResult) As String
    Dim sb As New StringBuilder()
    sb.AppendLine("左ZIP,右ZIP,比較日時,種別,相対パス,左のパス,右のパス,左サイズ,右サイズ,サイズ差(右-左)")
    If result.FatalError <> "" Then
        ' 失敗をヘッダーだけのCSVにしない(差分なしと誤認するため)。
        sb.AppendLine(String.Join(",", {
            Csv(result.LeftZipFileName), Csv(result.RightZipFileName),
            Csv(result.ComparedAt.ToString("yyyy-MM-dd HH:mm:ss")),
            Csv("エラー"), Csv(result.FatalError), Csv(""), Csv(""),
            Csv(""), Csv(""), Csv("")}))
        Return sb.ToString()
    End If
    For Each d In result.Diffs
        sb.AppendLine(String.Join(",", {
            Csv(result.LeftZipFileName), Csv(result.RightZipFileName),
            Csv(result.ComparedAt.ToString("yyyy-MM-dd HH:mm:ss")),
            Csv(d.KindLabel), Csv(d.RelativePath), Csv(d.LeftPath), Csv(d.RightPath),
            Csv(If(d.LeftLength.HasValue, d.LeftLength.Value.ToString(), "")),
            Csv(If(d.RightLength.HasValue, d.RightLength.Value.ToString(), "")),
            Csv(If(d.SizeDelta.HasValue, d.SizeDelta.Value.ToString(), ""))}))
    Next
    Return sb.ToString()
End Function

Public Function CompareSizeText(d As CompareEntry) As String
    Select Case d.Kind
        Case CompareDiffKind.OnlyInLeft
            Return "左: " & FormatBytes(d.LeftLength.GetValueOrDefault()) &
                   " (" & d.LeftLength.GetValueOrDefault() & " B) / 右: なし"
        Case CompareDiffKind.OnlyInRight
            Return "左: なし / 右: " & FormatBytes(d.RightLength.GetValueOrDefault()) &
                   " (" & d.RightLength.GetValueOrDefault() & " B)"
        Case Else
            Dim delta = d.SizeDelta.GetValueOrDefault()
            Dim sign = If(delta > 0, "+", "")
            Return "左: " & FormatBytes(d.LeftLength.GetValueOrDefault()) &
                   " (" & d.LeftLength.GetValueOrDefault() & " B) -> 右: " &
                   FormatBytes(d.RightLength.GetValueOrDefault()) &
                   " (" & d.RightLength.GetValueOrDefault() & " B) / 差: " &
                   sign & delta & " B"
    End Select
End Function
End Module
