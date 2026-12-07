# 仕組みの地図

各ファイルの先頭の `/// <summary>` に、詳しい役割とゲーム側の事情が書いてあります。ここはその索引です。行番号はすぐ変わるので、区切りコメントや名前で探してください。

## ファイル（src\ 直下：ボード以外）

ボード（`partial class Board`）のファイルは `src\Board\` にあります。下の「ボードのファイル」を参照してください。

| ファイル | 役割 |
|---|---|
| Plugin.cs | BepInEx の入口（`StashBoardPlugin`）。設定の登録（Config.Bind）、パッチの適用、倉庫の読み込み、手首メニューのボタン、版の定数 |
| Deleted.cs | 消したアイテムの一覧（`Deleted`、`DeletedItem`）と `deleted.json` の読み書き。最大 300 個、新しい順 |
| Ammo.cs | AMMO タブが覚えるもの（スロットの中身、サイクル、前に選んだもの）と `ammo.json` の読み書き |
| BoardPointable.cs | ゲーム純正のポインター（FVRPointable）でボードの部品を指せるようにする |
| Data.cs | 倉庫データの型（`StashData` → `StashGroup`（セット）→ `StashPage` → `StashEntry`、`StashVise`、`PartState`） |
| StashStore.cs | stash.json の読み書き（ファイル自体は SaveFile）、古い形式からの移行 |
| SaveFile.cs | StashBoard のファイル（stash.json・deleted.json・ammo.json）の読み書きの共通部分（1.3.2-a12 から）。読み込み（なければ `.tmp`、次に `.bak`。読めないファイルは `.corrupt-日時` に移して `.bak`）と、裏のスレッドでの書き込み（`.tmp` → 置き換え、`.bak`）、終了時の待ち。ファイルを足すときはこれを使い、`Backups.Files` にも足す |
| PageLayout.cs | ページのどこに置けるか（マスの数と、バッグの仕切り `Sections`。1.3.2-a12 から）。空きの判定はすべて `PageLayout.IsFree` を通す。仕切りがあれば、アイテムは 1 つの区画の中だけ。区画の外のマスは使わない |
| StashText.cs | 保存用の文字を、変わったページだけ作り直す。前回の中身の写しと、全項目を比べて変化を見つける |
| Backups.cs | 起動時のバックアップ（`StashBoard\backups\`）。ファイルを保存した版（`SavedBy`）を見て、自分より新しい版のものなら写しを別に残して警告する。版の比べ方（`CompareVersions`） |
| OldSettings.cs | 古い設定ファイルの項目を、新しい名前へ一度だけ移す |
| SizeRules.cs | マス数の決め方（Model モード＝実寸、Category モード、Overrides）。`sizes.json` |
| AmmoStacks.cs | 口径ごとの 1 マスの弾数（EFT 風） |
| ItemState.cs | Vault 形式が忘れるもの（折りたたみストック等の可動部、M134 の箱の残弾、弾のスタック、撃ち終わった薬莢と薬室に残った薬莢、グラップルガンのマガジン、燃料）と、使い捨てランチャーをデータ上で込める処理（`SingleUseChambers`、`LoadAsNewInData`：動く部品の記録は捨てて新品に。ランチャーの形は残す）、スタックの弾の並び（LayProxies）、片手分として取る数（PalmCount：ゲームの Smart Ammo Palming に合わせる） |
| Explosives.cs | 作動させた爆発物（ピンを抜いた手榴弾など）の判定。しまうときは新品と入れ替える（`Board.TryPlace`） |
| ItemWeight.cs | アイテム全体の重さ（テクスチャ・モデル）を量る。ICONS の判定に使う |
| ItemData.cs | アイテムの mod ファイルの大きさ、読み込み済みかどうか。`ModularParts` |
| ModNames.cs | 部品がどの mod のものかを覚える（`modnames.json`）。「Missing mod」の表示に使う |
| MountFix.cs | Vault の「何番目のマウント」がずれる問題の補正（Modular Workshop、Universal Muzzle Attachment Point） |
| BreakOpen.cs | 中折れ式の銃の開き具合を保存して戻す。ボードに出ている間は、開いた銃身を止める（BreakHold） |
| LauncherState.cs | 発射器の形を保存して戻す（M72 の筒など、リモートミサイルの電源、Carl Gustaf の尾部と弾の位置） |
| RoundFix.cs | ストリッパークリップとスピードローダーの弾を、保存したとおりに戻す（StashBoard 自身の読み込み中だけ） |
| SpawnerIdShim.cs | ItemSpawnerID のない mod 部品が読み込みで消えるのを防ぐ（StashBoard 自身の読み込み中だけ） |
| VaultCompare.cs | 出しているアイテムが保存内容から変わったか（位置は 2 mm / 約 0.6 度の誤差まで同じとみなす） |
| Patches.cs | Harmony パッチ（下の表を参照） |
| Perf.cs | メモリの読み取り（PERFORMANCE、ログ）、`Budget` |
| GameWatch.cs | ゲーム全体の様子を 30 秒ごとにログに 1 行（`Game (...)`、1.3.2-a15）。ボードを閉じていても書く。テスト版は常に、リリースは Detailed log のときだけ。フレームの時間（平均 fps・中央値・遅い 1%・最大）、ガベージコレクションの回数と、50 ms を超えたフレームのうち起きた数（1.3.2-a16）、`FVRInteractiveObject.All` の数（毎フレーム動かすもの、アイテム、物理で動いているもの）、GpuMemory、メモリ。`StashBoardPlugin.Update` から毎フレーム `Tick` |
| GpuMemory.cs | グラフィックカードのメモリと 3D の使用率（1.3.2-a15）。Windows のカウンター（PDH の `GPU Process Memory`・`GPU Adapter Memory`・`GPU Engine`）を、裏のスレッドで 5 秒ごとに読む（全プロセスを見るので数十 ms かかるため）。Unity には触らない |
| Scores.cs | ボードを開いたシーンでは、次のシーンまでスコアをランキングに送らない（Sodalite の `LeaderboardAPI.LeaderboardDisabled`） |
| Palette.cs | 配色（Field / Slate / Gunmetal / Midnight） |
| CallerName.cs | `CallerMemberNameAttribute` の自前定義 |

## Patches.cs の中身

| クラス | 何をするか |
|---|---|
| VaultScanPatches | ゲームがシーンを保存用に走査する間、ボードに出ているアイテムを隠し、二重に保存されないようにする（SafehouseProgression も Vault のシーン保存を使う） |
| RoundPatches | 手のひらの弾のスタックを、ボードの上で離したときにばらけさせず、スタックのまましまう |
| MagazinePatches、ClipPatches、SpeedloaderPatches | 持ったマガジン・クリップ・スピードローダーで B / Y（弾を 1 発出す操作）をしたとき、グリッドの上か AMMO タブの前なら、その弾を倉庫に入れる |
| GrabLaserPatches | B / Y のグラブレーザーでグリッドを指す。手の当たり位置（private な RaycastHit）は、DynamicMethod で直接読み書きする |
| WholeItemPatches | Board\WholeItem.cs の保護 |
| PointerPatches | 手ごとの更新のあとに、ボードのポインターを処理する（POINTER 設定） |
| SceneSavePatches | ボードを開いたままシーンを保存すると、ボードの位置も保存し、読み込むとそこに開き直す。ゲームが読み飛ばす項目として入れるので、StashBoard がなくてもセーブは読める。テスト版は、ゲームが読み込む Vault ファイルを 1 行ずつログに書く（`Vault load: ...`、1.3.2-a16。StashBoard 自身のアイテムの読み込みは書かない（a17 から。a16 では書いていた）。リリースは Detailed log のときだけ） |
| DamagePatches | ボード上のアイテムの `Damage(Damage)` を止める。弾の暴発（isCookingOff）も止める |

MountFixPatches は MountFix.cs に、RoundFixPatches は RoundFix.cs にあります。

## ボードのファイル（src\Board\、すべて `partial class Board`）

1.3.2-a2 で、1 万行あった Board.cs を話題ごとに分けました。ファイルの中は `// ---------- 名前 ----------` で区切っています。ボードの状態の変数は、多くが Board.cs の state にまとめてあります（話題のファイルの中にあるものもあります）。

