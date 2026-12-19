# BATLauncher

Windows 10/11 用BATランチャー・BMAX Agent。

## 導入と更新
[Releases](https://github.com/KAZUCISSUS/BATLauncher/releases/latest) から BATLauncher.exe を入手し、既存の BATLauncher.exe と同じ場所・同じ名前で上書きしてください。稼働中のジョブを終了してから上書きします。次回以降は「更新」ボタンで確認し、同じ場所で自動更新できます。起動時に新バージョンがあれば通知します（自動適用はしません）。

BMAX 側は、Agent を停止し、BMAX.zip を既存の BMAX フォルダに初回のみ上書き展開。以後は停止中に UpdateAgent.bat を実行してください。設定や既存ジョブのファイルは更新しません。更新後は Probe.bat で確認してください。v1.4.3以降は既存Edgeのみを利用し、新規ウィンドウは起動しません。

更新はこの公開リポジトリの Releases のみを使用し、SHA-256 の一致しないファイルは適用しません。署名による独立した発行元認証は未実装です。旧ファイルをバックアップします。Windows上の自己更新は初回実機確認が必要です。

開発時は OnlineUpdate.cs の CurrentVersion と BMAX/version.txt を同じ新しい値に変更し、main へコミットすると CI がビルド・テストしてリリースします。個人情報、設定ファイル、認証情報、音源は公開しません。

v1.4.6: MP3 1曲を8画面でそれぞれ生成し、8件すべて終了してから次の曲を開始します。メインPCとBMAX Agentを両方更新してください。

v1.4.8以降のUpdaterは、実行中の譜面を完了まで待ってAgentを停止し、更新成功後にStartAgent.batを自動起動します。Edge側の接続許可が必要になることがあります。旧版から1.4.8への更新時のみ従来の手動停止・起動が必要です。
