' 無料版/有料版の出し分け(無料版ビルド)。
' 無料版: ZIP1件の基本点検とレポート(CSV/テキスト書き出し)。
' 有料版(BOOTHで販売予定): 商品別プリセット、複数ZIP一括、
' 前回との差分比較、点検履歴、BOOTH説明文へ貼れる同梱物一覧生成。
' 有料版の実装はこのリポジトリには含まれず、無料版では案内表示のみ行う。
' 版はビルドで固定され、実行時の切替はない。

Public Enum Edition
    Free = 0
    Pro = 1
End Enum

Public Module EditionGate

    Public ReadOnly Property Current As Edition
        Get
            Return Edition.Free
        End Get
    End Property

    Public ReadOnly Property IsPro As Boolean
        Get
            Return False
        End Get
    End Property

    Public ReadOnly Property DisplayName As String
        Get
            Return "無料版"
        End Get
    End Property

    ' --- 無料版で使えるもの ---
    Public ReadOnly Property CanInspectSingleZip As Boolean
        Get
            Return True
        End Get
    End Property

    Public ReadOnly Property CanExportReport As Boolean
        Get
            Return True
        End Get
    End Property

    ' --- 有料版のみ(無料版では案内表示だけ) ---
    Public ReadOnly Property CanUsePresets As Boolean
        Get
            Return False
        End Get
    End Property

    Public ReadOnly Property CanBatchInspect As Boolean
        Get
            Return False
        End Get
    End Property

    Public ReadOnly Property CanCompareWithPrevious As Boolean
        Get
            Return False
        End Get
    End Property

    Public ReadOnly Property CanUseHistory As Boolean
        Get
            Return False
        End Get
    End Property

    Public ReadOnly Property CanGenerateContentsList As Boolean
        Get
            Return False
        End Get
    End Property

End Module
