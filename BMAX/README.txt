BATLauncher BMAX Agent
====================

【目的】
メインPCのBATLauncherから受け取ったMP3を、BMAX側のEdgeで最大8件同時に
BeatSage生成し、ZIPごとのフォルダに解凍してメインPCへ返します。
ChatGPTへの再接続は不要です。通常のWAV変換なども同時に実行できます。

【初回準備】
1. メインPCに専用のSMB共有キューフォルダを用意します。
   実際の共有名を使用してください。譜面保存先とは別のフォルダにし、
   BMAXとメインPCの対象Windowsユーザーだけに読み書きを許可します。
   ネット全体への共有やポート公開は不要です。
2. BMAXから最終解凍先にも読み書きできることを確認します。
   解凍先の実際のUNCパスは初回セットアップで指定します。
3. このBMAXフォルダをBMAXの任意の固定フォルダに展開します。
   Python 3.9以上（pyランチャー）・Microsoft Edge・pipの通信環境が必要です。
4. Setup.batを実行し、共有キューと解凍先のUNCパスを入力します。
   専用の仮想環境にPlaywrightをインストールします。
5. Probe.batを実行します。実際のBeatSage画面の設定を確認するだけで、
   音源送信・生成は行いません。設定を一意に確認できない場合は停止します。
6. Probe成功後、StartAgent.batを起動します。
7. メインPCのBATLauncher「BeatSage BMAX（8画面）」→「設定」で
   手順1と同じキューパスを入力します。MP3をドロップし処理開始します。
   最初は1音源で、実際の生成・ダウンロード・解凍先を確認してください。
8. 正常動作を確認してからInstallStartup.batを実行すると、
   Windowsユーザーのログオン時にAgentが自動起動します。
   RemoveStartup.batで解除できます。AgentはWindowsサービスではありません。
   Agentのコンソールを閉じると停止します。

【既存Edgeとの接続】
v1.4.3以降は既存Edge専用です。専用ウィンドウの新規起動・配置変更・終了は行いません。
既存Edgeで edge://inspect/#remote-debugging を開き、リモートデバッグを許可します。
SetupのCDP欄を空欄にすると remote-debugging://msedge で既存Edgeに接続します。
既存のローカルHTTP設定（ポート9222）が404の場合も、同じ既存Edgeのチャンネル接続を試します。
接続承認のダイアログが出たら、信頼できるローカルAgentであることを確認して許可してください。
BeatSageの既存ページを指定数（既定8）だけ開き、他のジョブが動いていない状態でProbeを実行します。
対象ページが不足・超過・接続失敗なら処理を停止します。既存プロファイル・拡張機能・配置は維持します。
CDPはブラウザの広い操作権限を持つため、LANへ公開せず、利用後は必要に応じ無効化してください。

【固定生成条件】
Difficulty: Expert+のみ
Game Modes: Standardのみ
Song Events: Bombs / Dot Blocks / Obstacles / Dynamic Light Show 全OFF
Environment: Origins
Model Version: V2-Flow
8件を上限として、空いた画面が次のMP3を順次受け付けます。
生成時に画面の選択値を必ず確認し、不明な画面・複数候補なら送信しません。
1回送信後に失敗しても自動再送しません。

【キュー・結果】
キュー内job-.../000001のような各音源フォルダに元MP3のコピー、
ZIP、status.txt、result.txt（OK / ERROR / CANCELED）を保存します。
解凍は書庫名単位。同名のフォルダがある場合は連番で別フォルダを作成し、
既存の譜面を上書きしません。Info.datを含むことを確認します。
元MP3やZIPを自動削除しません。不要な終了済みキューは確認後に手動整理してください。
途中停止は未開始分に適用します。生成を送信済みの音源は完了まで継続します。
Agent強制終了後の実行中だった音源はERRORとし、勝手に再生成しません。

【検証範囲】
Python構文、固定設定、キュー受理・停止・再起動時の重複防止、
書庫別解凍・同名回避・危険なZIP拒否は自動テスト済み。
実際のBeatSage DOMの設定値・生成コントロールは確認済みです。
BMAX実機のCDP接続と実音源の生成・ダウンロードは未検証です。
Probeが失敗した場合は、コンソールのエラーと
%LOCALAPPDATA%\BATLauncher\BMAX\probe-error.png を確認してください。
設定ファイル: %LOCALAPPDATA%\BATLauncher\BMAX\config.json

ローカルHTMLを使うブラウザ統合テスト (test_browser_fixture.py) も同梱しています。
GitHub ActionsのWindows環境で実行・検証します。

【チェックボックスの装飾対策】
装飾span.checkがクリックを妨げる場合も、特定済みの有効なネイティブ入力を
動作させる。ONを先に設定し、全条件の最終状態が一致するまで生成しない。
ブラウザ実機の再検証にはProbe.batを使用する。

【オンライン更新】
BMAX Agent停止中にUpdateAgent.batを起動。更新後はProbe.batで確認。
設定ファイル、音源、共有キュー、解凍先は更新対象外。

v1.4.6: MP3 1曲を8画面でそれぞれ生成し、8件すべて終了してから次の曲を開始します。メインPCとBMAX Agentを両方更新してください。

v1.4.8以降のUpdaterは、実行中の譜面を完了まで待ってAgentを停止し、更新成功後にStartAgent.batを自動起動します。Edge側の接続許可が必要になることがあります。旧版から1.4.8への更新時のみ従来の手動停止・起動が必要です。

v1.4.9: BeatSageの生成エラー、生成画面の消失、音源選択のリセット、生成・ZIP待機タイムアウトは、待ち時間を延ばしながら該当する生成枠だけ再試行します。ZIP受信済みの譜面は再生成しません。停止要求で再試行を終了でき、更新要求時は未完了枠を次回のAgentに引き継ぎます。
