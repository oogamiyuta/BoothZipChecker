Imports System.Globalization
Imports System.Text

' Hub485/323: 点検済みZIPのファイル構成リストを、BOOTH商品説明へ
' そのまま貼れるテキスト形式とMarkdown形式で生成する(UI分離)。
' 生成は点検結果(InspectionResult)だけを使い、ZIPの再読み込みはしない。
Public Module ContentsListBuilder

    ' フォルダエントリを除き、パス順(大文字小文字を区別しない)に並べる。
    Public Function FileEntries(result As InspectionResult) As List(Of ZipEntryInfo)
        If result Is Nothing Then Return New List(Of ZipEntryInfo)()
        Return result.Entries.
            Where(Function(e) Not e.IsDirectory).
            OrderBy(Function(e) e.FullName, StringComparer.OrdinalIgnoreCase).
            ToList()
    End Function

    Public Function TotalBytes(result As InspectionResult) As Long
        Return FileEntries(result).Sum(Function(e) e.Length)
    End Function

    ' サイズ表記はレポートと同じ整形(例: 512 B / 1.5 KB / 2.00 GB)。
    Public Function FormatSize(bytes As Long) As String
        Return ReportWriter.FormatBytes(bytes)
    End Function

    ' バイト数の生表記は桁区切り付きにする(例: 1,536 B)。カルチャに依存しない。
    Public Function FormatRawBytes(bytes As Long) As String
        Return bytes.ToString("N0", CultureInfo.InvariantCulture) & " B"
    End Function

    Public Function BuildTextList(result As InspectionResult) As String
        Dim files = FileEntries(result)
        Dim total = TotalBytes(result)
        Dim sb As New StringBuilder()
        sb.AppendLine("【同梱ファイル一覧】")
        sb.AppendLine("対象ZIP: " & If(result Is Nothing, "", result.ZipFileName))
        sb.AppendLine("ファイル: " & files.Count & "件 / 合計 " &
                      FormatSize(total) & " (" & FormatRawBytes(total) & ")")
        sb.AppendLine()
        If files.Count = 0 Then
            sb.AppendLine("(ファイルはありません)")
        Else
            For Each e In files
                sb.AppendLine("- " & e.FullName & " (" & FormatSize(e.Length) & ")")
            Next
        End If
        sb.AppendLine()
        sb.AppendLine("合計: " & files.Count & "件 / " & FormatSize(total) &
                      " (" & FormatRawBytes(total) & ")")
        Return sb.ToString()
    End Function

    Public Function BuildMarkdownList(result As InspectionResult) As String
        Dim files = FileEntries(result)
        Dim total = TotalBytes(result)
        Dim sb As New StringBuilder()
        sb.AppendLine("## 同梱ファイル一覧")
        sb.AppendLine()
        sb.AppendLine("対象ZIP: " & If(result Is Nothing, "", result.ZipFileName) &
                      " / ファイル: " & files.Count & "件 / 合計 " &
                      FormatSize(total) & " (" & FormatRawBytes(total) & ")")
        sb.AppendLine()
        sb.AppendLine("| ファイル名 | サイズ |")
        sb.AppendLine("|---|---|")
        If files.Count = 0 Then
            sb.AppendLine("| (ファイルはありません) | - |")
        Else
            For Each e In files
                sb.AppendLine("| " & EscapeMarkdownCell(e.FullName) & " | " &
                              FormatSize(e.Length) & " (" & FormatRawBytes(e.Length) & ") |")
            Next
        End If
        sb.AppendLine("| **合計 (" & files.Count & "件)** | **" &
                      FormatSize(total) & " (" & FormatRawBytes(total) & ")** |")
        Return sb.ToString()
    End Function

    ' Markdown表のセル内で表が壊れたり、ファイル名中の記号が装飾として
    ' 解釈されたりしないよう、区切り文字と改行とインライン記法の記号を逃がす。
    Public Function EscapeMarkdownCell(value As String) As String
        Dim v = If(value, "")
        v = v.Replace(vbCr, " ").Replace(vbLf, " ")
        v = v.Replace("\", "\\")
        For Each ch In {"`", "*", "_", "[", "]", "|", "<", ">"}
            v = v.Replace(ch, "\" & ch)
        Next
        Return v
    End Function
End Module
