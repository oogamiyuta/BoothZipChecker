Imports System.Drawing
Imports System.IO
Imports System.Windows.Forms

' 無料版メイン画面: ZIP1件の点検とレポート書き出し。
' 有料版はこの画面を継承し、下部パネルに有料機能を追加する。
Public Class MainForm
    Inherits Form

    Protected ReadOnly ZipPathBox As New TextBox()
    Protected ReadOnly SummaryLabel As New Label()
    Protected ReadOnly FindingsGrid As New DataGridView()
    Protected ReadOnly ReportBox As New TextBox()
    Protected LastResult As InspectionResult

    Public Sub New()
        Text = "BOOTH出品ZIP点検 (" & EditionGate.DisplayName & ")"
        Width = 980
        Height = 680
        MinimumSize = New Size(760, 520)
        StartPosition = FormStartPosition.CenterScreen
        AllowDrop = True

        Dim topPanel As New Panel With {.Dock = DockStyle.Top, .Height = 92, .Padding = New Padding(10)}
        Dim guide As New Label With {
            .Text = "出品予定ZIPを選ぶか、この画面へドラッグ&ドロップしてください(読み取り専用点検です)。",
            .Dock = DockStyle.Top, .Height = 22}
        ZipPathBox.Dock = DockStyle.Top
        ZipPathBox.ReadOnly = True
        ZipPathBox.PlaceholderText = "ZIPファイルのパス"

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
                .Text = "有料版: 商品別プリセット / 複数ZIP一括 / 前回との差分比較 / 点検履歴 / 同梱物一覧生成"}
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
        If files IsNot Nothing AndAlso files.Length > 0 Then
            SetZipPath(files(0))
            RunInspection()
        End If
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
            "直し方候補: " & CStr(row.Cells(4).Value)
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
End Class
