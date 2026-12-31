Imports System.Drawing
Imports System.IO
Imports System.Windows.Forms

' 無料版メイン画面: ZIP1件の点検、2つのZIPの版違い点検と
' レポート書き出し。
' 有料版はこの画面を継承し、下部パネルに有料機能を追加する。
Public Class MainForm
    Inherits Form

    Protected ReadOnly ZipPathBox As New TextBox()
    Protected ReadOnly CompareZipPathBox As New TextBox()
    Protected ReadOnly StripTopFolderCheck As New CheckBox()
    Protected ReadOnly SummaryLabel As New Label()
    Protected ReadOnly FindingsGrid As New DataGridView()
    Protected ReadOnly ReportBox As New TextBox()
    Protected LastResult As InspectionResult
    Protected LastCompareResult As ZipCompareResult
    Private BatchResults As List(Of InspectionResult)

    Public Sub New()
        Text = "BOOTH出品ZIP点検 (" & EditionGate.DisplayName & ")"
        Width = 980
        Height = 680
        MinimumSize = New Size(760, 520)
        StartPosition = FormStartPosition.CenterScreen
        AllowDrop = True

        Dim topPanel As New Panel With {.Dock = DockStyle.Top, .Height = 288, .Padding = New Padding(10)}
        Dim guide As New Label With {
            .Text = "出品予定ZIPを選ぶか、ドラッグ&ドロップしてください(読み取り専用)。" &
                    "2件まとめて落とすと版違い点検になります。",
            .Dock = DockStyle.Top, .Height = 22}
        ZipPathBox.Dock = DockStyle.Top
        ZipPathBox.ReadOnly = True
        ZipPathBox.PlaceholderText = "ZIPファイルのパス(左: 新版/有料版など)"

        Dim buttonRow As New FlowLayoutPanel With {
            .Dock = DockStyle.Top, .Height = 34, .Padding = New Padding(0, 4, 0, 0)}
        Dim selectButton As New Button With {.Text = "ZIPを選ぶ", .Width = 110, .Height = 28}
        AddHandler selectButton.Click, AddressOf OnSelectZip
        Dim inspectButton As New Button With {.Text = "点検する", .Width = 110, .Height = 28}
        AddHandler inspectButton.Click, AddressOf OnInspect
        Dim exportTextButton As New Button With {.Text = "レポート保存(テキスト)", .Width = 170, .Height = 28}
        AddHandler exportTextButton.Click, Sub() ExportReport(csv:=False)
        Dim exportCsvButton As New Button With {.Text = "レポート保存(CSV)", .Width = 150, .Height = 28}
        AddHandler exportCsvButton.Click, Sub() ExportReport(csv:=True)
        buttonRow.Controls.AddRange({selectButton, inspectButton, exportTextButton, exportCsvButton})

        Dim compareGuide As New Label With {
            .Text = "版違い点検: 比較先ZIP(右: 旧版/無料版など)と展開せずに比較します。",
            .Dock = DockStyle.Top, .Height = 22}
        CompareZipPathBox.Dock = DockStyle.Top
        CompareZipPathBox.ReadOnly = True
        CompareZipPathBox.PlaceholderText = "比較先ZIPファイルのパス(右)"

        ' 最小幅(760px)でもボタンが隠れないよう、比較操作は2行に分ける。
        Dim compareRow As New FlowLayoutPanel With {
            .Dock = DockStyle.Top, .Height = 34, .Padding = New Padding(0, 4, 0, 0),
            .WrapContents = False}
        Dim selectCompareButton As New Button With {.Text = "比較先ZIPを選ぶ", .Width = 140, .Height = 28}
        AddHandler selectCompareButton.Click, AddressOf OnSelectCompareZip
        Dim compareButton As New Button With {.Text = "版違い点検する", .Width = 130, .Height = 28}
        AddHandler compareButton.Click, AddressOf OnCompare
        StripTopFolderCheck.Text = "最上位フォルダ名を取り除いて比較"
        StripTopFolderCheck.Checked = True
        StripTopFolderCheck.Width = 250
        StripTopFolderCheck.Height = 28
        compareRow.Controls.AddRange({selectCompareButton, compareButton, StripTopFolderCheck})

        Dim compareExportRow As New FlowLayoutPanel With {
            .Dock = DockStyle.Top, .Height = 34, .Padding = New Padding(0, 4, 0, 0),
            .WrapContents = False}
        Dim exportCompareTextButton As New Button With {
            .Text = "比較レポート保存(テキスト)", .Width = 200, .Height = 28}
        AddHandler exportCompareTextButton.Click, Sub() ExportCompareReport(csv:=False)
        Dim exportCompareCsvButton As New Button With {
            .Text = "比較レポート保存(CSV)", .Width = 180, .Height = 28}
        AddHandler exportCompareCsvButton.Click, Sub() ExportCompareReport(csv:=True)
        compareExportRow.Controls.AddRange({exportCompareTextButton, exportCompareCsvButton})

        ' Hub485: 点検済みZIPの構成リストを商品説明用にコピーする行。
        Dim listRow As New FlowLayoutPanel With {
            .Dock = DockStyle.Top, .Height = 34, .Padding = New Padding(0, 4, 0, 0),
            .WrapContents = False}
        Dim copyTextListButton As New Button With {
            .Text = "構成リストをコピー(テキスト)", .Width = 190, .Height = 28}
        AddHandler copyTextListButton.Click, Sub() CopyContentsList(markdown:=False)
        Dim copyMarkdownListButton As New Button With {
            .Text = "構成リストをコピー(Markdown)", .Width = 200, .Height = 28}
        AddHandler copyMarkdownListButton.Click, Sub() CopyContentsList(markdown:=True)
        listRow.Controls.AddRange({copyTextListButton, copyMarkdownListButton})

        Dim batchRow As New FlowLayoutPanel With {
            .Dock = DockStyle.Top, .Height = 34, .Padding = New Padding(0, 4, 0, 0),
            .WrapContents = False}
        Dim batchButton As New Button With {.Text = "フォルダを一括点検", .Width = 150, .Height = 28}
        AddHandler batchButton.Click, AddressOf OnBatchInspect
        Dim batchCsvButton As New Button With {.Text = "一括結果をCSV保存", .Width = 150, .Height = 28}
        AddHandler batchCsvButton.Click, AddressOf OnExportBatchCsv
        batchRow.Controls.AddRange({batchButton, batchCsvButton})

        ' Dock=Topは後から追加したものが上になるため、逆順に追加する。
        topPanel.Controls.Add(batchRow)
        topPanel.Controls.Add(compareExportRow)
        topPanel.Controls.Add(compareRow)
        topPanel.Controls.Add(CompareZipPathBox)
        topPanel.Controls.Add(compareGuide)
        topPanel.Controls.Add(listRow)
        topPanel.Controls.Add(buttonRow)
        topPanel.Controls.Add(ZipPathBox)
        topPanel.Controls.Add(guide)

        SummaryLabel.Dock = DockStyle.Top
        SummaryLabel.Height = 26
        SummaryLabel.Padding = New Padding(10, 4, 10, 0)
        SummaryLabel.Text = "未点検"

        FindingsGrid.Dock = DockStyle.Fill
        FindingsGrid.ReadOnly = True
        FindingsGrid.AllowUserToAddRows = False
        FindingsGrid.AllowUserToDeleteRows = False
        FindingsGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect
        FindingsGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
        FindingsGrid.Columns.Add("severity", "重要度")
        FindingsGrid.Columns.Add("category", "分類")
        FindingsGrid.Columns.Add("target", "対象")
        FindingsGrid.Columns.Add("message", "内容")
        FindingsGrid.Columns.Add("suggestion", "直し方候補")
        FindingsGrid.Columns(0).FillWeight = 55
        FindingsGrid.Columns(1).FillWeight = 75
        FindingsGrid.Columns(2).FillWeight = 150
        FindingsGrid.Columns(3).FillWeight = 260
        FindingsGrid.Columns(4).FillWeight = 260
        AddHandler FindingsGrid.SelectionChanged, AddressOf OnFindingSelected

        ReportBox.Dock = DockStyle.Bottom
        ReportBox.Height = 150
        ReportBox.Multiline = True
        ReportBox.ReadOnly = True
        ReportBox.ScrollBars = ScrollBars.Vertical
        ReportBox.Font = New Font("Consolas", 9)

        Controls.Add(FindingsGrid)
        Controls.Add(ReportBox)
        Controls.Add(SummaryLabel)
        Controls.Add(topPanel)

        Dim extra = CreateExtraPanel()
        If extra IsNot Nothing Then
            extra.Dock = DockStyle.Bottom
            Controls.Add(extra)
            extra.BringToFront()
        ElseIf Not EditionGate.IsPro Then
            Dim proGuide As New Label With {
                .Dock = DockStyle.Bottom, .Height = 24,
                .Padding = New Padding(10, 4, 10, 0),
                .Text = "有料版: 商品別プリセット / 複数ZIP一括 / 前回との差分比較(履歴から自動) / 点検履歴 / 同梱物一覧生成"}
            Controls.Add(proGuide)
            proGuide.BringToFront()
        End If

        AddHandler DragEnter, Sub(sender, e)
                                  If e.Data.GetDataPresent(DataFormats.FileDrop) Then
                                      e.Effect = DragDropEffects.Copy
                                  End If
                              End Sub
        AddHandler DragDrop, AddressOf HandleDragDrop
    End Sub

    ' 有料版が下部パネルを追加するためのフック(無料版はNothing)。
    Protected Overridable Function CreateExtraPanel() As Control
        Return Nothing
    End Function

    ' 有料版プリセット等の点検オプション(無料版は既定)。
    Protected Overridable Function BuildOptions() As InspectionOptions
        Return New InspectionOptions()
    End Function

    ' 点検完了時のフック(有料版の履歴保存など)。
    Protected Overridable Sub OnInspected(result As InspectionResult)
    End Sub

    Protected Sub SetZipPath(path As String)
        ZipPathBox.Text = path
    End Sub

    Protected Function CurrentZipPath() As String
        Return ZipPathBox.Text.Trim()
    End Function

    Protected Sub SetCompareZipPath(path As String)
        CompareZipPathBox.Text = path
    End Sub

    Protected Function CurrentCompareZipPath() As String
        Return CompareZipPathBox.Text.Trim()
    End Function

    Private Sub OnSelectZip(sender As Object, e As EventArgs)
        Using dialog As New OpenFileDialog()
            dialog.Filter = "ZIPファイル (*.zip)|*.zip|すべてのファイル (*.*)|*.*"
            dialog.Title = "出品予定ZIPを選んでください"
            If dialog.ShowDialog(Me) = DialogResult.OK Then
                SetZipPath(dialog.FileName)
                RunInspection()
            End If
        End Using
    End Sub

    Private Sub HandleDragDrop(sender As Object, e As DragEventArgs)
        Dim files = TryCast(e.Data.GetData(DataFormats.FileDrop), String())
        If files IsNot Nothing AndAlso files.Length >= 2 Then
            SetZipPath(files(0))
            SetCompareZipPath(files(1))
            RunCompare()
        ElseIf files IsNot Nothing AndAlso files.Length > 0 Then
            SetZipPath(files(0))
            RunInspection()
        End If
    End Sub

    Private Sub OnSelectCompareZip(sender As Object, e As EventArgs)
        Using dialog As New OpenFileDialog()
            dialog.Filter = "ZIPファイル (*.zip)|*.zip|すべてのファイル (*.*)|*.*"
            dialog.Title = "比較先ZIP(旧版/無料版など)を選んでください"
            If dialog.ShowDialog(Me) = DialogResult.OK Then
                SetCompareZipPath(dialog.FileName)
                If CurrentZipPath() <> "" Then RunCompare()
            End If
        End Using
    End Sub

    Private Sub OnCompare(sender As Object, e As EventArgs)
        RunCompare()
    End Sub

    Protected Sub RunCompare()
        Dim leftPath = CurrentZipPath()
        Dim rightPath = CurrentCompareZipPath()
        If leftPath = "" OrElse rightPath = "" Then
            MessageBox.Show(Me, "左(新版など)と右(旧版など)の両方のZIPを選んでください。",
                            "確認", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Cursor = Cursors.WaitCursor
        Try
            Dim options As New CompareOptions With {
                .StripTopFolder = StripTopFolderCheck.Checked}
            LastCompareResult = ZipComparer.Compare(leftPath, rightPath, options)
            ShowCompareResult(LastCompareResult)
        Finally
            Cursor = Cursors.Default
        End Try
    End Sub

    Protected Sub ShowCompareResult(result As ZipCompareResult)
        If result.FatalError <> "" Then
            SummaryLabel.Text = "版違い点検: " & result.FatalError
            FindingsGrid.Rows.Clear()
            ReportBox.Text = ReportWriter.BuildCompareTextReport(result).Replace(vbLf, vbCrLf)
            Return
        End If
        SummaryLabel.Text = "版違い点検 " & result.LeftZipFileName & " / " &
            result.RightZipFileName & " : 左だけ" & result.OnlyInLeftCount &
            "件 / 右だけ" & result.OnlyInRightCount & "件 / サイズ変更" &
            result.SizeChangedCount & "件 / サイズ同じ・内容変更" &
            result.ContentChangedSameSizeCount & "件 / 同じ" & result.SameCount & "件"
        SetGridHeaders("種別", "相対パス", "左のパス", "右のパス", "サイズ")
        FindingsGrid.Rows.Clear()
        For Each d In result.Diffs
            Dim rowIndex = FindingsGrid.Rows.Add(
                d.KindLabel, d.RelativePath, d.LeftPath, d.RightPath,
                ReportWriter.CompareSizeText(d))
            Dim row = FindingsGrid.Rows(rowIndex)
            Select Case d.Kind
                Case CompareDiffKind.OnlyInLeft, CompareDiffKind.OnlyInRight
                    row.DefaultCellStyle.BackColor = Color.FromArgb(255, 244, 214)
                Case CompareDiffKind.SizeChanged,
                     CompareDiffKind.ContentChangedSameSize
                    row.DefaultCellStyle.BackColor = Color.FromArgb(225, 240, 255)
            End Select
        Next
        ReportBox.Text = ReportWriter.BuildCompareTextReport(result).Replace(vbLf, vbCrLf)
    End Sub

    Private Sub SetGridHeaders(h0 As String, h1 As String, h2 As String,
                               h3 As String, h4 As String)
        FindingsGrid.Columns(0).HeaderText = h0
        FindingsGrid.Columns(1).HeaderText = h1
        FindingsGrid.Columns(2).HeaderText = h2
        FindingsGrid.Columns(3).HeaderText = h3
        FindingsGrid.Columns(4).HeaderText = h4
    End Sub

    Private Sub OnBatchInspect(sender As Object, e As EventArgs)
        If Not EditionGate.CanBatchInspect Then
            MessageBox.Show(Me, "一括点検とCSV保存は有料版の機能です。", "ご案内",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Using dialog As New FolderBrowserDialog()
            dialog.Description = "点検するZIPがあるフォルダを選んでください。"
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            Cursor = Cursors.WaitCursor
            Try
                BatchResults = BatchInspector.InspectFolder(dialog.SelectedPath, BuildOptions())
                SetGridHeaders("ファイル名", "合否", "エラー件数", "警告件数", "情報件数")
                FindingsGrid.Rows.Clear()
                For Each result In BatchResults
                    FindingsGrid.Rows.Add(result.ZipFileName, BatchInspector.ResultLabel(result),
                                          result.ErrorCount.ToString(), result.WarningCount.ToString(),
                                          result.InfoCount.ToString())
                Next
                SummaryLabel.Text = "一括点検: " & BatchResults.Count & "件 / 合格 " &
                    BatchResults.Where(Function(r) BatchInspector.ResultLabel(r) = "合格").Count() & "件"
                ReportBox.Text = If(BatchResults.Count = 0, "フォルダ直下にZIPがありません。", "一括点検が完了しました。")
            Catch ex As Exception
                MessageBox.Show(Me, "一括点検に失敗しました: " & ex.Message, "エラー",
                                MessageBoxButtons.OK, MessageBoxIcon.Error)
            Finally
                Cursor = Cursors.Default
            End Try
        End Using
    End Sub

    Private Sub OnExportBatchCsv(sender As Object, e As EventArgs)
        If Not EditionGate.CanBatchInspect Then
            MessageBox.Show(Me, "一括点検とCSV保存は有料版の機能です。", "ご案内",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If BatchResults Is Nothing OrElse BatchResults.Count = 0 Then
            MessageBox.Show(Me, "先に一括点検を実行してください。", "確認",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Using dialog As New SaveFileDialog()
            dialog.Filter = "CSVファイル (*.csv)|*.csv"
            dialog.FileName = "一括点検結果.csv"
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            If BatchResults.Any(Function(r) String.Equals(Path.GetFullPath(r.ZipPath),
                                                        Path.GetFullPath(dialog.FileName),
                                                        StringComparison.OrdinalIgnoreCase)) Then
                MessageBox.Show(Me, "点検対象のZIPには保存できません。", "確認",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning)
                Return
            End If
            Try
                ReportWriter.SaveText(dialog.FileName, BatchInspector.BuildCsv(BatchResults))
                MessageBox.Show(Me, "保存しました: " & dialog.FileName, "完了",
                                MessageBoxButtons.OK, MessageBoxIcon.Information)
            Catch ex As Exception
                MessageBox.Show(Me, "保存に失敗しました: " & ex.Message, "エラー",
                                MessageBoxButtons.OK, MessageBoxIcon.Error)
            End Try
        End Using
    End Sub

    Private Sub OnInspect(sender As Object, e As EventArgs)
        RunInspection()
    End Sub

    Protected Sub RunInspection()
        Dim path = CurrentZipPath()
        If path = "" Then
            MessageBox.Show(Me, "先にZIPファイルを選んでください。", "確認",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Cursor = Cursors.WaitCursor
        Try
            LastResult = ZipInspector.Inspect(path, BuildOptions())
            ShowResult(LastResult)
            OnInspected(LastResult)
        Finally
            Cursor = Cursors.Default
        End Try
    End Sub

    Protected Sub ShowResult(result As InspectionResult)
        SummaryLabel.Text = result.ZipFileName & " : ファイル" & result.FileCount &
            "件 / エラー" & result.ErrorCount & "件 / 警告" & result.WarningCount &
            "件 / 情報" & result.InfoCount & "件"
        If result.ReadTest IsNot Nothing AndAlso result.ReadTest.FatalError = "" Then
            SummaryLabel.Text &= " / 展開テスト " & result.ReadTest.PassedCount &
                "/" & result.ReadTest.TotalCount & "件合格"
        End If
        SetGridHeaders("重要度", "分類", "対象", "内容", "直し方候補")
        FindingsGrid.Rows.Clear()
        For Each f In result.Findings.
                OrderByDescending(Function(x) CInt(x.Severity)).
                ThenBy(Function(x) x.Category)
            Dim rowIndex = FindingsGrid.Rows.Add(
                f.SeverityLabel, f.Category, f.Target, f.Message, f.Suggestion)
            Dim row = FindingsGrid.Rows(rowIndex)
            Select Case f.Severity
                Case FindingSeverity.Error
                    row.DefaultCellStyle.BackColor = Color.FromArgb(255, 225, 225)
                Case FindingSeverity.Warning
                    row.DefaultCellStyle.BackColor = Color.FromArgb(255, 244, 214)
            End Select
        Next
        ReportBox.Text = ReportWriter.BuildTextReport(result).Replace(vbLf, vbCrLf)
    End Sub

    Private Sub OnFindingSelected(sender As Object, e As EventArgs)
        If FindingsGrid.SelectedRows.Count = 0 Then Return
        Dim row = FindingsGrid.SelectedRows(0)
        ReportBox.Text = "[" & CStr(row.Cells(0).Value) & "] " &
            CStr(row.Cells(1).Value) & " - " & CStr(row.Cells(2).Value) & vbCrLf &
            CStr(row.Cells(3).Value) & vbCrLf &
            FindingsGrid.Columns(4).HeaderText & ": " & CStr(row.Cells(4).Value)
    End Sub

    Private Sub ExportReport(csv As Boolean)
        If LastResult Is Nothing Then
            MessageBox.Show(Me, "先に点検を実行してください。", "確認",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Using dialog As New SaveFileDialog()
            dialog.Filter = If(csv, "CSVファイル (*.csv)|*.csv", "テキストファイル (*.txt)|*.txt")
            dialog.FileName = Path.GetFileNameWithoutExtension(LastResult.ZipFileName) &
                              "-点検レポート" & If(csv, ".csv", ".txt")
            If dialog.ShowDialog(Me) = DialogResult.OK Then
                Dim content = If(csv, ReportWriter.BuildCsvReport(LastResult),
                                 ReportWriter.BuildTextReport(LastResult))
                ReportWriter.SaveText(dialog.FileName, content)
                MessageBox.Show(Me, "保存しました: " & dialog.FileName, "完了",
                                MessageBoxButtons.OK, MessageBoxIcon.Information)
            End If
        End Using
    End Sub

    ' Hub485: 構成リストを生成してクリップボードへコピーし、
    ' 生成結果をレポート欄にも表示する(貼り付け前に目で確認できる)。
    Private Sub CopyContentsList(markdown As Boolean)
        If LastResult Is Nothing Then
            MessageBox.Show(Me, "先に点検を実行してください。", "確認",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If LastResult.FatalError <> "" Then
            MessageBox.Show(Me, "点検が正常に完了していないため、構成リストは作れません。" & vbLf &
                            LastResult.FatalError, "確認",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If
        Try
            Dim content = If(markdown,
                             ContentsListBuilder.BuildMarkdownList(LastResult),
                             ContentsListBuilder.BuildTextList(LastResult))
            Clipboard.SetText(content)
            ReportBox.Text = content.Replace(vbLf, vbCrLf)
            SummaryLabel.Text = "構成リストをコピーしました(" &
                If(markdown, "Markdown", "テキスト") & "形式 / ファイル" &
                ContentsListBuilder.FileEntries(LastResult).Count & "件 / 合計 " &
                ContentsListBuilder.FormatSize(
                    ContentsListBuilder.TotalBytes(LastResult)) & ")"
        Catch ex As Exception
            Dim logPath = Diagnostics.SaveCrashLog(ex)
            MessageBox.Show(Me, "構成リストのコピーに失敗しました。" & vbLf &
                            ex.Message & vbLf & vbLf &
                            "クラッシュログ: " &
                            If(String.IsNullOrEmpty(logPath), "(保存できませんでした)", logPath),
                            "エラー", MessageBoxButtons.OK, MessageBoxIcon.Error)
        End Try
    End Sub

    Private Sub ExportCompareReport(csv As Boolean)
        If LastCompareResult Is Nothing Then
            MessageBox.Show(Me, "先に版違い点検を実行してください。", "確認",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Using dialog As New SaveFileDialog()
            dialog.Filter = If(csv, "CSVファイル (*.csv)|*.csv", "テキストファイル (*.txt)|*.txt")
            dialog.FileName = Path.GetFileNameWithoutExtension(LastCompareResult.LeftZipFileName) &
                              "-版違い点検レポート" & If(csv, ".csv", ".txt")
            If dialog.ShowDialog(Me) = DialogResult.OK Then
                Dim content = If(csv, ReportWriter.BuildCompareCsvReport(LastCompareResult),
                                 ReportWriter.BuildCompareTextReport(LastCompareResult))
                ReportWriter.SaveText(dialog.FileName, content)
                MessageBox.Show(Me, "保存しました: " & dialog.FileName, "完了",
                                MessageBoxButtons.OK, MessageBoxIcon.Information)
            End If
        End Using
    End Sub
End Class