| ファイル | 中身 |
|---|---|
| Board.cs | 本体：開く・閉じる（`OpenNew` → `Open` → `Setup`、`Rebuild`、`CloseBoard`）、入れ子の型（`Displayed`、`Slot`、`HandState`、`BoardButton` など）、状態の変数、保存（`SaveSoon` / `MarkDirty` / `FlushSave`）。`Carried`：作り直す・シーン保存から開くときに、新しいボードへ渡す横のパネルの状態（Setup の間だけ。1.3.2-a16） |
| Update.cs | 毎フレーム（`LateUpdate` → `LateUpdateBoard`）。`Lap` で部分ごとの時間を測り、遅いフレームのログに一番遅い部分を出す |
| Build.cs | ボードを組み立てる（`BuildVisuals`、ハンドル、ボタン `AddButton`、右パネルを隠す・出す、傾きのリセット、ロック） |
| Drawing.cs | 描画の部品：描く順番（`Q...`）、角の丸い四角、マテリアル、ボタンの形、アイコンの形。コードで作ったメッシュとマテリアルの持ち主の一覧（`Own`：ボード、`OwnWindow`：OPTIONS の窓、`OwnList`：セットの一覧、`OwnTable`：テーブル。1.3.2-a17 から。持ち主と一緒に捨てる）。新しく作るときは、どれかを通す |
| Text.cs | 文字を作る・幅を測る・入るように縮める |
| Cards.cs | グリッドのカード（色、名前・口径・弾数・MB の文字、作る・消す）とマスの枠 |
| Grid.cs | マス（空き `IsFree` → `PageLayout.IsFree`、指した位置のマス）、アイテムのマス数（実寸の測り方、`Footprint`。レーザーの点・抜いたピン・外れて自分で動く部品は測らない `EffectParts` / `LoosePieces`）、向き（`OrientForBoard`） |
| Store.cs | しまう（`TryPlace`、`ScanItem`）、取り出す（`Detach`）、出ているアイテムの読み直し（`Rescan`） |
| ShownItems.cs | 読み込んだアイテムをカードに載せる（`AttachDisplay`）、ポインター用の当たり判定、合わせ直し（`Refit`、`CheckFit`）。ボードにある間は、使い終わった物を消す mod のスクリプトを止める（`PauseRemovers`） |
| Loading.cs | ページのアイテムの読み込み（`LoadPage`、`StartSpawn`、`OnSpawned`）、MountFix からの呼び出し口 |
| Pages.cs | ページを出す・隠す（`ShowPage` / `HidePage`）、ページ送り、追加、削除 |
| Sets.cs | セットの一覧（ドロップダウン）、追加・移動・削除、名前の変更（キーボード）、PAGE SETS タブ |
| Icons.cs | 重いアイテムのアイコン表示（`WaitsAsIcon`、`StaysReal`、押したときの読み込み `LoadOnDemand`） |
| LoadingMarks.cs | 読み込み中の印（1.3.2-a14）：回るリング（`MakeSpinner`、毎フレーム `TurnSpinners`）、読み込み中のカード（`ShowCardLoading`）、指したときの経過秒数（`LoadingSub`）。バイスの板は Vise.cs |
| Preload.cs | Keep pages（離れたページを隠して残す）と PRELOAD（先読み）、止める基準（PC の残りメモリ `PreloadStopBytes` = 1 GB）、始める条件（ページとバイスの読み込みが終わって 0.5 秒、`PreloadMustWait`） |
| Performance.cs | PERFORMANCE タブとプリセット、DEBUG の数値パネル、遅いフレームとメモリのログ。設定はすべてのボードに共通なので、変えたときの処理（数値パネル、残したページ、カードの MB）は `OnEveryBoard` で開いている全部のボードにする（1.3.2-a16） |
| MissingMods.cs | 「Missing mod」：部品の mod 名を覚える（`ScanModNames`）、ゲームが知らない部品（`AbsentParts`）、表示する文字 |
| TopDisplay.cs | 上の表示（`UpdateHeader`、`Flash`、`FitHeadLine`）、右の列（PRELOADED / FROM MEMORY、先読みの進み具合） |
| NameWindow.cs | 指したアイテムの横に出る名札（`UpdateTooltip`） |
| Ghost.cs | 持ったアイテムを置く場所の表示（`UpdateGhost`、`BuildGhost`） |
| Hands.cs | 空いた手：ボタン・ハンドルに触る、ハンドルを動かす（`StartDrag` / `ContinueDrag`）、振動 |
| Pointer.cs | 指す・取る（POINTER 設定、B / Y のグラブレーザー、手を近づけて直接取る NearReach）、ゲームのポインターの準備（`ChoosePointLayer`）と呼び出し口（`OnPointed`） |
| RoundStacks.cs | グリッドの弾の束（1 マスの数、束に足す `MergeInto` / `AddToStack` / `StoreRoundAt`、取った残り、複数の種類）、SET OPTIONS の AMMO タブ（Rounds per cell） |
| Caliber.cs | 口径と残弾（`CaliberOf`、`LoadedOf`、17/30 の表示） |
| Table.cs | テーブル（セットごとの設定、作る、ボードの下に保つ、載った物を一緒に動かす）、TABLE タブ |
| Trash.cs | TRASH MODE、ゴミ箱、CLEAR TABLE |
| Options.cs | 窓（OPTIONS、確認）、設定の行（`OptionRow`、`RowLabel`、`BeginRows` / `EndRows`）、(?) の表示（`HelpDot`、`UpdateHelp`）、SIZE タブ、窓を開いている間のアイテムのロック |
| Help.cs | (?) の文：説明（`RowHelp`、`RowHelpJa`）、初期値（`RowDefault`）、数値の範囲（`RowRange`） |
| Lang.cs | LANGUAGE（`L(en, ja)`）、ボタンのヒント（`ApplyHints`）、LANGUAGE タブ |
| SceneSave.cs | ボードを開いたままのシーン保存と、読み込んだときに開き直す。保存する印の中身（セット・ページ・ロック、1.3.2-a16 から横のパネルの開閉・タブ・SIDE PAGE・バイスを持つボード）はファイル先頭の summary に。開き直すときは `Carried` で横のパネルを渡し、バイスを持っていたボードから開く |
| Shared.cs | 同じページを複数のボードで開いたときの、アイテムごとの受け渡し（`_away`、`PressIcon`、`BringHere`、`Adopt`、`SyncShared`）、セットやページが動いたときの付け直し（`FixIndices`。OPTIONS 画面とセットの一覧が選んだセットも `KeepChosenSets` で探し直す） |
| MiniPanel.cs | 右パネルのタブ（SIDE / AMMO / DELETED / OFF）と SIDE PAGE（子のボードを小さく表示。旧名 MINI PAGE。コードの中では mini のまま）。小さなボード（`IsMini`）と親のボード（`_miniParent`）は別のもので、親に頼る所は `Host`・`ParentWindowOpen`・null の確認を通す（親のないバッグのインベントリに向けて。1.3.2-a12 から） |
| PageRules.cs | ボードが出すページの種類（セットのページ / AMMO のスロット。1.3.3 でバッグ）と、その決まり（保存先、入る物、1 マス固定、アイコン、B / Y の 1 発、表示の文）。種類による違いはここにまとめ、印を散らさない（1.3.2-a11 までは `_ammoSlot` が約 20 か所） |
| AmmoPanel.cs | 右パネルの AMMO タブ。画面、弾の取り出し（`TakeAmmo`）、スロットと装填（`PressLoad` → `LoadInto`、使い捨てランチャーは `LoadLauncher`） |
| AmmoRounds.cs | 弾の種類（`RoundKind`）、束の数え方・減らし方（`StacksWith`、`TakeRounds`）、スロットに入る物の判定（`SlotRefuses`）、1 発の装填（`AddOneRound`） |
| AmmoStore.cs | 弾をセットにしまう（`StoreRounds`）、AMMO の前で離した・抜いた弾（`DropAtAmmo`、`StoreOne`）、UNLOAD TABLE（`PressUnloadTable`）、マガジンなどの中の弾の読み取り（`RunsIn`、`TopRound`） |
| DeletedPanel.cs | 右パネルの DELETED タブ。消すときの記録（`Remember` など）と、手に取る処理（`TakeDeleted`） |
| Vise.cs | バイス（Modular Workshop の土台を載せる台。全セット・全ボードで 1 つ）。読み込み中は台の上に板を出す（`UpdateViseLoading`、1.3.2-a14） |
| WholeItem.cs | ボード上のアイテムは丸ごと掴む・部品をいじれない・スロットの出し入れ不可・ダメージを受けない |

