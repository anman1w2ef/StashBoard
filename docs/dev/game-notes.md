# H3VR 本体について調べたこと

これまでに、ゲームのコード（Assembly-CSharp.dll）を読んだり、ゲーム内で試したりして分かったことです。ゲームや他の mod の更新で変わることがあるので、頼る前にコードで確かめてください。

## ゲームのコードを読む

- 対象は `F:\SteamLibrary\steamapps\common\H3VR\h3vr_Data\Managed\Assembly-CSharp.dll` です。主な名前空間は `FistVR` です。
- 逆コンパイルには ILSpy のコマンドライン版を使います（`dotnet tool install -g ilspycmd`）。
  - 例：`ilspycmd -t FistVR.FVRFireArmRound <Assembly-CSharp.dll のパス>`
  - ilspycmd の版によって、必要な .NET ランタイムが違うことがあります。動かなければ、入っている SDK に合う版を選んでください。
- BepInEx / HarmonyX / Sodalite の DLL は、Gale プロファイルの `BepInEx\core` と `BepInEx\plugins\nrgill28-Sodalite` にあります。

## 弾（FVRFireArmRound）

- **手のひらのスタック（palmed rounds）**：
  - 持った弾で別の弾に触れて集められるのは、`isPalmable`、`MaxPalmedAmount > 1`、タグ `FVRFireArmRound` の 3 つが揃った弾だけです（タグは `OnTriggerEnter` が見ます）。
  - 次の 5 種類は、`isPalmable = true`、`MaxPalmedAmount = 5`（マイクロロケットは 7）なのに、タグがありません。数だけを見ると、片手に 6 発持ててしまいます（1.3.0 までの不具合。1.3.1 で `ItemState.CanPalm` を作って修正）。
    - `aRPG7Rocket`、`aPanzerFaust3`、`aM72Rocket`、`aRemoteMissile`、`mf_Microrockets`
  - 片手から片手へ B / Y で渡す処理は、タグを見ません。この処理には手を加えていません。
  - `AddProxy` は `new GameObject("Proxy")` を作り、ワールドでの大きさを保ったまま弾の子にします（`SetParent(transform)`）。
  - そのため、縮小・拡大した弾に付けると、Proxy の scale は逆数になります。
  - `UpdateProxyPositions` は、Proxy をワールド単位で並べます。
    - 持っていないとき：`position - up * PalmingDimensions.y * (i + 2)`
    - 持っているとき：`-forward * z - up * y`
  - ボードは弾を縮小・拡大して並べるので、そのままでは間隔がずれます。そこで `ItemState.FixProxyScale` / `LayProxies` で、ボード上は実寸のときと同じ見た目に並べ直します。取り出すときは、元の大きさに戻してから `UpdateProxyDisplay()` を呼びます（1.2.1 で修正）。
- **暴発**：
  - `Damage(Damage d)` で `Dam_TotalKinetic > 100` のとき、private な `isCookingOff` が立ちます。すると `Splode` → `Fire` が起き、薬莢が消えます。
  - トマホークで雷管を叩くと、ボードの弾が消えていたのはこれが原因です。
  - `DamagePatches` で、ボード上のアイテムの `Damage` を止め、`isCookingOff` も戻しています。

## 弾を込める（マガジン、クリップ、スピードローダー）

コードで確認しました（ゲーム内では未確認）。

