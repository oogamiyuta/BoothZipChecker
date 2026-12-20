Imports System.IO
Imports System.IO.Compression

' 版違い点検: 2つの出品ZIP(旧版と新版、無料版と有料版など)を
' 展開せずに比較し、片方にだけあるファイルとサイズが変わった
' ファイルを一覧にする。
' 読み取るのは中央ディレクトリのメタデータ(パス・展開後サイズ・
' CRC32)だけで、エントリの中身は開かない。ZIPの修正・再圧縮・
' 展開先への書き出しも行わない読み取り専用処理。
Public Module ZipComparer

    Private Class EntryMeta
        Public Property FullName As String = ""
        Public Property Length As Long
        Public Property Crc32 As UInteger
    End Class

    Public Function Compare(leftZipPath As String, rightZipPath As String,
                            Optional options As CompareOptions = Nothing) As ZipCompareResult
        If options Is Nothing Then options = New CompareOptions()
        Dim result As New ZipCompareResult With {
            .LeftZipPath = leftZipPath,
            .RightZipPath = rightZipPath,
            .LeftZipFileName = Path.GetFileName(leftZipPath),
            .RightZipFileName = Path.GetFileName(rightZipPath),
            .ComparedAt = DateTime.Now,
            .StripTopFolder = options.StripTopFolder}

        Dim leftEntries As List(Of EntryMeta) = Nothing
        Dim rightEntries As List(Of EntryMeta) = Nothing
        Dim leftError = TryReadEntries(leftZipPath, leftEntries)
        If leftError <> "" Then
            result.FatalError = "左のZIP(" & result.LeftZipFileName & ")を読み取れませんでした: " & leftError
            Return result
        End If
        Dim rightError = TryReadEntries(rightZipPath, rightEntries)
        If rightError <> "" Then
            result.FatalError = "右のZIP(" & result.RightZipFileName & ")を読み取れませんでした: " & rightError
            Return result
        End If

        result.LeftFileCount = leftEntries.Count
        result.RightFileCount = rightEntries.Count

        Dim leftPrefix = If(options.StripTopFolder, DetermineTopFolderPrefix(leftEntries), "")
        Dim rightPrefix = If(options.StripTopFolder, DetermineTopFolderPrefix(rightEntries), "")
        result.LeftStrippedPrefix = leftPrefix
        result.RightStrippedPrefix = rightPrefix

        Dim leftMap = BuildMap(leftEntries, leftPrefix, result.LeftDuplicateCount)
        Dim rightMap = BuildMap(rightEntries, rightPrefix, result.RightDuplicateCount)

        ' Windowsのファイル名に合わせ、大文字小文字は区別しない。
        For Each pair In leftMap
            Dim rightMeta As EntryMeta = Nothing
            If Not rightMap.TryGetValue(pair.Key, rightMeta) Then
                result.Diffs.Add(New CompareEntry With {
                    .Kind = CompareDiffKind.OnlyInLeft,
                    .RelativePath = RelativePath(pair.Value.FullName, leftPrefix),
                    .LeftPath = pair.Value.FullName,
                    .LeftLength = pair.Value.Length})
            ElseIf pair.Value.Length <> rightMeta.Length Then
                result.Diffs.Add(New CompareEntry With {
                    .Kind = CompareDiffKind.SizeChanged,
                    .RelativePath = RelativePath(pair.Value.FullName, leftPrefix),
                    .LeftPath = pair.Value.FullName,
                    .RightPath = rightMeta.FullName,
                    .LeftLength = pair.Value.Length,
                    .RightLength = rightMeta.Length})
            ElseIf pair.Value.Crc32 <> rightMeta.Crc32 Then
                result.Diffs.Add(New CompareEntry With {
                    .Kind = CompareDiffKind.ContentChangedSameSize,
                    .RelativePath = RelativePath(pair.Value.FullName, leftPrefix),
                    .LeftPath = pair.Value.FullName,
                    .RightPath = rightMeta.FullName,
                    .LeftLength = pair.Value.Length,
                    .RightLength = rightMeta.Length})
            Else
                result.SameCount += 1
            End If
        Next

        For Each pair In rightMap
            If Not leftMap.ContainsKey(pair.Key) Then
                result.Diffs.Add(New CompareEntry With {
                    .Kind = CompareDiffKind.OnlyInRight,
                    .RelativePath = RelativePath(pair.Value.FullName, rightPrefix),
                    .RightPath = pair.Value.FullName,
                    .RightLength = pair.Value.Length})
            End If
        Next

        result.Diffs = result.Diffs.
            OrderBy(Function(d) CInt(d.Kind)).
            ThenBy(Function(d) d.RelativePath, StringComparer.OrdinalIgnoreCase).
            ToList()
        Return result
    End Function

    ' 全ファイルが1つの最上位フォルダ配下にある場合だけ、その
    ' フォルダ名を返す。ルート直下のファイルや複数のトップが
    ' 混ざる場合は空(取り除くと対応付けが壊れるため)。
    Private Function DetermineTopFolderPrefix(entries As List(Of EntryMeta)) As String
        If entries.Count = 0 Then Return ""
        Dim top As String = Nothing
        For Each entry In entries
            Dim slash = entry.FullName.IndexOf("/"c)
            If slash <= 0 Then Return ""
            Dim segment = entry.FullName.Substring(0, slash)
            If top Is Nothing Then
                top = segment
            ElseIf Not String.Equals(top, segment, StringComparison.OrdinalIgnoreCase) Then
                Return ""
            End If
        Next
        Return If(top, "")
    End Function

    Private Function RelativePath(fullName As String, prefix As String) As String
        If prefix <> "" AndAlso fullName.Length > prefix.Length + 1 AndAlso
           fullName.StartsWith(prefix & "/", StringComparison.OrdinalIgnoreCase) Then
            Return fullName.Substring(prefix.Length + 1)
        End If
        Return fullName
    End Function

    Private Function BuildMap(entries As List(Of EntryMeta), prefix As String,
                              ByRef duplicateCount As Integer) As Dictionary(Of String, EntryMeta)
        Dim map As New Dictionary(Of String, EntryMeta)(StringComparer.OrdinalIgnoreCase)
        duplicateCount = 0
        For Each entry In entries
            Dim key = RelativePath(entry.FullName, prefix)
            If map.ContainsKey(key) Then duplicateCount += 1
            ' 同じパスが複数ある場合は、展開時に上書きされる最後の1件で比べる。
            map(key) = entry
        Next
        Return map
    End Function

    ' 中央ディレクトリだけを読む。エントリの中身は開かないため、
    ' 大きなZIPでも展開も一時ファイル作成も発生しない。
    Private Function TryReadEntries(zipPath As String,
                                    ByRef entries As List(Of EntryMeta)) As String
        entries = New List(Of EntryMeta)()
        If Not File.Exists(zipPath) Then
            Return "ファイルが見つかりません。"
        End If
        Try
            Using fs As New FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read)
                Using archive As New ZipArchive(fs, ZipArchiveMode.Read)
                    For Each entry In archive.Entries
                        Dim isDirectory = entry.FullName.EndsWith("/") OrElse
                                          entry.FullName.EndsWith("\") OrElse entry.Name = ""
                        If isDirectory Then Continue For
                        entries.Add(New EntryMeta With {
                            .FullName = entry.FullName.Replace("\"c, "/"c),
                            .Length = entry.Length,
                            .Crc32 = entry.Crc32})
                    Next
                End Using
            End Using
            Return ""
        Catch ex As InvalidDataException
            Return "ZIPとして読み取れませんでした(" & ex.Message & ")。"
        Catch ex As Exception
            Return "読み取りに失敗しました(" & ex.Message & ")。"
        End Try
    End Function
End Module
