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
- **Vault のフラグ**：Vault はアイテムを保存するとき `FVRPhysicalObject.GetFlagDic()` の文字の組を一緒に書き（`VaultSystem.SavePhysicalObjectToVaultObject`）、読み込むとき `ConfigureFromFlagDic()` に返します（`SpawnVaultFileRoutine`）。どちらも virtual です。バッグごとのデータ（1.3.3 の予定）を、バッグのアイテムに番号で結び付けるのに使えそうです。確かめたのは呼び出しがあることだけで、試していません（2026-12-06）。
- **Smart Ammo Palming**（ゲームの設定。中の名前は `GM.Options.ControlOptions.SmartAmmoPalming`。`Enabled = 0` が初期値で、ON）：
  - クイックベルトの弾のスタックを掴んだとき（`BeginInteraction`）と、スポーンロックの弾を取ったとき（`DuplicateFromSpawnLock`）に、もう片方の手が持つ物の空きの分だけ取ります。残りはスロットに残ります。
  - 数え方（`GetNumRoundsPulled`）：同じ弾のマガジン・クリップは `m_capacity - m_numRounds`、スピードローダーは空のチャンバーの数、同じ弾の銃は「マガジン（`IsDropInLoadable` のときだけ）の空き＋手で込められる空のチャンバー（または撃ち殻の入ったチャンバー）」。0 になったとき（手が空、別の弾、満タン、ほかの物）は全部取ります。
  - スポーンロック版は、銃のマガジンに `IsDropInLoadable` を見ません。StashBoard はクイックベルト版に合わせました（`ItemState.PalmCount`、1.3.2。AMMO タブ・マスのスタック・DELETED で使います）。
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
      - 次のものは直していません：`RevolvingShotgun`（シリンダーの有無と揃える必要がある）、`SimpleLauncher2`（迫撃砲。筒に入った弾が発射されるおそれがある）、`Piat`、`HMFlareLauncher`、`RubberbandPistol`（`FChambers` に薬室が入っていない）、`BarrageBox`、`MeatNailer`、`HCB`、`SRG`、`Girandoni`、`Airgun`。
    - `DoesAutoChamber` の薬室は、出したときに `Start` が弾を込めます。空でしまった M72 が、弾入りで戻る原因でした。本体では `M72A7`、`CompoundPistol`、`RayGun` の 3 つです。`RestoreChambers` が `DoesAutoChamber` を切り、切ったことを `_comesLoaded` に覚えます（もう一度しまうときに必要）。
    - `StingerLauncher` は薬室がなく、`m_hasMissile` だけを見ます。撃った後は `@Chambers` に `-` を 1 つ入れて表します。
    - `CarlGustaf` は、薬室に弾があるのに `ShellInsertEject.CSState` が `In` でないと、尾部もロックも動かせなくなります（1.3.1-a2 の不具合）。弾を戻した後に `LauncherState.ShellIn` で奥まで入れます。
    - 発射器の形も Vault に残りません。`LauncherState.cs` が種類 `@Launcher` で持ちます（M72 の筒・フタ・安全装置・照準、リモートミサイルの電源、Carl Gustaf の尾部・ロック・弾の位置）。Carl Gustaf のハンドルを引いた状態は戻しません。
    - **グラップルガン（`GrappleGun`）**（1.3.2-a18 で修正）：マガジン（`MagazineGrappleGun`）は `Speedloader` です。差し込むと `LoadCylinder` がボルトを銃の `Chambers`（`Awake` で `FChambers` に入る）に移し、`IsMagLoaded` を true にして見た目だけのマガジン（`ProxyMag`）を出します。マガジンの物体は消えます。`EjectCylinder` は銃の薬室の状態を新しいマガジンに写し、`IsMagLoaded` を false にしますが、銃の薬室は空にしません。`GetChamberRoundList` はなく、Vault は `IsMagLoaded` も薬室も残さないので、マガジンを入れたまましまうと、マガジンのない銃で戻っていました。`@Chambers` に薬室の状態と `b:Mag=1` を持ち、`LoadCylinder` と同じ順に戻します。先に `IsMagLoaded` と `ProxyMag` を戻し（`PutGrappleMagIn`）、次に薬室に込め、最後に次に撃つ薬室 `m_curChamber` を最初の撃っていない薬室にします（`GrappleNextBolt`）。銃の薬室は `ProxyMag` の下にあり、出ていないと `Awake` が動いていません（`ProxyMesh` がなく、`SetRound` の `UpdateProxyDisplay` で `NullReferenceException`）。a18～a21 は薬室を先に込めていたため、「Could not restore @Chambers on GrappleGun(Clone)」となり、マガジンも戻っていませんでした（a21 のログ。a22 で修正）。ボルトは、撃った後に巻き戻すと `Retracting` が `Autochamber` で込め直します。Better GrapplingGun（cityrobo）は射程などの数値を変えるだけです。
    - **使い捨てランチャー**（1.3.2-a18）：`DoesAutoChamber` は `Start` で込めた後も true のままです。マガジン・クリップ・ベルトを使わず、薬室がすべて `DoesAutoChamber`（または `_comesLoaded`）の銃を使い捨てとみなします（`ItemState.SingleUseChambers`。M72、Volks の AT4（`SimpleLauncher` の子）・RPO「Shmel」、JerryAr の RPG-26）。使い終わったものは `@Chambers` に `-` で入っています。AMMO スロットでは、この印を弾の種類に書き換えて読み込み直します（`LoadLauncher`）。銃そのものに込めないのは、mod ごとに「撃った」の印の持ち方が違うためです。弾はアイテムとしてあります（2026-12-07 の本人のログに、M72Rocket・RPG7 Rocket を手に持ち、AT 84mm Warhead・RPO の弾をしまった記録。どこから出したかは未確認）。
    - **使い終わると消える mod のスクリプト**：Volks の mod の `DM34Destroy`（AT4、RPO「Shmel」など）は、`chamber` が空になると `timeBeforedestruction` 秒後に `triggerDestroy` を消します（手に持っている間は数え直し）。ボードの上でも働くので、使い終わった AT4 はボードから消え、StashBoard が一度だけ読み込み直していました。1.3.2-a18 から、ボードに出している間はこのスクリプトを止め、取り出すと戻します（`PauseRemovers`）。AT4 は撃った後、自分のコルーチン（`SelfDestructCheck`、`DestroyDelay` 秒）でも消えます。これは止めていません（撃った直後にしまうと一度消え、データから読み込み直したものは消えません）。
    - mod の `SingleUseLauncher`（JerryAr の RPG-26 など）は、薬室が空で `fired` が false だと、発射後の演出（フタが飛ぶ、炎、耳鳴り）を流します。空のまま戻すときは、`LauncherState.MarkUsed` が `fired` を true にします。
    - **RPG-26 のピン**（JerryAr、`JerryComponent.SingleUseLauncher`）：ピンを引く部品 `pull`（`PinBase/PinPull`、OpenScripts2 の `MovableObjectPart`、Z 方向に 0～0.03）が `localPosition.z >= 0.025` になると、`pinpulled` を true にし、`pullcol` を切り、ピン（`pin`）に Rigidbody を付けて親から外し、`kapin`（KillAfter）で消します。引き金は、手に持ち、薬室に弾があり、`pullcol` が切れているときだけ撃てます。StashBoard は `MovableObjectPart` の位置を残すので、AMMO スロットで込め直した RPG-26 も、出たとたんにピンが抜けていました。1.3.2-a20 から、込め直すときは `@Chambers` のほかの記録を捨て、スポナーから出したときと同じ形で読み込みます（`ItemState.LoadAsNewInData`）。ランチャーの形（`@Launcher`：M72 の筒・フタ・安全装置）はそのまま残します（a21 から。本人「M72は格納したときに展開されてるときは展開されたままにするようにしてください」、2026-12-07。a20 では縮んだ形に戻していました）。
    - RPG-26 の薬室は `RPG7 Rocket` 口径なので、RPG-7 のロケット弾ならどれでも入ります（本人「これはこれで面白そうなので残します」、2026-12-07）。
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
- **SafehouseProgression（NGA、Code_Beta 0.1.10）の移動と読み込み**（2026-12-07、`NGA.SHPlibs.dll` を読んで確認）：
  - 移動は `SceneTravelManager.RequestTravel`：先に `OnBeforeLoad`（`BeforeLeaveScene` → `SaveCurrentSceneHouse`、いまのハイドアウトを保存）、次に行き先が今のシーンと違えば `SteamVR_LoadLevel.Begin`、読み込み後に `WaitAndPopulate` で行き先ごとの処理（Home / TakeAndHold / SupplyRaid）を走らせます。ボードが開いた状態で保存されてから、StashBoard の `LoadLevelPrefix` がボードを閉じる順番なので、ボードの印は保存に入ります。
  - Home（`HomeTravelAction.PopulateHome`）：`ShHomesVault.TryLoadOfficialHome` が `<プロファイル>\Homes\<シーン>\official.json` を読み、`VaultSystem.ClearExistingSaveableObjects(false)` のあと `VaultSystem.SpawnObjects(SceneConfig, ...)`（= `SpawnVaultFile`、clearScene あり）で出します。StashBoard の `SpawnVaultFile` のパッチがそのまま効き、ボードが開き直ります（2026-12-07 の V1 のログで 4 回とも確認）。
  - ハイドアウトの自動保存（`Found 73 objects to save` / `Saved house: True`）は約 20 秒ごとで、そのたびに「Scene save: the board is saved with it」が出ます。
  - HUD の「QuickExtract」（`ShSpHudExtractionSection.BTN_UploadLoady`）は、身に着けている物を `Loadouts\ExtractionLoady.json` に保存するだけです（`LoadoutsService.SaveWornToExtractionLoady`）。シーンの移動は、HUD のハイドアウトへ戻るボタン（`BTN_GotoHouse`、Home へ）やランチャーへのボタン（`BTN_GotoLauncher`）です（ボタンの表示名はゲームでは未確認）。抜き出したロードアウトを着るときは `TryLoadExtractionLoady` が `SpawnObjects(Loadout, ...)`（clearScene なし）で出します。
  - Supply Raid との連携は、この版ではまだありません（説明文に「TBA: SupplyRaid ...」）。
  - 2026-12-07 の報告「エクストラクトでシーンに移動したら StashBoard が出なかった」は、その日の V1 のログには入っていませんでした（4 回のハイドアウトへの移動はすべてボードが開いた）。1.3.2-a16 から、テスト版はゲームが読み込む Vault ファイルを 1 行ずつ書き（`Vault load: ...`。StashBoard 自身のアイテムは a17 から除く）、開く前に取りやめたボードも書くので、次に起きたらログで追えます。
  - **セーブは全プロファイルで共通**：`Documents\My Games\H3VR\SafehouseProgressionModeFeat1\`（`GameSaveFile.json` と、プロファイルごとの `Homes\<シーン>\official.json`・`Loadouts\`）は、mod のプロファイル（Gale）に関係なく 1 つです。2026-12-07 の Test_3 での 1.3.2-a16 のテストで、V1 で使っていた GP_Hangar のハイドアウト（official.json）が、テストのシーン（26 個）で上書きされました。Safehouse は写しを残していません（`backupFileNames` は空）。テストで Safehouse を使うときは、先に写しを取ります。
- **弾の種類（クラス）の番号が無くなると、読み込みがそこで止まる**（2026-12-06、V1）：
  - Vault は弾を番号（`FireArmRoundClass`）で持ちます（手のひらの弾は `LoadedRoundsInMag`、マガジンも同じ）。読み込みは `AM.GetRoundSelfPrefab(種類, 番号)` を呼び、その種類にない番号だと `KeyNotFoundException` が出て、`SpawnVaultFileRoutine` がそこで止まります。残りのアイテムは出ません（例外は捕まえていません）。
  - 実例：Volks-9x19mm_Additional 1.1.2（2026-11-29 に更新。「Fixed ammo class to avoid conflicting」）で、9x19mm AP 6.3 の番号が 33 から 240 に変わりました（M882 は 241）。2026-10-30 のシーン保存「HIDEOUT 3 V1 MAIN」は 6 番目のアイテム（AP 6.3 の手のひらの弾）で止まりました。同じ弾を持つ SafehouseProgression のロードアウト（a76eca0e…）も同じはずです（未確認）。
  - 新しい番号は、mod の早い方の束（`9x19mm_additional`、UnityFS・LZ4）の `FVRFireArmRoundDisplayData` から読めました。並びは Name、Class、Cost、ObjectID、m_material、m_mesh です。
  - StashBoard の倉庫も弾を番号で持ちます。2026-12-06 の倉庫には、この弾はありませんでした。
  - mod が無いときも同じです（2026-12-07、Test_3。Volks-9x19mm_Additional が入っていない）：倉庫のマガジン GSh18（240 番の弾入り）で、`FVRFireArmMagazine.ReloadMagWithList` → `AddRound` → `AM.getRoundMesh` が `KeyNotFoundException` を出しました。StashBoard の読み込みなので `MountFix` が捕まえ、そのアイテムは出さずにデータを残しました（ログ「the game's loader stopped with an error」）。GSh18 は本体のアイテムなので、「mod が無い」の印は付きません。

- **手榴弾のピン**（2026-12-07、1.3.2-a18 で対応）：
  - `PinnedGrenade.FVRUpdate` は、毎フレーム `m_rings` の `HasPinDetached()` から `m_isPinPulled` を決め、ピンが抜けていて、手にもクイックベルトにもなければ `ReleaseLever` を呼びます（レバーが外れ、信管が燃え始める）。ボードに置いたものは、どちらにもないので爆発します。
  - `PinnedGrenade` のリング（`PinnedGrenadeRing`）を引き抜くと、`DetachPin` がピン（`Pin`）に Rigidbody を付けて手に持たせ、リングをピンの子にします。ピンはグレネードの子のまま残ります（親から外すのは `m_doesDirectParent` のときだけ）。そのため、抜いたピンの位置までグレネードの大きさに入っていました（2026-12-07、XM84 のピンを 2 本抜くと `773 x 274 mm -> 2x4`、ふだんは 1x1。ボードに手を近づけても「グリッドの外」とされた）。1.3.2-a20 から、`HasPinDetached` のピンは測りません（`Board.EffectParts`）。`FVRGrenade` のピン（`FVRGrenadePin`）は、つかんだときに自分で親から外れます。
  - 抜いたピン（`PinnedGrenadePin`）を戻す仕組みは、ゲームにはありません。Vault はピン・レバー・信管の状態を残さないので、データは新品です。
  - 1.3.2-a17 のテストでは、ピンを抜いた M67 がボードの上で爆発し、StashBoard が「destroyed by something else」として新品を読み込み直しました。a18 から、作動した爆発物（`Explosives.IsArmed`：`PinnedGrenade`、`FVRGrenade`、`FVRCappedGrenade` の `m_IsFuseActive`、`C4` の `m_isArmed`）は、しまうときに手を離した物を消し、データから新品を読み込みます（本人の選択。入れられないようにする案もありました）。
  - Two Pin Pull（invent60）は、フラッシュバンの 2 本のピンを一度に抜く mod で、この件とは関係ありません。
- **バイスの保存**（1.3.0-a3 で修正。1.2.0 から 1.2.2 までは保存できていませんでした）：
  - `ScanObjectToVaultFile` は、何かの子になっているアイテムを読みません。プラットフォームは台の子なので、読む間だけ親を外します。
  - ゲームの終了時は、壊れる順番が決まっていません。銃が先に消えた状態で読み直すと、銃を失います。そのため、閉じる前に読み、壊れるときには読みません（`SnapshotViseForQuit` / `DropVise`）。

## 手・ポインター

- **手に渡す**（`FVRViveHand.RetrieveObject`）：グリップを離したあとに渡しても、落ちません。手を離す判定は、ボタンを押した・離した瞬間（`TriggerUp`、`GripDown` など）で決まるためです（コードで確認、ゲームでは未確認）。
- ゲーム純正のポインター（アイテムスポナーやベンダーと同じもの）は、`FVRPointable` を継承したコンポーネントに当たると、毎フレーム `OnPoint` を呼びます。ボードは `BoardPointable` で、これに乗っています。
- グラブレーザー（B / Y）の当たり位置は、`FVRViveHand` の private な RaycastHit のフィールドに入っています。通常は 3 m まで届きます。
  - `GrabLaserPatches` が、DynamicMethod を使って直接読み書きします（毎フレームの boxing を避けるため）。作れないときはリフレクションで代わりにします。
  - 青になるのは、当たったコライダーの `attachedRigidbody` に `FVRPhysicalObject` があり、手に持たれておらず、`IsDistantGrabbable()`（`IsPivotLocked`・バイポッドを立てている・`IsPickUpLocked` のどれでもなく、`DistantGrabbable`）のときだけです。それ以外は赤です。青のときだけ、掴む操作で `RetrieveObject` を呼びます。
  - **ほかの mod が `FVRViveHand.Update` を書き換えている**（2026-12-06、V1 で確認）：
    - Mr.Zippy 0.9.5：グラブレーザーの `Physics.Raycast` を自分の `ZippyLaser.Raycast` に差し替えます（`RaycastAll` で、自分のフック・ロープ・ベルトの点を通り抜ける。結果はほぼ同じ）。戻り値は bool のままなので、`GrabLaserPatches` の差し込みはそのまま効きます。
    - CiarencesUnbelievableModifications（Thunderstore の 1.3.2）も、おそらく書き換えます（ログの順番から。中身は未確認）。
    - どちらも、ログの「Grab laser: reaches ...」が mod の読み込みのたびに出ることでわかります（Harmony は、同じメソッドにパッチが足されるたびに、全部のトランスパイラーをやり直すため）。
  - **グラブレーザーがいつも赤になる**（2026-12-06、V1）：OpenScripts2 2.13.2（2026-10-24。南京錠ボタンの追加）の `AdvancedMovingFireArmAttachmentInterface` が、static コンストラクターで `On.FistVR.FVRViveHand.Update` にフックを足します。フックは本体の Update のあとで、B / Y を押していて手が空なら、自分の部品（ロックしたもの）を指しているとき以外は、いつも青を消して赤を出します。そのため、この部品が一度でも読み込まれると、ゲームを終えるまで、何を指しても赤になります。
    - 掴む処理は本体の Update の中で済んでいるので、色が変わるだけのはずです（コードから。ゲームでは未確認）。ボードのアイテムを指したときの青も、同じく赤になります。
    - この部品を使う mod：PlaceAnywhereRails 2.0.0（cityrobo）。2026-12-06 の倉庫では、StenMk6 に `cityrobo.PlaceAnywhere Rail11` が付いています。ボードの PRELOAD がこのページの近くを読み込むと、それで始まることもあるはずです（未確認）。
    - ソースは `OpenScripts2/src/AttachmentScripts/AdvancedMovingFireArmAttachmentInterface.cs` の 600 行目あたり（GitHub、2026-12-06 時点）。直った版はまだありません。

## 性能（1.2.1 の時点で実測）

- **StashBoard の毎フレームの処理**：0.08〜0.50 ms
- **保存 1 回**：倉庫全体を文字にし直すので 14〜18 ms かかります（整形なし、約 2.05 MB）。整形ありの頃は 16〜20 ms でした。そのため、1 秒以内の変更はまとめて保存しています。
- **ページを開く時間**：0.2〜0.8 秒です。大半は、ゲームのアイテム生成の時間です。
- **メモリ**：
  - 読み込んだアイテムのデータは、ゲームを再起動するまで残ります。
    - 理由：読み込んだプレハブを、ゲーム自身が持ったままにします（`AnvilAsset` の `m_loadingState` と、`AnvilManager` の static な `m_assets`）。シーンを移ったときの Unity の掃除（`Unloading N unused Assets`）では、ほとんど減りません。
    - 1.3.2-a12 の V1 のログ（Unity 側の `h3vr_Data\output_log.txt`、2026-12-06）：読み込み済みのオブジェクトは、最初のシーンのあとが 12.7 万個でした。ボードで 18 分遊んだあとのシーン移動では 21.4 万個になり、掃除で消えたのは 2.5 万個です。そのあとのシーン移動でも 1,700 個ほどしか消えず、最後は 23.4 万個でした。
    - そのため、ページで表示したアイテムと PRELOAD で読んだアイテムは、そのセッションのあいだ RAM と GPU のメモリに残ります。
  - そのため MEMORY（離れたページを残す）では、メモリはほとんど増えません。メモリに効くのは PRELOAD と ICONS です。
  - コードで作ったメッシュ（`new Mesh()`）とマテリアル（`new Material()`）は、それを使う GameObject を Destroy しても消えません。自分で Destroy するまで（またはシーン移動の掃除まで）残ります。StashBoard は 1.3.2-a17 から、持ち主（ボード・窓・一覧・テーブル）と一緒に捨てています（`Drawing.cs`）。ゲームのアイテムのメッシュ（アセット）は捨ててはいけません（ゴーストはアイテムのメッシュをそのまま使うので、ボードの物を丸ごと探して捨てる形にはしていません）。
  - PRELOAD は、PC の空きメモリ（RAM＋ページファイル）が 1 GB を切ると止まります（1.3.2。前は 3 GB）。
  - PRELOAD は、どのボードのページもバイスも読み込み中でなくなって 0.5 秒たってから始めます（1.3.2-a9。a8 は 3 秒）。ページ・バイスの銃・先読みの読み込みが重なると、1 秒を超えるフレームが出ました（1.3.2-a7、原因の細かいところは未確認）。
  - 読み込んだかどうかは、`FVRObject` の private な `m_loadingState`（`AnvilCallback<GameObject>`）が完了しているかで見ます（`ItemData.IsLoaded`）。
- **ModulWorkshop Optimizer**：入れていると、Modular Workshop の銃が現れたときに部品を読み込むので、数秒止まることがあります（ICONS > Modular as icons の理由）。
  - 1.3.2-a12 の V1 プロファイル（mod 310 個）のログ（2026-12-06）：ボードを開いてバイスの ModulSR15 を読み込むと、Optimizer が AR 系を中心に Modular の束を 26 個読み込み、銃が台に戻るまで約 50 秒かかりました。同じ間に読み込んだ最初のページ（7 個、普通の銃）も 20 秒かかり、ゲームのメモリは最初の 1 分で約 25 GB から 42 GB に増えました（PC の RAM 47.7 GB、空き 1～3 GB、commit の残り 0.3～2 GB）。メモリはシーンを移っても減りませんでした（束はゲームを終えるまで残るとみられます）。
  - 部品の束が揃う前に銃ができるので、マウントの並びが保存したときと違い、MountFix が 7 個の部品を保存した場所へ付け直しました。束が揃ったあとの 2 回目からは、付け直しはありませんでした。
  - Test_3（mod 54 個、Optimizer なし）では、同じ ModulSR15 が 1 秒ほどで戻ります。
- **150〜200 ms の重いフレーム**：ログにありましたが、StashBoard は関わっていませんでした。
- **GPU が 100% になって非常に重くなる**（2026-12-06、V1、1.3.2-a12）：
  - 本人の報告：GPU が 100% に張り付き、ほとんどが 3D の処理でした。いつもはシーン移動や、Meta Quest / Virtual Desktop のパススルーの切り替えで直ることが多いのですが、このときは直りませんでした。
  - ログ：最後の GP_Hangar では、ボードを開いた 11 秒間、ほぼ毎フレームが 150〜200 ms でした（50 ms 超えが 69 回）。StashBoard は 0.55 ms/フレームで、特別なことはしていません。このときの空き RAM は 14 GB あり、RAM の不足ではありません。
  - PC：AMD Radeon RX 9070 XT（VRAM 16 GB）。ゲームを閉じているときでも、ほかのプログラムが GPU のメモリを約 6.6 GB 使っていました（dwm 3.0 GB、Chrome 0.95 GB、vrcompositor 0.89 GB、steamwebhelper 0.69 GB、Virtual Desktop Streamer 0.58 GB など）。遊んでいたときの数字は未確認です。
  - 推測（未確認）：GPU のメモリが足りなくなり、テクスチャがメインメモリとの間を行き来して遅くなっていた。1.3.2-a15 から、GPU のメモリと 3D の使用率を、ログの `Game` の行（30 秒ごと、ボードを閉じていても）に出します。
  - Windows のカウンター（`GPU Process Memory`、`GPU Adapter Memory` の Dedicated Usage と Shared Usage）があり、タスクマネージャーと同じ数字を読めます。
  - 3D の使用率は `\GPU Engine(*engtype_3D)\Utilization Percentage` です。インスタンスはプロセスとエンジンごと（`pid_1234_luid_0x..._phys_0_eng_0_engtype_3d`）なので、エンジンごとに全プロセスを足し、いちばん高いエンジンを取るとタスクマネージャーの「3D」に近くなります（ゲーム外で、Get-Counter の 15.2% に対して 14.5%）。この PC には luid が 2 つあります（グラフィックカードと、CPU 内蔵の GPU とみられます。未確認）。
  - StashBoard はカメラや RenderTexture を使っていません。描くのは、開いているボードとその上のアイテムだけです。

## そのほか

- **アイテムが多いときの毎フレームの処理**：ゲームは `FVRInteractiveObjectManager` の Update / FixedUpdate から `FVRInteractiveObject.GlobalUpdate` / `GlobalFixedUpdate` を呼び、static な一覧 `FVRInteractiveObject.All`（Awake で入り、OnDestroy で抜ける）の、有効で GameObject がアクティブなものすべての `FVRUpdate` / `FVRFixedUpdate` を、毎フレーム・物理の毎ステップに呼びます。出ているアイテム（部品・マガジン・弾を含む）が多いほど、この分が増えます。物理で動いている（眠っていない）剛体も重さになります。1.3.2-a15 から、ログの `Game` の行にこの数を出します。
- **ほかの mod のエラー**（2026-12-07、V1 のログ）：
  - TNH_Quality_of_Life_Improvements 1.2.5（muskit）の `HPHideWhenAiming` が、GP_Hangar からメインメニューに戻った後、`Start` で「Transform child out of bounds」、その後は `FixedUpdate` のたびに `NullReferenceException` を出しました（次の ProvingGround で約 5 万回）。そのときのフレームは 86～90 fps で、重さの原因ではありませんでしたが、ログが大きくなります。
  - RPO「Shmel」の `EnableEngine.FixedUpdate` は、撃った後に `NullReferenceException` を出し続けます（約 2000 回。捨てると止まる）。
    - 本人の報告（2026-12-07）：RPO は、撃ってからナパームが燃え尽きて少し経つまで、当たり判定（StashBoard が測る大きさ）がありえないほど大きくなります。ログでは、ボードに持っていくと 1.3～3.3 m と測られ、置き場所が出ませんでした（`No place shown ... not at the grid`）。大きさが変わるので、RPO の子のまま離れた所（床など）にある何かを測っていたとみています。このエラーは、その大きい間は出ず、その後に出始めます（`objectToEnable` が消えた後とみられます）。a21 のログで、外した部品は `Engine`（0.6～1.5 m 離れていた）と分かりました。`EnableEngine.objectToEnable` とみられます（未確認）。本人も a21 で問題ないと確認しました（2026-12-07）。1.3.2-a21 から、自分の物理で動く部品（Rigidbody が kinematic でなく、ジョイントでつながっていない子）は測りません（`Board.LoosePieces`。外したものはログに `leaves out` と出ます）。それでも大きく測られたときは、`No place shown` の行に、いちばん遠い部品の名前が出ます。
- **メモリが足りないときのカクつき**（2026-12-07、V1、1.3.2-a17）：ゲームのメモリは ProvingGround に入って 3 分で 18.7 GB から 51.6 GB に増え（多くは StashBoard の読み込みと先読み。先読みの合計 21 GB）、Windows の残り（コミット）は 0.4～1.7 GB のまま続きました。残り 0.4 GB のときに 4.1 秒止まったフレームがあります。GP_Hangar（ずっと 45 fps。GPU は約 50%）からメインメニューに戻った 30 秒間は 11.9 fps（中央値 126 ms）で、GPU は 83%（全体で最大 99%）、グラフィックのメモリは 0.7 GB が PC の RAM にあふれていました（ふだんは 0.3 GB）。そのあとの ProvingGround は 86～90 fps に戻りました。原因は確かめていません（メモリ不足が有力。先読みを OFF にして同じ道順で比べると分かります）。先読みを止める基準（1 GB）は変えないと、本人が決めました（2026-12-07）。
- ボードのフォントには日本語の文字がありません。日本語は、PC の日本語フォントで描いています（Lang.cs）。
- 設定の値は、BepInEx の config（プロファイルごと）に入ります。アイテム・ページ・セット（サイズ・弾薬・テーブル設定を含む）は倉庫データ（全プロファイル共通）に入ります。
- 起動時に OldSettings が古い設定を移すと、そのことがログに出ます。
