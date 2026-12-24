# 手順

## 作業を始めるとき

1. `git status` と `git fetch` で、手元が GitHub と揃っているか確かめます。本人が GitHub の画面から直接ファイルを上げることもあるので、ずれていたら本人に確かめてから `git pull` します。
2. 本人の報告やログを読むときは、`<Gale プロファイル>\BepInEx\LogOutput.log` を直接読みます（Test_3 / V1）。

## テスト版を渡す

1. コードを変えたら、`src/Plugin.cs` の `VersionLabel` を次のテスト版の表記にします（例：`1.3.0-a2`）。新しい版に入るときは `Version` も上げます。
2. 倉庫データに関わる変更なら、`--backup-stash` を付けます。全プロファイル共通のセーブ（StashBoard の `stash.json`・`deleted.json`・`ammo.json` と、SafehouseProgression のフォルダ）を `stash_backups\` に写します。
3. `dotnet run --project tools/Pack -- 1.3.0-a2 [--backup-stash]` を実行します。次のものが作られます。
   - `G:\倉庫\H3VR_mod\Stashboard\1.3.0_work\1.3.0-a2\`
     - `StashBoard-1.3.0-a2-test.zip`（Gale に取り込む用）
     - `StashBoard-1.3.0-a2.dll`
     - `BUILD-1.3.0-a2.txt`
     - `src\`
   - テスト版の zip では、manifest の版が `1.3.0-a2` に、説明の頭が `TEST 1.3.0-a2 - ` になります。CHANGELOG の見出しは `## 1.3.0 (test 1.3.0-a2)` になります。
   - `package\CHANGELOG.md` にその版の節がまだなければ、空の節が付きます。
4. 本人への報告（日本語、簡潔に）には、次を書きます。
   - 置いた場所
   - 変更点のまとめ
   - ゲーム内で確かめる手順（番号付き）。手順の最初は「Gale で zip を取り込み、ログに `StashBoard 1.3.0-a2 loaded` と出るか確認」にします。
5. 本人は Test_3 で試し、結果を報告します。ログは Claude Code が直接読みます。

## CHANGELOG と README

- **CHANGELOG**（`package/CHANGELOG.md`、リポジトリ直下の `CHANGELOG.md` は同じ内容）
  - Keep a Changelog 風に書きます。
    - 新しい版が上で、見出しは `## 1.3.0 - YYYY-MM-DD` です。日付は Thunderstore に上げた日（日本時間）にします。
    - 中は `### Added` / `### Changed` / `### Fixed` に分けます。
  - 日本語版は `docs/ja/CHANGELOG_ja.md`（追加 / 変更 / 修正）です。本人が文面を指定したら、そのとおりにします（1.2.1 の「変更」は本人の文面です）。
  - 開発中は、版の節を書きためます。リリース時に日付を入れます。
- **README**（`package/README.md` が Thunderstore 用です。リポジトリ直下の `README.md` は GitHub 用の短い紹介です）
  - 主な節：Quick start、Features、Controls、OPTIONS、Card colors and warnings、Your data、Performance tips、Links
  - 操作や設定の表は、ゲーム内の表記と揃えます。
  - 日本語の全訳 `docs/ja/README_ja.md` も合わせて直します。
  - 表示の確認は https://thunderstore.io/tools/markdown-preview/ でできます。
- `package/manifest.json` の description は 250 文字以内にします（Thunderstore の制限）。テスト版では頭に `TEST <表記> - ` が付きます。

## リリース

1. 本人がテスト版で OK を出したら、`VersionLabel` を `Version` と同じ（例：`1.3.0`）にします。
2. `package/CHANGELOG.md` の見出しに日付を入れます（`## 1.3.0 - 2026-12-20`）。リポジトリ直下の `CHANGELOG.md` と `docs/ja/CHANGELOG_ja.md` も揃えます。
3. `package/manifest.json` の `version_number` を新しい版にします。
4. `dotnet run --project tools/Pack -- 1.3.0` を実行します。
   - `1.3.0_work\1.3.0\StashBoard-1.3.0.zip` ができます。これを本人が Thunderstore に上げます。
5. GitHub のリリースノートを用意します。
   - 英語は `1.3.0_work\1.3.0\RELEASE_NOTES.md`、日本語は `RELEASE_NOTES_ja.md` です。`1.3.0` のフォルダは `Pack` が作るので、先に書いた下書きは `1.3.0_work\release_draft\` に置き、`Pack` のあとに移します。
   - 中身は CHANGELOG の節と同じで、最後に「Install」の節を付けます。
     - mod マネージャーで入れる方法
     - 手動で `BepInEx/plugins/StashBoard/` に展開する方法
     - Sodalite 1.5.2 以降が必要なこと
     - 前の版からの引き継ぎ
     - 全プロファイルを更新すること
6. 本人の指示で commit / push とタグ `v1.3.0` を用意します。GitHub のリリース作成と zip の添付は本人がします。
   - この PC の git には `user.name` / `user.email` が設定されていません（2026-12-07）。これまでと同じ作者にするため、`git -c user.name=anman1w2ef -c user.email=109513535+anman1w2ef@users.noreply.github.com commit ...` で commit します（設定は変えません）。
   - Claude Code の auto モードが、この commit や push を止めることがあります（1.3.2 公開後の記録の commit）。止められたら、別の方法で通そうとせず、本人にコマンドを渡します。
   - 本人が以前のように GitHub の画面から上げたい場合は、上げるファイルの一覧を渡します。
7. リリース後の確認：
   - GitHub のタグ・リリースの zip と、手元の zip がバイト単位で一致するか
     - `gh` は入っていません。`https://api.github.com/repos/anman1w2ef/StashBoard/releases/tags/v<版>` の `assets[].digest`（sha256）と `size` を、手元の zip と比べます（ダウンロードは不要です）。
   - Thunderstore に新しい版が出ているか（一覧の反映には数分〜十数分かかることがあります）
     - `https://thunderstore.io/api/experimental/package/AnNmann_1w2ef/StashBoard/` の `latest.version_number` で確かめられます。
8. 本人に、すべての Gale プロファイル（Test_3、V1 など）を新しい版に更新するよう伝えます。
   - 更新されたかは、`<プロファイル>\BepInEx\plugins\StashBoard\StashBoard.dll` の sha256 を、作業フォルダの `StashBoard-<版>.dll` と比べて確かめます（読むだけ）。

## そのほか

- **ビルドの方法**：1.2.1 までは Linux の Mono `mcs` で、ゲームの DLL と BepInEx / Harmony / Sodalite のスタブを使ってビルドしていました。1.2.2 からは .NET SDK（Roslyn）で、実物の DLL を参照してビルドします（テスト版 1.3.0-a1 で先に試し、1.2.2 に移しました）。
  - コンパイラが違うので、同じソースでも DLL のバイト列は 1.2.1 と一致しません。
  - 新しい方法で作った DLL は、ゲーム・BepInEx・Harmony の実物の DLL に対して、参照がすべて解決することを確かめてあります（Sodalite はスタブで確認）。手元では実物を参照してビルドするので、コンパイルが通れば参照も合っています。
- **録画**：本人が渡す録画は、作業フォルダの `videos\` に置きます（2026-12-22 から。それより前に渡された 12-13 からの分も移しました）。
- **作業フォルダの古い構成**（1.2.x）：`github\`（GitHub の画面から上げるファイル）、`github_release\`、`ja\`、`release_draft\` がありました。git を使うようになったので、今後は不要です。
