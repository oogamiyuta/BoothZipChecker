Imports System.IO
Imports System.IO.Compression

' 展開テスト(読み取りテスト): ZIP内の全ファイルを実際に最後まで
' 読み取り、CRC32の不一致や途中で壊れているファイルを名指しで検出する。
' 中央ディレクトリのメタデータだけを見る点検では、データ本体が
' 壊れていても見逃すため、出品前の最終確認として実読みを行う。
' 読み取り専用: エントリはメモリ上へ読み捨てるだけで、対象ZIPや
' 展開先への書き込みは一切行わない。
Public Module ZipReadTester

    Private ReadOnly CrcTable As UInteger() = BuildCrcTable()

    Private Function BuildCrcTable() As UInteger()
        Dim table(255) As UInteger
        For i = 0 To 255
            Dim crc = CUInt(i)
            For j = 0 To 7
                If (crc And 1UI) <> 0UI Then
                    crc = (crc >> 1) Xor &HEDB88320UI
                Else
                    crc = crc >> 1
                End If
            Next
            table(i) = crc
        Next
        Return table
    End Function

    ' ZIPで使われるCRC32(IEEE)を計算する。SelfTestの既知値検証用にも公開する。
    Public Function ComputeCrc32(data As Byte()) As UInteger
        Dim crc = &HFFFFFFFFUI
        For Each b In data
            crc = UpdateCrc(crc, b)
        Next
        Return crc Xor &HFFFFFFFFUI
    End Function

    Private Function UpdateCrc(crc As UInteger, b As Byte) As UInteger
        Return CrcTable(CInt((crc Xor CUInt(b)) And &HFFUI)) Xor (crc >> 8)
    End Function

    Public Function Test(zipPath As String) As ZipReadTestResult
        Dim result As New ZipReadTestResult With {
            .ZipPath = zipPath,
            .ZipFileName = Path.GetFileName(zipPath),
            .TestedAt = DateTime.Now}

        If Not File.Exists(zipPath) Then
            result.FatalError = "ファイルが見つかりません。"
            Return result
        End If

        Try
            Using fs As New FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read)
                Using archive As New ZipArchive(fs, ZipArchiveMode.Read)
                    For Each entry In archive.Entries
                        Dim isDirectory = entry.FullName.EndsWith("/") OrElse
                                          entry.FullName.EndsWith("\") OrElse entry.Name = ""
                        If isDirectory Then Continue For
                        result.Entries.Add(TestEntry(entry))
                    Next
                End Using
            End Using
        Catch ex As InvalidDataException
            result.FatalError = "ZIPとして読み取れませんでした(" & ex.Message & ")。"
        Catch ex As Exception
            result.FatalError = "読み取りに失敗しました(" & ex.Message & ")。"
        End Try
        Return result
    End Function

    ' 1エントリを最後まで読み捨て、読み取り量とCRC32を記録値と照合する。
    ' 途中で例外が出た場合も、そのファイル名で失敗として記録し、
    ' 残りのエントリのテストは続ける。
    Private Function TestEntry(entry As ZipArchiveEntry) As ReadTestEntryResult
        Dim item As New ReadTestEntryResult With {
            .FullName = entry.FullName.Replace("\"c, "/"c),
            .Length = entry.Length,
            .ExpectedCrc32 = entry.Crc32}
        Try
            Dim crc = &HFFFFFFFFUI
            Dim total As Long = 0
            Using stream = entry.Open()
                Dim buffer(81919) As Byte
                Dim read = stream.Read(buffer, 0, buffer.Length)
                While read > 0
                    For i = 0 To read - 1
                        crc = UpdateCrc(crc, buffer(i))
                    Next
                    total += read
                    read = stream.Read(buffer, 0, buffer.Length)
                End While
            End Using
            item.BytesRead = total
            item.Crc32 = crc Xor &HFFFFFFFFUI
            If total <> entry.Length Then
                item.ErrorMessage = "読み取れた量が記録と一致しません" &
                    "(記録 " & entry.Length & " バイト / 実測 " & total & " バイト)。"
            ElseIf item.Crc32 <> entry.Crc32 Then
                item.ErrorMessage = "CRC32が一致しません" &
                    "(記録 " & entry.Crc32.ToString("X8") &
                    " / 実測 " & item.Crc32.ToString("X8") & ")。"
            Else
                item.Success = True
            End If
        Catch ex As Exception
            item.BytesRead = 0
            item.ErrorMessage = "読み取り中にエラーが発生しました(" & ex.Message & ")。"
        End Try
        Return item
    End Function
End Module