- `FVRFireArmMagazine.AddRound(弾種, 音, 表示)` は、満タンなら何もしません。口径は見ずに、マガジンの口径の弾として入れます。音は足した後に鳴らすので、音の設定がないマガジンでは、足した後で例外になることがあります。
- マガジンとクリップは、末尾に足し、末尾から取ります。最後に込めた弾から撃ちます。
- `SpeedloaderChamber.Load` は、空きを見ません。空の穴をこちらで探します。
- `AM.GetRoundSelfPrefab(口径, 弾種)` は、その口径に登録のない弾種だと例外になります。
- `CartridgeBox`（弾箱）、`MinigunBox`、`sblpCell` は `FVRFireArmMagazine` から派生しています。AMMO のスロットは、`CartridgeBox` だけ受け付けません。
- `MinigunBox`（M134 の弾箱）は、弾の数を `NumBulletsLeft` で持ち、種類は `RoundClass` の 1 つだけです。込めるときは `NumBulletsLeft` を足します。マガジンとしての弾（`m_numRounds`）は、見た目の数発だけです。
- `RemoveRound`（マガジン、クリップ、`MinigunBox`）は、弾が無限の設定では何もしません。くり返しの条件に使うと終わらなくなります。決まった数を抜くときは、`LoadedRounds` と `m_numRounds` を直してから `UpdateBulletDisplay` を呼びます（AmmoStore.cs の `TakeOut`）。
- 持った M134 の弾箱で B / Y を押すと、ゲーム自身の処理が例外になることがあります（1.3.0-a9 のログ。`FVRFireArmMagazine.UpdateInteraction` の中）。そのため、グリッドと AMMO タブの前では、押しても何も起きないようにしています（1 発ずつ抜く機能は a11 でなくしました）。
- バラの弾が何百発も散らばると、ゲームがとても重くなります（本人が確認）。
- `Speedloader.ForceEmpty` は、撃ち終わった薬莢も消します。薬莢を残すときは、`SpeedloaderChamber.Unload` を 1 つずつ呼びます。
- クリップとスピードローダーも、B / Y（またはタッチパッドの上）で 1 発出ます（`CanManuallyEjectRounds` のとき）。スピードローダーは、最初の入っている穴から出ます。
- マガジン・クリップ・スピードローダーの弾は、Vault 形式で保存されます。

## Vault 形式（アイテムの保存・読み込み）

- 倉庫の各アイテムは、ゲームの Vault 形式の文字列（`StashEntry.VaultJson`）です。倉庫の約 8 割はこのデータで、1 個あたり約 1.8 KB あります。
- **Vault が持っていないもの**（`ItemState` で補う）：
  - 折りたたみストックなどの可動部の状態
  - M134 の弾箱の残弾（表示の 10 発しか持たない）
  - 手のひらの弾のスタック
- **マウントの番号**：
  - Vault は、アタッチメントが付いているマウントを「銃のマウント一覧の何番目か」で持っています。
  - Modular Workshop の銃は、部品から一覧を作り直します（1.3 からは並べ替えもします）。Universal Muzzle Attachment Point も、マウントを後から足します。
  - このため番号がずれることがあり、`MountFix` で位置から正しいマウントを選び直しています。
- **ItemSpawnerID**：ID の登録がない mod 部品（例：ModulAK の AK12 ストック）は、ゲームの Vault ローダーが捨てます。`SpawnerIdShim` で、StashBoard の読み込み中だけ仮の ID を登録しています。
- **クリップとスピードローダーの弾**（1.2.2 で修正）：
  - `FVRFireArmClip.Awake` は、最初の弾を入れた状態で作ります。ローダーは保存した弾が 1 発以上あるときだけ `ReloadClipWithList` を呼ぶので、0 発のクリップは満タンで戻っていました。
  - `ReloadClipWithList` は「保存した数 − 容量」番目から読みます。途中まで残ったクリップでは負の番号になり、`ArgumentOutOfRangeException` で読み込みが止まります。
  - `Speedloader` も、ローダーが 0 発のときに飛ばすのは同じです。保存した数だけ先頭から入れ、残りの穴には触りません。
  - `RoundFix` で、StashBoard の読み込み中だけ、空から始めて保存した弾を入れます。マガジンは 0 発でも入れ直されるので、問題ありません。
- **燃料（`FuelAmountLeft`）**（1.3.1 で修正）：
  - Vault に残らないので、満タンで戻っていました。`ItemState` が種類 `@Fuel` で持ちます。
  - 本体で燃料を持つマガジンは 6 つで、そのうち `aFlameThrowerFuel` の 5 つを対象にしています（火炎放射器のタンク 2 種、スティンガーの BCU、レーザーピストルのセル、クロスボウのバッテリー）。残りの `PotatoCannon_Cap` は、燃料が減らないので対象外です。
  - 満タンの量は、出てきたときの値（`m_startingFuel`）です。
