Imports System.IO
Imports System.Text

' フォルダ直下のZIPを順に読み取り専用で点検する。
Public Module BatchInspector
    Public Function InspectFolder(folder As String, Optional options As InspectionOptions = Nothing) As List(Of InspectionResult)
        Dim paths = Directory.GetFiles(folder).
            Where(Function(p) Path.GetExtension(p).Equals(".zip", StringComparison.OrdinalIgnoreCase)).
            OrderBy(Function(p) p, StringComparer.OrdinalIgnoreCase).ToArray()
        Dim results As New List(Of InspectionResult)
        For Each path In paths
            Try
                results.Add(ZipInspector.Inspect(path, options))
            Catch ex As Exception
                Dim result As New InspectionResult With {
                    .ZipPath = path, .ZipFileName = IO.Path.GetFileName(path), .FatalError = ex.Message}
                result.Add("読込", FindingSeverity.Error, result.ZipFileName,
                           "点検に失敗しました(" & ex.Message & ")。", "ファイルを確認してください。")
                results.Add(result)
            End Try
        Next
        Return results
    End Function

    Public Function ResultLabel(result As InspectionResult) As String
        Return If(result.FatalError <> "" OrElse result.ErrorCount > 0, "不合格", "合格")
    End Function

    Public Function BuildCsv(results As IEnumerable(Of InspectionResult)) As String
        Dim sb As New StringBuilder()
        sb.AppendLine("ファイル名,合否,エラー件数,警告件数,情報件数,ファイル数")
        For Each result In results
            sb.AppendLine(String.Join(",", {
                ReportWriter.Csv(result.ZipFileName), ResultLabel(result),
                result.ErrorCount.ToString(), result.WarningCount.ToString(),
                result.InfoCount.ToString(), result.FileCount.ToString()}))
        Next
        Return sb.ToString()
    End Function
End Module
