Imports System.IO
Imports System.Text

' クラッシュログ保存(個人フォルダ配下、失敗しても例外を投げない)。
Public Module Diagnostics

    Public Function SaveCrashLog(ex As Exception) As String
        Try
            Dim dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "BoothZipChecker", "logs")
            Directory.CreateDirectory(dir)
            Dim logPath = Path.Combine(dir,
                "crash-" & DateTime.Now.ToString("yyyyMMdd-HHmmss") & ".log")
            Dim sb As New StringBuilder()
            sb.AppendLine("BOOTH出品ZIP点検 (" & EditionGate.DisplayName & ") クラッシュログ")
            sb.AppendLine("日時: " & DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))
            sb.AppendLine(ex.ToString())
            File.WriteAllText(logPath, sb.ToString(), New UTF8Encoding(False))
            Return logPath
        Catch
            Return ""
        End Try
    End Function
End Module
