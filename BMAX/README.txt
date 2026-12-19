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
SetupでCDP URLを空にすると、Agentは既存Edgeプロファイルには触れず、
専用Edgeで最大8画面を起動します。ウィンドウを4列×2行に配置します（可能な場合）。
既存のブラウザ拡張はこの専用ブラウザに引き継がれません。
BeatSageがEdgeを拒否する表示を返した場合、Agentは生成を開始せず停止します。

現在の動作済みEdgeを利用する場合は、そのEdgeがローカルCDP接続を有効にして
起動していることが前提です。例: http://127.0.0.1:9222
既存EdgeのBeatSageページを8個用意してからSetupでURLを指定してください。
Agentは対象ページを借用し、ページ遷移と設定を行います。他のサイトは操作しません。
CDPの有効化はEdgeのバージョン・プロファイル・ポリシーに依存します。
既存Edgeを強制終了したり、既存プロファイルをコピー・上書きしたりはしません。
CDPポートはLANに公開せずループバックだけにしてください。
EdgeがCDPで既存プロファイルに接続できない場合は、
現行BMAXのEdge拡張・実機環境に合わせた追加調整が必要です。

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
BMAX実機へのインストール、実際のBeatSage DOM、CDP接続、
生成クリックとダウンロード、8画面の配置は未検証です。
Probeが失敗した場合は、コンソールのエラーと
%LOCALAPPDATA%\BATLauncher\BMAX\probe-error.png を確認してください。
設定ファイル: %LOCALAPPDATA%\BATLauncher\BMAX\config.json

ローカルHTMLを使うブラウザ統合テスト (test_browser_fixture.py) も同梱しています。
作業環境に実行可能なChromium本体がなかったため、このテストは未実行相当です。

【チェックボックスの装飾対策】
装飾span.checkがクリックを妨げる場合も、特定済みの有効なネイティブ入力を
動作させる。ONを先に設定し、全条件の最終状態が一致するまで生成しない。
ブラウザ実機の再検証にはProbe.batを使用する。

【オンライン更新】
BMAX Agent停止中にUpdateAgent.batを起動。更新後はProbe.batで確認。
設定ファイル、音源、共有キュー、解凍先は更新対象外。