- **撃ち終わった薬莢**（1.2.2 で修正）：
  - Vault は弾の種類だけを残し、撃ち終わった印を残しません。そのため、薬莢は未使用の弾で戻っていました。
  - 修正済み：薬莢と、スピードローダー（ドラム、ムーンクリップ）に残った薬莢。`ItemState` の `CaptureCasings` / `RestoreCasings` が `StashEntry.Parts` に持ちます。
  - 排出された薬莢は、ゲームの設定の時間がたつと消えます（`m_isKillCounting`）。ボードに置いたときに `SetKillCounting(false)` で止めます。
  - 修正済み：薬室に残った薬莢。`Revolver`、`SingleActionRevolver`、`BreakActionWeapon`、`Derringer`、`LAPD2019` の 5 つは、`GetChamberRoundList` が撃ち終わった弾も返します。`CaptureChambers` / `RestoreChambers` が、全部の薬室の状態を種類 `@Chambers` で `StashEntry.Parts` に持ちます。
    - ほかの銃（ボルトアクション、自動拳銃など）は撃ち終わった弾を返さないので、薬莢は消えて戻ります（コードで確認、ゲームでは未確認）。
    - `GetChamberRoundList` を持たない銃は、薬室の中身がまったく保存されません（`M72`、`RPG7`、`CarlGustaf`、`RGM40`、`RemoteMissileLauncher`、`FBlockPistol`、`MF2_RL`、`PotatoGun` など）。1.3.1 で、この 8 つの薬室も `@Chambers` で持つようにしました（`ChambersForgotten`）。
      - 次のものは直していません：`RevolvingShotgun` と `GrappleGun`（シリンダーの有無と揃える必要がある）、`SimpleLauncher2`（迫撃砲。筒に入った弾が発射されるおそれがある）、`Piat`、`HMFlareLauncher`、`RubberbandPistol`（`FChambers` に薬室が入っていない）、`BarrageBox`、`MeatNailer`、`HCB`、`SRG`、`Girandoni`、`Airgun`。
    - `DoesAutoChamber` の薬室は、出したときに `Start` が弾を込めます。空でしまった M72 が、弾入りで戻る原因でした。本体では `M72A7`、`CompoundPistol`、`RayGun` の 3 つです。`RestoreChambers` が `DoesAutoChamber` を切り、切ったことを `_comesLoaded` に覚えます（もう一度しまうときに必要）。
    - `StingerLauncher` は薬室がなく、`m_hasMissile` だけを見ます。撃った後は `@Chambers` に `-` を 1 つ入れて表します。
    - `CarlGustaf` は、薬室に弾があるのに `ShellInsertEject.CSState` が `In` でないと、尾部もロックも動かせなくなります（1.3.1-a2 の不具合）。弾を戻した後に `LauncherState.ShellIn` で奥まで入れます。
    - 発射器の形も Vault に残りません。`LauncherState.cs` が種類 `@Launcher` で持ちます（M72 の筒・フタ・安全装置・照準、リモートミサイルの電源、Carl Gustaf の尾部・ロック・弾の位置）。Carl Gustaf のハンドルを引いた状態は戻しません。
    - mod の `SingleUseLauncher`（JerryAr の RPG-26 など）は、薬室が空で `fired` が false だと、発射後の演出（フタが飛ぶ、炎、耳鳴り）を流します。空のまま戻すときは、`LauncherState.MarkUsed` が `fired` を true にします。
    - `SetLoadedChambers` は先頭の薬室から詰めて込めるので、途中に空きがあると弾の位置がずれます。薬莢が 1 つでもあれば、StashBoard が元の位置に直します。薬莢がないときは、ずれたままです。
    - 薬室の `m_round` はプレハブそのものです。`m_round.Fire()` を呼ぶと、その弾がすべて撃ち終わった扱いになります。薬室の `Fire()` を使います。
    - 薬室とスピードローダーを直すのは、読み込んだ直後の 1 回だけです（`RestoreParts` の `again`）。後からもう一度直すと、その間に抜いた弾が増えます。
  - 修正済み：バッグの中の薬莢（薬莢、スピードローダー、薬室に薬莢のある銃）。`CaptureInside` / `RestoreInside` が、スロットの番号（例：`@in/s2`）で場所を覚えます。バッグの中には同じ名前の物が並ぶので、名前では見分けられません。
    - ゲームの読み込みは、中身をスロットに入れ終えてから StashBoard に渡します。スロットにある薬莢は、時間がたっても消えません（どちらもコードで確認）。
    - バッグの中の銃は、薬室の薬莢だけを直します。折りたたみストックや、中折れ式の開き具合は戻しません。
