' BOOTH出品ZIP点検: 点検結果モデル。
' 点検は読み取り専用で、ZIPの修正・再圧縮は行わない。

Public Enum FindingSeverity
    Info = 0
    Warning = 1
    [Error] = 2
End Enum

Public Class Finding
    Public Property Category As String = ""
    Public Property Severity As FindingSeverity = FindingSeverity.Info
    Public Property Target As String = ""
    Public Property Message As String = ""
    Public Property Suggestion As String = ""

    Public ReadOnly Property SeverityLabel As String
        Get
            Select Case Severity
                Case FindingSeverity.Error : Return "エラー"
                Case FindingSeverity.Warning : Return "警告"
                Case Else : Return "情報"
            End Select
        End Get
    End Property

    ' 差分比較(有料版)用の安定キー。秘密らしき文字列はマスク済みの
    ' Messageしか入らないため、キーにも生の値は含まれない。
    Public ReadOnly Property Key As String
        Get
            Return Category & "|" & SeverityLabel & "|" & Target & "|" & Message
        End Get
    End Property
End Class

Public Class ZipEntryInfo
    Public Property FullName As String = ""
    Public Property Name As String = ""
    Public Property Length As Long
    Public Property IsDirectory As Boolean
    Public Property HasUtf8NameFlag As Boolean?
    ' ZIP仕様の区切りは "/"。 "\" 区切りはツールによって展開結果が変わる。
    Public Property UsesBackslashSeparator As Boolean
End Class

Public Class VersionMention
    Public Property Source As String = ""
    Public Property Version As String = ""
End Class

Public Class InspectionOptions
    ' 期待する版数(空なら照合しない)。有料版プリセットから渡される。
    Public Property ExpectedVersion As String = ""
    ' 容量上限(バイト)。0以下ならその照合をしない。
    ' 既定はBOOTHのファイルサイズ上限の目安(総容量500MB / 個別200MB)。
    ' プリセット等から差し替えて変更できる。
    Public Property MaxTotalBytes As Long = DefaultMaxTotalBytes
    Public Property MaxFileBytes As Long = DefaultMaxFileBytes

    Public Const DefaultMaxTotalBytes As Long = 500L * 1024 * 1024
    Public Const DefaultMaxFileBytes As Long = 200L * 1024 * 1024
    ' 必須ファイル名(部分一致、大文字小文字を区別しない)。
    Public Property RequiredFilePatterns As New List(Of String)
    ' 必須同梱ファイルのパターン一覧(hub 354)。1件が1種類の必須ファイルを表し、
    ' 「表示名:候補1|候補2|...」の形式で、ファイル名が候補のどれかを
    ' 含んでいれば同梱ありとみなす(部分一致、大文字小文字を区別しない)。
    ' 「:」がなければ全体がそのまま候補になる。プリセット等から編集できる。
    Public Property BundledRequiredPatterns As New List(Of String)(
        DefaultBundledRequiredPatterns)

    Public Shared ReadOnly DefaultBundledRequiredPatterns As String() = {
        "README:readme|読んで|はじめに|最初に|manual",
        "利用規約/ライセンス:利用規約|ライセンス|使用許諾|license|licence|eula|copying"}
    ' 混入チェックから除外するパターン(部分一致)。
    Public Property IgnorePatterns As New List(Of String)
    ' カスタム混入ルール(ワイルドカード * ? 、パス全体かファイル名に一致)。
    ' 有料版のカテゴリ別プロファイルから渡される。
    Public Property ForbiddenPatterns As New List(Of String)
    ' 許容拡張子(例: .png)。空なら制限なし。有料版プロファイルから渡される。
    Public Property AllowedExtensions As New List(Of String)
End Class

Public Class InspectionResult
    Public Property ZipPath As String = ""
    Public Property ZipFileName As String = ""
    Public Property InspectedAt As DateTime = DateTime.Now
    Public Property Entries As New List(Of ZipEntryInfo)
    Public Property Findings As New List(Of Finding)
    Public Property Versions As New List(Of VersionMention)
    Public Property FatalError As String = ""
    ' 展開テスト(読み取りテスト)の結果。ZipInspectorがZipReadTesterで埋める。
    Public Property ReadTest As ZipReadTestResult
    ' 展開後のフォルダ階層ツリープレビュー(テキスト)。ZipInspectorが埋める。
    Public Property TreePreview As String = ""
    ' 入れ子になっている圧縮ファイルの件数。
    Public ReadOnly Property NestedArchiveCount As Integer
        Get
            Return Entries.Where(Function(e) Not e.IsDirectory AndAlso
                ZipInspector.IsNestedArchiveFileName(e.Name)).Count()
        End Get
    End Property

    Public ReadOnly Property ErrorCount As Integer
        Get
            Return Findings.Where(Function(f) f.Severity = FindingSeverity.Error).Count()
        End Get
    End Property

    Public ReadOnly Property WarningCount As Integer
        Get
            Return Findings.Where(Function(f) f.Severity = FindingSeverity.Warning).Count()
        End Get
    End Property

    Public ReadOnly Property InfoCount As Integer
        Get
            Return Findings.Where(Function(f) f.Severity = FindingSeverity.Info).Count()
        End Get
    End Property

    Public ReadOnly Property FileCount As Integer
        Get
            Return Entries.Where(Function(e) Not e.IsDirectory).Count()
        End Get
    End Property

    Public ReadOnly Property TotalBytes As Long
        Get
            Return Entries.Sum(Function(e) e.Length)
        End Get
    End Property

    Public Sub Add(category As String, severity As FindingSeverity, target As String,
                   message As String, suggestion As String)
        Findings.Add(New Finding With {
            .Category = category, .Severity = severity, .Target = target,
            .Message = message, .Suggestion = suggestion})
    End Sub
