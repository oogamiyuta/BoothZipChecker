# BOOTH出品ZIP点検 (無料版)

BOOTHへ出品するZIPを、出品前に読み取り専用で点検するWindowsツールです。
ZIPの修正や再圧縮はせず、指摘と「直し方候補」だけを日本語レポートにします。

## 点検内容

- README / 利用規約(EULA) / 更新履歴の有無
- ZIP名・フォルダ名・README冒頭・exe/インストーラー名とexeファイル版数の食い違い
- 二重フォルダ / 空フォルダ
- .git・__MACOSX・.DS_Store・obj/bin・PDB・個人設定ファイル(.user等)・.env等の混入(重大度付き、フォルダ単位で報告)
- 0バイトファイル・入れ子ZIP・一時ファイルの混入
- Windowsで解凍できないパス(予約名・末尾の空白/ピリオド・使用不可文字・長すぎるパス・大文字小文字だけ違う重複・..等)
- ユーザー名入りパスやWebhook URL等の秘密らしき文字列(値はマスク表示)
- 日本語ファイル名のZIP文字化けリスク(UTF-8フラグの有無、文字化け名の判定)

## 使い方

1. BoothZipChecker.exe を起動します。
2. 出品予定ZIPを選ぶか、画面へドラッグ&ドロップします。
3. 指摘一覧を確認し、必要ならレポート(テキスト/CSV)を保存します。

## 動作環境

- Windows 10/11 (x64)
- .NET 10 Desktop Runtime (x64)

## 無料版と有料版

無料版はZIP1件の基本点検とレポート書き出しまでです。
有料版(BOOTHで販売予定)では、商品別プリセット、複数ZIP一括点検、
前回との差分比較、点検履歴、BOOTH説明文へ貼れる同梱物一覧生成が使えます。

## ライセンス

GPL-3.0(LICENSE参照)

## 開発者向け

- VB.NET / net10.0-windows / WinForms、Core/UI分離
- 自動検証: `BoothZipChecker.exe --selftest selftest-output`(全合格で終了コード0)
- publishとインストーラー: Installer/build.ps1 のあと Inno Setup で
  Installer/BoothZipChecker.iss をコンパイル
