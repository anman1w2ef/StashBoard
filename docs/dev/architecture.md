# 仕組みの地図

各ファイルの先頭の `/// <summary>` に、詳しい役割とゲーム側の事情が書いてあります。ここはその索引です。行番号はすぐ変わるので、区切りコメントや名前で探してください。

## ファイル

| ファイル | 役割 |
|---|---|
| Plugin.cs | BepInEx の入口（`StashBoardPlugin`）。設定の登録（Config.Bind）、パッチの適用、倉庫の読み込み、手首メニューのボタン、版の定数 |
| Board.cs | ボード本体（`partial class Board : MonoBehaviour`）。下の「Board.cs の区切り」を参照 |
| Lang.cs | LANGUAGE（`L(en, ja)`）、ボタンのヒント、(?) の日本語説明 `RowHelpJa`、初期値 `RowDefault` |
| Pointer.cs | 指す・取る（POINTER 設定、B / Y のグラブレーザー、手を近づけて直接取る NearReach） |
| MiniPanel.cs | 右パネルのタブ（SIDE / AMMO / DELETED / OFF）と SIDE PAGE（子のボードを小さく表示。旧名 MINI PAGE。コードの中では mini のまま） |
| DeletedPanel.cs | 右パネルの DELETED タブ。消すときの記録（`Remember` など）と、手に取る処理（`TakeDeleted`） |
| Deleted.cs | 消したアイテムの一覧（`Deleted`、`DeletedItem`）と `deleted.json` の読み書き。最大 300 個、新しい順 |
| AmmoPanel.cs | 右パネルの AMMO タブ。画面、弾の取り出し（`TakeAmmo`）、スロットと装填（`PressLoad` → `LoadInto`） |
| AmmoRounds.cs | 弾の種類（`RoundKind`）、束の数え方・減らし方（`StacksWith`、`TakeRounds`）、スロットに入る物の判定（`SlotRefuses`）、1 発の装填（`AddOneRound`） |
| AmmoStore.cs | 弾をセットにしまう（`StoreRounds`）、AMMO の前で離した・抜いた弾（`DropAtAmmo`、`StoreOne`）、UNLOAD TABLE（`PressUnloadTable`）、マガジンなどの中の弾の読み取り（`RunsIn`、`TopRound`） |
| Ammo.cs | AMMO タブが覚えるもの（スロットの中身、サイクル、前に選んだもの）と `ammo.json` の読み書き |
| Shared.cs | 同じページを複数のボードで開いたときの、アイテムごとの受け渡し（`_away`、`PressIcon`、`BringHere`、`Adopt`、`SyncShared`） |
| Vise.cs | バイス（Modular Workshop の土台を載せる台。全セット・全ボードで 1 つ） |
| WholeItem.cs | ボード上のアイテムは丸ごと掴む・部品をいじれない・スロットの出し入れ不可・ダメージを受けない |
| BoardPointable.cs | ゲーム純正のポインター（FVRPointable）でボードの部品を指せるようにする |
| Data.cs | 倉庫データの型（`StashData` → `StashGroup`（セット）→ `StashPage` → `StashEntry`、`StashVise`、`PartState`） |
| StashStore.cs | stash.json の読み書き（一時ファイル → 置き換え、`.bak`、裏のスレッドで書き込み）、古い形式からの移行 |
| StashText.cs | 保存用の文字を、変わったページだけ作り直す。前回の中身の写しと、全項目を比べて変化を見つける |
| OldSettings.cs | 古い設定ファイルの項目を、新しい名前へ一度だけ移す |
| SizeRules.cs | マス数の決め方（Model モード＝実寸、Category モード、Overrides）。`sizes.json` |
| AmmoStacks.cs | 口径ごとの 1 マスの弾数（EFT 風） |
| ItemState.cs | Vault 形式が忘れるもの（折りたたみストック等の可動部、M134 の箱の残弾、弾のスタック、撃ち終わった薬莢と薬室に残った薬莢）と、スタックの弾の並び（LayProxies） |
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
| Palette.cs | 配色（Field / Slate / Gunmetal / Midnight） |
| CallerName.cs | `CallerMemberNameAttribute` の自前定義 |

## Patches.cs の中身

