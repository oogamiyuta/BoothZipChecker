Imports System.Diagnostics
Imports System.IO
Imports System.IO.Compression
Imports System.Text
Imports System.Text.RegularExpressions

' 出品予定ZIPの読み取り専用点検。
' ZIPは開いて読むだけで、修正・再圧縮・展開先への書き出しはしない
' (exeの版数取得のためだけに一時ファイルへ1件ずつ取り出し、すぐ消す)。
Public Module ZipInspector

    Private ReadOnly VersionRegex As New Regex(
        "(?<![0-9])v?(\d+\.\d+(?:\.\d+){0,2})(?![0-9])",
        RegexOptions.IgnoreCase Or RegexOptions.Compiled)

    ' ファイル名等で使うアンダースコア区切り表記(例: v1_2_0)。
    ' ハイフン区切りは日付(2026-12-30)と区別できないため対象にしない。
    Private ReadOnly UnderscoreVersionRegex As New Regex(
        "(?<![0-9])v?(\d+)_(\d+)(?:_(\d+))?(?:_(\d+))?(?![0-9_])",
        RegexOptions.IgnoreCase Or RegexOptions.Compiled)

    ' 説明書本文のラベル付き表記(例: バージョン: 1.2.0 / Version 1.2 /
    ' Ver.1.2 / 第1.2版)。ラベルなしの数字列は履歴や日付と混同しやすいため、
    ' 本文全体(冒頭以外)を探すのはラベル付きだけにする。
    Private ReadOnly LabeledVersionRegex As New Regex(
        "(?:バージョン|版数|version|ver\.?)[\s:：]*v?(\d+\.\d+(?:\.\d+){0,2})\s*版?" &
        "|第\s*v?(\d+\.\d+(?:\.\d+){0,2})\s*版" &
        "|(?:バージョン|版数|version|ver\.?)[\s:：]*v?(\d+_\d+(?:_\d+){0,2})",
        RegexOptions.IgnoreCase Or RegexOptions.Compiled)

    Private ReadOnly TextExtensions As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
        ".txt", ".md", ".json", ".xml", ".config", ".ini", ".cfg", ".yml", ".yaml",
        ".vb", ".cs", ".ps1", ".bat", ".cmd", ".env", ".toml", ".properties", ".iss",
        ".csv", ".tsv"}

    Private Const MaxTextScanBytes As Long = 2L * 1024 * 1024
    Private Const MaxExeVersionBytes As Long = 300L * 1024 * 1024

    Public Function Inspect(zipPath As String,
                            Optional options As InspectionOptions = Nothing) As InspectionResult
        If options Is Nothing Then options = New InspectionOptions()
        Dim result As New InspectionResult With {
            .ZipPath = zipPath,
            .ZipFileName = Path.GetFileName(zipPath),
            .InspectedAt = DateTime.Now}

        If Not File.Exists(zipPath) Then
            result.FatalError = "ファイルが見つかりません: " & result.ZipFileName
            result.Add("読込", FindingSeverity.Error, result.ZipFileName,
                       "ZIPファイルが見つかりません。", "パスを確認してください。")
            Return result
        End If

        Dim utf8Flags As Dictionary(Of String, Boolean) = ReadUtf8NameFlags(zipPath)
        Dim textContents As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Dim exeVersions As New List(Of VersionMention)

        Try
            Using fs As New FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read)
                Using archive As New ZipArchive(fs, ZipArchiveMode.Read)
                    For Each entry In archive.Entries
                        Dim info As New ZipEntryInfo With {
                            .FullName = entry.FullName.Replace("\"c, "/"c),
                            .Name = entry.Name,
                            .Length = entry.Length,
                            .IsDirectory = entry.FullName.EndsWith("/") OrElse
                                           entry.FullName.EndsWith("\") OrElse entry.Name = "",
                            .UsesBackslashSeparator = entry.FullName.Contains("\")}
                        Dim flag As Boolean
                        If utf8Flags.TryGetValue(entry.FullName, flag) Then
                            info.HasUtf8NameFlag = flag
                        End If
                        result.Entries.Add(info)

                        If Not info.IsDirectory Then
                            Dim ext = Path.GetExtension(entry.Name)
                            If TextExtensions.Contains(ext) AndAlso entry.Length <= MaxTextScanBytes Then
                                textContents(info.FullName) = ReadEntryText(entry)
                            End If
                            If ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) AndAlso
                               entry.Length <= MaxExeVersionBytes Then
                                Dim v = ReadExeFileVersion(entry)
                                If v <> "" Then
                                    exeVersions.Add(New VersionMention With {
                                        .Source = "exeファイル版数(" & info.FullName & ")",
                                        .Version = NormalizeVersion(v)})
                                End If
                            End If
                        End If
                    Next
                End Using
            End Using
        Catch ex As InvalidDataException
            result.FatalError = "ZIPとして読み取れませんでした。"
            result.Add("読込", FindingSeverity.Error, result.ZipFileName,
                       "ZIPとして読み取れませんでした(" & ex.Message & ")。",
                       "圧縮し直して、開けることを確認してから出品してください。")
            Return result
        Catch ex As Exception
            result.FatalError = ex.Message
            result.Add("読込", FindingSeverity.Error, result.ZipFileName,
                       "読み取りに失敗しました(" & ex.Message & ")。",
                       "ファイルが他ソフトで開かれていないか確認してください。")
            Return result
        End Try

        result.ReadTest = ZipReadTester.Test(zipPath)

        If result.FileCount = 0 Then
            result.Add("構成", FindingSeverity.Error, result.ZipFileName,
                       "ファイルが1件も入っていません。",
                       "出品物一式を入れて圧縮し直してください。")
            Return result
        End If

        CheckReadTest(result)

        CheckDocuments(result)
        CheckRequiredFiles(result, options)
        CheckBundledFiles(result, options)
        CheckSizeLimits(result, options)
        CheckVersions(result, textContents, exeVersions, options)
        CheckFolderStructure(result)
        CheckContamination(result, options)
        CheckCustomRules(result, options)
        CheckSecrets(result, textContents)
        CheckPersonalInfo(result, textContents)
        result.TreePreview = BuildTreePreview(result.Entries)
        CheckJapaneseNames(result)
        CheckWindowsPaths(result)
        Return result
    End Function

    ' ---------- 展開テスト(読み取りテスト) ----------

    ' 全エントリを実際に最後まで読み取り、CRC不一致や途中で
    ' 壊れているファイルを名指しでエラーにする。読み取り専用のため
    ' 対象ZIPや展開先へは書き込まない(ZipReadTester参照)。
    Private Sub CheckReadTest(result As InspectionResult)
        Dim readTest = result.ReadTest
        If readTest Is Nothing Then Return
        If readTest.FatalError <> "" Then
            result.Add("展開テスト", FindingSeverity.Error, result.ZipFileName,
                       "読み取りテストでZIPを開けませんでした(" & readTest.FatalError & ")。",
                       "圧縮し直して、開けることを確認してから出品してください。")
            Return
        End If
        For Each entry In readTest.Entries.Where(Function(e) Not e.Success)
            result.Add("展開テスト", FindingSeverity.Error, entry.FullName,
                       "ファイルが破損している可能性があります。" &
                       "読み取りテストで最後まで正しく読めませんでした(" &
                       entry.ErrorMessage & ")。",
                       "元のファイルから圧縮し直してください。" &
                       "元ファイル自体が壊れている場合は、作り直してから同梱してください。")
        Next
        If readTest.TotalCount > 0 AndAlso readTest.FailedCount = 0 Then
            result.Add("展開テスト", FindingSeverity.Info, "(ZIP全体)",
                       "全" & readTest.TotalCount & "件のファイルを最後まで読み取る" &
                       "展開テストに合格しました(CRC不一致なし)。",
                       "")
        End If
    End Sub

    ' ---------- 必須ドキュメント ----------

    Private Sub CheckDocuments(result As InspectionResult)
        Dim names = result.Entries.Where(Function(e) Not e.IsDirectory).
            Select(Function(e) e.Name).ToList()

        If Not names.Any(Function(n) IsReadmeName(n)) Then
            result.Add("ドキュメント", FindingSeverity.Warning, "(ZIP全体)",
                       "README(読んでほしい説明ファイル)が見つかりません。",
                       "README.txt や README.md を同梱し、使い方・動作環境・連絡先を書いてください。")
        End If
        If Not names.Any(Function(n) IsEulaName(n)) Then
            result.Add("ドキュメント", FindingSeverity.Warning, "(ZIP全体)",
                       "利用規約(EULA/ライセンス)が見つかりません。",
                       "LICENSE.txt や 利用規約.txt を同梱し、再配布・商用利用の可否を明記してください。")
        End If
        If Not names.Any(Function(n) IsChangelogName(n)) Then
            result.Add("ドキュメント", FindingSeverity.Info, "(ZIP全体)",
                       "更新履歴(CHANGELOG)が見つかりません。",
                       "更新履歴.txt を同梱すると、購入者が版の違いを確認しやすくなります。")
        End If
    End Sub

    Public Function IsReadmeName(name As String) As Boolean
        Dim lower = name.ToLowerInvariant()
        Return lower.StartsWith("readme") OrElse lower.StartsWith("read_me") OrElse
               name.StartsWith("読んで") OrElse name.StartsWith("はじめに") OrElse
               name.StartsWith("最初に") OrElse lower.StartsWith("manual")
    End Function

    Public Function IsEulaName(name As String) As Boolean
        Dim lower = name.ToLowerInvariant()
        Return lower.StartsWith("license") OrElse lower.StartsWith("licence") OrElse
               lower.StartsWith("eula") OrElse lower.StartsWith("copying") OrElse
               name.Contains("利用規約") OrElse name.Contains("ライセンス") OrElse
               name.Contains("使用許諾")
    End Function

    Public Function IsChangelogName(name As String) As Boolean
        Dim lower = name.ToLowerInvariant()
        Return lower.StartsWith("changelog") OrElse lower.StartsWith("change_log") OrElse
               lower.StartsWith("history") OrElse lower.StartsWith("release") OrElse
               name.Contains("更新履歴") OrElse name.Contains("変更履歴") OrElse
               name.Contains("改訂履歴")
    End Function

    Private Sub CheckRequiredFiles(result As InspectionResult, options As InspectionOptions)
        For Each pattern In options.RequiredFilePatterns
            If String.IsNullOrWhiteSpace(pattern) Then Continue For
            Dim found = result.Entries.Any(
                Function(e) e.FullName.IndexOf(pattern.Trim(),
                    StringComparison.OrdinalIgnoreCase) >= 0)
            If Not found Then
                result.Add("必須ファイル", FindingSeverity.Error, pattern.Trim(),
                           "プリセットの必須ファイル「" & pattern.Trim() & "」が見つかりません。",
                           "同梱漏れでないか確認し、不要ならプリセットから外してください。")
            End If
        Next
    End Sub

    ' ---------- 必須同梱ファイルと空ファイル (hub 354) ----------

    ' 必須同梱ファイル(既定: README / 利用規約・ライセンス)の有無と、
    ' 空ファイル(0バイト)を点検する。パターン一覧は
    ' InspectionOptions.BundledRequiredPatterns で編集できる。
    Private Sub CheckBundledFiles(result As InspectionResult, options As InspectionOptions)
        Dim fileNames = result.Entries.Where(Function(e) Not e.IsDirectory).
            Select(Function(e) e.Name).ToList()
        For Each patternEntry In options.BundledRequiredPatterns
            If String.IsNullOrWhiteSpace(patternEntry) Then Continue For
            Dim label = patternEntry.Trim()
            Dim alternatives As String() = {label}
            Dim colon = label.IndexOf(":"c)
            If colon > 0 Then
                alternatives = label.Substring(colon + 1).Split("|"c)
                label = label.Substring(0, colon).Trim()
            End If
            Dim found = fileNames.Any(Function(n) alternatives.Any(
                Function(a) a.Trim() <> "" AndAlso
                            n.IndexOf(a.Trim(), StringComparison.OrdinalIgnoreCase) >= 0))
            If Not found Then
                result.Add("必須同梱", FindingSeverity.Warning, "(ZIP全体)",
                           "必須同梱ファイル「" & label & "」が見つかりません。",
                           "同梱漏れでないか確認してください。不要な種類なら" &
                           "点検オプション(BundledRequiredPatterns)から外せます。")
            End If
        Next

        For Each entry In result.Entries.Where(Function(e) Not e.IsDirectory AndAlso
                                                       e.Length = 0)
            Dim lower = entry.Name.ToLowerInvariant()
            If lower = ".gitkeep" OrElse lower = ".keep" Then Continue For
            result.Add("空ファイル", FindingSeverity.Warning, entry.FullName,
                       "空ファイル(0バイト)が入っています。",
                       "中身の入れ忘れや書き出し失敗でないか確認してください。" &
                       "意図した空ファイルならREADMEに理由を書いてください。")
        Next
    End Sub

    ' ---------- 容量上限 (hub 347) ----------

    ' ZIPの総容量(展開後サイズの合計)と個別ファイルの容量を、
    ' 設定された上限と照合し、超えたものを警告する。
    ' 上限は InspectionOptions で変更でき、0以下なら照合しない。
    Private Sub CheckSizeLimits(result As InspectionResult, options As InspectionOptions)
        If options.MaxTotalBytes > 0 AndAlso result.TotalBytes > options.MaxTotalBytes Then
            result.Add("容量", FindingSeverity.Warning, "(ZIP全体)",
                       "ZIPの総容量が上限を超えています(合計 " &
                       ReportWriter.FormatBytes(result.TotalBytes) & " / 上限 " &
                       ReportWriter.FormatBytes(options.MaxTotalBytes) & ")。",
                       "不要なファイルを除くか分割して出品してください。" &
                       "上限は点検オプション(MaxTotalBytes)で変更できます。")
        End If
        If options.MaxFileBytes > 0 Then
            For Each entry In result.Entries.Where(Function(e) Not e.IsDirectory)
                If entry.Length > options.MaxFileBytes Then
                    result.Add("容量", FindingSeverity.Warning, entry.FullName,
                               "ファイルの容量が上限を超えています(" &
                               ReportWriter.FormatBytes(entry.Length) & " / 上限 " &
                               ReportWriter.FormatBytes(options.MaxFileBytes) & ")。",
                               "ファイルを圧縮・分割するか、配布方法を見直してください。" &
                               "上限は点検オプション(MaxFileBytes)で変更できます。")
                End If
            Next
        End If
    End Sub

    ' ---------- 版数表記 ----------

    Private Sub CheckVersions(result As InspectionResult,
                              textContents As Dictionary(Of String, String),
                              exeVersions As List(Of VersionMention),
                              options As InspectionOptions)
        AddVersionMentions(result, "ZIPファイル名", result.ZipFileName)

        Dim topFolders = result.Entries.
            Select(Function(e) e.FullName.Split("/"c)(0)).
            Where(Function(s) s <> "").Distinct(StringComparer.OrdinalIgnoreCase).ToList()
        For Each folder In topFolders
            AddVersionMentions(result, "トップフォルダ名", folder)
        Next
        ' ZIP側(ZIP名+最上位フォルダ名)の表記。説明書側との照合に使う。
        Dim zipSide = result.Versions.ToList()

        ' 説明書側の表記(README/説明書等の冒頭と、txt/mdのラベル付き表記)。
        Dim manualSide As New List(Of VersionMention)
        For Each entry In result.Entries.Where(Function(e) Not e.IsDirectory)
            Dim ext = Path.GetExtension(entry.Name)
            Dim isTxtMd = ext.Equals(".txt", StringComparison.OrdinalIgnoreCase) OrElse
                          ext.Equals(".md", StringComparison.OrdinalIgnoreCase)
            If IsReadmeName(entry.Name) OrElse IsChangelogName(entry.Name) OrElse
               IsManualDocumentName(entry.Name) Then
                Dim text As String = Nothing
                If textContents.TryGetValue(entry.FullName, text) Then
                    ' 先頭付近の版数表記だけを見る(履歴の旧版数と混同しないため)。
                    Dim head = If(text.Length > 2000, text.Substring(0, 2000), text)
                    Dim before = result.Versions.Count
                    AddVersionMentions(result, entry.Name & " の冒頭", head)
                    If Not IsChangelogName(entry.Name) Then
                        manualSide.AddRange(result.Versions.Skip(before))
                    End If
                End If
            End If
            ' 説明書(txt/mdのみ対象)の本文全体からラベル付き表記を拾う。
            ' 更新履歴(旧版の列挙)と利用規約(ライセンス自体の版数)は対象外。
            If isTxtMd AndAlso Not IsChangelogName(entry.Name) AndAlso
               Not IsEulaName(entry.Name) Then
                Dim text As String = Nothing
                If textContents.TryGetValue(entry.FullName, text) Then
                    For Each v In ExtractLabeledVersions(text)
                        Dim source = entry.Name & " の版数表記"
                        If Not result.Versions.Any(Function(x) x.Source = source AndAlso x.Version = v) Then
                            Dim mention = New VersionMention With {.Source = source, .Version = v}
                            result.Versions.Add(mention)
                            manualSide.Add(mention)
                        End If
                    Next
                End If
            End If
            If ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) OrElse
               ext.Equals(".msi", StringComparison.OrdinalIgnoreCase) Then
                AddVersionMentions(result, "exe/インストーラー名(" & entry.FullName & ")", entry.Name)
            End If
        Next

        result.Versions.AddRange(exeVersions)

        Dim distinct = result.Versions.Select(Function(v) v.Version).
            Distinct(StringComparer.OrdinalIgnoreCase).ToList()
        If distinct.Count = 0 Then
            result.Add("版数", FindingSeverity.Info, "(ZIP全体)",
                       "版数表記(v1.0.0 など)がどこにも見つかりません。",
                       "ZIP名かREADME冒頭に版数を書くと、購入者が新旧を判別できます。")
        ElseIf distinct.Count > 1 Then
            Dim detail = String.Join(" / ", result.Versions.
                Select(Function(v) v.Source & ": " & v.Version))
            result.Add("版数", FindingSeverity.Warning, "(ZIP全体)",
                       "版数表記が食い違っています(" & detail & ")。",
                       "古い表記が残っていないか確認し、すべて同じ版数にそろえてください。")
        End If

        ' ZIP名・フォルダ名と説明書の照合(表記ゆれは正規化してから比べる)。
        If zipSide.Count > 0 AndAlso manualSide.Count > 0 Then
            Dim zipVersions = zipSide.Select(Function(v) v.Version).
                Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            Dim mismatched = manualSide.
                Where(Function(v) Not zipVersions.Contains(v.Version, StringComparer.OrdinalIgnoreCase)).
                ToList()
            If mismatched.Count > 0 Then
                Dim detail = String.Join(" / ", mismatched.
                    Select(Function(v) v.Source & ": " & v.Version))
                result.Add("版数", FindingSeverity.Warning, "(ZIP全体)",
                           "説明書のバージョン表記がZIPファイル名・フォルダ名と" &
                           "食い違っています(ZIP側: " & String.Join(", ", zipVersions) &
                           " / 説明書側: " & detail & ")。",
                           "説明書に古い版数の表記が残っていないか確認し、" &
                           "ZIP名・フォルダ名と同じ版数にそろえてください。")
            End If
        End If

        If Not String.IsNullOrWhiteSpace(options.ExpectedVersion) Then
            Dim expected = NormalizeVersion(options.ExpectedVersion.Trim())
            If distinct.Count > 0 AndAlso Not distinct.Contains(expected) Then
                result.Add("版数", FindingSeverity.Warning, "(ZIP全体)",
                           "プリセットの期待版数 " & expected & " と一致する表記がありません" &
                           "(見つかった版数: " & String.Join(", ", distinct) & ")。",
                           "出品する版が正しいか、プリセットの期待版数が古くないか確認してください。")
            End If
        End If
    End Sub

    ' 説明書らしいファイル名か(txt/md形式のみ対象)。
    ' README/更新履歴に加え、説明書・マニュアル・使い方等も説明書として扱う。
    Public Function IsManualDocumentName(name As String) As Boolean
        Dim ext = Path.GetExtension(name)
        If Not (ext.Equals(".txt", StringComparison.OrdinalIgnoreCase) OrElse
                ext.Equals(".md", StringComparison.OrdinalIgnoreCase)) Then
            Return False
        End If
        If IsReadmeName(name) OrElse IsChangelogName(name) Then Return True
        Dim lower = name.ToLowerInvariant()
        Return name.Contains("説明") OrElse name.Contains("マニュアル") OrElse
               name.Contains("使い方") OrElse name.Contains("取扱") OrElse
               name.Contains("導入") OrElse name.Contains("ガイド") OrElse
               name.Contains("ご案内") OrElse lower.Contains("manual") OrElse
               lower.Contains("guide") OrElse lower.Contains("howto") OrElse
               lower.Contains("how_to") OrElse lower.Contains("instruction")
    End Function

    Private Sub AddVersionMentions(result As InspectionResult, source As String, text As String)
        If String.IsNullOrEmpty(text) Then Return
        For Each v In ExtractVersions(text)
            If Not result.Versions.Any(Function(x) x.Source = source AndAlso x.Version = v) Then
                result.Versions.Add(New VersionMention With {.Source = source, .Version = v})
            End If
        Next
    End Sub

    ' テキストから版数らしい表記をすべて抽出し、正規化して返す(出現順・重複なし)。
    ' 表記ゆれ(全角数字・全角ピリオド・Ver.等の接頭辞・アンダースコア区切り)を
    ' そろえてから抽出する。
    Public Function ExtractVersions(text As String) As List(Of String)
        Dim found As New List(Of String)()
        If String.IsNullOrEmpty(text) Then Return found
        Dim normalized = NormalizeVersionNotationText(text)
        For Each m As Match In VersionRegex.Matches(normalized)
            Dim v = NormalizeVersion(m.Groups(1).Value)
            If v <> "" AndAlso Not found.Contains(v) Then found.Add(v)
        Next
        For Each m As Match In UnderscoreVersionRegex.Matches(normalized)
            Dim parts = {m.Groups(1).Value, m.Groups(2).Value,
                         m.Groups(3).Value, m.Groups(4).Value}.
                        Where(Function(g) g <> "").ToArray()
            Dim v = NormalizeVersion(String.Join(".", parts))
            If v <> "" AndAlso Not found.Contains(v) Then found.Add(v)
        Next
        Return found
    End Function

    ' ラベル付きの版数表記だけを抽出する(説明書本文全体の走査用)。
    Public Function ExtractLabeledVersions(text As String) As List(Of String)
        Dim found As New List(Of String)()
        If String.IsNullOrEmpty(text) Then Return found
        Dim normalized = NormalizeVersionNotationText(text)
        For Each m As Match In LabeledVersionRegex.Matches(normalized)
            Dim raw = ""
            For g = 1 To 3
                If m.Groups(g).Success AndAlso m.Groups(g).Value <> "" Then
                    raw = m.Groups(g).Value
                    Exit For
                End If
            Next
            If raw = "" Then Continue For
            Dim v = NormalizeVersion(raw.Replace("_", "."))
            If v <> "" AndAlso Not found.Contains(v) Then found.Add(v)
        Next
        Return found
    End Function

    ' 全角英数字・全角ピリオド等を半角へそろえる(表記ゆれ吸収)。
    Public Function NormalizeVersionNotationText(text As String) As String
        If String.IsNullOrEmpty(text) Then Return ""
        Dim sb As New StringBuilder(text.Length)
        For Each c In text
            Dim code = AscW(c)
            If code = &H3000 Then
                sb.Append(" "c)
            ElseIf code >= &HFF01 AndAlso code <= &HFF5E Then
                sb.Append(ChrW(code - &HFEE0))
            Else
                sb.Append(c)
            End If
        Next
        Return sb.ToString()
    End Function

    ' 1.0.0.0 と 1.0.0 を同じ版として比べるため末尾の .0 を落とす。
    ' 表記ゆれ(Ver. / バージョン: 等の接頭辞、全角、_ 区切り、末尾の「版」)も
    ' ここでそろえる。
    Public Function NormalizeVersion(version As String) As String
        If String.IsNullOrWhiteSpace(version) Then Return ""
        Dim v = NormalizeVersionNotationText(version).Trim()
        v = Regex.Replace(v, "^(?:バージョン|版数|version|ver)\s*[:：]?\s*",
                          "", RegexOptions.IgnoreCase)
        v = v.Trim().TrimStart("."c)
        If v.EndsWith("版") Then v = v.Substring(0, v.Length - 1).Trim()
        v = v.TrimStart("v"c, "V"c)
        v = v.Replace("_", ".").Replace("-", ".").Replace(" ", "")
        Dim parts = v.Split("."c).Where(Function(p) p <> "").ToList()
        If parts.Count = 0 Then Return ""
        While parts.Count > 3 AndAlso parts(parts.Count - 1) = "0"
            parts.RemoveAt(parts.Count - 1)
        End While
        While parts.Count < 3
            parts.Add("0")
        End While
        Return String.Join(".", parts)
    End Function

    ' ---------- フォルダ構成 ----------

    Private Sub CheckFolderStructure(result As InspectionResult)
        Dim paths = result.Entries.Select(Function(e) e.FullName).ToList()
        Dim topSegments = paths.Select(Function(p) p.Split("/"c)(0)).
            Where(Function(s) s <> "").Distinct(StringComparer.OrdinalIgnoreCase).ToList()

        ' 二重フォルダ: トップが1フォルダだけで、その中も1フォルダだけ。
        If topSegments.Count = 1 Then
            Dim top = topSegments(0)
            Dim underTop = paths.Where(Function(p) p.StartsWith(top & "/")).
                Select(Function(p) p.Substring(top.Length + 1)).
                Where(Function(p) p <> "").ToList()
            Dim secondSegments = underTop.Select(Function(p) p.Split("/"c)(0)).
                Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            Dim hasFileDirectly = underTop.Any(Function(p) Not p.Contains("/"))
            If secondSegments.Count = 1 AndAlso Not hasFileDirectly Then
                Dim second = secondSegments(0)
                Dim sameName = String.Equals(top, second, StringComparison.OrdinalIgnoreCase)
                result.Add("構成", FindingSeverity.Warning, top & "/" & second & "/",
                           If(sameName,
                              "同名フォルダが二重になっています(" & top & "/" & second & "/)。",
                              "フォルダが二重になっています(" & top & "/" & second & "/)。"),
                           "展開したときに余分な階層ができないよう、1階層にまとめて圧縮し直してください。")
            End If
        End If

        ' 空フォルダ
        For Each entry In result.Entries.Where(Function(e) e.IsDirectory)
            Dim prefix = entry.FullName.TrimEnd("/"c) & "/"
            Dim hasChild = result.Entries.Any(
                Function(e) e.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) AndAlso
                            e.FullName.Length > prefix.Length)
            If Not hasChild Then
                result.Add("構成", FindingSeverity.Warning, entry.FullName,
                           "空フォルダが入っています。",
                           "不要なら削除して圧縮し直してください。必要な場合は理由をREADMEに書いてください。")
            End If
        Next

        ' ルート直下に散らばっている場合の案内
        Dim rootFiles = result.Entries.Where(
            Function(e) Not e.IsDirectory AndAlso Not e.FullName.Contains("/")).Count()
        If rootFiles >= 10 AndAlso topSegments.Count > 1 Then
            result.Add("構成", FindingSeverity.Info, "(ZIP全体)",
                       "ルート直下にファイルが" & rootFiles & "件散らばっています。",
                       "商品名フォルダにまとめると、展開先が散らからず購入者に親切です。")
        End If
    End Sub

    ' ---------- 混入 ----------

    ' 重大度の目安: 秘密情報を含みうるもの=エラー、OS/開発生成物や
    ' 作業ファイルの混入=警告、意図した同梱もありうるもの=情報。
    ' フォルダ単位の混入(.gitや__MACOSX等)は配下ファイルごとに
    ' 繰り返さず、フォルダごとに1件だけ報告する。
    Private Sub CheckContamination(result As InspectionResult, options As InspectionOptions)
        Dim reportedFolders As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For Each entry In result.Entries
            Dim path = entry.FullName
            If options.IgnorePatterns.Any(
                Function(p) p.Trim() <> "" AndAlso
                            path.IndexOf(p.Trim(), StringComparison.OrdinalIgnoreCase) >= 0) Then
                Continue For
            End If
            Dim segments = path.Split("/"c)
            Dim lowerName = entry.Name.ToLowerInvariant()

            Dim folderRule = FolderContaminationRule(segments)
            If folderRule IsNot Nothing Then
                Dim folderPath = String.Join("/", segments.Take(folderRule.Item1 + 1))
                If reportedFolders.Add(folderPath) Then
                    result.Add("混入", folderRule.Item3, folderPath & "/",
                               folderRule.Item2,
                               "配布用フォルダだけを圧縮し直してください。" &
                               "意図した同梱なら、除外パターンで対象外にできます。")
                End If
                Continue For
            End If

            If lowerName.EndsWith(".pdb") Then
                AddContamination(result, entry, "PDBファイル(デバッグ情報)が混入しています。",
                                 "通常は出品物に不要です。publish時に除外してください。")
            ElseIf lowerName.EndsWith(".user") OrElse lowerName.EndsWith(".suo") Then
                AddContamination(result, entry, "個人設定ファイル(" & entry.Name & ")が混入しています。",
                                 "開発者個人の設定です。除外して圧縮し直してください。")
            ElseIf lowerName = ".env" OrElse
                   (lowerName.StartsWith(".env.") AndAlso Not lowerName.EndsWith(".example") AndAlso
                    Not lowerName.EndsWith(".sample")) OrElse
                   lowerName.EndsWith(".pfx") OrElse lowerName.EndsWith(".key") OrElse
                   lowerName.EndsWith(".pem") OrElse lowerName = "id_rsa" OrElse
                   lowerName = "id_ed25519" OrElse lowerName = "credentials.json" Then
                result.Add("混入", FindingSeverity.Error, path,
                           "秘密情報を含みうるファイル(" & entry.Name & ")が混入しています。",
                           "直ちに除外してください。既に公開した場合は鍵・パスワードの変更も検討してください。")
            ElseIf lowerName = "thumbs.db" OrElse lowerName = "ehthumbs.db" OrElse
                   lowerName = "desktop.ini" OrElse lowerName = ".ds_store" OrElse
                   lowerName = ".localized" OrElse lowerName = "icon" & ChrW(13) Then
                AddContamination(result, entry, "OSの自動生成ファイル(" & entry.Name & ")が混入しています。",
                                 "除外して圧縮し直してください。")
            ElseIf lowerName.StartsWith("._") AndAlso lowerName.Length > 2 Then
                AddContamination(result, entry,
                                 "macOSのリソースフォーク(._で始まるファイル)が混入しています。",
                                 "Macで圧縮したときに自動生成されます。除外して圧縮し直してください。")
            ElseIf lowerName = "appsettings.development.json" Then
                AddContamination(result, entry, "開発用設定ファイルが混入しています。",
                                 "接続先や鍵が書かれていないか確認し、原則除外してください。")
            ElseIf lowerName.EndsWith(".tmp") OrElse lowerName.EndsWith(".temp") OrElse
                   lowerName.EndsWith(".bak") OrElse lowerName.EndsWith(".orig") OrElse
                   lowerName.EndsWith("~") OrElse lowerName.StartsWith("~$") OrElse
                   lowerName.StartsWith(".#") Then
                AddContamination(result, entry, "一時ファイル/バックアップファイル(" & entry.Name & ")が混入しています。",
                                 "作業中の残骸でないか確認し、不要なら除外してください。")
            ElseIf lowerName.EndsWith(".log") OrElse lowerName.EndsWith(".dmp") OrElse
                   lowerName.EndsWith(".dump") OrElse lowerName.EndsWith(".cache") OrElse
                   lowerName.EndsWith(".pyc") OrElse lowerName.EndsWith(".swp") OrElse
                   lowerName.EndsWith(".swo") Then
                AddContamination(result, entry, "不要ファイル(" & entry.Name & ")が混入しています。ログ・ダンプ・キャッシュ等の作業ファイルです。",
                                 "配布物に不要です。除外して圧縮し直してください。")
            ElseIf Not entry.IsDirectory AndAlso IsNestedArchiveName(lowerName) Then
                result.Add("混入", FindingSeverity.Info, path,
                           "ZIPの中に圧縮ファイル(" & entry.Name & ")が入れ子になっています。",
                           "意図した同梱(素材パック等)なら問題ありません。" &
                           "旧版ZIPの入れ忘れでないか確認してください。")
            ElseIf Not entry.IsDirectory AndAlso entry.Length = 0 AndAlso
                   lowerName <> ".gitkeep" AndAlso lowerName <> ".keep" Then
                result.Add("混入", FindingSeverity.Warning, path,
                           "0バイトのファイルが入っています。",
                           "中身の入れ忘れや書き出し失敗でないか確認してください。" &
                           "意図した空ファイルならREADMEに理由を書いてください。")
            End If
        Next
    End Sub

    ' フォルダ名で判定する混入ルール。(セグメント位置, メッセージ, 重大度)
    Private Function FolderContaminationRule(segments As String()) As Tuple(Of Integer, String, FindingSeverity)
        For i = 0 To segments.Length - 1
            Dim seg = segments(i)
            Dim msg As String = Nothing
            Dim severity = FindingSeverity.Warning
            If seg.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase) Then
                msg = "__MACOSXフォルダ(macOSの自動生成)が混入しています。"
            ElseIf seg.Equals(".git", StringComparison.OrdinalIgnoreCase) Then
                msg = ".git フォルダ(履歴情報)が混入しています。"
            ElseIf seg.Equals(".svn", StringComparison.OrdinalIgnoreCase) OrElse
                   seg.Equals(".hg", StringComparison.OrdinalIgnoreCase) Then
                msg = seg & " フォルダ(バージョン管理情報)が混入しています。"
            ElseIf seg.Equals(".vs", StringComparison.OrdinalIgnoreCase) OrElse
                   seg.Equals(".idea", StringComparison.OrdinalIgnoreCase) Then
                msg = seg & " フォルダ(開発環境の作業情報)が混入しています。"
            ElseIf seg.Equals("obj", StringComparison.OrdinalIgnoreCase) Then
                msg = "obj フォルダ(中間生成物)が混入しています。"
            ElseIf seg.Equals("__pycache__", StringComparison.OrdinalIgnoreCase) Then
                msg = "__pycache__ フォルダ(Pythonのキャッシュ)が混入しています。"
            ElseIf seg.Equals(".Spotlight-V100", StringComparison.OrdinalIgnoreCase) OrElse
                   seg.Equals(".Trashes", StringComparison.OrdinalIgnoreCase) OrElse
                   seg.Equals(".fseventsd", StringComparison.OrdinalIgnoreCase) OrElse
                   seg.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase) OrElse
                   seg.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase) Then
                msg = seg & " フォルダ(OSの管理情報)が混入しています。"
            ElseIf seg.Equals("node_modules", StringComparison.OrdinalIgnoreCase) Then
                msg = "node_modules フォルダが入っています。意図した同梱か確認してください。"
                severity = FindingSeverity.Info
            ElseIf seg.Equals("bin", StringComparison.OrdinalIgnoreCase) AndAlso
                   i < segments.Length - 1 Then
                msg = "bin フォルダ配下のファイルが入っています。開発用ビルド出力の混入でないか確認してください。"
                severity = FindingSeverity.Info
            End If
            If msg IsNot Nothing Then
                Return Tuple.Create(i, msg, severity)
            End If
        Next
        Return Nothing
    End Function

    ' ファイル名(大文字小文字不問)が入れ子圧縮ファイルかどうか。
    Public Function IsNestedArchiveFileName(name As String) As Boolean
        Return IsNestedArchiveName(name.ToLowerInvariant())
    End Function

    Private Function IsNestedArchiveName(lowerName As String) As Boolean
        Return lowerName.EndsWith(".zip") OrElse lowerName.EndsWith(".rar") OrElse
               lowerName.EndsWith(".7z") OrElse lowerName.EndsWith(".tar") OrElse
               lowerName.EndsWith(".tar.gz") OrElse lowerName.EndsWith(".tgz") OrElse
               lowerName.EndsWith(".lzh")
    End Function

    Private Sub AddContamination(result As InspectionResult, entry As ZipEntryInfo,
                                 message As String, suggestion As String)
        result.Add("混入", FindingSeverity.Warning, entry.FullName, message, suggestion)
    End Sub

    ' ---------- カスタムルール(有料版プロファイルから) ----------

    Private Sub CheckCustomRules(result As InspectionResult, options As InspectionOptions)
        Dim forbidden = options.ForbiddenPatterns.
            Where(Function(p) Not String.IsNullOrWhiteSpace(p)).
            Select(Function(p) p.Trim()).ToList()
        Dim allowed = options.AllowedExtensions.
            Where(Function(p) Not String.IsNullOrWhiteSpace(p)).
            Select(Function(p) NormalizeExtension(p)).ToList()
        If forbidden.Count = 0 AndAlso allowed.Count = 0 Then Return

        For Each entry In result.Entries.Where(Function(e) Not e.IsDirectory)
            For Each pattern In forbidden
                If GlobMatch(pattern, entry.FullName) OrElse GlobMatch(pattern, entry.Name) Then
                    result.Add("カスタムルール", FindingSeverity.Warning, entry.FullName,
                               "プロファイルの禁止パターン「" & pattern & "」に一致します。",
                               "意図した同梱でなければ除外してください。" &
                               "必要なファイルならプロファイルのルールを見直してください。")
                    Exit For
                End If
            Next
            If allowed.Count > 0 Then
                Dim ext = NormalizeExtension(Path.GetExtension(entry.Name))
                If Not allowed.Contains(ext) Then
                    result.Add("カスタムルール", FindingSeverity.Warning, entry.FullName,
                               "プロファイルの許容拡張子にない形式(" &
                               If(ext = "", "拡張子なし", ext) & ")のファイルです。",
                               "作業ファイルの混入でないか確認し、必要な形式なら" &
                               "プロファイルの許容拡張子へ追加してください。")
                End If
            End If
        Next
    End Sub

    Private Function NormalizeExtension(value As String) As String
        Dim v = value.Trim().ToLowerInvariant()
        If v <> "" AndAlso Not v.StartsWith(".") Then v = "." & v
        Return v
    End Function

    ' * は任意の文字列(/を含む)、? は任意の1文字。大文字小文字を区別しない。
    Public Function GlobMatch(pattern As String, value As String) As Boolean
        Dim regexText = "^" & Regex.Escape(pattern).
            Replace("\*", ".*").Replace("\?", ".") & "$"
        Return Regex.IsMatch(value, regexText,
                             RegexOptions.IgnoreCase Or RegexOptions.Singleline)
    End Function

    ' ---------- 秘密らしき文字列(値はマスク) ----------

    Private Class SecretPattern
        Public Property Label As String = ""
        Public Property Pattern As Regex
        Public Property ValueGroup As Integer = 1
    End Class

    Private ReadOnly SecretPatterns As SecretPattern() = {
        New SecretPattern With {.Label = "Discord Webhook URL",
            .Pattern = New Regex("https://(?:discord\.com|discordapp\.com)/api/webhooks/(\d+)/([\w\-]+)",
                                 RegexOptions.Compiled), .ValueGroup = 2},
        New SecretPattern With {.Label = "Webhook URL",
            .Pattern = New Regex("https?://[^\s""']*webhook[^\s""']*",
                                 RegexOptions.IgnoreCase Or RegexOptions.Compiled),
            .ValueGroup = 0},
        New SecretPattern With {.Label = "ユーザー名入りWindowsパス",
            .Pattern = New Regex("[A-Za-z]:\\+Users\\+([^\\\s""']+)\\+",
                                 RegexOptions.Compiled), .ValueGroup = 1},
        New SecretPattern With {.Label = "ユーザー名入りホームパス",
            .Pattern = New Regex("/(?:home|Users)/([^/\s""']+)/",
                                 RegexOptions.Compiled), .ValueGroup = 1},
        New SecretPattern With {.Label = "トークン/鍵らしき代入",
            .Pattern = New Regex("(?i)(?:api[_-]?key|access[_-]?token|auth[_-]?token|secret|password|passwd)\s*[:=]\s*[""']?([^\s""',;]{6,})",
                                 RegexOptions.Compiled), .ValueGroup = 1},
        New SecretPattern With {.Label = "Bearerトークン",
            .Pattern = New Regex("(?i)Bearer\s+([\w\-\.]{10,})",
                                 RegexOptions.Compiled), .ValueGroup = 1},
        New SecretPattern With {.Label = "GitHubトークンらしき文字列",
            .Pattern = New Regex("\b(gh[pousr]_[A-Za-z0-9]{20,})\b",
                                 RegexOptions.Compiled), .ValueGroup = 1},
        New SecretPattern With {.Label = "APIキーらしき文字列",
            .Pattern = New Regex("\b(sk-[A-Za-z0-9\-_]{16,}|AKIA[0-9A-Z]{16})\b",
                                 RegexOptions.Compiled), .ValueGroup = 1}
    }

    ' 値は先頭数文字だけ残して伏せる。レポートに生の値を残さない。
    Public Function MaskSecret(value As String) As String
        If String.IsNullOrEmpty(value) Then Return "***"
        If value.Length <= 4 Then Return "***"
        Return value.Substring(0, 4) & "***(" & value.Length & "文字)"
    End Function

    Private Sub CheckSecrets(result As InspectionResult,
                             textContents As Dictionary(Of String, String))
        For Each pair In textContents
            For Each sp In SecretPatterns
                For Each m As Match In sp.Pattern.Matches(pair.Value)
                    Dim raw = m.Groups(sp.ValueGroup).Value
                    If IsPlaceholder(raw) Then Continue For
                    ' Discord専用パターンで拾ったURLを汎用Webhookで二重報告しない。
                    If sp.Label = "Webhook URL" AndAlso
                       raw.IndexOf("discord", StringComparison.OrdinalIgnoreCase) >= 0 Then
                        Continue For
                    End If
                    result.Add("秘密情報", FindingSeverity.Error, pair.Key,
                               sp.Label & "らしき文字列があります: " & MaskSecret(raw),
                               "実物の値なら削除し、既に公開済みなら無効化・再発行してください。" &
                               "サンプル値なら example 等の表記に変えてください。")
                Next
            Next
        Next
    End Sub

    Private Function IsPlaceholder(value As String) As Boolean
        Dim lower = value.ToLowerInvariant()
        Return lower.Contains("example") OrElse lower.Contains("sample") OrElse
               lower.Contains("your_") OrElse lower.Contains("your-") OrElse
               lower.Contains("xxxx") OrElse lower.Contains("dummy") OrElse
               lower = "user" OrElse lower = "username" OrElse lower = "ユーザー名"
    End Function

    ' ---------- 日本語ファイル名 ----------

    Private Sub CheckJapaneseNames(result As InspectionResult)
        For Each entry In result.Entries
            If LooksMojibake(entry.FullName) Then
                result.Add("文字化け", FindingSeverity.Error, entry.FullName,
                           "ファイル名が既に文字化けしている可能性があります。",
                           "元のファイル名を確認し、UTF-8で圧縮できるツールで圧縮し直してください。")
                Continue For
            End If
            Dim hasNonAscii = entry.FullName.Any(Function(c) AscW(c) > 127)
            If hasNonAscii AndAlso entry.HasUtf8NameFlag.HasValue AndAlso
               Not entry.HasUtf8NameFlag.Value Then
                result.Add("文字化け", FindingSeverity.Warning, entry.FullName,
                           "日本語ファイル名ですが、ZIPにUTF-8フラグがありません" &
                           "(環境によっては文字化けします)。",
                           "UTF-8で圧縮できるツール(エクスプローラーの圧縮等)で圧縮し直すか、" &
                           "ファイル名を英数字にしてください。")
            End If
        Next
    End Sub

    ' ---------- Windowsで解凍できないパス ----------

    Private ReadOnly ReservedNames As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"}

    Public Function IsWindowsReservedName(segment As String) As Boolean
        Dim baseName = segment.Split("."c)(0).Trim()
        Return ReservedNames.Contains(baseName)
    End Function

    Private Sub CheckWindowsPaths(result As InspectionResult)
        Dim seen As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        For Each entry In result.Entries
            Dim path = entry.FullName
            Dim trimmedPath = path.TrimEnd("/"c)
            Dim segments = trimmedPath.Split("/"c)

            If path.StartsWith("/") OrElse Regex.IsMatch(path, "^[A-Za-z]:") Then
                result.Add("パス", FindingSeverity.Error, path,
                           "絶対パスで収録されています。展開先によっては開けません。",
                           "相対パスになるよう、商品フォルダの中身から圧縮し直してください。")
            End If
            If segments.Any(Function(seg) seg = "..") Then
                result.Add("パス", FindingSeverity.Error, path,
                           "「..」を含むパスです。展開時にフォルダの外へ出る危険があります。",
                           "商品フォルダの中だけを圧縮し直してください。")
            End If
            If entry.UsesBackslashSeparator Then
                result.Add("パス", FindingSeverity.Warning, path,
                           "区切りに「\」が使われています。ツールによっては" &
                           "フォルダではなく名前の一部として展開されます。",
                           "ZIP標準の「/」区切りで圧縮できるツールで圧縮し直してください。")
            End If
            If trimmedPath.Contains("//") Then
                result.Add("パス", FindingSeverity.Warning, path,
                           "パスに空の階層(//)が含まれています。",
                           "圧縮し直して、階層が正しいか確認してください。")
            End If
            If trimmedPath.Length > 240 Then
                result.Add("パス", FindingSeverity.Warning, path,
                           "パスが長すぎます(" & trimmedPath.Length & "文字)。" &
                           "展開先の深さによってはWindowsで開けなくなります。",
                           "フォルダ階層を浅くするか、名前を短くしてください。")
            End If

            For Each segment In segments
                If segment = "" Then Continue For
                If IsWindowsReservedName(segment) Then
                    result.Add("パス", FindingSeverity.Error, path,
                               "Windowsの予約名「" & segment & "」が使われています。" &
                               "Windowsではその名前のファイルを作れません。",
                               "予約名(CON/PRN/AUX/NUL/COM1-9/LPT1-9)を避けた名前に変えてください。")
                End If
                If segment.EndsWith(" ") OrElse segment.EndsWith(".") Then
                    result.Add("パス", FindingSeverity.Warning, path,
                               "名前の末尾に空白またはピリオドがあります(「" & segment & "」)。" &
                               "Windowsでは末尾が切り捨てられ、別ファイルと衝突することがあります。",
                               "末尾の空白・ピリオドを取り除いて圧縮し直してください。")
                End If
                If segment.Length > 255 Then
                    result.Add("パス", FindingSeverity.Error, path,
                               "1階層の名前が長すぎます(" & segment.Length & "文字)。",
                               "255文字以内に短くしてください。")
                End If
                Dim invalid = segment.Where(
                    Function(c) "<>:""|?*".Contains(c) OrElse AscW(c) < 32).ToList()
                If invalid.Count > 0 Then
                    result.Add("パス", FindingSeverity.Error, path,
                               "Windowsで使えない文字が含まれています(「" & segment & "」)。",
                               "< > : "" | ? * と制御文字を避けた名前に変えてください。")
                End If
            Next

            ' 大文字小文字だけが違う重複と、完全な重複。
            Dim existing As String = Nothing
            If seen.TryGetValue(trimmedPath, existing) Then
                If existing = trimmedPath Then
                    result.Add("パス", FindingSeverity.Warning, path,
                               "同じパスが複数回収録されています。",
                               "どちらが正しいか確認し、1件だけ残して圧縮し直してください。")
                Else
                    result.Add("パス", FindingSeverity.Error, path,
                               "大文字小文字だけが違う名前が重複しています(「" & existing &
                               "」と「" & trimmedPath & "」)。" &
                               "Windowsでは同じファイルとして上書きされます。",
                               "どちらかの名前を変えて圧縮し直してください。")
                End If
            Else
                seen(trimmedPath) = trimmedPath
            End If
        Next
    End Sub

    Public Function LooksMojibake(name As String) As Boolean
        If name.Contains(ChrW(&HFFFD)) Then Return True
        ' Shift_JISをLatin-1等で誤読したときに頻出する並びの簡易判定。
        Dim hits = 0
        For Each marker In {"縺", "繧", "繝", "螟", "譁", "蜷", "荳", "逕ｨ"}
            If name.Contains(marker) Then hits += 1
        Next
        Return hits >= 2
    End Function

    ' ---------- 個人情報らしき混入 (#453) ----------

    ' ファイル名に個人情報らしさがある語(強い語はエラー、弱い語は警告)。
    Private ReadOnly PersonalNameStrong As String() = {
        "マイナンバー", "個人番号", "身分証", "免許証", "パスポート", "クレジットカード",
        "銀行口座", "口座番号", "mynumber"}
    Private ReadOnly PersonalNameWeak As String() = {
        "個人情報", "住所録", "住所一覧", "電話番号", "電話帳", "名簿", "顧客", "会員一覧",
        "会員リスト", "注文一覧", "発送先", "履歴書", "個人データ",
        "address", "phone", "personal", "customer", "member_list", "resume"}

    Private ReadOnly EmailRegex As New Regex(
        "[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}",
        RegexOptions.Compiled)
    Private ReadOnly PhoneRegex As New Regex(
        "(?:0\d{1,4}[- ]\d{1,4}[- ]\d{4}|0[789]0\d{8})",
        RegexOptions.Compiled)
    Private ReadOnly PostalRegex As New Regex(
        "〒\s*\d{3}[- ]\d{4}", RegexOptions.Compiled)

    ' 値はマスクして報告する(生の個人情報をレポートに残さない)。
    Private Sub CheckPersonalInfo(result As InspectionResult,
                                  textContents As Dictionary(Of String, String))
        For Each entry In result.Entries.Where(Function(e) Not e.IsDirectory)
            Dim lower = entry.Name.ToLowerInvariant()
            Dim hay = entry.FullName
            Dim strong = PersonalNameStrong.FirstOrDefault(
                Function(k) hay.Contains(k) OrElse lower.Contains(k))
            If strong IsNot Nothing Then
                result.Add("個人情報", FindingSeverity.Error, entry.FullName,
                           "個人情報を含みうるファイル名です(「" & strong & "」)。",
                           "配布物に個人情報ファイルが混入していないか中身を確認し、不要なら直ちに除外してください。")
                Continue For
            End If
            Dim weak = PersonalNameWeak.FirstOrDefault(
                Function(k) hay.Contains(k) OrElse lower.Contains(k))
            If weak IsNot Nothing Then
                result.Add("個人情報", FindingSeverity.Warning, entry.FullName,
                           "個人情報を含みうるファイル名です(「" & weak & "」)。",
                           "中身に実在の氏名・住所・連絡先が含まれていないか確認し、不要なら除外してください。")
            End If
        Next

        For Each pair In textContents
            Dim text = pair.Value
            For Each m As Match In EmailRegex.Matches(text)
                Dim raw = m.Value
                Dim domain = raw.Substring(raw.IndexOf("@"c) + 1).ToLowerInvariant()
                If domain.StartsWith("example.") OrElse domain = "example.com" OrElse
                   domain = "example.jp" OrElse domain.EndsWith(".example") OrElse
                   domain.EndsWith(".invalid") OrElse domain.EndsWith(".test") Then
                    Continue For
                End If
                result.Add("個人情報", FindingSeverity.Warning, pair.Key,
                           "メールアドレスらしき文字列があります: " & MaskSecret(raw),
                           "作者自身の公開連絡先なら問題ありません。第三者のアドレスや非公開のアドレスなら削除してください。")
                Exit For
            Next
            For Each m As Match In PhoneRegex.Matches(text)
                result.Add("個人情報", FindingSeverity.Warning, pair.Key,
                           "電話番号らしき文字列があります: " & MaskSecret(m.Value),
                           "作者自身の公開連絡先なら問題ありません。第三者の番号や非公開の番号なら削除してください。")
                Exit For
            Next
            For Each m As Match In PostalRegex.Matches(text)
                result.Add("個人情報", FindingSeverity.Warning, pair.Key,
                           "郵便番号らしき文字列があります: " & MaskSecret(m.Value),
                           "住所と組み合わさると個人の特定につながります。不要なら削除してください。")
                Exit For
            Next
            ' カード番号らしき数字列はLuhn検査を通ったものだけ警告する。
            ' 番号ごとに個別に報告する(複数あっても1件目で止めない)。
            For Each digits In FindCardNumbers(text)
                result.Add("個人情報", FindingSeverity.Error, pair.Key,
                           "クレジットカード番号らしき数字列があります: " & MaskSecret(digits),
                           "実物の番号なら直ちに削除してください。テスト用の番号ならその旨を明記してください。")
            Next
            ' マイナンバー文脈: キーワードと同じ行にある12桁の数字列。
            For Each line In text.Split({vbLf, vbCr}, StringSplitOptions.RemoveEmptyEntries)
                If (line.Contains("マイナンバー") OrElse line.Contains("個人番号")) AndAlso
                   Regex.IsMatch(line, "(?<!\d)\d{12}(?!\d)") Then
                    result.Add("個人情報", FindingSeverity.Error, pair.Key,
                               "マイナンバー(個人番号)らしき12桁の数字列が、個人番号の文脈で書かれています(値は伏せています)。",
                               "実物の番号なら直ちに削除してください。")
                    Exit For
                End If
            Next
        Next
    End Sub

    ' カード番号候補を1件ずつ切り出す正規表現。
    ' 数字の総数を13-16桁に制限するのが要点: 無制限の貪欲マッチだと
    ' 空白区切りで並んだ複数の番号(例 "4242... 4242...")を1つの
    ' 32桁として飲み込み、桁数超過で両方とも漏れてしまう。
    ' 単一番号内の空白・ハイフン区切り(4桁ずつ等)は従来どおり許す。
    ' 前後に数字が続く長い数字列からは部分一致しない(境界で弾く)。
    Private ReadOnly CardNumberRegex As New Regex(
        "(?<!\d)(?:\d[ \-]?){12,15}\d(?!\d)",
        RegexOptions.Compiled)

    ' テキスト中のカード番号らしき数字列(数字のみ、Luhn合格)を出現順に返す。
    Public Function FindCardNumbers(text As String) As List(Of String)
        Dim found As New List(Of String)()
        If String.IsNullOrEmpty(text) Then Return found
        For Each m As Match In CardNumberRegex.Matches(text)
            Dim digits = New String(m.Value.Where(Function(c) Char.IsDigit(c)).ToArray())
            If digits.Length >= 13 AndAlso digits.Length <= 16 AndAlso LuhnValid(digits) Then
                found.Add(digits)
            End If
        Next
        Return found
    End Function

    Public Function LuhnValid(digits As String) As Boolean
        If digits.Length < 13 OrElse Not digits.All(Function(c) Char.IsDigit(c)) Then Return False
        Dim sum = 0
        Dim dbl = False
        For i = digits.Length - 1 To 0 Step -1
            Dim d = AscW(digits(i)) - AscW("0"c)
            If dbl Then
                d *= 2
                If d > 9 Then d -= 9
            End If
            sum += d
            dbl = Not dbl
        Next
        Return sum Mod 10 = 0
    End Function

    ' ---------- フォルダ階層ツリープレビュー (#468) ----------

    ' 展開後の階層をテキストツリーにする。読み取り専用で展開はしない。
    Public Function BuildTreePreview(entries As List(Of ZipEntryInfo)) As String
        Dim sb As New StringBuilder()
        ' ディレクトリのパスの集合を事前に1回だけ構築する。
        ' 以前は葉の判定のたびに entries.Any で全件走査していたため
        ' エントリ数の二乗に比例する時間がかかっていた(N²問題)。
        Dim directoryPaths As New HashSet(Of String)(
            entries.Where(Function(e) e.IsDirectory).
                    Select(Function(e) e.FullName.TrimEnd("/"c)),
            StringComparer.OrdinalIgnoreCase)
        Dim sorted = entries.Select(Function(e) e.FullName.TrimEnd("/"c)).
            Where(Function(p) p <> "").
            OrderBy(Function(p) p, StringComparer.OrdinalIgnoreCase).ToList()
        Dim shown As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For Each path In sorted
            Dim parts = path.Split("/"c)
            For depth = 0 To parts.Length - 1
                Dim partialPath = String.Join("/", parts.Take(depth + 1))
                If Not shown.Add(partialPath) Then Continue For
                Dim isFileLeaf = (depth = parts.Length - 1) AndAlso
                    Not directoryPaths.Contains(path)
                For d = 0 To depth - 1
                    sb.Append("│  ")
                Next
                sb.Append(If(depth = 0, "", "├─ "))
                sb.Append(parts(depth))
                If Not isFileLeaf Then sb.Append("/")
                sb.AppendLine()
            Next
        Next
        Return sb.ToString().TrimEnd()
    End Function

    ' ---------- 低レベル読み取り ----------

    Private Function ReadEntryText(entry As ZipArchiveEntry) As String
        Try
            Using stream = entry.Open()
                Using ms As New MemoryStream()
                    stream.CopyTo(ms)
                    Dim bytes = ms.ToArray()
                    ' BOMがあればそれに従い、なければUTF-8として読む(失敗時は置換)。
                    If bytes.Length >= 3 AndAlso bytes(0) = &HEF AndAlso
                       bytes(1) = &HBB AndAlso bytes(2) = &HBF Then
                        Return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3)
                    End If
                    If bytes.Length >= 2 AndAlso bytes(0) = &HFF AndAlso bytes(1) = &HFE Then
                        Return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2)
                    End If
                    Return Encoding.UTF8.GetString(bytes)
                End Using
            End Using
        Catch
            Return ""
        End Try
    End Function

    Private Function ReadExeFileVersion(entry As ZipArchiveEntry) As String
        Dim tempPath = Path.Combine(Path.GetTempPath(),
                                    "bzc-" & Guid.NewGuid().ToString("N") & ".exe")
        Try
            Using stream = entry.Open()
                Using fs As New FileStream(tempPath, FileMode.CreateNew, FileAccess.Write)
                    stream.CopyTo(fs)
                End Using
            End Using
            Dim info = FileVersionInfo.GetVersionInfo(tempPath)
            Return If(info.FileVersion, "")
        Catch
            Return ""
        Finally
            Try
                If File.Exists(tempPath) Then File.Delete(tempPath)
            Catch
            End Try
        End Try
    End Function

    ' 中央ディレクトリを直接読み、エントリ名ごとのUTF-8フラグ(bit 11)を返す。
    ' ZipArchiveEntryでは取得できないため。読めなければ空を返す。
    Public Function ReadUtf8NameFlags(zipPath As String) As Dictionary(Of String, Boolean)
        Dim flags As New Dictionary(Of String, Boolean)(StringComparer.Ordinal)
        Try
            Dim bytes = File.ReadAllBytes(zipPath)
            If bytes.Length < 22 Then Return flags
            Dim eocd = -1
            For i = bytes.Length - 22 To Math.Max(0, bytes.Length - 22 - 65536) Step -1
                If bytes(i) = &H50 AndAlso bytes(i + 1) = &H4B AndAlso
                   bytes(i + 2) = &H5 AndAlso bytes(i + 3) = &H6 Then
                    eocd = i
                    Exit For
                End If
            Next
            If eocd < 0 Then Return flags
            Dim count = BitConverter.ToUInt16(bytes, eocd + 10)
            Dim offset = BitConverter.ToUInt32(bytes, eocd + 16)
            Dim pos = CInt(offset)
            For n = 0 To count - 1
                If pos + 46 > bytes.Length Then Exit For
                If Not (bytes(pos) = &H50 AndAlso bytes(pos + 1) = &H4B AndAlso
                        bytes(pos + 2) = &H1 AndAlso bytes(pos + 3) = &H2) Then Exit For
                Dim generalFlags = BitConverter.ToUInt16(bytes, pos + 8)
                Dim nameLen = BitConverter.ToUInt16(bytes, pos + 28)
                Dim extraLen = BitConverter.ToUInt16(bytes, pos + 30)
                Dim commentLen = BitConverter.ToUInt16(bytes, pos + 32)
                If pos + 46 + nameLen > bytes.Length Then Exit For
                Dim nameBytes(nameLen - 1) As Byte
                Array.Copy(bytes, pos + 46, nameBytes, 0, nameLen)
                Dim name = Encoding.UTF8.GetString(nameBytes)
                flags(name) = (generalFlags And &H800) <> 0
                pos += 46 + nameLen + extraLen + commentLen
            Next
        Catch
            ' フラグが読めなくても点検自体は続ける。
        End Try
        Return flags
    End Function
End Module