## 流れ

- **しまう**：手を離した位置で `TryPlace` が置き場所を決めます。
  - マス数（SizeRules）、向き（`LocalRot`）、マス（X, Y, W, H）を決め、ゲームの Vault 形式でアイテムを文字にして `StashEntry.VaultJson` にします。
  - Vault が忘れる状態（ItemState）は `Parts`・`Proxies` に入れます。
  - アイテム自身は表示用に縮小して、ボードの子にします（`AttachDisplay`）。最後に `SaveSoon()` を呼びます。
- **取り出す**：掴むと `Detach` で元の大きさ・物理に戻し、エントリを消して `SaveSoon()` を呼びます。
- **ページを出す**：
  - エントリをゲームの Vault ローダーで生成します。同時に何個まで読むかは LOADING > Items at once です。
  - その間だけ MountFix、RoundFix、SpawnerIdShim が効きます。
  - 重いアイテムは、押されるまでアイテムスポナーの画像（アイコン）で出します（ICONS、判定は `WaitsAsIcon`）。メモリにあるかどうかは見ません。
  - 一度実物になったアイテムは、ゲームを終えるまで実物のままです（`StaysReal`）。押した物・しまった物は `_opened`、押さずに実物になった物は `_shownReal` に入ります。ICONS の設定を変えると `_shownReal` だけ空にします。
  - 前後のページの先読み（PRELOAD）と、離れたページを残す設定（MEMORY）があります。