| クラス | 何をするか |
|---|---|
| VaultScanPatches | ゲームがシーンを保存用に走査する間、ボードに出ているアイテムを隠し、二重に保存されないようにする（SafehouseProgression も Vault のシーン保存を使う） |
| RoundPatches | 手のひらの弾のスタックを、ボードの上で離したときにばらけさせず、スタックのまましまう |
| MagazinePatches、ClipPatches、SpeedloaderPatches | 持ったマガジン・クリップ・スピードローダーで B / Y（弾を 1 発出す操作）をしたとき、グリッドの上か AMMO タブの前なら、その弾を倉庫に入れる |
| GrabLaserPatches | B / Y のグラブレーザーでグリッドを指す。手の当たり位置（private な RaycastHit）は、DynamicMethod で直接読み書きする |
| WholeItemPatches | WholeItem.cs の保護 |
| PointerPatches | 手ごとの更新のあとに、ボードのポインターを処理する（POINTER 設定） |
| SceneSavePatches | ボードを開いたままシーンを保存すると、ボードの位置も保存し、読み込むとそこに開き直す。ゲームが読み飛ばす項目として入れるので、StashBoard がなくてもセーブは読める |
| DamagePatches | ボード上のアイテムの `Damage(Damage)` を止める。弾の暴発（isCookingOff）も止める |

MountFixPatches は MountFix.cs に、RoundFixPatches は RoundFix.cs にあります。

## Board.cs の区切り（`// ---------- 名前 ----------`）

上から順に並べています。

- static entry points / saved with the scene / types / state / lifecycle
- which mod each stored part comes from / pointer setup
- visuals / table under the board / vertex-colored rectangles / styled parts
- rounds of several kinds in one slot / occupied areas / large items as icons
- item name window（ネームプレート） / grid helpers
- pages / page sets (drop-down list) / trash / windows (options / confirm)
- options: performance / rows under a setting that is OFF（灰色） / PERFORMANCE presets / debug: stat panel / debug: memory per item
- options: ammo / options: table / options: page sets / options: keyboard for set names
- more than one board / the game's loader building StashBoard's items (MountFix)
- performance: kept pages / performance: preload
- placing / taking / caliber
- game pointer callbacks / per frame / top display, right column
- empty hand: touch buttons / handles / ghost

主なメソッドは次のとおりです。

- 開く：`OpenNew()` → `Setup()` → `Rebuild()`
- ページ：`ShowPage()` / `HidePage()` / `LoadOnDemand()`
- しまう：`TryPlace()` → `AttachDisplay()`
- 取り出す：`Detach()`
- 弾：`StoreRoundAt()` / `AddToStack()` / `MergeInto()`
- 保存：`SaveSoon()` / `MarkDirty()` / `FlushSave()`
- OPTIONS：`ShowOptions()` / `OptionRow()` / `RowLabel()` / `BeginRows()` / `EndRows()`
- 上の表示：`UpdateTooltip()`、`Flash()`、`FitHeadLine()`（下の行の左と右が重ならないようにする）
- 毎フレーム：`LateUpdate()` → `LateUpdateBoard()`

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
  - 弾をしまうときは、データを先に変えます。同じ種類の弾があるスタック（その種類だけのものが先）、次に 1 ページ目の左上から順に空いている所です。ボードに出ているページは、`StackChanged` と `SyncShared` が後から合わせます。入らない弾は抜きません（散らばると重いため）。
  - スロットは、どのセットにも入らない 1 マスのページ（`Ammo.SlotPage`）です。SIDE PAGE と同じしくみの、小さなボード（`_ammoSlot`）で出します。
  - 装填のあとは、`ammo.json`（スロット）を先に、`stash.json`（弾）を後に保存します。間でゲームが落ちると、弾が増えることはあっても、減ることはありません。
- **シーン保存**：ボードのアイテムはシーン保存に入れず、倉庫にだけ持ちます（VaultScanPatches と Vise）。
- **保存**：`StashStore.Save()` は、`StashText` が作ったページごとの文字をつなげて、裏のスレッドで書きます。
  - どのページが変わったかを、コードのほかの場所が知らせる必要はありません（`SaveSoon()` を呼ぶだけ）。
  - `StashEntry` / `PartState` / `StashPage` に項目を足したら、`StashText` の `Same()` と項目の一覧にも足します。足し忘れると、起動時に警告を出し、毎回全体を作り直します（遅いだけで、データは正しい）。
  - 確認：全体を一度に作った文字と比べ、違えば警告を出して全体のほうを書きます。テスト版ではボードを閉じたときと、Detailed log が ON なら毎回。リリース版ではゲームの終了時だけ。
- **ログ**：`StashBoardPlugin.Detail()` は Detailed log が ON のときだけ書きます。`Perf.SaveReason()` は保存の理由を数えます。
