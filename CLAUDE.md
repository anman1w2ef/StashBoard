# StashBoard

H3VR（Hot Dogs, Horseshoes & Hand Grenades）用の BepInEx 5 プラグインです。手首メニューから出す、H3VR2 / EFT 風のグリッド倉庫を作ります。

- 公開先：Thunderstore の `AnNmann_1w2ef/StashBoard`、GitHub の `anman1w2ef/StashBoard`（MIT）
- 依存：Sodalite 1.5.2 以降（`[BepInDependency("nrgill28.Sodalite")]`）
- 公開済みの最新版は 1.3.0（2026-12-03）です。予定は `docs/dev/roadmap.md` にあります。

作業の進め方と本人との約束事は `CLAUDE.local.md` にあります（必ず従うこと）。

## ビルド

```
dotnet build -c Release                                  # → bin\StashBoard.dll
dotnet run --project tools/Pack -- <label> [--backup-stash]   # テスト版・リリースの zip を作業フォルダに作る
```

- `StashBoard.csproj` は net35 向けです。ゲーム自身の `mscorlib` / `System` / `System.Core` / `UnityEngine` / `Assembly-CSharp` と、Gale プロファイル Test_3 の BepInEx / 0Harmony / Sodalite を直接参照します。
  - パスが変わったら `-p:H3VRManaged=...` / `-p:GaleProfile=...` で上書きしてください（初期値は csproj の先頭）。
- 警告 CS0618（`WristMenuAPI.Buttons` が obsolete）は前からあるもので、問題ありません。
- `tools/Pack` が、版の表記の確認、ビルド、zip 作成、作業フォルダへの配置まで行います。詳細は `docs/dev/workflow.md` と `tools/Pack/Program.cs` の先頭にあります。
- 任意のチェック（Python が必要）：
  - `python tools/checks/selfcall.py src`：自分自身を呼ぶメソッド（無限再帰）を探します。
  - `python tools/checks/unused.py`（リポジトリ直下で実行）：使われていない宣言を探します。次のものは出ても正常です。
    - Harmony の Prefix / Postfix / Transpiler（`UpdateTranspiler` など。名前で呼ばれます）
    - `PeakWorkingSetSize`

## 版の表記

`src/Plugin.cs` の 2 つの定数で決まります。

- `Version`：`BepInPlugin` に入る版です。`1.3.0` のように数字 3 つにします。
- `VersionLabel`：ログに出る表記です。テスト版は `1.3.0-a1`、リリースは `Version` と同じにします。

起動時のログに `StashBoard <VersionLabel> loaded` と出るので、本人はこれで確認します。

## コードの前提

- ゲームのランタイムは Unity 5.6 の Mono（.NET 3.5 相当）です。
  - 使える API はそれだけです。.NET 4 以降の API（`string.IsNullOrWhiteSpace`、`Tuple`、`Task`、`Lazy` など）は使えません。
  - 言語は C# 7.0 までです（`LangVersion 7`）。ValueTuple、`Span`、async は使えません。
- `CallerMemberName` はランタイムにないので、`CallerName.cs` で自前で定義しています。
- Harmony パッチは `Patches.cs`（目的ごとの static class）と `MountFix.cs` にあります。
  - 当て方は `Plugin.cs` のとおりで、パッチごとに try/catch で包みます。1 つ失敗しても、プラグイン全体は動くようにします。
- 画面の文字：
  - ボタン・設定の名前は英語です。説明文・ボタンのヒント・上の表示のメッセージは `L(en, ja)` で日本語も用意します（OPTIONS > UNIVERSAL OPTIONS > LANGUAGE）。
  - (?) の説明は `RowHelp`（Board.cs）と `RowHelpJa`（Lang.cs）、初期値は `RowDefault`（Lang.cs）にあります。
- 設定ファイル（BepInEx config）：
  - 項目名と説明はゲーム内の表示名と揃えます。
  - 名前を変えたら、`OldSettings.cs` で旧キーから一度だけ値を引き継ぎます。
  - 例外として、ファイルでしか変えられないのは Spawn 位置、Color、Haptics だけです。
- 倉庫データ（`stash.json`）：
  - すべての mod プロファイルで共通で、置き場所は `%USERPROFILE%\AppData\LocalLow\RUST LTD\Hot Dogs Horseshoes and Hand Grenades\StashBoard\` です。
  - `StashStore.cs` が JsonUtility で整形なしの JSON にし、裏のスレッドで書き込み、`.bak` を残します。
  - 変更したら `SaveSoon()` を呼びます。1 秒以内の変更はまとめて 1 回で保存し、閉じる・シーン移動・終了のときはすぐ保存します。
  - `StashEntry` / `PartState` / `StashPage` に項目を足したら、`StashText.cs` にも足します（変化を見つけるため）。
  - `Data.cs` の項目を変えるときは、古い版との互換を考えてください。古い版は知らない項目を落として保存するので、プロファイルごとに版が違うと消えます。
- 消したアイテムの一覧（`deleted.json`、同じフォルダ）：`Deleted.cs` が読み書きします。古い版は知らない項目を落とすので、`stash.json` とは別にしています。
- AMMO タブのスロットの中身とサイクル（`ammo.json`、同じフォルダ）：`Ammo.cs` が読み書きします。別にしている理由は `deleted.json` と同じです。
- アイテムのマス数（`SizeRules.cs`、`AmmoStacks.cs`、`sizes.json`）：ルールを足したり変えたりしたときは、どのルールをどう変えたかを毎回本人に説明します。
- `Board.cs` は約 1 万行の partial class です。
  - 探すときは `// ---------- 名前 ----------` の区切りを目印にしてください。一覧は `docs/dev/architecture.md` にあります。
  - Lang.cs、MiniPanel.cs、DeletedPanel.cs、AmmoPanel.cs、AmmoRounds.cs、AmmoStore.cs、Shared.cs、Pointer.cs、Vise.cs、WholeItem.cs も同じ `Board` の一部です。
- 各ファイルの先頭の `/// <summary>` に、そのファイルの役割と、ゲーム側の事情が書いてあります。変更するときは先にそこを読んでください。

## もっと詳しく

- `docs/dev/architecture.md`：ファイルと仕組みの地図
- `docs/dev/game-notes.md`：これまでに調べた H3VR 本体の挙動と、ゲームのコードの読み方
- `docs/dev/workflow.md`：テスト版とリリースの手順、作業フォルダ、CHANGELOG / README の書き方
- `docs/dev/roadmap.md`：これまでの経緯、決めたこと・やめたこと、今後の予定
- `docs/ja/`：CHANGELOG と README の日本語版（本人の確認用。英語版を変えたら合わせて直す）