- **変更の検出**：出しているアイテムを読み直して、VaultCompare で比べます。変わっていれば保存します（マガジンを抜いた、など）。
- **複数のボードの設定と状態**（1.3.2-a16）：
  - 設定（設定ファイル・stash.json）はすべてのボードで共通です。1 つのボードの窓で変えたら、見た目や状態を変える処理は全部のボードにします（`OnEveryBoard`、Performance.cs）。
  - 横のパネルの開閉・タブ・SIDE PAGE は、ボードごとに持ちます。`Data.PanelClosed`・`Data.MiniSet` / `MiniPage` は「最後に使ったもの」で、新しく開くボードの初めの状態にだけ使います。作り直すボード（`Rebuild`）とシーン保存から開くボード（`OpenAt`）は、`Carried` で元の状態を受け取ります。
  - バイスは全ボードで 1 つで、最初に組み立てたボードが持ちます（`_viseBoard`）。シーン保存から開くときは、持っていたボードを先に開きます。
- **複数のボード**（Shared.cs。SIDE PAGE も同じしくみ）：
  - 同じページを開いたボードのうち、アイテムの実物を持つのは 1 つだけです（`HolderElsewhere`）。ほかのボードではアイコンになります（`_away`）。
  - アイコンを押すと、実物をそのまま受け取ります（`BringHere`）。読み込み中か、出てから 2.5 秒以内なら、向こうで消してこちらで読み込みます。
  - ページを離れるボード、閉じるボードは、持っている実物を、残るボードに渡します（`AdoptAll`）。
  - ほかのボードで起きた変化（しまう、取り出す、移動）には、0.2 秒ごとに合わせます（`SyncShared`）。
