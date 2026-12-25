# 開発・ビルド

公開用の最新ソースは `src/DojoFishing/` です。
`validation/` と `release-work/` はGit管理対象外の作業用フォルダです。
利用方法はルートの [README](../README.md) を参照してください。

## 必要な環境

- Windows 11 x64
- .NET 10 SDK
- 自分で用意した検出対象のWAVファイル
- 初回のNuGetパッケージ復元時のインターネット接続

元音源、生成済みの解析データ、アイコン画像は公開ソースに含まれません。
以下のコマンドはリポジトリルートで実行します。

## 解析データの生成

自分のWAVを `assets/sounds/sound.wav` に配置します。必要ならフォルダを作成してください。
ファイル全体が検出対象になります。前後の無音を含め、必要な編集は配置前に行います。

```powershell
dotnet run --project developer/TemplateCompiler -c Debug -- assets/sounds/sound.wav src/DojoFishing/Detection/Templates/target.bin
```

生成ツールはアプリ本体とは独立してビルドでき、出力先フォルダも作成します。
生成したスペクトル特徴量がアプリに埋め込まれ、WAV自体は埋め込まれません。
音源を変更した場合は生成し直してから再ビルドしてください。
特徴量そのものを実行ファイルから抽出することまでは防げません。

## ビルド・起動

```powershell
dotnet build DojoFishing.slnx -c Debug
dotnet run --project src/DojoFishing -c Debug --no-build
```

実行ファイルの出力先は `src/DojoFishing/bin/Debug/net10.0-windows10.0.19041.0/` です。
これは通常の開発用ビルドです。配布用ZIPの作成やGitHub Releaseへの公開は別途行います。
アイコンを用意しない場合もビルドできます。

## 自動検証

```powershell
dotnet run --project developer/Checks -c Debug
dotnet run --project developer/Checks -c Debug -- --ui
dotnet run --project developer/Checks -c Debug -- --live
```

- 通常の検証：設定、検出、操作シーケンス、多重実行防止、押下・解放、キュー復旧。
- `--ui`：ライト／ダークの配色とレイアウト。画像をGit除外の `artifacts/ui-checks/` に保存します。
- `--live`：用意したWAVを再生し、自プロセスのWASAPIキャプチャから検出まで確認します。

検証は開発時の短い効果音を前提としています。別の音源を用いる場合、検出に関する結果は音源に依存します。
マウス操作の検証は入力の差し替え、または最前面条件を不成立にする方法で実入力を防ぎます。
OSCの検証はテスト専用のローカルUDP受信先を使います。VRChatの既定ポートには送信しません。
`--ui` と `--live` は同時に指定できます。

## 現在の構成

- `src/DojoFishing/MainWindow.xaml`：配置・共通スタイル・角丸のセクション枠。
- `src/DojoFishing/MainWindow.xaml.cs`：監視開始・停止、設定反映、表示更新。
- `src/DojoFishing/Audio/`：プロセス音声の取得、前処理、キュー復旧。
- `src/DojoFishing/Detection/`：スペクトル照合、検出・解除条件。
- `src/DojoFishing/Automation/`：共通シーケンス、OSC UseRight、マウス入力。
- `src/DojoFishing/Settings.cs`：JSON設定、初期値、入力検証、旧設定の移行。
- `developer/TemplateCompiler/`：WAVから解析データを生成するツール。
- `developer/Checks/`：自動検証コード。

初期モードはOSC、接続先は `127.0.0.1:9000`、送信操作は `/input/UseRight` 固定です。
OSCはバックグラウンド動作、マウスは対象プロセスまたは子プロセスが最前面の場合に操作します。
共通押下時間は50ms、解放から次の押下までの待機は1800msが初期値です。
音声キュー満杯、または250msを超える遅延では、古い音声と照合履歴を破棄して監視を継続します。

設定は実行ファイルと同じ階層の `settings.json` に自動保存します。
この設定、音源・解析データ・アイコン画像、ビルド成果物、検証画像、配布ZIPはGit管理対象外です。
