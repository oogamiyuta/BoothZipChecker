Imports System.IO
Imports System.IO.Compression
Imports System.Text

' --selftest: 架空データのZIPを作って点検結果が意図どおりか検証する。
' 合否件数を報告し、全合格で終了コード0。
Public Module SelfTestRunner

    Private _pass As Integer
    Private _fail As Integer
    Private ReadOnly _log As New StringBuilder()

    Public Function Run(outputDir As String) As Integer
        _pass = 0
        _fail = 0
        _log.Clear()
        Directory.CreateDirectory(outputDir)

        TestCleanZip(outputDir)
        TestMissingDocuments(outputDir)
        TestVersionMismatch(outputDir)
        TestFolderStructure(outputDir)
        TestContamination(outputDir)
        TestSecrets(outputDir)
        TestJapaneseNames(outputDir)
        TestBrokenZip(outputDir)
        TestReportsAndHelpers(outputDir)
        TestOptions(outputDir)

        Dim summary = "selftest (" & EditionGate.DisplayName & "): " &
                      _pass & "件合格 / " & _fail & "件不合格"
        _log.AppendLine(summary)
        Console.WriteLine(_log.ToString())
        File.WriteAllText(Path.Combine(outputDir, "selftest-report.txt"),
                          _log.ToString(), New UTF8Encoding(False))
        Return If(_fail = 0, 0, 1)
    End Function

    Private Sub Check(name As String, condition As Boolean, detail As String)
        If condition Then
            _pass += 1
            _log.AppendLine("[合格] " & name)
        Else
            _fail += 1
            _log.AppendLine("[不合格] " & name & " : " & detail)
        End If
    End Sub

    Private Function MakeZip(outputDir As String, fileName As String,
                             entries As Dictionary(Of String, String)) As String
        Dim zipPath = Path.Combine(outputDir, fileName)
        If File.Exists(zipPath) Then File.Delete(zipPath)
        Using fs As New FileStream(zipPath, FileMode.CreateNew)
            Using archive As New ZipArchive(fs, ZipArchiveMode.Create, False, Encoding.UTF8)
                For Each pair In entries
                    Dim entry = archive.CreateEntry(pair.Key)
                    If Not pair.Key.EndsWith("/") Then
                        Using writer As New StreamWriter(entry.Open(), New UTF8Encoding(False))
                            writer.Write(pair.Value)
                        End Using
                    End If
                Next
            End Using
        End Using
        Return zipPath
    End Function

    Private Function HasFinding(result As InspectionResult, category As String,
                                Optional severity As FindingSeverity? = Nothing) As Boolean
        Return result.Findings.Any(Function(f) f.Category = category AndAlso
                                   (Not severity.HasValue OrElse f.Severity = severity.Value))
    End Function

    Private Sub TestCleanZip(outputDir As String)
        Dim zip = MakeZip(outputDir, "SampleTool_v1.2.0.zip", New Dictionary(Of String, String) From {
            {"SampleTool_v1.2.0/README.txt", "サンプルツール v1.2.0" & vbLf & "使い方の説明です。"},
            {"SampleTool_v1.2.0/LICENSE.txt", "利用規約のサンプルです。"},
            {"SampleTool_v1.2.0/更新履歴.txt", "v1.2.0 機能追加"},
            {"SampleTool_v1.2.0/SampleTool.exe", "MZ-dummy-not-a-real-exe"}})
        Dim result = ZipInspector.Inspect(zip)
        Check("正常ZIPはエラー0件", result.ErrorCount = 0,
              "errors=" & result.ErrorCount)
        Check("正常ZIPは警告0件", result.WarningCount = 0,
              "warnings=" & result.WarningCount & " " &
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("正常ZIPのファイル数", result.FileCount = 4, "files=" & result.FileCount)
        Check("版数が1.2.0にそろう",
              result.Versions.Count > 0 AndAlso
              result.Versions.All(Function(v) v.Version = "1.2.0"),
              String.Join(";", result.Versions.Select(Function(v) v.Source & "=" & v.Version)))
    End Sub

    Private Sub TestMissingDocuments(outputDir As String)
        Dim zip = MakeZip(outputDir, "NoDocs.zip", New Dictionary(Of String, String) From {
            {"tool.exe", "MZ-dummy"}})
        Dim result = ZipInspector.Inspect(zip)
        Check("README欠落を警告",
              result.Findings.Any(Function(f) f.Message.Contains("README")),
              "findings=" & result.Findings.Count)
        Check("利用規約欠落を警告",
              result.Findings.Any(Function(f) f.Message.Contains("利用規約")),
              "findings=" & result.Findings.Count)
        Check("更新履歴欠落を情報",
              result.Findings.Any(Function(f) f.Message.Contains("更新履歴") AndAlso
                                              f.Severity = FindingSeverity.Info),
              "findings=" & result.Findings.Count)
    End Sub

    Private Sub TestVersionMismatch(outputDir As String)
        Dim zip = MakeZip(outputDir, "SampleTool_v1.0.0.zip", New Dictionary(Of String, String) From {
            {"SampleTool/README.txt", "サンプルツール v2.0.0"},
            {"SampleTool/LICENSE.txt", "規約"},
            {"SampleTool/更新履歴.txt", "履歴"},
            {"SampleTool/SampleTool_v1.0.0.exe", "MZ-dummy"}})
        Dim result = ZipInspector.Inspect(zip)
        Check("版数食い違いを警告", HasFinding(result, "版数", FindingSeverity.Warning),
              String.Join(";", result.Versions.Select(Function(v) v.Source & "=" & v.Version)))
    End Sub

    Private Sub TestFolderStructure(outputDir As String)
        Dim zip = MakeZip(outputDir, "Double.zip", New Dictionary(Of String, String) From {
            {"SampleTool/SampleTool/README.txt", "説明"},
            {"SampleTool/SampleTool/LICENSE.txt", "規約"},
            {"SampleTool/SampleTool/更新履歴.txt", "履歴"},
            {"SampleTool/SampleTool/空フォルダ/", ""}})
        Dim result = ZipInspector.Inspect(zip)
        Check("二重フォルダを警告",
              result.Findings.Any(Function(f) f.Message.Contains("二重")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("空フォルダを警告",
              result.Findings.Any(Function(f) f.Message.Contains("空フォルダ")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
    End Sub

    Private Sub TestContamination(outputDir As String)
        Dim zip = MakeZip(outputDir, "Dirty.zip", New Dictionary(Of String, String) From {
            {"SampleTool/README.txt", "説明"},
            {"SampleTool/LICENSE.txt", "規約"},
            {"SampleTool/更新履歴.txt", "履歴"},
            {"SampleTool/.git/config", "[core]"},
            {"SampleTool/obj/Debug/tool.dll", "dummy"},
            {"SampleTool/tool.pdb", "dummy"},
            {"SampleTool/tool.csproj.user", "<Project />"},
            {"SampleTool/.env", "SAMPLE=1"}})
        Dim result = ZipInspector.Inspect(zip)
        Check(".git混入を検出",
              result.Findings.Any(Function(f) f.Message.Contains(".git")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("obj混入を検出",
              result.Findings.Any(Function(f) f.Message.Contains("obj")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("PDB混入を検出",
              result.Findings.Any(Function(f) f.Message.Contains("PDB")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("個人設定ファイル混入を検出",
              result.Findings.Any(Function(f) f.Message.Contains("個人設定")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check(".env混入をエラー",
              result.Findings.Any(Function(f) f.Target.EndsWith(".env") AndAlso
                                              f.Severity = FindingSeverity.Error),
              String.Join(";", result.Findings.Select(Function(f) f.Target)))
    End Sub

    Private Sub TestSecrets(outputDir As String)
        ' 架空の値のみを使う(実在のWebhookやユーザー名ではない)。
        Dim fakeWebhook = "https://discord.com/api/webhooks/123456789012345678/" &
                          "FAKEfakeFAKEfakeFAKEfakeFAKEfakeFAKE"
        Dim zip = MakeZip(outputDir, "Secret.zip", New Dictionary(Of String, String) From {
            {"SampleTool/README.txt", "説明"},
            {"SampleTool/LICENSE.txt", "規約"},
            {"SampleTool/更新履歴.txt", "履歴"},
            {"SampleTool/settings.json",
             "{""webhook"": """ & fakeWebhook & """, ""path"": ""C:\\Users\\testuser01\\data""}"},
            {"SampleTool/example.txt", "api_key = your_api_key_here_example"}})
        Dim result = ZipInspector.Inspect(zip)
        Check("Webhookらしき文字列をエラー", HasFinding(result, "秘密情報", FindingSeverity.Error),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("ユーザー名入りパスを検出",
              result.Findings.Any(Function(f) f.Message.Contains("ユーザー名入り")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Dim report = ReportWriter.BuildTextReport(result)
        Check("レポートに生のWebhook値が残らない",
              Not report.Contains("FAKEfakeFAKEfake"), "raw value leaked")
        Check("レポートに生のユーザー名が残らない",
              Not report.Contains("testuser01"), "raw username leaked")
        Check("プレースホルダは誤検出しない",
              Not result.Findings.Any(Function(f) f.Target.EndsWith("example.txt")),
              String.Join(";", result.Findings.Select(Function(f) f.Target)))
    End Sub

    Private Sub TestJapaneseNames(outputDir As String)
        Dim zip = MakeZip(outputDir, "Japanese.zip", New Dictionary(Of String, String) From {
            {"サンプル/README.txt", "説明"},
            {"サンプル/LICENSE.txt", "規約"},
            {"サンプル/更新履歴.txt", "履歴"},
            {"サンプル/取扱説明書.txt", "本文"}})
        Dim result = ZipInspector.Inspect(zip)
        Check("UTF-8日本語名は文字化け警告なし",
              Not HasFinding(result, "文字化け"),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("UTF-8フラグを読める",
              result.Entries.Any(Function(e) e.HasUtf8NameFlag.HasValue AndAlso
                                             e.HasUtf8NameFlag.Value),
              "flags unread")
        Check("文字化け名の判定",
              ZipInspector.LooksMojibake("縺繧繝.txt") AndAlso
              Not ZipInspector.LooksMojibake("取扱説明書.txt"),
              "mojibake detection")
    End Sub

    Private Sub TestBrokenZip(outputDir As String)
        Dim brokenPath = Path.Combine(outputDir, "Broken.zip")
        File.WriteAllText(brokenPath, "これはZIPではありません", New UTF8Encoding(False))
        Dim result = ZipInspector.Inspect(brokenPath)
        Check("壊れたZIPをエラー", result.ErrorCount >= 1 AndAlso result.FatalError <> "",
              "errors=" & result.ErrorCount)
        Dim missing = ZipInspector.Inspect(Path.Combine(outputDir, "存在しない.zip"))
        Check("存在しないZIPをエラー", missing.ErrorCount >= 1,
              "errors=" & missing.ErrorCount)
    End Sub

    Private Sub TestReportsAndHelpers(outputDir As String)
        Dim zip = MakeZip(outputDir, "Report.zip", New Dictionary(Of String, String) From {
            {"tool.exe", "MZ-dummy"}})
        Dim result = ZipInspector.Inspect(zip)
        Dim text = ReportWriter.BuildTextReport(result)
        Check("テキストレポートに件数と直し方候補",
              text.Contains("エラー") AndAlso text.Contains("直し方候補"), "text report")
        Dim csv = ReportWriter.BuildCsvReport(result)
        Check("CSVレポートにヘッダーと行",
              csv.StartsWith("対象ZIP,") AndAlso csv.Split(vbLf).Length > 2, "csv report")
        Check("CSVエスケープ", ReportWriter.Csv("a,""b""") = """a,""""b""""""",
              ReportWriter.Csv("a,""b"""))
        Check("秘密マスク", ZipInspector.MaskSecret("abcdefghij").StartsWith("abcd***"),
              ZipInspector.MaskSecret("abcdefghij"))
        Check("版数正規化", ZipInspector.NormalizeVersion("v1.2.0.0") = "1.2.0" AndAlso
              ZipInspector.NormalizeVersion("1.2.3") = "1.2.3", "normalize")
        Check("ドキュメント名判定",
              ZipInspector.IsReadmeName("README.md") AndAlso
              ZipInspector.IsEulaName("利用規約.txt") AndAlso
              ZipInspector.IsChangelogName("CHANGELOG.md"), "doc names")
        Check("無料版ゲート",
              EditionGate.CanInspectSingleZip AndAlso Not EditionGate.CanBatchInspect AndAlso
              EditionGate.IsPro = False, "edition gate")
    End Sub

    Private Sub TestOptions(outputDir As String)
        Dim zip = MakeZip(outputDir, "Options_v3.0.0.zip", New Dictionary(Of String, String) From {
            {"SampleTool/README.txt", "説明 v3.0.0"},
            {"SampleTool/LICENSE.txt", "規約"},
            {"SampleTool/更新履歴.txt", "履歴"},
            {"SampleTool/tool.pdb", "dummy"}})
        Dim options As New InspectionOptions With {.ExpectedVersion = "v9.9.9"}
        options.RequiredFilePatterns.Add("必須データ.dat")
        options.IgnorePatterns.Add(".pdb")
        Dim result = ZipInspector.Inspect(zip, options)
        Check("必須ファイル欠落をエラー",
              HasFinding(result, "必須ファイル", FindingSeverity.Error),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("期待版数不一致を警告",
              result.Findings.Any(Function(f) f.Message.Contains("期待版数")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("除外パターンが効く",
              Not result.Findings.Any(Function(f) f.Message.Contains("PDB")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
    End Sub
End Module