- **消したアイテムの記憶**：
  - 消す前に、アイテムを `StashEntry` の形で `Deleted` に入れます。しまってあるアイテムは読み直してから、落ちているアイテムはバイスと同じ `ScanToEntry` で読みます。
  - 読めなかったときは記憶せずに消し、ログに書きます。
  - バイスに保存してあって読み込めない物（mod がない、データが壊れている、ローダーのエラー、90 秒の時間切れ、部品が欠ける）も、ここに入れます（`ViseToDeleted`）。ほかの物がバイスに載って、行き場がなくなった物も同じです（`SetViseItems`）。mod の読み込みが終わるまでは、バイスの物を読み込みません。
  - 取り出すときは、ゲームのローダーで作って手に渡し、渡せたら一覧から消します。渡せないとき（手がふさがっている、mod や部品が足りない）は、作った物を消し、一覧に残します。
- **AMMO タブ**：
  - 弾の数は、選んだセットの倉庫データだけで数えます（アイテムは読み込みません）。マガジン・バッグの中の弾と、撃ち終わった薬莢は数えません。
  - 弾を使うときは、ボードに出ているページの束から先に使います。束のデータを減らしてから、出ている実物を作り直します。
  - 弾をしまうときは、データを先に変えます。同じ種類の弾があるスタック（その種類だけのものが先）、次に 1 ページ目の左上から順に空いている所です（横向き。そのページに横向きで入らなくなったら、1 マスより長い弾は縦向きでも探します。1.3.2-a19 から）。ボードに出ているページは、`StackChanged` と `SyncShared` が後から合わせます。入らない弾は抜きません（散らばると重いため）。
  - スロットは、どのセットにも入らない 1 マスのページ（`Ammo.SlotPage`）です。SIDE PAGE と同じしくみの、小さなボード（決まりは `AmmoSlotRules`、PageRules.cs）で出します。
  - 装填のあとは、`ammo.json`（スロット）を先に、`stash.json`（弾）を後に保存します。間でゲームが落ちると、弾が増えることはあっても、減ることはありません。