End Class

' ---------- 版違い点検(2つのZIPの比較) ----------

Public Enum CompareDiffKind
    OnlyInLeft = 0
    OnlyInRight = 1
    SizeChanged = 2
    ' サイズは同じだがCRC32が違う(中身が変わっている)。
    ContentChangedSameSize = 3
    Same = 4
End Enum

Public Class CompareOptions
    ' 各ZIPで全ファイルが1つの最上位フォルダ配下にある場合、その
    ' フォルダ名を取り除いて比較する(旧版/新版でフォルダ名だけが
    ' 違う場合でも中身同士を対応付けられる)。
    Public Property StripTopFolder As Boolean = True
End Class

Public Class CompareEntry
    Public Property Kind As CompareDiffKind
    ' 比較キーとして使った相対パス(接頭辞除去後)。
    Public Property RelativePath As String = ""
    ' ZIP内の元のパス(片方にない場合は空)。
    Public Property LeftPath As String = ""
    Public Property RightPath As String = ""
    Public Property LeftLength As Long?
    Public Property RightLength As Long?

    Public ReadOnly Property KindLabel As String
        Get
            Select Case Kind
                Case CompareDiffKind.OnlyInLeft : Return "左だけにある"
                Case CompareDiffKind.OnlyInRight : Return "右だけにある"
                Case CompareDiffKind.SizeChanged : Return "サイズ変更"
                Case CompareDiffKind.ContentChangedSameSize : Return "サイズ同じ・内容変更"
                Case Else : Return "同じ"
            End Select
        End Get
    End Property

    ' 右 - 左(両方にある場合のみ)。それ以外はNothing。
    Public ReadOnly Property SizeDelta As Long?
        Get
            If LeftLength.HasValue AndAlso RightLength.HasValue Then
                Return RightLength.Value - LeftLength.Value
            End If
            Return Nothing
        End Get
    End Property
End Class

Public Class ZipCompareResult
    Public Property LeftZipPath As String = ""
    Public Property RightZipPath As String = ""
    Public Property LeftZipFileName As String = ""
    Public Property RightZipFileName As String = ""
    Public Property ComparedAt As DateTime = DateTime.Now
    Public Property StripTopFolder As Boolean
    ' 実際に取り除いた最上位フォルダ名(取り除かなかった場合は空)。
    Public Property LeftStrippedPrefix As String = ""
    Public Property RightStrippedPrefix As String = ""
    Public Property LeftFileCount As Integer
    Public Property RightFileCount As Integer
    ' 同じZIP内に同じパスが複数あった件数(最後の1件で比較した)。
    Public Property LeftDuplicateCount As Integer
    Public Property RightDuplicateCount As Integer
    ' 差分だけ(同じファイルは含まない)。SameCountに件数だけ残す。
    Public Property Diffs As New List(Of CompareEntry)
    Public Property SameCount As Integer
    Public Property FatalError As String = ""

    Public ReadOnly Property OnlyInLeftCount As Integer
        Get
            Return Diffs.Where(Function(d) d.Kind = CompareDiffKind.OnlyInLeft).Count()
        End Get
    End Property

    Public ReadOnly Property OnlyInRightCount As Integer
        Get
            Return Diffs.Where(Function(d) d.Kind = CompareDiffKind.OnlyInRight).Count()
        End Get
    End Property

    Public ReadOnly Property SizeChangedCount As Integer
        Get
            Return Diffs.Where(Function(d) d.Kind = CompareDiffKind.SizeChanged).Count()
        End Get
    End Property

    Public ReadOnly Property ContentChangedSameSizeCount As Integer
        Get
            Return Diffs.Where(Function(d) d.Kind = CompareDiffKind.ContentChangedSameSize).Count()
        End Get
    End Property
End Class
' ---------- 展開テスト(読み取りテスト) ----------

Public Class ReadTestEntryResult
    Public Property FullName As String = ""
    ' ZIPに記録された展開後サイズ。
    Public Property Length As Long
    ' 実際に最後まで読み取れたバイト数。
    Public Property BytesRead As Long
    ' 実際に読み取ったデータから計算したCRC32。
    Public Property Crc32 As UInteger
    ' ZIPに記録されたCRC32。
    Public Property ExpectedCrc32 As UInteger
    Public Property Success As Boolean
    ' 失敗理由(CRC不一致、読み取り量不一致、例外メッセージ)。
    Public Property ErrorMessage As String = ""
End Class

Public Class ZipReadTestResult
    Public Property ZipPath As String = ""
    Public Property ZipFileName As String = ""
    Public Property TestedAt As DateTime = DateTime.Now
    ' ファイルエントリだけ(フォルダエントリは含まない)。
    Public Property Entries As New List(Of ReadTestEntryResult)
    Public Property FatalError As String = ""

    Public ReadOnly Property TotalCount As Integer
        Get
            Return Entries.Count
        End Get
    End Property

    Public ReadOnly Property PassedCount As Integer
        Get
            Return Entries.Where(Function(e) e.Success).Count()
        End Get
    End Property

    Public ReadOnly Property FailedCount As Integer
        Get
            Return Entries.Where(Function(e) Not e.Success).Count()
        End Get
    End Property

    Public ReadOnly Property AllPassed As Boolean
        Get
            Return FatalError = "" AndAlso FailedCount = 0
        End Get
    End Property
End Class
