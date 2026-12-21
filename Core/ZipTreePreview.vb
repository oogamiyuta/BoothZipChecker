Imports System.IO
Imports System.IO.Compression
Imports System.Text

' ZIP展開後のフォルダ階層ツリープレビュー (hub task 305)。
' ZIPを展開せず、中央ディレクトリのエントリ一覧だけから階層ツリーを
' 組み立て、二重フォルダ・入れ子ZIP・空フォルダ・深すぎる階層を
' 出品前に警告する。読み取り専用: 対象ZIPへの書き込みは行わない。

Public Class ZipTreeNode
    Public Property Name As String = ""
    Public Property FullPath As String = ""
    Public Property IsDirectory As Boolean
    Public Property Length As Long
    ' ZIP内にフォルダエントリとして明示的に収録されていたか。
    ' ファイルのパスから自動生成した中間フォルダは False。
    Public Property IsExplicit As Boolean
    Public Property Children As New List(Of ZipTreeNode)

    Public ReadOnly Property Depth As Integer
        Get
            If FullPath = "" Then Return 0
            Return FullPath.TrimEnd("/"c).Split("/"c).Length
        End Get
    End Property
End Class

Public Class ZipTreePreviewResult
    Public Property ZipPath As String = ""
    Public Property ZipFileName As String = ""
    Public Property Roots As New List(Of ZipTreeNode)
    Public Property Issues As New List(Of Finding)
    Public Property MaxDepth As Integer
    Public Property FolderCount As Integer
    Public Property FileCount As Integer
    Public Property FatalError As String = ""

    Public ReadOnly Property TreeText As String
        Get
            Return ZipTreePreviewer.RenderTree(Me)
        End Get
    End Property
End Class