- **シーン保存**：ボードのアイテムはシーン保存に入れず、倉庫にだけ持ちます（VaultScanPatches と Vise）。
- **保存**：`StashStore.Save()` は、`StashText` が作ったページごとの文字をつなげて、裏のスレッドで書きます（`SaveFile`）。
  - どのページが変わったかを、コードのほかの場所が知らせる必要はありません（`SaveSoon()` を呼ぶだけ）。
  - `StashEntry` / `PartState` / `StashPage` に項目を足したら、`StashText` の `Same()` と項目の一覧にも足します。足し忘れると、起動時に警告を出し、毎回全体を作り直します（遅いだけで、データは正しい）。
  - 確認：全体を一度に作った文字と比べ、違えば警告を出して全体のほうを書きます。テスト版ではボードを閉じたとき、リリース版ではゲームの終了時だけ（1 回 30～40 ms かかるため。1.3.2-a10 までは、テスト版で Detailed log が ON なら保存のたびにしていました）。
- **バックアップと古い版**（1.3.2）：
  - 起動時、何かを書く前に、`stash.json`・`deleted.json`・`ammo.json`・`sizes.json` を `backups\<日時>\` に写します（`Backups.AtStart`）。前の写しと同じなら写しません。新しい 5 つと、新しい 7 日分の各日の最新を残し、ほかは消します（名前の形が合うフォルダだけ）。
  - 3 つのファイルは、保存した版を `SavedBy` に持ちます（`stash.json` と `ammo.json` は `Version` の次の項目、`deleted.json` は `Deleted.Save` が頭に書く）。古い版は知らない項目を落とすので、1.3.2 より前の版で保存すると消えます。消えたファイルは古い版のものとみなします。
  - 自分より新しい版が保存したファイルがあれば、写しを `backups\<日時>_from-<版>\` に作り（新しい 3 つを残す）、ログとボードの上の表示（開くたび、10 秒）で知らせます。保存はそのまま続けます（保存を止めると、しまった物が消えるため）。
- **スコア**（1.3.2）：ボードを開くと `Scores.BoardOpened()` が Sodalite のロックを取り、次のシーンを読み込んだとき（`SceneManager.sceneLoaded`、Single のみ）に返します。Sodalite は Steamworks の `SteamUserStats.UploadLeaderboardScore` に Prefix を当てていて、ロック中は送りません（1.5.2 の DLL で確認）。TnH では、ボードの上の表示で知らせます。
- **ログ**：`StashBoardPlugin.Detail()` は Detailed log が ON のときだけ書きます。`Perf.SaveReason()` は保存の理由を数えます。