- **中折れ式の銃の開き具合**（1.2.2 で修正）：
  - `BreakActionWeapon` の銃身は、本体とは別の Rigidbody で、HingeJoint でつながっています。本体を固定しても、ラッチが外れていれば重力で開きます。HingeJoint で開く銃は、この種類だけです。
  - Vault は開き具合を残さないので、読み込むと閉じて戻ります。ラッチの状態は private な `m_isLatched` です。
  - `HingeEjectLimit` より開くと、ゲームが薬莢を出します（`m_EjectsOnOpen` の銃）。そのため、ボードの上で勝手に開くと薬莢も落ちます。
  - `BreakOpen` が、角度を種類 `@BreakOpen` で `StashEntry.Parts` に持ちます。ボードに出ている間は銃身を kinematic にして止め、取り出すときに戻します。
  - Unity は、HingeJoint のある物を非表示にして出し直すと、そのときの角度を 0 とみなします。`BreakHold` が、隠すときに閉じ、出すときに開き直します（本人が 1.2.2-a4 で確認）。
- **シーン保存**：
  - Vault のシーン保存（SafehouseProgression、SceneSaveEverywhere も使う）は、シーンを走査して保存します。
  - ボードに出ているアイテムは倉庫側にあるので、走査中は隠します（`VaultScanPatches`）。

- **バイスの保存**（1.3.0-a3 で修正。1.2.0 から 1.2.2 までは保存できていませんでした）：
  - `ScanObjectToVaultFile` は、何かの子になっているアイテムを読みません。プラットフォームは台の子なので、読む間だけ親を外します。
  - ゲームの終了時は、壊れる順番が決まっていません。銃が先に消えた状態で読み直すと、銃を失います。そのため、閉じる前に読み、壊れるときには読みません（`SnapshotViseForQuit` / `DropVise`）。

## 手・ポインター

- **手に渡す**（`FVRViveHand.RetrieveObject`）：グリップを離したあとに渡しても、落ちません。手を離す判定は、ボタンを押した・離した瞬間（`TriggerUp`、`GripDown` など）で決まるためです（コードで確認、ゲームでは未確認）。
- ゲーム純正のポインター（アイテムスポナーやベンダーと同じもの）は、`FVRPointable` を継承したコンポーネントに当たると、毎フレーム `OnPoint` を呼びます。ボードは `BoardPointable` で、これに乗っています。
- グラブレーザー（B / Y）の当たり位置は、`FVRViveHand` の private な RaycastHit のフィールドに入っています。通常は 3 m まで届きます。
  - `GrabLaserPatches` が、DynamicMethod を使って直接読み書きします（毎フレームの boxing を避けるため）。作れないときはリフレクションで代わりにします。

## 性能（1.2.1 の時点で実測）

- **StashBoard の毎フレームの処理**：0.08〜0.50 ms
- **保存 1 回**：倉庫全体を文字にし直すので 14〜18 ms かかります（整形なし、約 2.05 MB）。整形ありの頃は 16〜20 ms でした。そのため、1 秒以内の変更はまとめて保存しています。
- **ページを開く時間**：0.2〜0.8 秒です。大半は、ゲームのアイテム生成の時間です。
- **メモリ**：
  - 読み込んだアイテムのデータは、ゲームを再起動するまで残ります。
  - そのため MEMORY（離れたページを残す）では、メモリはほとんど増えません。メモリに効くのは PRELOAD と ICONS です。
  - PRELOAD は、PC の空きメモリが 3 GB を切ると自動で止まります。
- **ModulWorkshop Optimizer**：入れていると、Modular Workshop の銃が現れたときに部品を読み込むので、数秒止まることがあります（ICONS > Modular as icons の理由）。
- **150〜200 ms の重いフレーム**：ログにありましたが、StashBoard は関わっていませんでした。

## そのほか

- ボードのフォントには日本語の文字がありません。日本語は、PC の日本語フォントで描いています（Lang.cs）。
- 設定の値は、BepInEx の config（プロファイルごと）に入ります。アイテム・ページ・セット（サイズ・弾薬・テーブル設定を含む）は倉庫データ（全プロファイル共通）に入ります。
- 起動時に OldSettings が古い設定を移すと、そのことがログに出ます。