Public Module ZipTreePreviewer

    ' これより深い階層は、展開先のパス長制限にも触れやすいため警告する。
    Public Const MaxRecommendedDepth As Integer = 8

    ' エントリ一覧(ZipInspectorが収集したもの)からツリーを組み立てる。
    Public Function Build(entries As List(Of ZipEntryInfo),
                          Optional zipFileName As String = "") As ZipTreePreviewResult
        Dim result As New ZipTreePreviewResult With {.ZipFileName = zipFileName}
        Dim byPath As New Dictionary(Of String, ZipTreeNode)(StringComparer.OrdinalIgnoreCase)

        For Each entry In entries
            Dim normalized = entry.FullName.Replace("\"c, "/"c).TrimStart("/"c)
            If normalized = "" Then Continue For
            Dim isDir = entry.IsDirectory OrElse normalized.EndsWith("/")
            Dim segments = normalized.TrimEnd("/"c).Split("/"c).
                Where(Function(s) s <> "").ToArray()
            If segments.Length = 0 Then Continue For
            result.MaxDepth = Math.Max(result.MaxDepth, segments.Length)

            ' 親フォルダを必要に応じて生成しながら辿る。
            Dim currentPath = ""
            Dim parent As ZipTreeNode = Nothing
            For i = 0 To segments.Length - 1
                currentPath = If(i = 0, segments(i), currentPath & "/" & segments(i))
                Dim isLast = (i = segments.Length - 1)
                Dim node As ZipTreeNode = Nothing
                If Not byPath.TryGetValue(currentPath, node) Then
                    node = New ZipTreeNode With {
                        .Name = segments(i),
                        .FullPath = currentPath,
                        .IsDirectory = (Not isLast) OrElse isDir}
                    byPath(currentPath) = node
                    If parent Is Nothing Then
                        result.Roots.Add(node)
                    Else
                        parent.Children.Add(node)
                    End If
                End If
                If isLast Then
                    If isDir Then
                        node.IsDirectory = True
                        node.IsExplicit = True
                    Else
                        node.Length = entry.Length
                    End If
                End If
                parent = node
            Next
        Next

        SortNodes(result.Roots)
        CountNodes(result.Roots, result)
        Analyze(result)
        Return result
    End Function

    ' ZIPファイルから直接プレビューを作る(単体利用・SelfTest用)。
    Public Function BuildFromZip(zipPath As String) As ZipTreePreviewResult
        Dim result As New ZipTreePreviewResult With {
            .ZipPath = zipPath, .ZipFileName = Path.GetFileName(zipPath)}
        If Not File.Exists(zipPath) Then
            result.FatalError = "ファイルが見つかりません。"
            Return result
        End If
        Try
            Dim entries As New List(Of ZipEntryInfo)
            Using fs As New FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read)
                Using archive As New ZipArchive(fs, ZipArchiveMode.Read)
                    For Each entry In archive.Entries
                        entries.Add(New ZipEntryInfo With {
                            .FullName = entry.FullName.Replace("\"c, "/"c),
                            .Name = entry.Name,
                            .Length = entry.Length,
                            .IsDirectory = entry.FullName.EndsWith("/") OrElse
                                           entry.FullName.EndsWith("\") OrElse entry.Name = ""})
                    Next
                End Using
            End Using
            Dim built = Build(entries, result.ZipFileName)
            built.ZipPath = zipPath
            Return built
        Catch ex As Exception
            result.FatalError = "ZIPとして読み取れませんでした(" & ex.Message & ")。"
            Return result
        End Try
    End Function

    Private Sub SortNodes(nodes As List(Of ZipTreeNode))
        nodes.Sort(Function(a, b)
                       If a.IsDirectory <> b.IsDirectory Then
                           Return If(a.IsDirectory, -1, 1)
                       End If
                       Return String.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase)
                   End Function)
        For Each node In nodes
            SortNodes(node.Children)
        Next
    End Sub

    Private Sub CountNodes(nodes As List(Of ZipTreeNode), result As ZipTreePreviewResult)
        For Each node In nodes
            If node.IsDirectory Then
                result.FolderCount += 1
            Else
                result.FileCount += 1
            End If
            CountNodes(node.Children, result)
        Next
    End Sub

    ' ---------- 点検 ----------

    Private Sub Analyze(result As ZipTreePreviewResult)
        ' 先頭フォルダが1つだけで、その中身もフォルダ1つだけなら二重フォルダ。
        ' 同名の場合は下の同名チェックでも拾うため、ここでは異なる名前の
        ' ときだけ追加で報告し、二重報告を避ける。
        If result.Roots.Count = 1 AndAlso result.Roots(0).IsDirectory Then
            Dim top = result.Roots(0)
            If top.Children.Count = 1 AndAlso top.Children(0).IsDirectory AndAlso
               Not String.Equals(top.Name, top.Children(0).Name,
                                 StringComparison.OrdinalIgnoreCase) Then
                AddIssue(result, top.FullPath & "/" & top.Children(0).Name & "/",
                         "フォルダが二重になっています(先頭フォルダ「" & top.Name &
                         "」の中にフォルダ「" & top.Children(0).Name & "」が1つだけ入っています)。",
                         "展開したときに余分な階層ができないよう、1階層にまとめて圧縮し直してください。")
            End If
        End If
        AnalyzeNodes(result.Roots, result)
    End Sub

    Private Sub AnalyzeNodes(nodes As List(Of ZipTreeNode), result As ZipTreePreviewResult)
        For Each node In nodes
            If node.IsDirectory Then
                ' 同名フォルダの入れ子 (例: SampleTool/SampleTool/)
                For Each child In node.Children.Where(Function(c) c.IsDirectory)
                    If String.Equals(node.Name, child.Name,
                                     StringComparison.OrdinalIgnoreCase) Then
                        AddIssue(result, child.FullPath & "/",
                                 "同名フォルダが二重になっています(" &
                                 node.FullPath & "/" & child.Name & "/)。先頭フォルダ名と" &
                                 "内包フォルダ名が一致しています。",
                                 "展開したときに余分な階層ができないよう、1階層にまとめて圧縮し直してください。")
                    End If
                Next
                ' 空フォルダ: 明示エントリがあり、子が1件もない。
                If node.IsExplicit AndAlso node.Children.Count = 0 Then
                    AddIssue(result, node.FullPath & "/",
                             "空フォルダが入っています(階層プレビューで中身が空です)。",
                             "不要なら削除して圧縮し直してください。必要な場合は理由をREADMEに書いてください。")
                End If
            Else
                ' 入れ子ZIP: 拡張子 .zip のファイルエントリ。
                If node.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) Then
                    AddIssue(result, node.FullPath,
                             "入れ子ZIP(" & node.Name & ")が入っています。" &
                             "中身はこのZIPの階層プレビューには展開されません。",
                             "意図した同梱(素材パック等)なら問題ありません。" &
                             "旧版ZIPの入れ忘れでないか確認し、購入者が二重に展開する手間を考えてください。")
                End If
            End If
            ' 深すぎる階層 (フォルダ・ファイル共通、末端だけを対象にするため
            ' 子を持つフォルダは子の側で判定する)。
            If node.Depth > MaxRecommendedDepth AndAlso
               (Not node.IsDirectory OrElse node.Children.Count = 0) Then
                AddIssue(result, node.FullPath & If(node.IsDirectory, "/", ""),
                         "階層が深すぎます(深さ" & node.Depth & "、推奨は" &
                         MaxRecommendedDepth & "階層まで)。",
                         "フォルダ階層を浅くしてください。展開先のパスが長くなり、" &
                         "Windowsで開けなくなることがあります。")
            End If
            AnalyzeNodes(node.Children, result)
        Next
    End Sub

    Private Sub AddIssue(result As ZipTreePreviewResult, target As String,
                         message As String, suggestion As String)
        If result.Issues.Any(Function(f) f.Target = target AndAlso f.Message = message) Then Return
        result.Issues.Add(New Finding With {
            .Category = "階層プレビュー", .Severity = FindingSeverity.Warning,
            .Target = target, .Message = message, .Suggestion = suggestion})
    End Sub

    ' ---------- ツリー描画 ----------

    Public Function RenderTree(result As ZipTreePreviewResult) As String
        If result Is Nothing Then Return ""
        Dim sb As New StringBuilder()
        sb.AppendLine(If(result.ZipFileName = "", "(ZIP)", result.ZipFileName))
        RenderNodes(result.Roots, "", sb)
        Return sb.ToString().TrimEnd()
    End Function

    Private Sub RenderNodes(nodes As List(Of ZipTreeNode), prefix As String,
                            sb As StringBuilder)
        For i = 0 To nodes.Count - 1
            Dim node = nodes(i)
            Dim isLast = (i = nodes.Count - 1)
            Dim branch = If(isLast, "└── ", "├── ")
            Dim label = node.Name & If(node.IsDirectory, "/", "")
            If Not node.IsDirectory AndAlso node.Length > 0 Then
                label &= " (" & node.Length & " B)"
            End If
            sb.AppendLine(prefix & branch & label)
            If node.Children.Count > 0 Then
                RenderNodes(node.Children,
                            prefix & If(isLast, "    ", "│   "), sb)
            End If
        Next
    End Sub
End Module
