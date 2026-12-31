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
        TestBundledFiles(outputDir)
        TestSizeLimits(outputDir)
        TestContaminationSeverity(outputDir)
        TestWindowsPaths(outputDir)
        TestCustomRules(outputDir)
        TestZipCompare(outputDir)
        TestZipReadTest(outputDir)
        TestPersonalInfo(outputDir)
        TestJunkFiles(outputDir)
        TestTreePreview(outputDir)
        TestCsvTsvContentScan(outputDir)
        TestMultipleCardNumbers(outputDir)
        TestManualVersionConsistency(outputDir)
        TestContentsList()
        TestBatchCsv(outputDir)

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

    ' ---------- hub 381: ZIP名と説明書(txt/md)のバージョン照合 ----------
    Private Sub TestManualVersionConsistency(outputDir As String)
        ' 説明書(READMEでないtxt)にだけ違う版数があれば専用の警告を出す。
        Dim zip = MakeZip(outputDir, "GuideTool_v1.2.0.zip", New Dictionary(Of String, String) From {
            {"GuideTool_v1.2.0/README.txt", "説明"},
            {"GuideTool_v1.2.0/LICENSE.txt", "規約"},
            {"GuideTool_v1.2.0/更新履歴.txt", "履歴"},
            {"GuideTool_v1.2.0/説明書.txt", "このツールのバージョン: 1.3.0 です。使い方は本文を見てください。"}})
        Dim result = ZipInspector.Inspect(zip)
        Check("説明書照合: 説明書だけ違う版数を警告",
              result.Findings.Any(Function(f) f.Category = "版数" AndAlso
                                              f.Severity = FindingSeverity.Warning AndAlso
                                              f.Message.Contains("説明書のバージョン表記がZIP")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("説明書照合: 説明書の版数を抽出",
              result.Versions.Any(Function(v) v.Source.Contains("説明書.txt") AndAlso
                                              v.Version = "1.3.0"),
              String.Join(";", result.Versions.Select(Function(v) v.Source & "=" & v.Version)))
        Check("説明書判定: txt/mdの説明書名だけ対象",
              ZipInspector.IsManualDocumentName("説明書.txt") AndAlso
              ZipInspector.IsManualDocumentName("マニュアル.md") AndAlso
              ZipInspector.IsManualDocumentName("manual.txt") AndAlso
              Not ZipInspector.IsManualDocumentName("説明書.csv") AndAlso
              Not ZipInspector.IsManualDocumentName("data.txt"),
              "manual document names")

        ' 表記ゆれ(アンダースコア区切り / Ver. / 2桁表記)は食い違いにしない。
        Dim yure = MakeZip(outputDir, "YureTool_v1_2_0.zip", New Dictionary(Of String, String) From {
            {"YureTool_v1.2.0/README.txt", "説明"},
            {"YureTool_v1.2.0/LICENSE.txt", "規約"},
            {"YureTool_v1.2.0/更新履歴.txt", "履歴"},
            {"YureTool_v1.2.0/マニュアル.md", "# 使い方" & vbLf & "Ver.1.2" & vbLf & "バージョン: １．２．０"}})
        Dim yureResult = ZipInspector.Inspect(yure)
        Check("説明書照合: 表記ゆれは警告しない",
              Not yureResult.Findings.Any(Function(f) f.Category = "版数" AndAlso
                                                      f.Severity = FindingSeverity.Warning),
              String.Join(";", yureResult.Findings.Select(Function(f) f.Message)) & " / " &
              String.Join(";", yureResult.Versions.Select(Function(v) v.Source & "=" & v.Version)))
        Check("版数正規化: 表記ゆれ",
              ZipInspector.NormalizeVersion("Ver. 1.2") = "1.2.0" AndAlso
              ZipInspector.NormalizeVersion("1_2_3") = "1.2.3" AndAlso
              ZipInspector.NormalizeVersion("１．２．０") = "1.2.0" AndAlso
              ZipInspector.NormalizeVersion("バージョン: 2.0") = "2.0.0" AndAlso
              ZipInspector.NormalizeVersion("1.2.0版") = "1.2.0",
              "normalize variants")
        Check("ラベル付き抽出: ラベルなしは拾わない",
              ZipInspector.ExtractLabeledVersions("ただの数字 9.9.9 と日付 2026.12.30").Count = 0 AndAlso
              ZipInspector.ExtractLabeledVersions("Version: 3.4.5")(0) = "3.4.5" AndAlso
              ZipInspector.ExtractLabeledVersions("第2.0版")(0) = "2.0.0",
              "labeled extraction")

        ' 冒頭2000文字より後ろのラベル付き表記も本文全体から拾う。
        Dim longIntro = New String("あ"c, 2100)
        Dim late = MakeZip(outputDir, "LateTool_v1.0.0.zip", New Dictionary(Of String, String) From {
            {"LateTool_v1.0.0/README.txt", "説明"},
            {"LateTool_v1.0.0/LICENSE.txt", "規約"},
            {"LateTool_v1.0.0/更新履歴.txt", "履歴"},
            {"LateTool_v1.0.0/使い方.txt", longIntro & vbLf & "バージョン: 3.1.0"}})
        Dim lateResult = ZipInspector.Inspect(late)
        Check("説明書照合: 本文後半のラベル付き表記も照合",
              lateResult.Findings.Any(Function(f) f.Category = "版数" AndAlso
                                                  f.Message.Contains("説明書のバージョン表記がZIP")),
              String.Join(";", lateResult.Versions.Select(Function(v) v.Source & "=" & v.Version)))

        ' txt/md以外(csv)の版数表記は説明書照合の対象にしない。
        Dim csvZip = MakeZip(outputDir, "CsvTool_v1.0.0.zip", New Dictionary(Of String, String) From {
            {"CsvTool_v1.0.0/README.txt", "説明 v1.0.0"},
            {"CsvTool_v1.0.0/LICENSE.txt", "規約"},
            {"CsvTool_v1.0.0/更新履歴.txt", "履歴"},
            {"CsvTool_v1.0.0/data.csv", "name,version" & vbLf & "dummy,9.9.9"}})
        Dim csvResult = ZipInspector.Inspect(csvZip)
        Check("説明書照合: csvの版数は対象外",
              Not csvResult.Versions.Any(Function(v) v.Version = "9.9.9") AndAlso
              Not csvResult.Findings.Any(Function(f) f.Category = "版数" AndAlso
                                                     f.Severity = FindingSeverity.Warning),
              String.Join(";", csvResult.Versions.Select(Function(v) v.Source & "=" & v.Version)))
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

    Private Sub TestContaminationSeverity(outputDir As String)
        Dim zip = MakeZip(outputDir, "MacDirty.zip", New Dictionary(Of String, String) From {
            {"SampleTool/README.txt", "説明"},
            {"SampleTool/LICENSE.txt", "規約"},
            {"SampleTool/更新履歴.txt", "履歴"},
            {"__MACOSX/SampleTool/._README.txt", "dummy"},
            {"__MACOSX/SampleTool/._LICENSE.txt", "dummy"},
            {"SampleTool/.DS_Store", "dummy"},
            {"SampleTool/._data.bin", "dummy"},
            {"SampleTool/empty.dat", ""},
            {"SampleTool/old_version.zip", "dummy-not-a-zip"},
            {"SampleTool/memo.txt~", "dummy"},
            {"SampleTool/.git/objects/aa/bb", "dummy"},
            {"SampleTool/.git/objects/cc/dd", "dummy"}})
        Dim result = ZipInspector.Inspect(zip)
        Check("__MACOSX混入を警告",
              result.Findings.Any(Function(f) f.Message.Contains("__MACOSX") AndAlso
                                              f.Severity = FindingSeverity.Warning),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("__MACOSXはフォルダ単位で1件",
              result.Findings.Where(Function(f) f.Message.Contains("__MACOSX")).Count() = 1,
              "macosx findings=" &
              result.Findings.Where(Function(f) f.Message.Contains("__MACOSX")).Count())
        Check(".DS_Store混入を検出",
              result.Findings.Any(Function(f) f.Target.EndsWith(".DS_Store")),
              String.Join(";", result.Findings.Select(Function(f) f.Target)))
        Check("._リソースフォークを検出",
              result.Findings.Any(Function(f) f.Message.Contains("リソースフォーク")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("0バイトファイルを警告",
              result.Findings.Any(Function(f) f.Message.Contains("0バイト") AndAlso
                                              f.Severity = FindingSeverity.Warning),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("入れ子ZIPを情報",
              result.Findings.Any(Function(f) f.Message.Contains("入れ子") AndAlso
                                              f.Severity = FindingSeverity.Info),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("一時ファイルを検出",
              result.Findings.Any(Function(f) f.Message.Contains("一時ファイル")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check(".gitはフォルダ単位で1件",
              result.Findings.Where(Function(f) f.Message.Contains(".git フォルダ")).Count() = 1,
              "git findings=" &
              result.Findings.Where(Function(f) f.Message.Contains(".git フォルダ")).Count())
    End Sub

    Private Sub TestWindowsPaths(outputDir As String)
        Dim longSegment = New String("a"c, 100)
        Dim zip = MakeZip(outputDir, "BadPaths.zip", New Dictionary(Of String, String) From {
            {"SampleTool/README.txt", "説明"},
            {"SampleTool/LICENSE.txt", "規約"},
            {"SampleTool/更新履歴.txt", "履歴"},
            {"SampleTool/CON.txt", "dummy"},
            {"SampleTool/name. .txt", "dummy"},
            {"SampleTool/trailing.", "dummy"},
            {"SampleTool/Data.dat", "dummy"},
            {"SampleTool/data.DAT", "dummy"},
            {"SampleTool/same.txt", "dummy1"},
            {"SampleTool/bad<name>.txt", "dummy"},
            {"SampleTool/" & longSegment & "/" & longSegment & "/" & longSegment & ".txt", "dummy"}})
        ' 完全重複はDictionaryで作れないため別ZIPで確認する。
        Dim result = ZipInspector.Inspect(zip)
        Check("予約名CONをエラー",
              result.Findings.Any(Function(f) f.Message.Contains("予約名") AndAlso
                                              f.Severity = FindingSeverity.Error),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("末尾ピリオドを警告",
              result.Findings.Any(Function(f) f.Message.Contains("末尾に空白またはピリオド")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("大文字小文字だけ違う重複をエラー",
              result.Findings.Any(Function(f) f.Message.Contains("大文字小文字だけが違う") AndAlso
                                              f.Severity = FindingSeverity.Error),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("使用不可文字をエラー",
              result.Findings.Any(Function(f) f.Message.Contains("使えない文字")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("長すぎるパスを警告",
              result.Findings.Any(Function(f) f.Message.Contains("パスが長すぎます")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("予約名判定ヘルパー",
              ZipInspector.IsWindowsReservedName("nul") AndAlso
              ZipInspector.IsWindowsReservedName("COM1.txt") AndAlso
              Not ZipInspector.IsWindowsReservedName("console.txt"),
              "reserved names")

        Dim dupPath = Path.Combine(outputDir, "DupPaths.zip")
        If File.Exists(dupPath) Then File.Delete(dupPath)
        Using fs As New FileStream(dupPath, FileMode.CreateNew)
            Using archive As New ZipArchive(fs, ZipArchiveMode.Create, False, Encoding.UTF8)
                For Each entryName In {"SampleTool/README.txt", "SampleTool/README.txt",
                                       "../outside.txt", "SampleTool\win.txt"}
                    Dim entry = archive.CreateEntry(entryName)
                    Using writer As New StreamWriter(entry.Open(), New UTF8Encoding(False))
                        writer.Write("dummy")
                    End Using
                Next
            End Using
        End Using
        Dim dup = ZipInspector.Inspect(dupPath)
        Check("完全重複パスを警告",
              dup.Findings.Any(Function(f) f.Message.Contains("同じパスが複数回")),
              String.Join(";", dup.Findings.Select(Function(f) f.Message)))
        Check("..を含むパスをエラー",
              dup.Findings.Any(Function(f) f.Message.Contains("フォルダの外") AndAlso
                                           f.Severity = FindingSeverity.Error),
              String.Join(";", dup.Findings.Select(Function(f) f.Message)))
        Check("バックスラッシュ区切りを警告",
              dup.Findings.Any(Function(f) f.Message.Contains("区切りに")),
              String.Join(";", dup.Findings.Select(Function(f) f.Message)))
    End Sub

    Private Sub TestCustomRules(outputDir As String)
        Dim zip = MakeZip(outputDir, "CustomRules.zip", New Dictionary(Of String, String) From {
            {"SampleTool/README.txt", "説明"},
            {"SampleTool/LICENSE.txt", "規約"},
            {"SampleTool/更新履歴.txt", "履歴"},
            {"SampleTool/workメモ.txt", "dummy"},
            {"SampleTool/image.psd", "dummy"},
            {"SampleTool/image.png", "dummy"}})
        Dim options As New InspectionOptions()
        options.ForbiddenPatterns.Add("*メモ*")
        options.AllowedExtensions.AddRange({".txt", "png"})
        Dim result = ZipInspector.Inspect(zip, options)
        Check("カスタム禁止パターンを検出",
              result.Findings.Any(Function(f) f.Category = "カスタムルール" AndAlso
                                              f.Message.Contains("禁止パターン")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("許容外拡張子を検出",
              result.Findings.Any(Function(f) f.Message.Contains("許容拡張子") AndAlso
                                              f.Target.EndsWith(".psd")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("許容拡張子は誤検出しない",
              Not result.Findings.Any(Function(f) f.Message.Contains("許容拡張子") AndAlso
                                                  f.Target.EndsWith(".png")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("ワイルドカード照合",
              ZipInspector.GlobMatch("*.pdb", "a/b.pdb") AndAlso
              ZipInspector.GlobMatch("data?.csv", "data1.csv") AndAlso
              Not ZipInspector.GlobMatch("*.pdb", "a/b.dll"),
              "glob match")
    End Sub
    ' Hub354: 必須同梱ファイルの有無と空ファイルの点検。
    Private Sub TestBundledFiles(outputDir As String)
        Dim zip = MakeZip(outputDir, "Bundled.zip", New Dictionary(Of String, String) From {
            {"SampleTool/tool.exe", "MZ-dummy"},
            {"SampleTool/empty.dat", ""}})
        Dim result = ZipInspector.Inspect(zip)
        Check("必須同梱: README欠落を警告",
              result.Findings.Any(Function(f) f.Category = "必須同梱" AndAlso
                                              f.Severity = FindingSeverity.Warning AndAlso
                                              f.Message.Contains("README")),
              String.Join(";", result.Findings.Select(Function(f) f.Category & ":" & f.Message)))
        Check("必須同梱: 利用規約/ライセンス欠落を警告",
              result.Findings.Any(Function(f) f.Category = "必須同梱" AndAlso
                                              f.Message.Contains("利用規約/ライセンス")),
              String.Join(";", result.Findings.Select(Function(f) f.Category & ":" & f.Message)))
        Check("空ファイル: 0バイトを警告",
              result.Findings.Any(Function(f) f.Category = "空ファイル" AndAlso
                                              f.Severity = FindingSeverity.Warning AndAlso
                                              f.Target.EndsWith("empty.dat")),
              String.Join(";", result.Findings.Select(Function(f) f.Category & ":" & f.Target)))

        Dim clean = MakeZip(outputDir, "BundledClean.zip", New Dictionary(Of String, String) From {
            {"SampleTool/README.txt", "説明"},
            {"SampleTool/利用規約.txt", "規約"},
            {"SampleTool/tool.exe", "MZ-dummy"}})
        Dim cleanResult = ZipInspector.Inspect(clean)
        Check("必須同梱: 揃っていれば警告なし",
              Not HasFinding(cleanResult, "必須同梱"),
              String.Join(";", cleanResult.Findings.Select(Function(f) f.Category & ":" & f.Message)))
        Check("空ファイル: なければ警告なし",
              Not HasFinding(cleanResult, "空ファイル"),
              String.Join(";", cleanResult.Findings.Select(Function(f) f.Category & ":" & f.Target)))

        ' パターンを差し替えると、その種類だけが必須になる。
        Dim customOptions As New InspectionOptions()
        customOptions.BundledRequiredPatterns.Clear()
        customOptions.BundledRequiredPatterns.Add("独自マニュアル:マニュアル")
        Dim custom = ZipInspector.Inspect(clean, customOptions)
        Check("必須同梱: 編集したパターンの欠落を警告",
              custom.Findings.Any(Function(f) f.Category = "必須同梱" AndAlso
                                              f.Message.Contains("独自マニュアル")),
              String.Join(";", custom.Findings.Select(Function(f) f.Category & ":" & f.Message)))
        Dim withManual = MakeZip(outputDir, "BundledManual.zip", New Dictionary(Of String, String) From {
            {"SampleTool/マニュアル.pdf", "dummy"},
            {"SampleTool/tool.exe", "MZ-dummy"}})
        Dim manualResult = ZipInspector.Inspect(withManual, customOptions)
        Check("必須同梱: 編集したパターンがあれば警告なし",
              Not HasFinding(manualResult, "必須同梱"),
              String.Join(";", manualResult.Findings.Select(Function(f) f.Category & ":" & f.Message)))
        Check("必須同梱: 既定パターンの内容",
              InspectionOptions.DefaultBundledRequiredPatterns.Length = 2 AndAlso
              InspectionOptions.DefaultBundledRequiredPatterns(0).StartsWith("README:") AndAlso
              InspectionOptions.DefaultBundledRequiredPatterns(1).Contains("利用規約"),
              "defaults changed")
    End Sub

    ' Hub347: 容量上限(総容量・個別ファイル)の照合。
    Private Sub TestSizeLimits(outputDir As String)
        ' 個別上限だけ小さくする: tool.exe(10文字=10バイト相当)が対象。
        Dim zip = MakeZip(outputDir, "SizeLimits.zip", New Dictionary(Of String, String) From {
            {"SampleTool/README.txt", "説明"},
            {"SampleTool/LICENSE.txt", "規約"},
            {"SampleTool/更新履歴.txt", "履歴"},
            {"SampleTool/tool.exe", "MZ-dummy-longer-content"}})
        Dim perFile As New InspectionOptions With {.MaxFileBytes = 10, .MaxTotalBytes = 0}
        Dim r1 = ZipInspector.Inspect(zip, perFile)
        Check("容量: 個別上限超過を警告",
              r1.Findings.Any(Function(f) f.Category = "容量" AndAlso
                                          f.Severity = FindingSeverity.Warning AndAlso
                                          f.Target.EndsWith("tool.exe")),
              String.Join(";", r1.Findings.Select(Function(f) f.Category & ":" & f.Message)))
        Check("容量: 総容量の照合OFFでは総容量警告なし",
              Not r1.Findings.Any(Function(f) f.Category = "容量" AndAlso
                                             f.Target = "(ZIP全体)"),
              String.Join(";", r1.Findings.Select(Function(f) f.Category & ":" & f.Target)))
        ' 総容量だけ小さくする: 個別警告は出ず、総容量警告だけ出る。
        Dim totalOnly As New InspectionOptions With {.MaxFileBytes = 0, .MaxTotalBytes = 10}
        Dim r2 = ZipInspector.Inspect(zip, totalOnly)
        Check("容量: 総容量超過を警告",
              r2.Findings.Any(Function(f) f.Category = "容量" AndAlso
                                          f.Severity = FindingSeverity.Warning AndAlso
                                          f.Target = "(ZIP全体)"),
              String.Join(";", r2.Findings.Select(Function(f) f.Category & ":" & f.Message)))
        Check("容量: 個別の照合OFFでは個別警告なし",
              Not r2.Findings.Any(Function(f) f.Category = "容量" AndAlso
                                             f.Target.EndsWith("tool.exe")),
              String.Join(";", r2.Findings.Select(Function(f) f.Category & ":" & f.Target)))
        ' 既定の上限では通常サイズのZIPに容量警告は出ない。
        Dim r3 = ZipInspector.Inspect(zip)
        Check("容量: 既定上限では警告なし",
              Not HasFinding(r3, "容量"),
              String.Join(";", r3.Findings.Select(Function(f) f.Category & ":" & f.Message)))
        Check("容量: 既定上限の値",
              InspectionOptions.DefaultMaxTotalBytes = 500L * 1024 * 1024 AndAlso
              InspectionOptions.DefaultMaxFileBytes = 200L * 1024 * 1024,
              "defaults changed")
    End Sub

    Private Sub TestZipCompare(outputDir As String)
        ' 旧版(左)と新版(右)。最上位フォルダ名だけが版数で違う。
        Dim leftZip = MakeZip(outputDir, "CompareOld_v1.0.0.zip", New Dictionary(Of String, String) From {
            {"SampleTool_v1.0.0/README.txt", "説明"},
            {"SampleTool_v1.0.0/tool.exe", "MZ-old"},
            {"SampleTool_v1.0.0/only_old.txt", "旧版だけ"},
            {"SampleTool_v1.0.0/data/config.txt", "mode=aaaa"},
            {"SampleTool_v1.0.0/sub/keep.dat", "keep"}})
        Dim rightZip = MakeZip(outputDir, "CompareNew_v1.2.0.zip", New Dictionary(Of String, String) From {
            {"SampleTool_v1.2.0/README.txt", "説明"},
            {"SampleTool_v1.2.0/tool.exe", "MZ-new-version-longer"},
            {"SampleTool_v1.2.0/only_new.txt", "新版だけ"},
            {"SampleTool_v1.2.0/data/config.txt", "mode=bbbb"},
            {"SampleTool_v1.2.0/sub/keep.dat", "keep"}})

        ' 展開していないことの確認用に、比較前後のファイル一覧と
        ' ZIP自体のサイズ・更新日時を控える。
        Dim filesBefore = Directory.GetFiles(outputDir).
            Select(Function(f) Path.GetFileName(f)).OrderBy(Function(f) f).ToList()
        Dim dirsBefore = Directory.GetDirectories(outputDir).
            Select(Function(d) Path.GetFileName(d)).OrderBy(Function(d) d).ToList()
        Dim leftInfoBefore = New FileInfo(leftZip)
        Dim leftLengthBefore = leftInfoBefore.Length
        Dim leftWriteBefore = leftInfoBefore.LastWriteTimeUtc

        Dim result = ZipComparer.Compare(leftZip, rightZip,
                                         New CompareOptions With {.StripTopFolder = True})
        Check("版違い: 接頭辞除去で最上位フォルダ名を記録",
              result.LeftStrippedPrefix = "SampleTool_v1.0.0" AndAlso
              result.RightStrippedPrefix = "SampleTool_v1.2.0",
              result.LeftStrippedPrefix & " / " & result.RightStrippedPrefix)
        Check("版違い: 左だけにあるファイルを検出",
              result.OnlyInLeftCount = 1 AndAlso
              result.Diffs.Any(Function(d) d.Kind = CompareDiffKind.OnlyInLeft AndAlso
                                           d.RelativePath = "only_old.txt"),
              String.Join(";", result.Diffs.Select(Function(d) d.KindLabel & ":" & d.RelativePath)))
        Check("版違い: 右だけにあるファイルを検出",
              result.OnlyInRightCount = 1 AndAlso
              result.Diffs.Any(Function(d) d.Kind = CompareDiffKind.OnlyInRight AndAlso
                                           d.RelativePath = "only_new.txt"),
              String.Join(";", result.Diffs.Select(Function(d) d.KindLabel & ":" & d.RelativePath)))
        Check("版違い: サイズ変更と差分バイト数を検出",
              result.SizeChangedCount = 1 AndAlso
              result.Diffs.Any(Function(d) d.Kind = CompareDiffKind.SizeChanged AndAlso
                                           d.RelativePath = "tool.exe" AndAlso
                                           d.SizeDelta.HasValue AndAlso d.SizeDelta.Value > 0),
              String.Join(";", result.Diffs.Select(Function(d) d.KindLabel & ":" & d.RelativePath)))
        Check("版違い: サイズ同じ・内容変更(CRC)を検出",
              result.ContentChangedSameSizeCount = 1 AndAlso
              result.Diffs.Any(Function(d) d.Kind = CompareDiffKind.ContentChangedSameSize AndAlso
                                           d.RelativePath = "data/config.txt" AndAlso
                                           d.SizeDelta.GetValueOrDefault() = 0),
              String.Join(";", result.Diffs.Select(Function(d) d.KindLabel & ":" & d.RelativePath)))
        Check("版違い: 同じファイルは差分に入れない",
              result.SameCount = 2 AndAlso
              Not result.Diffs.Any(Function(d) d.RelativePath = "README.txt" OrElse
                                               d.RelativePath = "sub/keep.dat"),
              "same=" & result.SameCount)

        ' 接頭辞除去OFFでは最上位フォルダ名の違いで全件が片方だけになる。
        Dim noStrip = ZipComparer.Compare(leftZip, rightZip,
                                          New CompareOptions With {.StripTopFolder = False})
        Check("版違い: 接頭辞除去OFFではパスそのままで比較",
              noStrip.LeftStrippedPrefix = "" AndAlso noStrip.RightStrippedPrefix = "" AndAlso
              noStrip.OnlyInLeftCount = 5 AndAlso noStrip.OnlyInRightCount = 5 AndAlso
              noStrip.SizeChangedCount = 0 AndAlso noStrip.SameCount = 0,
              "leftOnly=" & noStrip.OnlyInLeftCount & " rightOnly=" & noStrip.OnlyInRightCount)

        ' 同じZIP同士は差分なし。
        Dim selfCompare = ZipComparer.Compare(leftZip, leftZip)
        Check("版違い: 同じZIP同士は差分0件",
              selfCompare.Diffs.Count = 0 AndAlso selfCompare.SameCount = 5,
              "diffs=" & selfCompare.Diffs.Count & " same=" & selfCompare.SameCount)

        ' ルート直下のファイルは接頭辞除去の対象にならない。
        Dim rootLeft = MakeZip(outputDir, "CompareRootLeft.zip", New Dictionary(Of String, String) From {
            {"README.txt", "説明"},
            {"tool.exe", "MZ-old"}})
        Dim rootRight = MakeZip(outputDir, "CompareRootRight.zip", New Dictionary(Of String, String) From {
            {"readme.txt", "説明"},
            {"tool.exe", "MZ-new-longer"},
            {"added.txt", "追加"}})
        Dim rootResult = ZipComparer.Compare(rootLeft, rootRight)
        Check("版違い: ルート直下は除去せず大文字小文字を区別しない",
              rootResult.LeftStrippedPrefix = "" AndAlso rootResult.RightStrippedPrefix = "" AndAlso
              rootResult.SameCount = 1 AndAlso rootResult.SizeChangedCount = 1 AndAlso
              rootResult.OnlyInRightCount = 1,
              "same=" & rootResult.SameCount & " size=" & rootResult.SizeChangedCount &
              " rightOnly=" & rootResult.OnlyInRightCount)

        ' 壊れたZIP・存在しないZIPはFatalErrorで返し、差分は作らない。
        Dim brokenCompare = ZipComparer.Compare(leftZip, Path.Combine(outputDir, "Broken.zip"))
        Check("版違い: 壊れたZIPはエラー",
              brokenCompare.FatalError <> "" AndAlso brokenCompare.Diffs.Count = 0,
              brokenCompare.FatalError)
        Check("版違い: 失敗時のCSVにもエラーが残る",
              ReportWriter.BuildCompareCsvReport(brokenCompare).Contains("エラー") AndAlso
              ReportWriter.BuildCompareCsvReport(brokenCompare).Contains(brokenCompare.FatalError),
              ReportWriter.BuildCompareCsvReport(brokenCompare))
        Dim missingCompare = ZipComparer.Compare(Path.Combine(outputDir, "存在しない.zip"), rightZip)
        Check("版違い: 存在しないZIPはエラー",
              missingCompare.FatalError <> "" AndAlso missingCompare.Diffs.Count = 0,
              missingCompare.FatalError)

        ' レポートに差分と判定方法が入る。
        Dim compareText = ReportWriter.BuildCompareTextReport(result)
        Check("版違い: テキストレポートに差分一覧",
              compareText.Contains("only_old.txt") AndAlso compareText.Contains("only_new.txt") AndAlso
              compareText.Contains("サイズ変更") AndAlso compareText.Contains("展開せず"),
              "compare text report")
        Dim compareCsv = ReportWriter.BuildCompareCsvReport(result)
        Check("版違い: CSVレポートにヘッダーと行",
              compareCsv.StartsWith("左ZIP,右ZIP,") AndAlso
              compareCsv.Contains("only_old.txt") AndAlso compareCsv.Contains("tool.exe"),
              "compare csv report")
        Check("版違い: 無料版ゲートで使える", EditionGate.CanCompareTwoZips, "edition gate")

        ' 比較でZIPを展開していないこと: 出力フォルダに新しい
        ' ファイル/フォルダが増えず、ZIP自体も変わっていない。
        Dim filesAfter = Directory.GetFiles(outputDir).
            Select(Function(f) Path.GetFileName(f)).OrderBy(Function(f) f).ToList()
        Dim dirsAfter = Directory.GetDirectories(outputDir).
            Select(Function(d) Path.GetFileName(d)).OrderBy(Function(d) d).ToList()
        Dim expectedFiles = filesBefore.
            Union({"CompareRootLeft.zip", "CompareRootRight.zip"}).
            OrderBy(Function(f) f).ToList()
        Dim leftInfoAfter = New FileInfo(leftZip)
        Check("版違い: ZIPを展開せず読み取り専用",
              filesAfter.SequenceEqual(expectedFiles) AndAlso
              dirsAfter.SequenceEqual(dirsBefore) AndAlso
              leftInfoAfter.Length = leftLengthBefore AndAlso
              leftInfoAfter.LastWriteTimeUtc = leftWriteBefore,
              "files=" & String.Join(",", filesAfter) &
              " dirs=" & String.Join(",", dirsAfter))
    End Sub
    ' ---------- 展開テスト(読み取りテスト) ----------

    ' 無圧縮(Stored)で作る。データがそのまま格納されるため、
    ' バイト列を直接書き換えてCRC不一致を再現できる。
    Private Function MakeStoredZip(outputDir As String, fileName As String,
                                   entries As Dictionary(Of String, Byte())) As String
        Dim zipPath = Path.Combine(outputDir, fileName)
        If File.Exists(zipPath) Then File.Delete(zipPath)
        Using fs As New FileStream(zipPath, FileMode.CreateNew)
            Using archive As New ZipArchive(fs, ZipArchiveMode.Create, False, Encoding.UTF8)
                For Each pair In entries
                    Dim entry = archive.CreateEntry(pair.Key, CompressionLevel.NoCompression)
                    If Not pair.Key.EndsWith("/") Then
                        Using stream = entry.Open()
                            stream.Write(pair.Value, 0, pair.Value.Length)
                        End Using
                    End If
                Next
            End Using
        End Using
        Return zipPath
    End Function

    Private Function RepeatBytes(text As String, count As Integer) As Byte()
        Dim one = Encoding.ASCII.GetBytes(text)
        Dim bytes(count * one.Length - 1) As Byte
        For i = 0 To count - 1
            Array.Copy(one, 0, bytes, i * one.Length, one.Length)
        Next
        Return bytes
    End Function

    Private Function IndexOfBytes(haystack As Byte(), needle As Byte()) As Integer
        For i = 0 To haystack.Length - needle.Length
            Dim matched = True
            For j = 0 To needle.Length - 1
                If haystack(i + j) <> needle(j) Then
                    matched = False
                    Exit For
                End If
            Next
            If matched Then Return i
        Next
        Return -1
    End Function

    Private Sub TestZipReadTest(outputDir As String)
        ' CRC32の既知値("123456789" のCRC32は CBF43926)。
        Check("展開テスト: CRC32既知値",
              ZipReadTester.ComputeCrc32(Encoding.ASCII.GetBytes("123456789")) = &HCBF43926UI,
              "crc32 vector")

        ' 正常ZIPは全件合格。
        Dim goodZip = MakeZip(outputDir, "ReadTestGood.zip", New Dictionary(Of String, String) From {
            {"SampleTool/README.txt", "説明"},
            {"SampleTool/data.bin", "0123456789abcdef"}})
        Dim good = ZipReadTester.Test(goodZip)
        Check("展開テスト: 正常ZIPは全件合格",
              good.FatalError = "" AndAlso good.TotalCount = 2 AndAlso
              good.PassedCount = 2 AndAlso good.FailedCount = 0 AndAlso good.AllPassed,
              "total=" & good.TotalCount & " passed=" & good.PassedCount &
              " fatal=" & good.FatalError)
        Check("展開テスト: 正常ZIPは点検でも合格情報",
              ZipInspector.Inspect(goodZip).Findings.Any(
                  Function(f) f.Category = "展開テスト" AndAlso
                              f.Severity = FindingSeverity.Info),
              "no info finding")

        ' データ本体を1バイト壊したZIPは、そのファイルだけ名指しで失敗。
        Dim uniqueMarker = "READTEST-UNIQUE-CONTENT-0123456789"
        Dim storedZip = MakeStoredZip(outputDir, "ReadTestStored.zip",
            New Dictionary(Of String, Byte()) From {
                {"SampleTool/good.txt", RepeatBytes("GOOD-DATA-", 20)},
                {"SampleTool/broken.bin", RepeatBytes(uniqueMarker, 10)}})
        Dim zipBytes = File.ReadAllBytes(storedZip)
        Dim pos = IndexOfBytes(zipBytes, Encoding.ASCII.GetBytes(uniqueMarker))
        Check("展開テスト: 破損位置を特定できる", pos >= 0, "marker not found")
        If pos >= 0 Then
            zipBytes(pos + 5) = CByte(zipBytes(pos + 5) Xor &HFF)
            File.WriteAllBytes(storedZip, zipBytes)
        End If
        Dim storedInfoBefore = New FileInfo(storedZip)
        Dim storedLengthBefore = storedInfoBefore.Length
        Dim storedWriteBefore = storedInfoBefore.LastWriteTimeUtc
        Dim broken = ZipReadTester.Test(storedZip)
        Check("展開テスト: CRC不一致を失敗として検出",
              broken.FatalError = "" AndAlso broken.TotalCount = 2 AndAlso
              broken.FailedCount = 1 AndAlso Not broken.AllPassed,
              "total=" & broken.TotalCount & " failed=" & broken.FailedCount &
              " fatal=" & broken.FatalError)
        Check("展開テスト: 破損ファイルを名指ししCRC理由を出す",
              broken.Entries.Any(Function(e) e.FullName = "SampleTool/broken.bin" AndAlso
                                             Not e.Success AndAlso
                                             e.ErrorMessage.Contains("CRC32")) AndAlso
              broken.Entries.Any(Function(e) e.FullName = "SampleTool/good.txt" AndAlso
                                             e.Success),
              String.Join(";", broken.Entries.Select(
                  Function(e) e.FullName & "=" & e.Success & ":" & e.ErrorMessage)))
        Dim inspected = ZipInspector.Inspect(storedZip)
        Check("展開テスト: 点検結果に破損ファイルのエラー",
              inspected.Findings.Any(Function(f) f.Category = "展開テスト" AndAlso
                                                 f.Severity = FindingSeverity.Error AndAlso
                                                 f.Target = "SampleTool/broken.bin"),
              String.Join(";", inspected.Findings.Select(Function(f) f.Category & ":" & f.Target)))
        Check("展開テスト: レポートに実施結果が入る",
              ReportWriter.BuildTextReport(inspected).Contains("展開テスト(読み取りテスト)"),
              "report missing read test")
        Dim storedInfoAfter = New FileInfo(storedZip)
        Check("展開テスト: 対象ZIPへ書き込まない",
              storedInfoAfter.Length = storedLengthBefore AndAlso
              storedInfoAfter.LastWriteTimeUtc = storedWriteBefore,
              "zip modified")

        ' 空ZIPとフォルダだけのZIPは対象0件で致命的エラーにしない。
        Dim emptyPath = Path.Combine(outputDir, "ReadTestEmpty.zip")
        If File.Exists(emptyPath) Then File.Delete(emptyPath)
        Using fs As New FileStream(emptyPath, FileMode.CreateNew)
            Using archive As New ZipArchive(fs, ZipArchiveMode.Create)
            End Using
        End Using
        Dim emptyResult = ZipReadTester.Test(emptyPath)
        Check("展開テスト: 空ZIPは対象0件",
              emptyResult.FatalError = "" AndAlso emptyResult.TotalCount = 0 AndAlso
              emptyResult.FailedCount = 0,
              "fatal=" & emptyResult.FatalError & " total=" & emptyResult.TotalCount)
        Dim folderOnly = MakeZip(outputDir, "ReadTestFolders.zip",
                                 New Dictionary(Of String, String) From {{"folder/", ""}})
        Dim folderResult = ZipReadTester.Test(folderOnly)
        Check("展開テスト: フォルダのみは対象0件",
              folderResult.FatalError = "" AndAlso folderResult.TotalCount = 0,
              "fatal=" & folderResult.FatalError & " total=" & folderResult.TotalCount)

        ' 末尾を切り落としたZIPはZIP自体の破損としてFatalErrorにする。
        Dim truncatedPath = Path.Combine(outputDir, "ReadTestTruncated.zip")
        Dim goodBytes = File.ReadAllBytes(goodZip)
        Dim truncated(goodBytes.Length - 31) As Byte
        Array.Copy(goodBytes, truncated, truncated.Length)
        File.WriteAllBytes(truncatedPath, truncated)
        Dim truncatedResult = ZipReadTester.Test(truncatedPath)
        Check("展開テスト: 切り落としたZIPはエラー",
              truncatedResult.FatalError <> "",
              "no fatal error")
        Dim missingResult = ZipReadTester.Test(Path.Combine(outputDir, "存在しない-readtest.zip"))
        Check("展開テスト: 存在しないZIPはエラー",
              missingResult.FatalError <> "" AndAlso Not missingResult.AllPassed,
              "no fatal error")
    End Sub

Private Sub TestPersonalInfo(outputDir As String)
        ' 架空の連絡先のみを使う(テスト用カード番号 4242... はLuhn合格の周知のテスト番号)。
        Dim zip = MakeZip(outputDir, "Personal.zip", New Dictionary(Of String, String) From {
            {"SampleTool/README.txt", "説明"},
            {"SampleTool/LICENSE.txt", "規約"},
            {"SampleTool/更新履歴.txt", "履歴"},
            {"SampleTool/顧客名簿.csv", "name,note" & vbLf & "dummy,dummy"},
            {"SampleTool/contact.txt",
             "連絡先 taro.yamada@sample-company.co.jp 電話 090-1234-5678 〒100-0001" & vbLf &
             "card 4242424242424242" & vbLf & "マイナンバー 123456789012"},
            {"SampleTool/public.txt", "連絡先は info@example.com です"}})
        Dim result = ZipInspector.Inspect(zip)
        Check("個人情報: 名簿ファイル名を警告",
              result.Findings.Any(Function(f) f.Category = "個人情報" AndAlso
                                              f.Target.EndsWith("顧客名簿.csv")),
              String.Join(";", result.Findings.Select(Function(f) f.Category & ":" & f.Target)))
        Check("個人情報: メールアドレスを検出",
              result.Findings.Any(Function(f) f.Category = "個人情報" AndAlso
                                              f.Message.Contains("メールアドレス")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("個人情報: 電話番号を検出",
              result.Findings.Any(Function(f) f.Category = "個人情報" AndAlso
                                              f.Message.Contains("電話番号らしき")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("個人情報: 郵便番号を検出",
              result.Findings.Any(Function(f) f.Category = "個人情報" AndAlso
                                              f.Message.Contains("郵便番号")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("個人情報: カード番号(Luhn合格)をエラー",
              result.Findings.Any(Function(f) f.Category = "個人情報" AndAlso
                                              f.Message.Contains("クレジットカード") AndAlso
                                              f.Severity = FindingSeverity.Error),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("個人情報: マイナンバー文脈をエラー",
              result.Findings.Any(Function(f) f.Category = "個人情報" AndAlso
                                              f.Message.Contains("マイナンバー")),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
        Check("個人情報: example.comは誤検出しない",
              Not result.Findings.Any(Function(f) f.Category = "個人情報" AndAlso
                                                  f.Target.EndsWith("public.txt")),
              String.Join(";", result.Findings.Select(Function(f) f.Target)))
        Dim report = ReportWriter.BuildTextReport(result)
        Check("個人情報: レポートに生の値が残らない",
              Not report.Contains("taro.yamada@sample-company.co.jp") AndAlso
              Not report.Contains("090-1234-5678") AndAlso
              Not report.Contains("4242424242424242") AndAlso
              Not report.Contains("123456789012"),
              "raw personal value leaked")
        Check("個人情報: Luhn判定",
              ZipInspector.LuhnValid("4242424242424242") AndAlso
              Not ZipInspector.LuhnValid("4242424242424241") AndAlso
              Not ZipInspector.LuhnValid("123"),
              "luhn")
    End Sub

    Private Sub TestCsvTsvContentScan(outputDir As String)
        ' Codex指摘: CSV/TSVも個人情報の内容スキャン対象にする。
        ' 架空の連絡先とテスト用カード番号のみを使う。
        Dim zip = MakeZip(outputDir, "CsvTsv.zip", New Dictionary(Of String, String) From {
            {"SampleTool/README.txt", "説明"},
            {"SampleTool/LICENSE.txt", "規約"},
            {"SampleTool/更新履歴.txt", "履歴"},
            {"SampleTool/data.csv",
             "name,mail,tel,card" & vbLf &
             "dummy,taro.yamada@sample-company.co.jp,090-1234-5678,4242424242424242"},
            {"SampleTool/data.tsv",
             "mail" & vbTab & "card" & vbLf &
             "hanako.sato@sample-company.co.jp" & vbTab & "378282246310005"}})
        Dim result = ZipInspector.Inspect(zip)
        Check("CSV/TSV: CSV内のメールを検出",
              result.Findings.Any(Function(f) f.Category = "個人情報" AndAlso
                                              f.Target.EndsWith("data.csv") AndAlso
                                              f.Message.Contains("メールアドレス")),
              String.Join(";", result.Findings.Select(Function(f) f.Category & ":" & f.Target & ":" & f.Message)))
        Check("CSV/TSV: CSV内の電話を検出",
              result.Findings.Any(Function(f) f.Category = "個人情報" AndAlso
                                              f.Target.EndsWith("data.csv") AndAlso
                                              f.Message.Contains("電話番号らしき")),
              String.Join(";", result.Findings.Select(Function(f) f.Category & ":" & f.Target & ":" & f.Message)))
        Check("CSV/TSV: CSV内のカード番号をエラー",
              result.Findings.Any(Function(f) f.Category = "個人情報" AndAlso
                                              f.Target.EndsWith("data.csv") AndAlso
                                              f.Message.Contains("クレジットカード") AndAlso
                                              f.Severity = FindingSeverity.Error),
              String.Join(";", result.Findings.Select(Function(f) f.Category & ":" & f.Target & ":" & f.Message)))
        Check("CSV/TSV: TSV内のメールを検出",
              result.Findings.Any(Function(f) f.Category = "個人情報" AndAlso
                                              f.Target.EndsWith("data.tsv") AndAlso
                                              f.Message.Contains("メールアドレス")),
              String.Join(";", result.Findings.Select(Function(f) f.Category & ":" & f.Target & ":" & f.Message)))
        Check("CSV/TSV: TSV内のカード番号をエラー",
              result.Findings.Any(Function(f) f.Category = "個人情報" AndAlso
                                              f.Target.EndsWith("data.tsv") AndAlso
                                              f.Message.Contains("クレジットカード") AndAlso
                                              f.Severity = FindingSeverity.Error),
              String.Join(";", result.Findings.Select(Function(f) f.Category & ":" & f.Target & ":" & f.Message)))
        Dim report = ReportWriter.BuildTextReport(result)
        Check("CSV/TSV: レポートに生の値が残らない",
              Not report.Contains("taro.yamada@sample-company.co.jp") AndAlso
              Not report.Contains("4242424242424242") AndAlso
              Not report.Contains("378282246310005"),
              "raw personal value leaked")
    End Sub

    Private Sub TestMultipleCardNumbers(outputDir As String)
        ' Codex指摘: 空白区切りの複数カード番号が貪欲マッチで32桁化し両方漏れる。
        ' テスト用番号(4242... / 3782...、いずれもLuhn合格の周知のテスト番号)のみ。
        Check("カード複数: 空白区切りの2件を個別に検出",
              ZipInspector.FindCardNumbers("4242424242424242 4242424242424242").Count = 2,
              String.Join(",", ZipInspector.FindCardNumbers("4242424242424242 4242424242424242")))
        Check("カード複数: 区切り形式の異なる2件を個別に検出",
              ZipInspector.FindCardNumbers("4242 4242 4242 4242 378282246310005").Count = 2,
              String.Join(",", ZipInspector.FindCardNumbers("4242 4242 4242 4242 378282246310005")))
        Check("カード単独: 空白区切りは1件として検出",
              ZipInspector.FindCardNumbers("4242 4242 4242 4242").Count = 1 AndAlso
              ZipInspector.FindCardNumbers("4242 4242 4242 4242")(0) = "4242424242424242",
              String.Join(",", ZipInspector.FindCardNumbers("4242 4242 4242 4242")))
        Check("カード単独: ハイフン区切りは1件として検出",
              ZipInspector.FindCardNumbers("4242-4242-4242-4242").Count = 1 AndAlso
              ZipInspector.FindCardNumbers("4242-4242-4242-4242")(0) = "4242424242424242",
              String.Join(",", ZipInspector.FindCardNumbers("4242-4242-4242-4242")))
        Check("カード複数: 区切りなし32桁は部分一致しない",
              ZipInspector.FindCardNumbers("42424242424242424242424242424242").Count = 0,
              String.Join(",", ZipInspector.FindCardNumbers("42424242424242424242424242424242")))

        Dim zip = MakeZip(outputDir, "TwoCards.zip", New Dictionary(Of String, String) From {
            {"SampleTool/README.txt", "説明"},
            {"SampleTool/LICENSE.txt", "規約"},
            {"SampleTool/更新履歴.txt", "履歴"},
            {"SampleTool/cards.txt", "cards: 4242424242424242 378282246310005"}})
        Dim result = ZipInspector.Inspect(zip)
        Check("カード複数: ZIP点検で2件とも個別に報告",
              result.Findings.Where(Function(f) f.Category = "個人情報" AndAlso
                                                  f.Target.EndsWith("cards.txt") AndAlso
                                                  f.Message.Contains("クレジットカード")).Count() = 2,
              String.Join(";", result.Findings.Select(Function(f) f.Category & ":" & f.Message)))
    End Sub

    Private Sub TestJunkFiles(outputDir As String)
        Dim zip = MakeZip(outputDir, "Junk.zip", New Dictionary(Of String, String) From {
            {"SampleTool/README.txt", "説明"},
            {"SampleTool/LICENSE.txt", "規約"},
            {"SampleTool/更新履歴.txt", "履歴"},
            {"SampleTool/debug.log", "dummy"},
            {"SampleTool/crash.dmp", "dummy"},
            {"SampleTool/work.swp", "dummy"}})
        Dim result = ZipInspector.Inspect(zip)
        Check("不要ファイル: ログ/ダンプ/スワップを検出",
              result.Findings.Where(Function(f) f.Message.Contains("不要ファイル")).Count() = 3,
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
    End Sub

    Private Sub TestTreePreview(outputDir As String)
        Dim zip = MakeZip(outputDir, "Tree.zip", New Dictionary(Of String, String) From {
            {"SampleTool/README.txt", "説明"},
            {"SampleTool/LICENSE.txt", "規約"},
            {"SampleTool/更新履歴.txt", "履歴"},
            {"SampleTool/sub/data.txt", "dummy"},
            {"SampleTool/inner.zip", "dummy-not-a-zip"}})
        Dim result = ZipInspector.Inspect(zip)
        Check("階層ツリー: プレビューが生成される",
              result.TreePreview.Contains("SampleTool/") AndAlso
              result.TreePreview.Contains("sub/") AndAlso
              result.TreePreview.Contains("data.txt"),
              result.TreePreview)
        Check("階層ツリー: レポートにツリーが入る",
              ReportWriter.BuildTextReport(result).Contains("フォルダ階層ツリー"),
              "tree missing in report")
        Check("入れ子ZIP: 件数を数える",
              result.NestedArchiveCount = 1,
              "nested=" & result.NestedArchiveCount)
        Check("入れ子ZIP: 既存の入れ子指摘(情報)も維持",
              result.Findings.Any(Function(f) f.Message.Contains("入れ子") AndAlso
                                              f.Severity = FindingSeverity.Info),
              String.Join(";", result.Findings.Select(Function(f) f.Message)))
    End Sub


    ' Hub485/323: 構成リスト(テキスト/Markdown)の生成検証。
    Private Sub TestContentsList()
        Dim result As New InspectionResult With {.ZipFileName = "SampleTool_v1.2.0.zip"}
        result.Entries.Add(New ZipEntryInfo With {
            .FullName = "SampleTool/", .Name = "", .Length = 0, .IsDirectory = True})
        result.Entries.Add(New ZipEntryInfo With {
            .FullName = "SampleTool/SampleTool.exe", .Name = "SampleTool.exe", .Length = 1024})
        result.Entries.Add(New ZipEntryInfo With {
            .FullName = "SampleTool/README.txt", .Name = "README.txt", .Length = 512})
        result.Entries.Add(New ZipEntryInfo With {
            .FullName = "SampleTool/a|b.txt", .Name = "a|b.txt", .Length = 0})

        Check("構成リスト: フォルダを除き3件", ContentsListBuilder.FileEntries(result).Count = 3,
              "count=" & ContentsListBuilder.FileEntries(result).Count)
        Check("構成リスト: 合計は1536B", ContentsListBuilder.TotalBytes(result) = 1536,
              "total=" & ContentsListBuilder.TotalBytes(result))
        Check("構成リスト: バイト数生表記は桁区切り付き",
              ContentsListBuilder.FormatRawBytes(0) = "0 B" AndAlso
              ContentsListBuilder.FormatRawBytes(512) = "512 B" AndAlso
              ContentsListBuilder.FormatRawBytes(1536) = "1,536 B" AndAlso
              ContentsListBuilder.FormatRawBytes(1234567) = "1,234,567 B",
              ContentsListBuilder.FormatRawBytes(1234567))
        Check("構成リスト: サイズ整形 0B/512B/1.0KB",
              ContentsListBuilder.FormatSize(0) = "0 B" AndAlso
              ContentsListBuilder.FormatSize(512) = "512 B" AndAlso
              ContentsListBuilder.FormatSize(1024) = "1.0 KB" AndAlso
              ContentsListBuilder.FormatSize(1536) = "1.5 KB",
              ContentsListBuilder.FormatSize(1536))
        Dim textList = ContentsListBuilder.BuildTextList(result)
        Check("構成リスト(テキスト): 見出しと対象ZIPと合計を含む",
              textList.Contains("【同梱ファイル一覧】") AndAlso
              textList.Contains("SampleTool_v1.2.0.zip") AndAlso
              textList.Contains("合計: 3件 / 1.5 KB (1,536 B)"),
              textList)
        Check("構成リスト(テキスト): パス順でファイル行を含む",
              textList.Contains("- SampleTool/README.txt (512 B)") AndAlso
              textList.IndexOf("README.txt") < textList.IndexOf("SampleTool.exe"),
              textList)
        Dim md = ContentsListBuilder.BuildMarkdownList(result)
        Check("構成リスト(Markdown): 表ヘッダーと行と合計行を含む",
              md.Contains("| ファイル名 | サイズ |") AndAlso
              md.Contains("| SampleTool/README.txt | 512 B (512 B) |") AndAlso
              md.Contains("| SampleTool/SampleTool.exe | 1.0 KB (1,024 B) |") AndAlso
              md.Contains("| **合計 (3件)** | **1.5 KB (1,536 B)** |"),
              md)
        Check("構成リスト(Markdown): パイプはエスケープされる",
              md.Contains("a\|b.txt") AndAlso
              ContentsListBuilder.EscapeMarkdownCell("a|b") = "a\|b",
              md)
        Check("構成リスト(Markdown): アンダースコア等の記法記号もエスケープされる",
              ContentsListBuilder.EscapeMarkdownCell("__init__.py") = "\_\_init\_\_.py" AndAlso
              ContentsListBuilder.EscapeMarkdownCell("a`b*c") = "a\`b\*c",
              ContentsListBuilder.EscapeMarkdownCell("__init__.py"))
        Dim empty = New InspectionResult With {.ZipFileName = "Empty.zip"}
        Check("構成リスト: 空ZIPでも生成できる",
              ContentsListBuilder.BuildTextList(empty).Contains("(ファイルはありません)") AndAlso
              ContentsListBuilder.BuildMarkdownList(empty).Contains("合計 (0件)"),
              ContentsListBuilder.BuildTextList(empty))
    End Sub

    Private Sub TestBatchCsv(outputDir As String)
        Dim folder = Path.Combine(outputDir, "batch-test")
        Directory.CreateDirectory(folder)
        MakeZip(folder, "clean,zip.zip", New Dictionary(Of String, String) From {
            {"Tool/README.txt", "説明"}, {"Tool/LICENSE.txt", "規約"},
            {"Tool/更新履歴.txt", "履歴"}, {"Tool/data.txt", "data"}})
        MakeZip(folder, "warning.zip", New Dictionary(Of String, String) From {
            {"Tool/data.txt", "data"}})
        File.WriteAllText(Path.Combine(folder, "broken.zip"), "not a zip")
        Dim results = BatchInspector.InspectFolder(folder)
        Dim clean = results.Single(Function(r) r.ZipFileName = "clean,zip.zip")
        Dim warning = results.Single(Function(r) r.ZipFileName = "warning.zip")
        Dim broken = results.Single(Function(r) r.ZipFileName = "broken.zip")
        Dim csvPath = Path.Combine(outputDir, "batch-result.csv")
        ReportWriter.SaveText(csvPath, BatchInspector.BuildCsv(results))
        Dim bytes = File.ReadAllBytes(csvPath)
        Dim lines = File.ReadAllLines(csvPath, Encoding.UTF8)
        Check("一括点検: 3件を処理", results.Count = 3, "count=" & results.Count)
        Check("一括CSV: BOMと見出しを含む4行", bytes.Length >= 3 AndAlso
              bytes(0) = &HEF AndAlso bytes(1) = &HBB AndAlso bytes(2) = &HBF AndAlso
              lines.Length = 4 AndAlso lines(0).StartsWith("ファイル名,合否,"), "lines=" & lines.Length)
        Check("一括CSV: カンマ入りファイル名と合格を出力",
              BatchInspector.ResultLabel(clean) = "合格" AndAlso
              lines.Any(Function(line) line.StartsWith("""clean,zip.zip"",合格,")), String.Join(";", lines))
        Check("一括CSV: 警告件数を出力", warning.WarningCount > 0 AndAlso
              lines.Any(Function(line) line = "warning.zip," & BatchInspector.ResultLabel(warning) &
                  "," & warning.ErrorCount & "," & warning.WarningCount & "," & warning.InfoCount &
                  "," & warning.FileCount), String.Join(";", lines))
        Check("一括CSV: 壊れたZIPを不合格で出力", BatchInspector.ResultLabel(broken) = "不合格" AndAlso
              lines.Any(Function(line) line.StartsWith("broken.zip,不合格,")), String.Join(";", lines))
    End Sub

End Module
