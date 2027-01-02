# ゲームの内部状態の棚卸し（state inventory）

> この文書は `tools/state_inventory.py` が生成する。手で書き換えない。分類は `docs/state-inventory-classification.json` に書き、生成し直す。

- ゲームの版: **v0.115.0**（デコンパイル `sts2-370a9fc5`）
- 全候補の機械向けの表: [`state-inventory-members.tsv`](state-inventory-members.tsv)
- `event.body` はソロ・マルチとも `EventRoom.LocalMutableEvent.Description` から読む（schema 2.9.1）。[イベントの契約](raw-full.md#event--event--ancient-encounter)
- 生成: `bin/sts2-python -B tools/state_inventory.py --decompile <dir> --mod . --game-version <版>`
- 許可リスト: `--write-allowlist` が public の項目から [`../McpMod.StateAllowlist.Generated.cs`](../McpMod.StateAllowlist.Generated.cs) を作る。`section` の項目は各行の `internal_state`、`reader_key` の項目は専用 reader が備考の公開パスに出す。`--check-allowlist` が分類表との一致を、棚卸しの実行が今の版の宣言との一致を確かめる

## 分類の意味

| 分類 | 意味 |
|---|---|
| exposed | すでに MOD の state に出ている（MOD のソースで読み取りを検出、分類表で確認、または生成した許可リストを使う `internal_state`・専用 reader で出す〔判定 allowlist〕） |
| partial | 基底クラスのメンバーを、MOD が派生の分岐（case・is・その分岐からしか呼ばれない補助）の中だけで読んでいる。ほかの派生の行には出ていない。許可リストで全派生に出すか、分類表の `partial_reason` で解消する（判定 partial-resolved）。解消していないと棚卸しは終了コード 4 |
| public | 人間が見える・見たものから確定できる。まだ出ていない（出す対象） |
| hidden | 人間に見えない（乱数・未公開の山の順・まだ見せていない生成物）。出さない |
| cosmetic | 戦闘・進行に効かない（台詞・演出・UI）。出す必要は無い |
| static/derived | 定数、または出ている値・アセンション・強化から決まる。出す必要は無い |
| out_of_scope | 標準のモード以外（Blitz・Dread・カスタム）だけのもの。対象外 |
| unknown | ソースからは決めきれない（理由を備考に書く） |
| unclassified | 分類表に無い（版が上がって増えた候補など） |

種別（kind）: `field` = インスタンスのフィールド、`auto_property` = 自動実装プロパティ（setter あり）、`getonly_auto_property` = get だけの自動実装プロパティ、`data_field` = パワーの入れ子 `Data` の欄、`dynamic_var_mutation` = 実行時に `DynamicVars.<名前>.BaseValue` を書き換える箇所（強化 `OnUpgrade` を除く）。

## 件数（種別 × 分類）

| 種別 | exposed | partial | public | hidden | cosmetic | static/derived | out_of_scope | unknown | unclassified | 計 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| monster | 27 | 0 | 0 | 2 | 38 | 20 | 0 | 0 | 0 | 87 |
| relic | 98 | 0 | 3 | 0 | 29 | 16 | 0 | 0 | 0 | 146 |
| power | 60 | 0 | 24 | 0 | 9 | 4 | 0 | 0 | 0 | 97 |
| card | 48 | 0 | 8 | 0 | 7 | 17 | 0 | 0 | 0 | 80 |
| potion | 2 | 0 | 0 | 0 | 1 | 4 | 0 | 0 | 0 | 7 |
| enchantment | 6 | 0 | 0 | 0 | 1 | 3 | 0 | 0 | 0 | 10 |
| affliction | 2 | 0 | 0 | 0 | 0 | 1 | 0 | 0 | 0 | 3 |
| orb | 4 | 0 | 0 | 0 | 0 | 1 | 0 | 0 | 0 | 5 |
| base | 1 | 0 | 0 | 0 | 0 | 3 | 0 | 0 | 0 | 4 |
| entity | 116 | 0 | 0 | 14 | 12 | 61 | 0 | 0 | 0 | 203 |
| **計** | 364 | 0 | 35 | 16 | 97 | 130 | 0 | 0 | 0 | 642 |

### アイアンクラッドの範囲だけ（他キャラ・廃止・モックを除く）

| 種別 | exposed | partial | public | hidden | cosmetic | static/derived | out_of_scope | unknown | unclassified | 計 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| monster | 27 | 0 | 0 | 2 | 38 | 20 | 0 | 0 | 0 | 87 |
| relic | 96 | 0 | 0 | 0 | 27 | 16 | 0 | 0 | 0 | 139 |
| power | 53 | 0 | 0 | 0 | 5 | 2 | 0 | 0 | 0 | 60 |
| card | 40 | 0 | 0 | 0 | 5 | 14 | 0 | 0 | 0 | 59 |
| potion | 2 | 0 | 0 | 0 | 0 | 4 | 0 | 0 | 0 | 6 |
| enchantment | 6 | 0 | 0 | 0 | 1 | 3 | 0 | 0 | 0 | 10 |
| affliction | 2 | 0 | 0 | 0 | 0 | 1 | 0 | 0 | 0 | 3 |
| orb | 2 | 0 | 0 | 0 | 0 | 1 | 0 | 0 | 0 | 3 |
| base | 1 | 0 | 0 | 0 | 0 | 3 | 0 | 0 | 0 | 4 |
| entity | 116 | 0 | 0 | 14 | 12 | 61 | 0 | 0 | 0 | 203 |
| **計** | 345 | 0 | 0 | 16 | 88 | 125 | 0 | 0 | 0 | 574 |

範囲（pool）: `ironclad`・`colorless`・`curse`・`status`・`event-only`・`shared`・`ancient`・`monster`・`enchantment`・`affliction`・`base`（モデルの基底）・`entity`（Creature・Player など）を範囲に入れる。`other-character`・`deprecated`・`mock`・`unreferenced` は範囲外（一覧には残す）。ランの `RunState` は、Deck の追加通知に使う `Modifiers`、モード、ボス報酬の退出分岐に使う現在地・残りの幕などを対象にする。パワー・トークンのカード・プール外のレリックは、参照するクラスのプールから決める（アイアンクラッドの札・共有のレリックが付けるならその範囲）。

何でも屋+ の `player.jack_observation_context`、豊穣+ の `player.abundance_observation_context`、発見の `player.discovery_observation_context` は、使用前の安定入力での派生値。`CombatState.IterateHookListeners()` と `RunState.IterateHookListeners(combat)` から型・ID ごとの件数を出す。run 側には恒久デッキの札とエンチャント、および combat 側の全モデルが入る。モード固有のモデルも同じ集計に入る。個体の位置・山札の順は公開しない。発火した通知の記録は [event inventory](event-inventory.md) を参照。

豊穣+ と発見の親 UID ごとの費用は、手札の実個体について、監査済みの費用 getter を読む。通常の選択経路はローカル所有・ネットワーク種別・選択器の有無と、`TestRngInjector._combatCardGenerationOverride` の有無から判定する。発見では親ごとの `Discovery._mockSelectedCard` の有無も調べる。上書きの内容・乱数 seed は公開しない。条件と欠測時の形式は [豊穣+](raw-full.md#豊穣-の使用前の観測schema-250)・[発見](raw-full.md#発見の使用前の観測schema-260) を参照。

宝箱の専用 reader は `TreasureRoom.EnterInternal` での入室完了と、現在の `NTreasureRoom` が前面にあることを確かめる。`NTreasureRoomRelicCollection.PickRelic` の時刻条件は操作可否にだけ反映する。候補は提示中の holder を選択列と照合したものに限り、開封前の抽選結果、袋、乱数は出さない。空箱・回・Skip と退出の判定は [宝箱の契約](raw-full.md#treasure--treasure-room) を参照。

レリック取得時のカード選択は `NChooseACardSelectionScreen.ShowScreen` の札と表示 holder の実体、保留中の `CardSelectCmd.FromChooseACardScreen` を照合する。`SelectHolder` の時計条件と完了状態は `card_select.pickup_choice.phase` に反映する。[レリック取得時のカード選択の契約](raw-full.md#レリック取得時のカード選択schema-2210)を参照。

クリスタル球の専用 reader は `NCrystalSphereScreen.UpdateDivinationsLeft` と `CrystalSphereMinigame.CellClicked` が使う残数と実効道具を読む。セルは UI に結び付いた個体から読み、品は開いたセルを根拠に型・矩形・善悪だけを出す。全配置・未開示セルの中身・乱数や報酬の抽選は公開しない。`NOverlayStack.Push/Remove` の直下関係で、球と報酬の最終盤・消費履歴を結ぶ。[クリスタル球の契約](raw-full.md#crystal_sphere--crystal-sphere-minigame)を参照。

通常イベント9件の専用 reader は、表示中のボタンを本人の現在の選択肢と照合し、`EventOption.TextKey`、付与量・要求枚数、本人の公開デッキからゲームの述語で絞った適格集合を出す。開いた付与画面の専用 reader は `NDeckEnchantSelectScreen.ShowScreen` が保持したモデルの ID と量を読み、グリッドの候補を本人のデッキ内の実札と参照照合する。[通常イベントと付与画面の契約](raw-full.md#通常イベントの付与先enchantment_targetsschema-2160)を参照。

通常イベント15件のデッキ効果は、表示中のボタンと `EventModel._currentOptions` を参照照合する。`deck_effect_targets` の候補は本人の公開デッキを各 selector の述語で絞り、動的枚数は初期化済みの `EventModel._dynamicVars` から読む。対象局面のデッキには `CardModel.Tags/IsRemovable/IsTransformable` に由来する表示と、強化提示時の一段階先のプレビューを出す。[通常イベントのデッキ効果対象の契約](raw-full.md#通常イベントのデッキ効果対象schema-2190)を参照。

通常イベントの無作為効果は、本人の現在の選択肢だけに `random_effect_inputs` を出す。石板の回数は `TabletOfTruth._decipherCount` と選択肢キーを照合し、代価は初期化済みの `EventModel._dynamicVars` から読む。対象個体、変化先と報酬の母集団を公開する。滑りやすい橋の乗り越える行は、表示中の `SlipperyBridge._randomCardToLose` を公開デッキの同一参照の位置に、行のホバーの札とタイトルの変数を照合して出す。次の札の除外集合 `_skippedRemovals` は出さない。ゲームの抽選、報酬袋、次ページの結果は読まない。[無作為効果の入力契約](raw-full.md#通常イベントの無作為効果の入力schema-2200)を参照。

エンシェントを除く全通常イベントは、照合できた現在のページの行に `EventOption.TextKey` を出し、全行に `EventOption.WillKillPlayer` を本人で評価した `will_kill_player`（述語が無い行は null）を出す。[通常イベントの選択肢キーと致死の印](raw-full.md#通常イベントの選択肢キーと致死の印schema-2240)を参照。

通常イベントの取得・交換は、準備済みの本人の行に `relic_offer` を出す。商人の新旧候補・展示品・目玉商品・浴場の品は初期化済みの専用フィールドから読み、人形の静的な型一覧は表示中のタイトルキーの照合に使う。[通常イベントのレリック取得・交換](raw-full.md#通常イベントのレリック取得交換schema-360)を参照。

ポーション報酬の基礎率は、`Player.PlayerOdds` を hidden とし、`Player.PlayerOdds.PotionReward.CurrentValue` だけを専用 reader で公開する。map、進行中の戦闘、その戦闘の選択画面で、本人の `player.potion_reward_base_odds` に `float` の実値を出す。[ポーション報酬基礎率の契約](raw-full.md#ポーション報酬基礎率schema-2180)を参照。

単人 map と戦闘のポーション報酬の投影条件は、幕の件数と添字、標準ソロと初回 Ironclad の判定を共有する。`Hook.ShouldForcePotionReward` は、map では戦闘部屋 3 種、戦闘では本人と現在室についてだけ読む。戦闘では `CombatRoom.RoomType` と `EncounterModel.ShouldGiveRewards` から、勝利時の標準経路の有無を判定する。双方のラン実体 ID、本人、幕、`RunState.CurrentMapCoord` 由来の座標を照合に使う。map の描画用入力 ID は公開済みの座標・種別・辺・訪問列・基礎率と各判定を引き続き結び付ける。[地図](raw-full.md#ポーション報酬の投影条件schema-2230)・[戦闘](raw-full.md#戦闘中のポーション報酬の投影条件schema-310)の契約を参照。

## public（まだ出ていない・出す対象）— アイアンクラッドの範囲（0 件）

書き込み・読む側の列は、分類表に記述があればそれを、無ければ同じファイルの中で検出したメソッド名（と別クラスからの参照）を出す。

（なし）

## public — 範囲外（他キャラ・廃止）（35 件）

| クラス.メンバー | 型 | kind | 範囲 | 書き込み | 効果（読む側） | 提案キー | 備考 |
|---|---|---|---|---|---|---|---|
| `Claw._extraDamageFromClawPlays` | decimal | field | other-character | BuffFromClawPlay | AfterDowngraded | `extra_damage` | BuffFromClawPlay で DynamicVars.Damage と同じだけ足す累計。AfterDowngraded（DampenPower などの強化の取り消し）で基礎値に足し戻す。今の Damage は dynamic_vars に出ているが、取り消し後の値はこれが無いと決まらない |
| `GeneticAlgorithm._increasedBlock` | int | field · saved | other-character | BuffFromPlay | Update* | `increased_amount` | プレイのたびに増える累計（保存される）。Update* が基礎値に足して今の値を作る |
| `KinglyPunch._extraDamage` | decimal | field | other-character | AfterCardDrawn | AfterDowngraded | `extra_damage` | AfterCardDrawn で DynamicVars.Damage と同じだけ足す累計。AfterDowngraded（DampenPower などの強化の取り消し）で基礎値に足し戻す。今の Damage は dynamic_vars に出ているが、取り消し後の値はこれが無いと決まらない |
| `ShowOff._increasedAim` | int | field · saved | other-character | IncreaseAim | Update* | `increased_amount` | プレイのたびに増える累計（保存される）。Update* が基礎値に足して今の値を作る |
| `SovereignBlade._createdThroughForge` | bool | field | other-character | AfterCloned | AfterCardChangedPiles | `created_through_forge` | 鍛造（ForgeCmd）で作られたか。AfterCardChangedPiles が読む |
| `SovereignBlade._currentDamage` | decimal | field | other-character | AddDamage | AfterDowngraded | `current_damage` | AddDamage の累計。AfterDowngraded で戻す |
| `SovereignBlade._currentRepeats` | decimal | field | other-character | SetRepeats | AfterDowngraded | `current_repeats` | SetRepeats の値。AfterDowngraded で戻す |
| `TheScythe._increasedDamage` | int | field · saved | other-character | BuffFromPlay | Update* | `increased_amount` | プレイのたびに増える累計（保存される）。Update* が基礎値に足して今の値を作る |
| `AfterimagePower.Data.amountsForPlayedCards` | Dictionary<CardModel, int> | data_field | other-character | AfterCardPlayed, BeforeCardPlayed | AfterCardPlayed | `amounts_for_played_cards` | カードのプレイ・攻撃の解決の途中だけ意味を持つ値（書き込み・読む側のメソッドは表の列）。解決の途中で選択画面が開いたときに効くので出す。BeforeCardPlayed でプレイ中のカードと量を記録し、AfterCardPlayed で使う（Calamity・Strangle と同じ形で、そちらは出ている） |
| `AimPower.Data.amountWhenAttackStarted` | int | data_field | other-character | BeforeAttack | AfterAttack | `amount_when_started` | カードのプレイ・攻撃の解決の途中だけ意味を持つ値（書き込み・読む側のメソッドは表の列）。解決の途中で選択画面が開いたときに効くので出す。攻撃の開始時の量（Vigor と同じ形）。AimPower を付けるのは ShowOff（他キャラのカード）と PrecisionPotion（どのポーションのプールにも無い）。範囲は other-character に上書きする。 |
| `AimPower.Data.commandToModify` | AttackCommand? | data_field | other-character | BeforeAttack | ModifyDamageAdditive・AfterAttack | `has_command_to_modify` | カードのプレイ・攻撃の解決の途中だけ意味を持つ値（書き込み・読む側のメソッドは表の列）。解決の途中で選択画面が開いたときに効くので出す。BeforeAttack で修正する攻撃を記録する（Vigor・Gigantification と同じ形で、そちらは出ている）。AimPower を付けるのは ShowOff（他キャラのカード）と PrecisionPotion（どのポーションのプールにも無い）。範囲は other-character に上書きする。 |
| `DislikeYouPower.Data.commandToModify` | AttackCommand? | data_field | other-character | BeforeAttack | AfterAttack | `has_command_to_modify` | カードのプレイ・攻撃の解決の途中だけ意味を持つ値（書き込み・読む側のメソッドは表の列）。解決の途中で選択画面が開いたときに効くので出す。v0.115.0: BeforeAttack で修正する攻撃を記録し、AfterAttack で使う（AimPower と同じ形） |
| `EncorePower.Data.cardsBeingPlayed` | List<CardModel> | data_field | other-character | AfterCardPlayed, BeforeCardPlayed | ShouldPlay | `cards_being_played` | カードのプレイ・攻撃の解決の途中だけ意味を持つ値（書き込み・読む側のメソッドは表の列）。解決の途中で選択画面が開いたときに効くので出す。 |
| `EncorePower.Data.numberOfCardsPlayedSinceApplied` | int | data_field | other-character | AfterCardPlayed | PlaysRemaining・ShouldPlay | `cards_played_since_applied` | 付いてからプレイしたカードの数。PlaysRemaining・ShouldPlay が読む |
| `GravityPower.Data.amountsForPlayedCards` | Dictionary<CardModel, int> | data_field | unreferenced | AfterCardPlayed, BeforeCardPlayed | AfterCardPlayed | `amounts_for_played_cards` | カードのプレイ・攻撃の解決の途中だけ意味を持つ値（書き込み・読む側のメソッドは表の列）。解決の途中で選択画面が開いたときに効くので出す。BeforeCardPlayed でプレイ中のカードと量を記録し、AfterCardPlayed で使う（Calamity・Strangle と同じ形で、そちらは出ている） |
| `ImitationLearningPower._playerTarget` | Player? | field | other-character | PlayerTarget | BeforeCardPlayed | `player_target_id` | 対象のプレイヤー（マルチプレイ） |
| `LullabyPower.Data.paidCompletions` | HashSet<int> | data_field | other-character | AfterApplied, AfterCardPlayed, BeforeSideTurnStart | AfterCardPlayed | `paid_completions` | v0.115.0: このターンに払った旋律の完成（MelodyCmd.AllMelodiesCompletion の番号）。AfterCardPlayed が同じ完成で二度発動しないように見る。BeforeSideTurnStart で空にする（旧 _proccdThisTurn の置き換え） |
| `MonologuePower.Data.amountsForPlayedCards` | Dictionary<CardModel, int> | data_field | other-character | AfterCardPlayed, BeforeCardPlayed | AfterCardPlayed | `amounts_for_played_cards` | カードのプレイ・攻撃の解決の途中だけ意味を持つ値（書き込み・読む側のメソッドは表の列）。解決の途中で選択画面が開いたときに効くので出す。BeforeCardPlayed でプレイ中のカードと量を記録し、AfterCardPlayed で使う（Calamity・Strangle と同じ形で、そちらは出ている） |
| `OblivionPower.Data.amountsForPlayedCards` | Dictionary<CardModel, int> | data_field | other-character | AfterCardPlayed, BeforeCardPlayed | AfterCardPlayed | `amounts_for_played_cards` | カードのプレイ・攻撃の解決の途中だけ意味を持つ値（書き込み・読む側のメソッドは表の列）。解決の途中で選択画面が開いたときに効くので出す。BeforeCardPlayed でプレイ中のカードと量を記録し、AfterCardPlayed で使う（Calamity・Strangle と同じ形で、そちらは出ている） |
| `OrbitPower.Data.energySpent` | int | data_field | other-character | AfterEnergySpent | AfterEnergySpent | `energy_spent` | 使ったエネルギーの累計（表示にも使う） |
| `OrbitPower.Data.triggerCount` | int | data_field | other-character | AfterEnergySpent | AfterEnergySpent | `trigger_count` | 発動した回数 |
| `PaleBlueDotPower.Data.alreadyActivatedThisTurn` | bool | data_field | other-character | AfterCardPlayed, AfterSideTurnEnd | AfterCardPlayed | `already_activated_this_turn` | このターンに発動したか |
| `QuietusPower.Data.commandToModify` | AttackCommand? | data_field | other-character | BeforeAttack | ModifyDamageMultiplicative・AfterAttack | `has_command_to_modify` | カードのプレイ・攻撃の解決の途中だけ意味を持つ値（書き込み・読む側のメソッドは表の列）。解決の途中で選択画面が開いたときに効くので出す。BeforeAttack で修正する攻撃を記録する（Vigor・Gigantification と同じ形で、そちらは出ている） |
| `SerpentFormPower.Data.amountsForPlayedCards` | Dictionary<CardModel, int> | data_field | other-character | AfterCardPlayed, BeforeCardPlayed | AfterCardPlayed | `amounts_for_played_cards` | カードのプレイ・攻撃の解決の途中だけ意味を持つ値（書き込み・読む側のメソッドは表の列）。解決の途中で選択画面が開いたときに効くので出す。BeforeCardPlayed でプレイ中のカードと量を記録し、AfterCardPlayed で使う（Calamity・Strangle と同じ形で、そちらは出ている） |
| `ShowOffPower.Data.shotCommand` | AttackCommand? | data_field | other-character | AfterDeath, BeforeAttack | AfterAttack | `has_shot_command` | カードのプレイ・攻撃の解決の途中だけ意味を持つ値（書き込み・読む側のメソッドは表の列）。解決の途中で選択画面が開いたときに効くので出す。v0.115.0: BeforeAttack で shotSource の攻撃を記録し、AfterAttack で使う |
| `ShowOffPower.Data.shotSource` | CardModel? | data_field | other-character | AfterArrowShot, AfterDeath | BeforeAttack・AfterCardPlayed | `shot_source` | カードのプレイ・攻撃の解決の途中だけ意味を持つ値（書き込み・読む側のメソッドは表の列）。解決の途中で選択画面が開いたときに効くので出す。v0.115.0: AfterArrowShot で矢を放った札を記録し、BeforeAttack でその札の攻撃を shotCommand に結ぶ |
| `StormPower.Data.amountsForPlayedCards` | Dictionary<CardModel, int> | data_field | other-character | AfterCardPlayed, BeforeCardPlayed | AfterCardPlayed | `amounts_for_played_cards` | カードのプレイ・攻撃の解決の途中だけ意味を持つ値（書き込み・読む側のメソッドは表の列）。解決の途中で選択画面が開いたときに効くので出す。BeforeCardPlayed でプレイ中のカードと量を記録し、AfterCardPlayed で使う（Calamity・Strangle と同じ形で、そちらは出ている） |
| `StretchPower.Data.amountWhenCardStarted` | int | data_field | other-character | BeforeCardPlayed | AfterCardPlayed | `amount_when_card_started` | カードのプレイ・攻撃の解決の途中だけ意味を持つ値（書き込み・読む側のメソッドは表の列）。解決の途中で選択画面が開いたときに効くので出す。 |
| `StretchPower.Data.cardPlay` | CardPlay? | data_field | other-character | AfterCardPlayed, BeforeCardPlayed | ModifyBlockAdditive・AfterCardPlayed | `card_play_in_progress` | カードのプレイ・攻撃の解決の途中だけ意味を持つ値（書き込み・読む側のメソッドは表の列）。解決の途中で選択画面が開いたときに効くので出す。 |
| `StretchPower.Data.gaveBonusBlock` | bool | data_field | other-character | AfterCardPlayed, ModifyBlockAdditive | AfterCardPlayed | `gave_bonus_block` | カードのプレイ・攻撃の解決の途中だけ意味を持つ値（書き込み・読む側のメソッドは表の列）。解決の途中で選択画面が開いたときに効くので出す。 |
| `SubroutinePower.Data.amountsForPlayedCards` | Dictionary<CardModel, int> | data_field | other-character | AfterCardPlayed, BeforeCardPlayed | AfterCardPlayed | `amounts_for_played_cards` | カードのプレイ・攻撃の解決の途中だけ意味を持つ値（書き込み・読む側のメソッドは表の列）。解決の途中で選択画面が開いたときに効くので出す。BeforeCardPlayed でプレイ中のカードと量を記録し、AfterCardPlayed で使う（Calamity・Strangle と同じ形で、そちらは出ている） |
| `VoidFormPower.Data.cardsPlayedThisTurn` | int | data_field | other-character | AfterCardPlayed, BeforeSideTurnStart, HideTemporaryZeroCostVisual | AfterCardPlayed・ShouldSkip | `cards_played_this_turn` | このターンにプレイしたカードの数 |
| `ConductorsBaton._triggeredCompletions` | HashSet<int> | field | other-character | AfterCardPlayed, BeforeSideTurnStart, DeepCloneFields | AfterCardPlayed | `triggered_completions` | v0.115.0: このターンに払った旋律の完成（MelodyCmd.AllMelodiesCompletion の番号）。AfterCardPlayed が同じ完成で二度発動しないように見る。BeforeSideTurnStart で空にする（旧 _triggeredThisTurn の置き換え） |
| `GalacticDust._starsSpent` | int | field · saved | other-character | AfterStarsSpent | AfterStarsSpent | `stars_spent` | 使った星の累計（DisplayAmount にも使う。星はリージェント専用） |
| `Metronome._orbsChanneled` | int | field | other-character | AfterCombatEnd, AfterOrbChanneled, AfterRoomEntered | AfterOrbChanneled | `orbs_channeled` | チャネルしたオーブの数（ディフェクト専用） |

## partial（未解消。棚卸しは終了コード 4）（0 件）

（なし）

## unknown（ソースから決めきれない）（0 件）

（なし）

## unclassified（分類表に無い）（0 件）

（なし）

## hidden（出さない）（16 件）

| クラス.メンバー | 型 | 範囲 | 理由 |
|---|---|---|---|
| `CrystalSphereCell.Item` | CrystalSphereItem? | entity | 参照は霧の下の中身も指す。霧が開いたセルだけ型・善悪・矩形を投影する。 |
| `CrystalSphereMinigame.PlacedAllItems` | bool | entity | 配置処理の内部結果。未公開の品の有無を推定する材料にしない。 |
| `CrystalSphereMinigame.Rng` | Rng | entity | PopulateItems の配置・報酬の抽選に関わる乱数。 |
| `CrystalSphereMinigame._items` | List<CrystalSphereItem> | entity | PopulateItems が置く全品。まだ一部も開いていない品を含む。 |
| `CrystalSphereMinigame.cells` | CrystalSphereCell[,] | entity | 全盤の生配列は未公開の Item を含む。公開盤は UI のセルから霧の条件付きで投影する。 |
| `NAncientEventLayout._dialogue` | List<AncientDialogueLine> | entity | Count を現在行の有効範囲の検査にだけ使う。件数、台詞、行の中身、会話列は非公開。 |
| `NCrystalSphereScreen._itemsContainer` | Control | entity | _Ready が全品のノードを作る。配置の読み取りには使わない。 |
| `Player.PlayerOdds` | PlayerOddsSet | entity | odds 集合・カードレア度・乱数・将来の抽選結果は非公開。公開例外は Player.PlayerOdds.PotionReward.CurrentValue のみ（2026-12-08 ユーザー指示、sts2#1835）。 |
| `Player.PlayerRng` | PlayerRngSet | entity | 型が乱数（Rng 系） |
| `Player.RelicGrabBag` | RelicGrabBag | entity | これから出るレリックの袋（順番を含む）。まだ見せていない生成物 |
| `SlipperyBridge._skippedRemovals` | HashSet<CardModel>? | entity | SlipperyBridge.GetNewRandomCard が次の抽選から除く、しがみついて見送った個体の集合。次に表示される札の母集団を決める乱択の入力で、表示されない |
| `TreasureRoomRelicSynchronizer._currentRelics` | List<RelicModel>? | entity | BeginRelicPicking が入室時に生成する未開封の内容を含む。列そのものは公開せず、開封後に表示される holder と同じ個体かを検査する。 |
| `TreasureRoomRelicSynchronizer._rng` | Rng | entity | 候補生成や競合の抽選に使う乱数。 |
| `TreasureRoomRelicSynchronizer._sharedGrabBag` | RelicGrabBag | entity | BeginRelicPicking が使う未公開のレリック袋。 |
| `MonsterModel._rng` | Rng? | base | 型が乱数（Rng 系） |
| `MonsterModel._runRng` | RunRngSet? | base | 型が乱数（Rng 系） |

## out_of_scope（対象外）（0 件）

（なし）

## cosmetic（効果なし。engine は効果なしとして扱ってよい）

97 件。型・名前の規則で決めたもの（ノード・効果音・アイコンの path など）は `source=rule`、判断したものは `source=manual`。全件は TSV。判断したものだけ列挙する。

- `CardModel._isEnchantmentPreview`（bool）: エンチャントのプレビュー表示用のコピーの印（DamageVar などの表示値の計算を切り替える）
- `CardModel._upgradePreviewType`（CardUpgradePreviewType）: 強化プレビューの表示の種類（UI）。MOD は強化プレビューの組み立ての検査に読むだけ
- `CardModel._wasStarCostJustUpgraded`（bool）: 強化直後の星のコストを強調表示する印
- `UpMySleeve._timesPlayedThisCombat`（int）: OnPlay が足すだけで、読む箇所が無い
- `Wither._fakeUpgradeLevel`（int）: Title（+N）と絵だけ。ダメージは FakeUpgrade が DynamicVars.Damage を直接上げる（dynamic_vars に出る）
- `CardEnergyCost.WasJustUpgraded`（bool）: 強化直後のコストを強調表示する印（CalculatedVar の表示）
- `CrystalSphereCell._isHighlighted`（bool）: IsHighlighted は操作前の範囲表示。入力 ID と報酬由来の盤には使わない。
- `CrystalSphereCell._isHovered`（bool）: IsHovered はホバー表示。入力 ID と報酬由来の盤には使わない。
- `CrystalSphereMinigame.HighlightedCells`（List<CrystalSphereCell>）: SetHoveredCell が更新する予告範囲。既存のセル表示に反映し入力 ID には使わない。
- `CrystalSphereMinigame.HoveredCell`（CrystalSphereCell?）: SetHoveredCell が更新する指示セル。既存のセル表示に反映し入力 ID には使わない。
- `ExtraPlayerFields.CccomboBadgeUnlocked`（bool）: 実績・バッジ・統計の集計（CccCombo・DamageLeader・Debuffer・ProgressSaveManager）。ランの判断に効かない
- `ExtraPlayerFields.DamageDealt`（int）: 実績・バッジ・統計の集計（CccCombo・DamageLeader・Debuffer・ProgressSaveManager）。ランの判断に効かない
- `ExtraPlayerFields.DebuffsApplied`（int）: 実績・バッジ・統計の集計（CccCombo・DamageLeader・Debuffer・ProgressSaveManager）。ランの判断に効かない
- `ExtraPlayerFields.IsPlayingRotatingCharacter`（bool）: 実績・バッジ・統計の集計（CccCombo・DamageLeader・Debuffer・ProgressSaveManager）。ランの判断に効かない
- `ExtraPlayerFields.WongoPoints`（int）: ラン中に得たウォンゴのポイント。WelcomeToWongos は書くだけ（WelcomeToWongos.cs:131。条件に読むのはプロファイルの SaveManager.Instance.Progress.WongoPoints）で、ランの終わりに進捗へ足す（ProgressSaveManager）。ラン中に読む効果は無い統計（DamageDealt・DebuffsApplied と同じ）。PR #108 のレビュー P3-1
- `Player.DiscoveredEnemies`（List<ModelId>）: 図鑑・年代記の発見の記録。ランの判断に効かない
- `Player.DiscoveredEpochs`（List<string>）: 図鑑・年代記の発見の記録。ランの判断に効かない
- `CeremonialBeast._inMidCharge`（bool）: アニメーション（GenerateAnimator の遷移条件）・効果音だけが読む。行動の選択・数値に効かない
- `CeremonialBeast._isInSecondPhase`（bool）: SetStunned が書くだけで、読む箇所が無い
- `CeremonialBeast._isStunnedByPlowRemoval`（bool）: アニメーション（GenerateAnimator の遷移条件）・効果音だけが読む。行動の選択・数値に効かない
- `CorpseSlug._isRavenous`（bool）: アニメーション（GenerateAnimator の遷移条件）・効果音だけが読む。行動の選択・数値に効かない
- `CrossbowRubyRaider._isCrossbowReloaded`（bool）: アニメーション（GenerateAnimator の遷移条件）・効果音だけが読む。行動の選択・数値に効かない
- `CubexConstruct._isBurrowed`（bool）: アニメーション（GenerateAnimator の遷移条件）・効果音だけが読む。行動の選択・数値に効かない
- `CubexConstruct._isCharging`（bool）: アニメーション（GenerateAnimator の遷移条件）・効果音だけが読む。行動の選択・数値に効かない
- `FatGremlin._isAwake`（bool）: アニメーション（GenerateAnimator の遷移条件）・効果音だけが読む。行動の選択・数値に効かない
- `FuzzyWurmCrawler._isPuffed`（bool）: アニメーション（GenerateAnimator の遷移条件）・効果音だけが読む。行動の選択・数値に効かない
- `GasBomb._hasExploded`（bool）: アニメーション（GenerateAnimator の遷移条件）・効果音だけが読む。行動の選択・数値に効かない
- `KnowledgeDemon._isBurnt`（bool）: アニメーション（GenerateAnimator の遷移条件）・効果音だけが読む。行動の選択・数値に効かない
- `LagavulinMatriarch._isAwake`（bool）: WakeUpMove の効果音・アニメーションの重複を防ぐだけ（目覚めの効果は AsleepPower の除去と行動の遷移で決まり、status・move_state に出る）
- `LagavulinMatriarch._isShellAwake`（bool）: AfterDamageReceived で目を開くアニメーションを一度だけ流す印
- `LouseProgenitor._curled`（bool）: PounceMove・WebMove が丸まりを解くアニメーション・効果音を流すかだけ。丸まりの効果は CurlUpPower（status）
- `MechaKnight._isWoundUp`（bool）: アニメーション（GenerateAnimator の遷移条件）・効果音だけが読む。行動の選択・数値に効かない
- `OwlMagistrate._isFlying`（bool）: 飛行中の効果音のループ（DeathSfx・HurtSfx・BeforeRemovedFromRoom）だけ
- `PhantasmalGardener.CurrentScale`（float）: EnlargeMove の見た目の大きさ（SetDefaultScaleTo）だけ
- `PhantasmalGardener._enlargeTriggers`（int）: EnlargeMove の見た目の大きさ（SetDefaultScaleTo）だけ
- `Queen._amalgam`（Creature?）: AfterAddedToRoom・AfterDeath が書くだけで、読む箇所が無い（分岐は _hasAmalgamDied）
- `SlumberingBeetle._isAwake`（bool）: アニメーション（GenerateAnimator の遷移条件）・効果音だけが読む。行動の選択・数値に効かない
- `SneakyGremlin._isAwake`（bool）: アニメーション（GenerateAnimator の遷移条件）・効果音だけが読む。行動の選択・数値に効かない
- `SoulFysh._isInvisible`（bool）: アニメーション（GenerateAnimator の遷移条件）・効果音だけが読む。行動の選択・数値に効かない
- `SpinyToad._isSpiny`（bool）: アニメーション（GenerateAnimator の遷移条件）・効果音だけが読む。行動の選択・数値に効かない
- `TheInsatiable._hasLiquified`（bool）: アニメーション（GenerateAnimator の遷移条件）・効果音だけが読む。行動の選択・数値に効かない
- `TheObscura._hasSummoned`（bool）: アニメーション（GenerateAnimator の遷移条件）・効果音だけが読む。行動の選択・数値に効かない
- `ThievingHopper._isHovering`（bool）: 効果音（AttackSfx・FleeSfx のホバー版）とループの停止だけ
- `ToughEgg._hatched`（bool）: Title・DeathSfx（孵化後の名前・効果音）だけ
- `Tunneler._isStunned`（bool）: アニメーション（GenerateAnimator の遷移条件）・効果音だけが読む。行動の選択・数値に効かない
- `WaterfallGiant._pressureBuildupIdx`（int）: BGM のトラック（IncrementBuildUpAnimationTrack）と死亡時のフェード（ShouldFadeAfterDeath）だけ
- `HellraiserPower.Data.showedCapReachedMessage`（bool）: 自動プレイの上限に達したメッセージを一度だけ出す印
- `SandpitPower._initialAmount`（int）: UpdateCreaturePositions（クリーチャーの表示位置）だけ
- `SandpitPower._initialTargetPosition`（float）: UpdateCreaturePositions（クリーチャーの表示位置）だけ
- `BookOfFiveRings._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `Byrdine._hair`（string）: 見た目（ペットの髪型）
- `FakeHappyFlower._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `GalacticDust._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `HappyFlower._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `IronClub._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `JossPaper._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `Kunai._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `Kusarigama._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `LastingCandy._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `LetterOpener._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `Metronome._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `Nunchaku._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `OrnamentalFan._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `PaelsLegion[relic]._triggeredBlockLastTurn`（bool）: AfterSideTurnStart でペットの眠りのアニメーションを選ぶだけ
- `PaelsWing._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `PenNib._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `Pendulum._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `PollinousCore._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `Shuriken._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `StoneCalendar._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `ToyBox._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用
- `TuningFork._isActivating`（bool）: DoActivateVisuals の発動演出の間だけ true で、DisplayAmount を満了の値で見せる表示用

## partial-resolved（派生の分岐の中だけで読み、ほかの派生は要らないと判断した基底のメンバー）（1 件）

MOD の箇所の `[only T]` は、その読み取りが届く派生の型（`!T` は T 以外）。

| クラス.メンバー | 範囲 | MOD の箇所（only は読む派生） | ほかの派生が要らない理由 |
|---|---|---|---|
| `PowerModel._internalData` | base | McpMod.PowerInternalState.cs:425[only AdaptablePower,AutomationPower,CalamityPower,ChainsOfBindingPower,CurlUpPower,DampenPower,DarkEmbracePower,GigantificationPower,HardenedShellPower,HellraiserPower,IllusionPower,JugglingPower,NightmarePower,PanachePower,PossessSpeedPower,PossessStrengthPower,ReattachPower,RupturePower,SkittishPower,StranglePower,VigorPower] | 容器そのものは値ではない。中身は派生ごとの Data の欄（Power.Data.field の行、kind=data_field）として一つずつ分類し、出すものはその行の判断で出す（PowerInternalState の各 case・許可リストの DataField）。Data を持たない派生には読むものが無い |

## exposed（出ている）（364 件）

| クラス.メンバー | 範囲 | MOD の箇所 | 判定 |
|---|---|---|---|
| `AfflictionModel._amount` | base | McpMod.CardDetails.cs:50, McpMod.CardEnergyCost.cs:114, McpMod.CardPreview.cs:100 … | mod-scan |
| `AfflictionModel._canonicalInstance` | base | McpMod.EventRelicOffers.cs:238 | mod-scan |
| `AbstractModel.Id` | base | McpMod.Actions.cs:1055, McpMod.Actions.cs:1672, McpMod.Actions.cs:2561 … | mod-scan |
| `CardModel.Affliction` | base | McpMod.CardDetails.cs:47, McpMod.ChoiceContinuationState.cs:183, McpMod.CombatHistory.cs:126 … | mod-scan |
| `CardModel.Enchantment` | base | McpMod.StateAllowlist.Generated.cs:136 | allowlist |
| `CardModel._baseReplayCount` | base | McpMod.CardDetails.cs:110, McpMod.KnownDrawTop.cs:127 | mod-scan |
| `CardModel._baseStarCost` | base | McpMod.CardStarCost.cs:23 | mod-scan |
| `CardModel._canonicalInstance` | base | McpMod.EventRelicOffers.cs:238 | mod-scan |
| `CardModel._cloneOf` | base | McpMod.StateAllowlist.Generated.cs:13 | allowlist |
| `CardModel._currentPlayIndex` | base | McpMod.StateAllowlist.Generated.cs:16 | allowlist |
| `CardModel._currentTarget` | base | McpMod.StateAllowlist.Generated.cs:19 | allowlist |
| `CardModel._currentUpgradeLevel` | base | McpMod.CombatUpgradePreview.cs:137, McpMod.CombatUpgradePreview.cs:188, McpMod.CombatUpgradePreview.cs:292 … | mod-scan |
| `CardModel._deckVersion` | base | McpMod.StateAllowlist.Generated.cs:22 | allowlist |
| `CardModel._dynamicVars` | base | McpMod.CardDetails.cs:72, McpMod.HeadlessCombat.cs:75, McpMod.HeadlessCombat.cs:76 … | mod-scan |
| `CardModel._energyCost` | base | McpMod.AbundanceObservationContext.cs:43, McpMod.AbundanceObservationContext.cs:52, McpMod.CardEnergyCost.cs:36 … | mod-scan |
| `CardModel._exhaustOnNextPlay` | base | McpMod.CardSelection.cs:226, McpMod.ChooseCardSelection.cs:43, McpMod.HeadlessCombat.cs:165 … | mod-scan |
| `CardModel._extraReplayThisTurn` | base | McpMod.CardDetails.cs:111, McpMod.KnownDrawTop.cs:127 | mod-scan |
| `CardModel._floorAddedToDeck` | base | McpMod.StateAllowlist.Generated.cs:25 | allowlist |
| `CardModel._hasSingleTurnRetain` | base | McpMod.CardDetails.cs:106 | mod-scan |
| `CardModel._hasSingleTurnSly` | base | McpMod.CardDetails.cs:109 | mod-scan |
| `CardModel._isDupe` | base | McpMod.StateAllowlist.Generated.cs:28 | allowlist |
| `CardModel._keywords` | base | キーワードはカードの keywords（CardModel.HoverTips）に出る。恒久デッキでは Eternal が IsRemovable/IsTransformable を決め、対象の通常イベント・鍛冶・通常店の player.deck と event.options[].deck_effect_targets の削除・変化適格性、ダーヴの空っぽの檻とヴァクーの瓶詰めの霧の deck_targets.rows[].is_removable に反映する。map.event_context の札集計では Eternal、Unplayable、Local Exhaust をコピー上で読む。 | manual |
| `CardModel._keywordsAddedFromOutside` | base | McpMod.StateAllowlist.Generated.cs:31 | allowlist |
| `CardModel._keywordsRemovedFromOutside` | base | McpMod.StateAllowlist.Generated.cs:34 | allowlist |
| `CardModel._lastStarsSpent` | base | McpMod.StateAllowlist.Generated.cs:138 | allowlist |
| `CardModel._temporaryStarCosts` | base | McpMod.CardStarCost.cs:26 | mod-scan |
| `CardModel._transformIntoAfterPlay` | base | McpMod.StateAllowlist.Generated.cs:37 | allowlist |
| `Claw.DynamicVars.Damage` | other-character | McpMod.CardDetails.cs:72（DynamicVars を丸ごと出す） | mod-scan |
| `Discovery._mockSelectedCard` | colorless | McpMod.StateAllowlist.Generated.cs:148 | allowlist |
| `Dowsing.DynamicVars.Rooms` | event-only | McpMod.CardDetails.cs:72（DynamicVars を丸ごと出す） | mod-scan |
| `GeneticAlgorithm.DynamicVars.Block` | other-character | McpMod.CardDetails.cs:72（DynamicVars を丸ごと出す） | mod-scan |
| `Guilty.DynamicVars.Combats` | curse | McpMod.CardDetails.cs:72（DynamicVars を丸ごと出す） | mod-scan |
| `KinglyPunch.DynamicVars.Damage` | other-character | McpMod.CardDetails.cs:72（DynamicVars を丸ごと出す） | mod-scan |
| `MadScience._tinkerTimeRider` | event-only | McpMod.CardDetails.cs:125, McpMod.PermanentDeck.cs:53 | mod-scan |
| `MadScience._tinkerTimeType` | event-only | Type の getter がこの値を返し、カードの type に出る（McpMod.StateBuilder.cs:1829） | manual |
| `Maul.DynamicVars.Damage` | event-only | McpMod.CardDetails.cs:72（DynamicVars を丸ごと出す） | mod-scan |
| `Maul._extraDamageFromMaulPlays` | event-only | McpMod.StateAllowlist.Generated.cs:70 | allowlist |
| `Monologue.DynamicVars.Strength` | other-character | McpMod.CardDetails.cs:72（DynamicVars を丸ごと出す） | mod-scan |
| `Rampage.DynamicVars.Damage` | ironclad | McpMod.CardDetails.cs:72（DynamicVars を丸ごと出す） | mod-scan |
| `Rampage._extraDamageFromPlays` | ironclad | McpMod.StateAllowlist.Generated.cs:97 | allowlist |
| `Regret._cardsInHand` | curse | McpMod.StateAllowlist.Generated.cs:100 | allowlist |
| `ShowOff.DynamicVars.AimPower` | other-character | McpMod.CardDetails.cs:72（DynamicVars を丸ごと出す） | mod-scan |
| `SovereignBlade.DynamicVars.Damage` | other-character | McpMod.CardDetails.cs:72（DynamicVars を丸ごと出す） | mod-scan |
| `SovereignBlade.DynamicVars.HitCount` | other-character | McpMod.CardDetails.cs:72（DynamicVars を丸ごと出す） | mod-scan |
| `SpoilsMap.SpoilsCoord` | event-only | ModifyGeneratedMapLate で地図の点に AddQuest する。地図の点の quests に出る（McpMod.StateBuilder.cs:2976） | manual |
| `SpoilsMap._spoilsActIndex` | event-only | McpMod.StateAllowlist.Generated.cs:115 | allowlist |
| `TheBall.DynamicVars.Damage` | colorless | McpMod.CardDetails.cs:72（DynamicVars を丸ごと出す） | mod-scan |
| `TheBall._extraDamageFromPlays` | colorless | McpMod.StateAllowlist.Generated.cs:118 | allowlist |
| `TheScythe.DynamicVars.Damage` | other-character | McpMod.CardDetails.cs:72（DynamicVars を丸ごと出す） | mod-scan |
| `Thrash.DynamicVars.Damage` | ironclad | McpMod.CardDetails.cs:72（DynamicVars を丸ごと出す） | mod-scan |
| `Thrash._extraDamage` | ironclad | McpMod.StateAllowlist.Generated.cs:121 | allowlist |
| `Adroit.DynamicVars.Block` | enchantment | McpMod.CardDetails.cs:130（DynamicVars を丸ごと出す） | mod-scan |
| `EnchantmentModel._amount` | base | McpMod.StateAllowlist.Generated.cs:150 | allowlist |
| `EnchantmentModel._canonicalInstance` | base | McpMod.EventRelicOffers.cs:238 | mod-scan |
| `EnchantmentModel._dynamicVars` | base | McpMod.CardDetails.cs:130, McpMod.HeadlessCombat.cs:78, McpMod.HeadlessCombat.cs:79 … | mod-scan |
| `EnchantmentModel._status` | base | McpMod.ArrowState.cs:28, McpMod.CardDetails.cs:140, McpMod.PermanentDeck.cs:47 | mod-scan |
| `Momentum._extraDamage` | enchantment | McpMod.CardDetails.cs:162 | mod-scan |
| `CardEnergyCost.Canonical` | entity | McpMod.CardEnergyCost.cs:47 | mod-scan |
| `CardEnergyCost.CostsX` | entity | McpMod.AbundanceObservationContext.cs:43, McpMod.CardEnergyCost.cs:45, McpMod.StateBuilder.cs:1893 | mod-scan |
| `CardEnergyCost._base` | entity | energy_cost.base_raw（GetWithModifiers(None)。McpMod.CardEnergyCost.cs:46） | manual |
| `CardEnergyCost._capturedXValue` | entity | McpMod.CardEnergyCost.cs:49 | mod-scan |
| `CardEnergyCost._localModifiers` | entity | energy_cost の local_modifiers（McpMod.CardEnergyCost.cs:52。ReadLocalEnergyCostModifiers〔同 :103〕が cost.GetType() で読むので型の文脈が無く、mod-scan では数えない） | manual |
| `CombatRoom.RoomType` | entity | McpMod.BattlePotionRewardContext.cs:30, McpMod.BossRewardExit.cs:23, McpMod.DecisionContext.cs:133 … | manual |
| `CombatState.BadgeModels` | entity | McpMod.StateAllowlist.Generated.cs:140 | allowlist |
| `CombatState.CurrentSide` | entity | McpMod.AutoPlayReservationPatches.cs:103, McpMod.CombatLog.cs:102, McpMod.Helpers.cs:46 … | mod-scan |
| `CombatState.Dominion` | entity | 適用中の支配。両通知元の列に含まれる型・ID・数を、安定入力で豊穣+・何でも屋+・発見が手札にあるとき、それぞれの observation_context に出す。 | manual |
| `CombatState.Modifiers` | entity | 適用中の修飾子。両通知元の列に含まれる型・ID・数を、安定入力で豊穣+・何でも屋+・発見が手札にあるとき、それぞれの observation_context に出す。 | manual |
| `CombatState.RoundNumber` | entity | McpMod.AutoPlayReservationPatches.cs:103, McpMod.CombatLog.cs:101, McpMod.EntropicBrew.cs:125 … | mod-scan |
| `CombatState.RunModels` | entity | McpMod.StateAllowlist.Generated.cs:142 | allowlist |
| `CombatState._allies` | entity | McpMod.StateAllowlist.Generated.cs:40 | allowlist |
| `CombatState._encounter` | entity | McpMod.EnemyMoveContext.cs:59 | mod-scan |
| `CombatState._enemies` | entity | battle.enemies（McpMod.StateBuilder.cs:1603） | manual |
| `CombatState._escapedCreatures` | entity | McpMod.StateAllowlist.Generated.cs:43 | allowlist |
| `Creature.CombatId` | entity | McpMod.ArrowState.cs:78, McpMod.ChoiceContinuationState.cs:311, McpMod.ChoiceContinuationState.cs:314 … | mod-scan |
| `Creature.HpDisplay` | entity | McpMod.EnemyHpDisplay.cs:22 | manual |
| `Creature.IsAttacking` | entity | McpMod.StateAllowlist.Generated.cs:144 | allowlist |
| `Creature.Side` | entity | McpMod.CombatLogPatches.cs:862, McpMod.PotionUsabilityLive.cs:177, McpMod.PotionUsabilityLive.cs:299 | mod-scan |
| `Creature.SlotName` | entity | McpMod.EnemyMoveContext.cs:106, McpMod.EnemyMoveContext.cs:94 | mod-scan |
| `Creature._block` | entity | McpMod.CombatLogPatches.cs:911, McpMod.MultiplayerState.cs:416, McpMod.PetsState.cs:119 … | mod-scan |
| `Creature._currentHp` | entity | McpMod.CombatLogPatches.cs:866, McpMod.CombatLogPatches.cs:909, McpMod.FakeMerchant.cs:283 … | mod-scan |
| `Creature._maxHp` | entity | McpMod.CombatLogPatches.cs:867, McpMod.CombatLogPatches.cs:910, McpMod.EventRandomInputs.cs:68 … | mod-scan |
| `Creature._powers` | entity | McpMod.StateAllowlist.Generated.cs:146 | allowlist |
| `CrystalSphereCell.X` | entity | McpMod.CrystalSphere.cs:134, McpMod.CrystalSphere.cs:146, McpMod.CrystalSphere.cs:206 … | manual |
| `CrystalSphereCell.Y` | entity | McpMod.CrystalSphere.cs:134, McpMod.CrystalSphere.cs:146, McpMod.CrystalSphere.cs:206 … | manual |
| `CrystalSphereCell._isHidden` | entity | McpMod.CrystalSphere.cs:133, McpMod.CrystalSphere.cs:226, McpMod.CrystalSphere.cs:234 … | manual |
| `CrystalSphereItem.Position` | entity | McpMod.AutoPlayReservation.cs:255, McpMod.AutoPlayReservation.cs:51, McpMod.CombatHistory.cs:251 … | manual |
| `CrystalSphereMinigame.CrystalSphereTool` | entity | McpMod.CrystalSphere.cs:196, McpMod.HeadlessSphere.cs:65 | manual |
| `CrystalSphereMinigame._divinationCount` | entity | McpMod.CrystalSphere.cs:194, McpMod.HeadlessSphere.cs:131, McpMod.HeadlessSphere.cs:140 … | manual |
| `EncounterModel.ShouldGiveRewards` | entity | McpMod.BattlePotionRewardContext.cs:42, McpMod.StateBuilder.cs:884 | manual |
| `EventModel.Description` | entity | McpMod.CrystalSphereRewards.cs:96, McpMod.HeadlessRun.cs:170, McpMod.HeadlessRun.cs:179 … | manual |
| `EventOption.Description` | entity | McpMod.CrystalSphereRewards.cs:96, McpMod.EventCardRewards.cs:163, McpMod.EventCardRewards.cs:166 … | manual |
| `EventOption.HoverTips` | entity | McpMod.EventRandomInputs.cs:263, McpMod.EventRelicOffers.cs:172, McpMod.EventRelicOffers.cs:232 … | manual |
| `EventOption.IsLocked` | entity | McpMod.Actions.cs:2564, McpMod.Actions.cs:604, McpMod.AncientDeckTargets.cs:27 … | manual |
| `EventOption.IsProceed` | entity | McpMod.AncientDeckTargets.cs:27, McpMod.CrystalSphereEvent.cs:29, McpMod.EventDeckTargets.cs:37 … | manual |
| `EventOption.Relic` | entity | McpMod.AncientDeckTargets.cs:22, McpMod.AncientDeckTargets.cs:24, McpMod.EventRelicOffers.cs:131 … | manual |
| `EventOption.TextKey` | entity | McpMod.StateAllowlist.Generated.cs:152 | allowlist |
| `EventOption.Title` | entity | McpMod.Actions.cs:1212, McpMod.Actions.cs:1497, McpMod.Actions.cs:2562 … | manual |
| `EventOption.WasChosen` | entity | McpMod.CrystalSphereEvent.cs:29, McpMod.EventDeckTargets.cs:37, McpMod.EventEnchantmentTargets.cs:177 … | manual |
| `ExtraPlayerFields.CardShopRemovalsUsed` | entity | McpMod.StateAllowlist.Generated.cs:49 | allowlist |
| `MapPoint.Children` | entity | McpMod.HeadlessRun.cs:210, McpMod.MapPotionRewardContext.cs:223, McpMod.MapPotionRewardContext.cs:224 … | manual |
| `MapPoint.PointType` | entity | McpMod.HeadlessRun.cs:207, McpMod.HeadlessRun.cs:212, McpMod.MapPotionNote.cs:137 … | manual |
| `MapPoint.coord` | entity | 幕地図上の座標。ボス報酬では第1ボスから退出する場合の第2ボス座標を公開する。分岐の現在地照合には点の参照を使う。 | manual |
| `MerchantInventory._purchaseInFlight` | entity | McpMod.StateAllowlist.Generated.cs:156 | allowlist |
| `MerchantRelicEntry.Model` | entity | McpMod.AsyncChain.cs:382, McpMod.FakeMerchant.cs:262, McpMod.PotionUsabilityLive.cs:114 … | manual |
| `MonsterMoveStateMachine.StateLog` | entity | McpMod.EnemyMoveState.cs:103, McpMod.EnemyMoveState.cs:45 | mod-scan |
| `MonsterMoveStateMachine.States` | entity | McpMod.EnemyMoveState.cs:72 | mod-scan |
| `MonsterMoveStateMachine._currentState` | entity | McpMod.EnemyMoveState.cs:71 | mod-scan |
| `MonsterMoveStateMachine._initialState` | entity | McpMod.EnemyMoveState.cs:76 | mod-scan |
| `MonsterMoveStateMachine._performedFirstMove` | entity | McpMod.EnemyMoveState.cs:78 | mod-scan |
| `MuseumOfTorture._offeredRelic` | entity | McpMod.EventDeckEntryHooks.cs:71 | manual |
| `NAncientEventLayout._currentDialogueLine` | entity | McpMod.AncientDialogue.cs:39, McpMod.RoomInput.cs:177 | manual |
| `NChooseACardSelectionScreen._completionSource` | entity | McpMod.PickupChoice.cs:88 | manual |
| `NChooseACardSelectionScreen._screenComplete` | entity | McpMod.GuardedChooseAction.cs:35, McpMod.PickupChoice.cs:89 | manual |
| `NClickableControl._isEnabled` | entity | Enable と Disable が更新する IsEnabled の元。アーキテクトでは現レイアウトと選択肢の参照、ボタンの可視性と合わせて現在の入力可否に使う。 | manual |
| `NDeckEnchantSelectScreen._enchantment` | entity | McpMod.StateAllowlist.Generated.cs:160 | allowlist |
| `NDeckEnchantSelectScreen._enchantmentAmount` | entity | McpMod.StateAllowlist.Generated.cs:162 | allowlist |
| `NProceedButton.IsSkip` | entity | McpMod.Treasure.cs:105, McpMod.Treasure.cs:152, McpMod.Treasure.cs:186 | manual |
| `NRestSiteButton._isUnclickable` | entity | McpMod.RoomInput.cs:221 | manual |
| `NRestSiteRoom._roomExiting` | entity | McpMod.RoomInput.cs:118 | manual |
| `NRewardsScreen._isTerminal` | entity | McpMod.BossRewardExit.cs:61, McpMod.RoomRewards.cs:40 | manual |
| `NTreasureRoom._isRelicCollectionOpen` | entity | McpMod.Treasure.cs:133 | manual |
| `NTreasureRoomRelicCollection._holdersInUse` | entity | InitializeRelics が提示に使う holder を集め、AnimateRelicAwards が次回の列に更新する。表示中で全件が CurrentRelics と一致する列だけを出す。 | manual |
| `NTreasureRoomRelicCollection._isEmptyChest` | entity | McpMod.StateAllowlist.Generated.cs:164 | allowlist |
| `NTreasureRoomRelicCollection._relicPickingCompleteTaskCompletionSource` | entity | RelicPickingFinished の Task の正常完了を通常退出できる条件に使う。 | manual |
| `NTreasureRoomRelicHolder.Index` | entity | McpMod.RelicSelection.cs:114, McpMod.StateBuilder.cs:3765, McpMod.Treasure.cs:184 … | manual |
| `NTreasureRoomRelicHolder.Relic` | entity | McpMod.AncientDeckTargets.cs:22, McpMod.AncientDeckTargets.cs:24, McpMod.EventRelicOffers.cs:131 … | manual |
| `Player.Character` | entity | McpMod.Actions.cs:2560, McpMod.Actions.cs:2561, McpMod.Actions.cs:2562 … | mod-scan |
| `Player.Creature` | entity | McpMod.StateAllowlist.Generated.cs:85 | allowlist |
| `Player.Deck` | entity | McpMod.AncientDeckTargets.cs:85, McpMod.CardIdentity.cs:158, McpMod.CardSelection.cs:156 … | mod-scan |
| `Player.DiscoveredCards` | entity | McpMod.Compendium.cs:83, McpMod.Profile.cs:329, McpMod.Wiki.cs:74 | mod-scan |
| `Player.DiscoveredPotions` | entity | McpMod.Compendium.cs:85, McpMod.Profile.cs:331 | mod-scan |
| `Player.DiscoveredRelics` | entity | McpMod.Compendium.cs:84, McpMod.Profile.cs:330, McpMod.Wiki.cs:78 | mod-scan |
| `Player.MaxEnergy` | entity | McpMod.StateBuilder.cs:1228 | mod-scan |
| `Player.NetId` | entity | McpMod.BurningPactContinuation.cs:113, McpMod.CardIdentity.cs:164, McpMod.ChoiceAwaitChain.cs:235 … | mod-scan |
| `Player.UnlockState` | entity | McpMod.EventCardRewards.cs:151, McpMod.EventRandomInputs.cs:109, McpMod.GenerationPool.cs:41 … | mod-scan |
| `Player._canUseOrRemovePotions` | entity | McpMod.PotionUsabilityLive.cs:166, McpMod.RewardPotionState.cs:199, McpMod.RewardPotionState.cs:279 | mod-scan |
| `Player._gold` | entity | McpMod.FakeMerchant.cs:264, McpMod.FakeMerchant.cs:283, McpMod.MultiplayerState.cs:411 … | mod-scan |
| `Player._potionSlots` | entity | McpMod.StateAllowlist.Generated.cs:170 | allowlist |
| `Player._relics` | entity | player.relics。本人の所持を照合し、Player.HasEventPet と RelicModel.IsTradable から map.event_context のペットの有無と交換可能数を出す。 | manual |
| `Player._runPiles` | entity | player.deck。map.event_context では本人の恒久 Deck と公開した位置・ID・個体を照合してから集計する。 | manual |
| `Player.PlayerOdds.PotionReward.CurrentValue` | entity | McpMod.StateAllowlist.Generated.cs:168 | allowlist |
| `PlayerCombatState.DiscardPile` | entity | McpMod.StateBuilder.cs:1773, McpMod.StateBuilder.cs:1780 | mod-scan |
| `PlayerCombatState.DrawPile` | entity | McpMod.ChoiceAwaitChain.cs:134, McpMod.ChoiceAwaitChain.cs:394, McpMod.KnownDrawTop.cs:81 … | mod-scan |
| `PlayerCombatState.ExhaustPile` | entity | McpMod.StateBuilder.cs:1774, McpMod.StateBuilder.cs:1781 | mod-scan |
| `PlayerCombatState.Hand` | entity | McpMod.Actions.cs:209, McpMod.Actions.cs:281, McpMod.CardStarXValue.cs:22 … | mod-scan |
| `PlayerCombatState.OrbQueue` | entity | McpMod.StateBuilder.cs:1792 | mod-scan |
| `PlayerCombatState.PlayPile` | entity | McpMod.StateBuilder.cs:1775, McpMod.StateBuilder.cs:1782 | mod-scan |
| `PlayerCombatState.TurnNumber` | entity | McpMod.Actions.cs:291, McpMod.AutoPlayReservationPatches.cs:102, McpMod.CombatHistory.cs:36 … | mod-scan |
| `PlayerCombatState._arrows` | entity | McpMod.StateAllowlist.Generated.cs:172 | allowlist |
| `PlayerCombatState._energy` | entity | McpMod.CardStarXValue.cs:46, McpMod.CombatLogPatches.cs:315, McpMod.CombatLogPatches.cs:918 … | mod-scan |
| `PlayerCombatState._pets` | entity | McpMod.StateAllowlist.Generated.cs:174 | allowlist |
| `PlayerCombatState._phase` | entity | McpMod.Helpers.cs:26, McpMod.Helpers.cs:36, McpMod.StateBuilder.cs:785 | mod-scan |
| `PlayerCombatState._piles` | entity | McpMod.TransformationOptions.cs:29, McpMod.TransformationOptions.cs:44 | manual |
| `PlayerCombatState._stars` | entity | McpMod.StateBuilder.cs:1754, McpMod.StateBuilder.cs:1756 | mod-scan |
| `RelicTrader._newRelics` | entity | McpMod.EventRelicOffers.cs:250 | manual |
| `RelicTrader._ownedRelics` | entity | McpMod.EventRelicOffers.cs:248 | manual |
| `RunManager.IsChangingRooms` | entity | McpMod.AncientDeckTargets.cs:48, McpMod.AncientDialogue.cs:25, McpMod.AncientDialogueScenario.cs:72 … | manual |
| `RunState.Acts` | entity | McpMod.StateAllowlist.Generated.cs:178 | allowlist |
| `RunState.CurrentMapCoord` | entity | McpMod.BattlePotionRewardContext.cs:48, McpMod.FakeMerchant.cs:202, McpMod.FakeMerchant.cs:91 | manual |
| `RunState.GameMode` | entity | McpMod.Actions.cs:1101, McpMod.AncientDeckTargets.cs:26, McpMod.AncientDeckTargets.cs:48 … | manual |
| `RunState.Modifiers` | entity | McpMod.StateAllowlist.Generated.cs:112 | allowlist |
| `RunState.VisitedEventIds` | entity | McpMod.StateAllowlist.Generated.cs:180 | allowlist |
| `RunState._currentActIndex` | entity | McpMod.AncientDialogueScenario.cs:76, McpMod.BossRewardExit.cs:75, McpMod.CrystalSphere.cs:166 … | manual |
| `RunState._players` | entity | Players が返す参加者。ボス報酬とアーキテクトでは人数と NetService.Type で標準ソロの範囲を確かめる。水晶玉の初期二択と球の standard_solo では参加者1人と本人の参照の一致を確かめる。 | manual |
| `RunState._visitedMapCoords` | entity | CurrentMapCoord の元。CurrentMapPoint が現在の地図上の点を取得する。 | manual |
| `SlipperyBridge._randomCardToLose` | entity | McpMod.StateAllowlist.Generated.cs:182 | allowlist |
| `TabletOfTruth._decipherCount` | entity | McpMod.StateAllowlist.Generated.cs:186 | allowlist |
| `ThermaeNonupeipe._drinkRelic` | entity | CalculateVars が保持する提示個体。DRINK_WATERS 行の DrinkRelicName とホバーを照合する。 | manual |
| `TreasureRoom._runState` | entity | McpMod.Treasure.cs:110 | manual |
| `TreasureRoomRelicSynchronizer._currentRound` | entity | McpMod.StateAllowlist.Generated.cs:188 | allowlist |
| `TreasureRoomRelicSynchronizer._predictedVote` | entity | PickRelicLocally が記録する本人の送信済み投票。GetPlayerVote を通して表示と再送防止に使う。 | manual |
| `TreasureRoomRelicSynchronizer._votes` | entity | GetPlayerVote が返す投票状態。マルチの提示中に確定済み投票を表示する。 | manual |
| `WelcomeToWongos._featuredItem` | entity | 初期化済みの目玉商品。購入可能な FEATURED_ITEM 行の説明の RandomRelic とホバーを照合する。 | manual |
| `Aeonglass._additionalStrength` | monster | McpMod.EnemyCombatState.cs:52 | mod-scan |
| `Aeonglass._witherUpgradeCount` | monster | McpMod.EnemyCombatState.cs:54 | mod-scan |
| `Axebot._stockOverrideAmount` | monster | public getter StockAmount（_stockOverrideAmount ?? 2）として combat_state.stock_amount に出ている（McpMod.EnemyCombatState.cs:58） | manual |
| `BowlbugRock._isOffBalance` | monster | McpMod.EnemyCombatState.cs:62 | mod-scan |
| `Fabricator._lastSpawned` | monster | McpMod.EnemyCombatState.cs:127, McpMod.EnemyCombatState.cs:129 | mod-scan |
| `FrogKnight._hasBeetleCharged` | monster | McpMod.EnemyCombatState.cs:69 | mod-scan |
| `GremlinMerc._hasSpoken` | monster | McpMod.EnemyCombatState.cs:74 | mod-scan |
| `KinPriest._speechUsed` | monster | McpMod.EnemyCombatState.cs:78 | mod-scan |
| `KnowledgeDemon.DynamicVars.DisintegrationPower` | monster | ChooseCurse が生成したカード Disintegration の DynamicVars を書き換える（モンスター自身の変数ではない）。カードの dynamic_vars に出る（McpMod.CardDetails.cs:72） | manual |
| `KnowledgeDemon._curseOfKnowledgeCounter` | monster | McpMod.EnemyCombatState.cs:82 | mod-scan |
| `LivingFog._bloatAmount` | monster | McpMod.EnemyCombatState.cs:86 | mod-scan |
| `MonsterModel.NextMove` | base | McpMod.EnemyMoveState.cs:30, McpMod.EnemyStunHandler.cs:48, McpMod.StateBuilder.cs:2276 … | mod-scan |
| `MonsterModel._canonicalInstance` | base | McpMod.EventRelicOffers.cs:238 | mod-scan |
| `MonsterModel._isPerformingMove` | base | McpMod.StateAllowlist.Generated.cs:158 | allowlist |
| `MonsterModel._moveStateMachine` | base | McpMod.EnemyMoveState.cs:32 | mod-scan |
| `MonsterModel._spawnedThisTurn` | base | McpMod.EnemyMoveState.cs:80 | mod-scan |
| `Nibbit._isAlone` | monster | McpMod.EnemyCombatState.cs:90 | mod-scan |
| `Nibbit._isFront` | monster | McpMod.EnemyCombatState.cs:91 | mod-scan |
| `Queen._hasAmalgamDied` | monster | McpMod.EnemyCombatState.cs:95 | mod-scan |
| `TestSubject._extraMultiClawCount` | monster | McpMod.EnemyCombatState.cs:101 | mod-scan |
| `TestSubject._respawns` | monster | McpMod.EnemyCombatState.cs:99 | mod-scan |
| `Toadpole._isFront` | monster | McpMod.EnemyCombatState.cs:105 | mod-scan |
| `TwoTailedRat._callForBackupCount` | monster | McpMod.EnemyCombatState.cs:111 | mod-scan |
| `TwoTailedRat._turnsUntilSummonable` | monster | McpMod.EnemyCombatState.cs:109 | mod-scan |
| `WaterfallGiant._currentPressureGunDamage` | monster | McpMod.EnemyCombatState.cs:39 | mod-scan |
| `WaterfallGiant._isAboutToBlow` | monster | McpMod.EnemyCombatState.cs:34 | mod-scan |
| `WaterfallGiant._steamEruptionDamage` | monster | McpMod.EnemyCombatState.cs:36 | mod-scan |
| `DarkOrb._evokeVal` | other-character | McpMod.StateAllowlist.Generated.cs:46 | allowlist |
| `GlassOrb._passiveVal` | other-character | McpMod.StateAllowlist.Generated.cs:58 | allowlist |
| `OrbModel._canonicalInstance` | base | McpMod.EventRelicOffers.cs:238 | mod-scan |
| `OrbModel._owner` | base | McpMod.Actions.cs:341, McpMod.AutoPlayReservation.cs:169, McpMod.AutoPlayReservation.cs:230 … | mod-scan |
| `PotionModel.IsQueued` | base | McpMod.Actions.cs:339, McpMod.PotionUsabilityLive.cs:161, McpMod.PotionUsabilityLive.cs:406 … | mod-scan |
| `PotionModel._canonicalInstance` | base | McpMod.EventRelicOffers.cs:238 | mod-scan |
| `AdaptablePower.Data.isReviving` | monster | McpMod.PowerInternalState.cs:159 | mod-scan |
| `AutomationPower.Data.cardsLeft` | colorless | McpMod.PowerInternalState.cs:137 | mod-scan |
| `BeaconOfHopePower._hasAlreadyBeenGivenBlock` | colorless | McpMod.PowerInternalState.cs:192 | mod-scan |
| `CacophonyPower.DynamicVars.Cards` | other-character | McpMod.PowerInternalState.cs:322（DynamicVars を丸ごと出す） | mod-scan |
| `CalamityPower.Data.amountsForPlayedCards` | colorless | McpMod.PowerInternalState.cs:123 | mod-scan |
| `ChainsOfBindingPower.Data.boundCardPlayed` | affliction | McpMod.PowerInternalState.cs:265 | mod-scan |
| `CrimsonMantlePower.DynamicVars.SelfDamage` | ironclad | McpMod.PowerInternalState.cs:322（DynamicVars を丸ごと出す） | mod-scan |
| `CurlUpPower.Data.playedCard` | monster | McpMod.PowerInternalState.cs:272 | mod-scan |
| `DampenPower.Data.casters` | monster | status の caster_combat_ids（McpMod.PowerInternalState.cs:430） | manual |
| `DampenPower.Data.downgradedCardsToOldUpgradeLevels` | monster | status の downgraded_cards（McpMod.PowerInternalState.cs:446） | manual |
| `DarkEmbracePower.Data.etherealCount` | ironclad | McpMod.PowerInternalState.cs:142 | mod-scan |
| `EncorePower.DynamicVars.PlaysRemaining` | other-character | McpMod.PowerInternalState.cs:322（DynamicVars を丸ごと出す） | mod-scan |
| `EnnuiPower.DynamicVars.Cards` | other-character | McpMod.PowerInternalState.cs:322（DynamicVars を丸ごと出す） | mod-scan |
| `FeralPower.Data.zeroCostAttacksPlayed` | other-character | McpMod.StateAllowlist.Generated.cs:55 | allowlist |
| `GigantificationPower.Data.commandToModify` | shared | status の has_command_to_modify（McpMod.PowerInternalState.cs:154） | manual |
| `HardenedShellPower.Data.damageReceivedThisTurn` | monster | McpMod.PowerInternalState.cs:153 | mod-scan |
| `HellraiserPower.Data.autoPlayingCards` | ironclad | McpMod.PowerInternalState.cs:132 | mod-scan |
| `HellraiserPower.Data.infiniteAutoPlaysThisTurn` | ironclad | McpMod.PowerInternalState.cs:131 | mod-scan |
| `IllusionPower._followUpStateId` | monster | McpMod.PowerInternalState.cs:169 | mod-scan |
| `IllusionPower.Data.isReviving` | monster | McpMod.PowerInternalState.cs:159 | mod-scan |
| `ImpaledPower.DynamicVars.HitCounter` | monster | McpMod.PowerInternalState.cs:322（DynamicVars を丸ごと出す） | mod-scan |
| `ImpaledPower.Data.arrowSources` | shared | McpMod.StateAllowlist.Generated.cs:154 | allowlist |
| `InfernoPower.DynamicVars.SelfDamage` | ironclad | McpMod.PowerInternalState.cs:322（DynamicVars を丸ごと出す） | mod-scan |
| `InsatiableDominionPower.DynamicVars.Damage` | unreferenced | McpMod.PowerInternalState.cs:322（DynamicVars を丸ごと出す） | mod-scan |
| `InterceptPower.Data.coveredCreatures` | colorless | McpMod.StateAllowlist.Generated.cs:67 | allowlist |
| `JugglingPower.Data.attacksPlayedThisTurn` | ironclad | McpMod.PowerInternalState.cs:268 | mod-scan |
| `JugglingPower.Data.cardToClone` | ironclad | McpMod.PowerInternalState.cs:269 | mod-scan |
| `MonologuePower.DynamicVars.StrengthApplied` | other-character | McpMod.PowerInternalState.cs:322（DynamicVars を丸ごと出す） | mod-scan |
| `NemesisPower._shouldApplyIntangible` | monster | McpMod.PowerInternalState.cs:178 | mod-scan |
| `NightmarePower.Data.selectedCard` | other-character | 悪夢で人間が手札から選んだ札の複製（SetSelectedCard が作り、BeforeHandDraw が Amount 枚に増やして手札に入れる）。複製はどの山にも無く uid を持たないので、許可リストの CardUid では出せない。status[].selected_card に、選んだ手札の札（CloneOf）の uid と、複製の中身 copy を出す | allowlist |
| `PanachePower.DynamicVars.CardsLeft` | colorless | McpMod.PowerInternalState.cs:322（DynamicVars を丸ごと出す） | mod-scan |
| `PanachePower.Data.alreadyApplied` | colorless | McpMod.PowerInternalState.cs:93 | mod-scan |
| `PlatingPower.DynamicVars.Decrement` | ironclad | McpMod.PowerInternalState.cs:322（DynamicVars を丸ごと出す） | mod-scan |
| `PossessSpeedPower.Data.stolenDexterity` | monster | McpMod.PowerInternalState.cs:259 | mod-scan |
| `PossessStrengthPower.Data.stolenStrength` | monster | McpMod.PowerInternalState.cs:256 | mod-scan |
| `PowerModel._amount` | base | McpMod.CardEnergyCost.cs:114, McpMod.CardPreview.cs:100, McpMod.CardPreview.cs:89 … | mod-scan |
| `PowerModel._amountOnTurnStart` | base | McpMod.StateAllowlist.Generated.cs:88 | allowlist |
| `PowerModel._applier` | base | McpMod.StateAllowlist.Generated.cs:91 | allowlist |
| `PowerModel._canonicalInstance` | base | McpMod.EventRelicOffers.cs:238 | mod-scan |
| `PowerModel._dynamicVars` | base | McpMod.HeadlessCombat.cs:78, McpMod.HeadlessCombat.cs:79, McpMod.HeadlessRun.cs:174 … | mod-scan |
| `PowerModel._internalData` | base | McpMod.PowerInternalState.cs:425[only AdaptablePower,AutomationPower,CalamityPower,ChainsOfBindingPower,CurlUpPower,DampenPower,DarkEmbracePower,GigantificationPower,HardenedShellPower,HellraiserPower,IllusionPower,JugglingPower,NightmarePower,PanachePower,PossessSpeedPower,PossessStrengthPower,ReattachPower,RupturePower,SkittishPower,StranglePower,VigorPower] | partial-resolved |
| `PowerModel._skipNextDurationTick` | base | McpMod.CombatLogPatches.cs:1010, McpMod.PowerInternalState.cs:246 | mod-scan |
| `PowerModel._target` | base | McpMod.StateAllowlist.Generated.cs:94 | allowlist |
| `ReattachPower.Data.isReviving` | monster | McpMod.PowerInternalState.cs:159 | mod-scan |
| `RitualPower._wasJustAppliedByEnemy` | shared | McpMod.PowerInternalState.cs:67 | mod-scan |
| `RupturePower.Data.playedCards` | ironclad | McpMod.PowerInternalState.cs:115 | mod-scan |
| `SkittishPower.Data.hasGainedBlockThisTurn` | monster | McpMod.PowerInternalState.cs:262 | mod-scan |
| `SlothPower._cardsPlayedThisTurn` | monster | McpMod.PowerInternalState.cs:183 | mod-scan |
| `SlowPower.DynamicVars.DisplayAmount` | monster | McpMod.PowerInternalState.cs:322（DynamicVars を丸ごと出す） | mod-scan |
| `SlowPower.DynamicVars.SlowAmount` | monster | McpMod.PowerInternalState.cs:322（DynamicVars を丸ごと出す） | mod-scan |
| `StranglePower.Data.amountsForPlayedCards` | event-only | McpMod.PowerInternalState.cs:123 | mod-scan |
| `SurroundedPower._facing` | monster | McpMod.PowerInternalState.cs:253 | mod-scan |
| `SwipePower._stolenCard` | monster | McpMod.StateAllowlist.Generated.cs:184 | allowlist |
| `TenderPower._cardsPlayedThisTurn` | monster | McpMod.PowerInternalState.cs:188 | mod-scan |
| `TheBombPower.DynamicVars.Damage` | colorless | McpMod.PowerInternalState.cs:322（DynamicVars を丸ごと出す） | mod-scan |
| `ThieveryPower.DynamicVars.Gold` | monster | McpMod.PowerInternalState.cs:322（DynamicVars を丸ごと出す） | mod-scan |
| `ToricToughnessPower.DynamicVars.Block` | event-only | McpMod.PowerInternalState.cs:322（DynamicVars を丸ごと出す） | mod-scan |
| `VigorPower.Data.amountWhenAttackStarted` | colorless | status の vigor_attack.amount_when_started（McpMod.PowerInternalState.cs:353） | manual |
| `VigorPower.Data.commandToModify` | colorless | status の vigor_attack.has_command・attacker_is_owner（McpMod.PowerInternalState.cs:378） | manual |
| `WitheringPresencePower.DynamicVars.CardsLeft` | monster | McpMod.PowerInternalState.cs:322（DynamicVars を丸ごと出す） | mod-scan |
| `ArtOfWar._anyAttacksPlayedLastTurn` | shared | McpMod.RelicCombatState.cs:49 | mod-scan |
| `ArtOfWar._anyAttacksPlayedThisTurn` | shared | McpMod.RelicCombatState.cs:48 | mod-scan |
| `BathRobes._wasUsed` | event-only | IsUsedUp => _wasUsed。レリックの used_up に出ている（McpMod.StateBuilder.cs:1722） | manual |
| `BeatingRemnant._damageReceivedThisTurn` | shared | McpMod.RelicCombatState.cs:89 | mod-scan |
| `BeltBuckle._dexterityApplied` | shared | McpMod.RelicCombatState.cs:70 | mod-scan |
| `BoneTea.DynamicVars.Combats` | event-only | McpMod.RelicCombatState.cs:300（DynamicVars を丸ごと出す） | mod-scan |
| `BoneTea._combatsLeft` | event-only | setter が DynamicVars["Combats"] に写す。レリックの vars.Combats に出ている（McpMod.RelicCombatState.cs:271） | manual |
| `BookOfFiveRings._cardsAdded` | shared | McpMod.RelicCombatState.cs:208 | mod-scan |
| `BrilliantScarf._cardsPlayedThisTurn` | ancient | McpMod.RelicCombatState.cs:111 | mod-scan |
| `BurningSticks._wasUsedThisCombat` | shared | McpMod.RelicCombatState.cs:73 | mod-scan |
| `Byrdpip[relic]._swoopsPlayed` | event-only | DisplayAmount = Math.Min(SwoopsPlayed, 6)。AfterCardPlayed は 6 以上なら数えないので値は 6 を超えず、counter と一致（McpMod.StateBuilder.cs:1721） | manual |
| `CentennialPuzzle._usedThisCombat` | shared | McpMod.RelicCombatState.cs:36 | mod-scan |
| `DemonTongue._triggeredThisTurn` | ironclad | McpMod.RelicCombatState.cs:58 | mod-scan |
| `EmberTea.DynamicVars.Combats` | event-only | McpMod.RelicCombatState.cs:300（DynamicVars を丸ごと出す） | mod-scan |
| `EmberTea._combatsLeft` | event-only | setter が DynamicVars["Combats"] に写す。レリックの vars.Combats に出ている（McpMod.RelicCombatState.cs:271） | manual |
| `FakeHappyFlower._grantEnergyThisTurn` | event-only | McpMod.StateAllowlist.Generated.cs:52 | allowlist |
| `FakeHappyFlower._turnsSeen` | event-only | McpMod.RelicCombatState.cs:194 | mod-scan |
| `FakeOrichalcum._shouldTrigger` | event-only | McpMod.RelicCombatState.cs:144 | mod-scan |
| `FakeVenerableTeaSet._gainEnergyInNextCombat` | event-only | McpMod.RelicCombatState.cs:213 | mod-scan |
| `FishingRod._combatsSeen` | ancient | McpMod.RelicCombatState.cs:237 | mod-scan |
| `FurCoat.FurCoatCoordCols` | ancient | McpMod.RelicCombatState.cs:313 | mod-scan |
| `FurCoat.FurCoatCoordRows` | ancient | McpMod.RelicCombatState.cs:314 | mod-scan |
| `FurCoat.FurCoatCoordsSet` | ancient | McpMod.RelicCombatState.cs:311 | mod-scan |
| `FurCoat._furCoatActIndex` | ancient | FurCoatActIndex として地図の印の絞り込みに使い、印のある部屋が map に出る（McpMod.StateBuilder.cs:3012） | manual |
| `Girya._timesLifted` | shared | McpMod.RelicCombatState.cs:199 | mod-scan |
| `GoldenCompass._goldenPathAct` | ancient | McpMod.StateAllowlist.Generated.cs:61 | allowlist |
| `HappyFlower._grantEnergyThisTurn` | shared | McpMod.StateAllowlist.Generated.cs:64 | allowlist |
| `HappyFlower._turnsSeen` | shared | McpMod.RelicCombatState.cs:194 | mod-scan |
| `IronClub._cardsPlayed` | ancient | McpMod.RelicCombatState.cs:183 | mod-scan |
| `JossPaper._cardsExhausted` | shared | McpMod.RelicCombatState.cs:114 | mod-scan |
| `JossPaper._etherealCount` | shared | McpMod.RelicCombatState.cs:116 | mod-scan |
| `Kunai._attacksPlayedThisTurn` | shared | McpMod.RelicCombatState.cs:134 | mod-scan |
| `Kusarigama._attacksPlayedThisTurn` | shared | McpMod.RelicCombatState.cs:134 | mod-scan |
| `LastingCandy._combatRewardsSeen` | event-only | McpMod.RelicCombatState.cs:204 | mod-scan |
| `LavaLamp._tookDamageThisCombat` | shared | McpMod.RelicCombatState.cs:104 | mod-scan |
| `LavaRock._hasTriggered` | ancient | McpMod.RelicCombatState.cs:246 | mod-scan |
| `LetterOpener._skillsPlayedThisTurn` | shared | McpMod.RelicCombatState.cs:137 | mod-scan |
| `LizardTail._wasUsed` | shared | IsUsedUp => _wasUsed。レリックの used_up に出ている（McpMod.StateBuilder.cs:1722） | manual |
| `MawBank._hasItemBeenBought` | event-only | IsUsedUp => HasItemBeenBought。レリックの used_up に出ている（McpMod.StateBuilder.cs:1722） | manual |
| `MiniRegent._usedThisTurn` | other-character | McpMod.RelicCombatState.cs:92 | mod-scan |
| `MusicBox._cardBeingPlayed` | ancient | McpMod.StateAllowlist.Generated.cs:73 | allowlist |
| `MusicBox._wasUsedThisTurn` | ancient | McpMod.RelicCombatState.cs:76 | mod-scan |
| `Nunchaku._attacksPlayed` | shared | McpMod.RelicCombatState.cs:177 | mod-scan |
| `Orichalcum._shouldTrigger` | shared | McpMod.RelicCombatState.cs:144 | mod-scan |
| `OrnamentalFan._attacksPlayedThisTurn` | shared | McpMod.RelicCombatState.cs:134 | mod-scan |
| `PaelsEye._usedThisCombat` | ancient | McpMod.RelicCombatState.cs:79 | mod-scan |
| `PaelsEye._wasOwnerPartOfLastPlayerTurn` | ancient | McpMod.RelicCombatState.cs:80 | mod-scan |
| `PaelsLegion[relic]._affectedCardPlay` | ancient | McpMod.StateAllowlist.Generated.cs:76 | allowlist |
| `PaelsLegion[relic]._cooldown` | ancient | McpMod.RelicCombatState.cs:86 | mod-scan |
| `PaelsTears._hadLeftoverEnergy` | ancient | McpMod.RelicCombatState.cs:52 | mod-scan |
| `PaelsTooth._serializableCards` | ancient | McpMod.StateAllowlist.Generated.cs:79 | allowlist |
| `PaelsWing._rewardsSacrificed` | ancient | McpMod.RelicCombatState.cs:243 | mod-scan |
| `PenNib._attackToDouble` | shared | McpMod.StateAllowlist.Generated.cs:82 | allowlist |
| `PenNib._attacksPlayed` | shared | McpMod.RelicCombatState.cs:107 | mod-scan |
| `Pendulum._turnsSeen` | shared | McpMod.RelicCombatState.cs:194 | mod-scan |
| `Permafrost._activatedThisCombat` | shared | McpMod.RelicCombatState.cs:45 | mod-scan |
| `Pocketwatch._cardsPlayedLastTurn` | shared | McpMod.RelicCombatState.cs:61 | mod-scan |
| `Pocketwatch._cardsPlayedThisTurn` | shared | McpMod.RelicCombatState.cs:64 | mod-scan |
| `PollinousCore._turnsSeen` | event-only | McpMod.RelicCombatState.cs:194 | mod-scan |
| `PumpkinCandle._kindleCount` | ancient | McpMod.RelicCombatState.cs:217 | mod-scan |
| `RainbowRing._activationCountThisTurn` | shared | McpMod.RelicCombatState.cs:42 | mod-scan |
| `RainbowRing._attacksPlayedThisTurn` | shared | McpMod.RelicCombatState.cs:39 | mod-scan |
| `RainbowRing._powersPlayedThisTurn` | shared | McpMod.RelicCombatState.cs:41 | mod-scan |
| `RainbowRing._skillsPlayedThisTurn` | shared | McpMod.RelicCombatState.cs:40 | mod-scan |
| `RedSkull._strengthApplied` | ironclad | McpMod.RelicCombatState.cs:67 | mod-scan |
| `Regalite._usedThisTurn` | other-character | McpMod.RelicCombatState.cs:95 | mod-scan |
| `RelicModel._canonicalInstance` | base | McpMod.EventRelicOffers.cs:238 | mod-scan |
| `RelicModel._dynamicVars` | base | McpMod.StateAllowlist.Generated.cs:176 | allowlist |
| `RelicModel._floorAddedToDeck` | base | McpMod.StateAllowlist.Generated.cs:103 | allowlist |
| `RelicModel._isMelted` | base | McpMod.EventCardRewardHooks.cs:264, McpMod.PetsState.cs:73, McpMod.StateBuilder.cs:1844 | mod-scan |
| `RelicModel._isWax` | base | McpMod.StateAllowlist.Generated.cs:106 | allowlist |
| `RelicModel._status` | base | McpMod.StateAllowlist.Generated.cs:109 | allowlist |
| `RuinedHelmet._usedThisCombat` | ironclad | McpMod.RelicCombatState.cs:98 | mod-scan |
| `Shuriken._attacksPlayedThisTurn` | shared | McpMod.RelicCombatState.cs:134 | mod-scan |
| `SilkenTress._isUsed` | ancient | IsUsedUp => IsUsed。レリックの used_up に出ている（McpMod.StateBuilder.cs:1722） | manual |
| `SilverCrucible._timesUsed` | ancient | McpMod.RelicCombatState.cs:232 | mod-scan |
| `SilverCrucible._treasureRoomsEntered` | ancient | McpMod.RelicCombatState.cs:233 | mod-scan |
| `SwordOfStone._elitesDefeated` | event-only | McpMod.RelicCombatState.cs:226 | mod-scan |
| `TeaOfDiscourtesy.DynamicVars.Combats` | event-only | McpMod.RelicCombatState.cs:300（DynamicVars を丸ごと出す） | mod-scan |
| `TeaOfDiscourtesy._combatsLeft` | event-only | setter が DynamicVars["Combats"] に写す。レリックの vars.Combats に出ている（McpMod.RelicCombatState.cs:271） | manual |
| `ThrowingAxe._usedThisCombat` | ancient | McpMod.RelicCombatState.cs:83 | mod-scan |
| `ToyBox._combatsSeen` | ancient | McpMod.RelicCombatState.cs:237 | mod-scan |
| `TuningFork._skillsPlayed` | shared | McpMod.RelicCombatState.cs:180 | mod-scan |
| `UnsettlingLamp._doubledPowers` | shared | McpMod.StateAllowlist.Generated.cs:124 | allowlist |
| `UnsettlingLamp._isFinishedTriggering` | shared | McpMod.RelicCombatState.cs:101 | mod-scan |
| `UnsettlingLamp._triggeringCard` | shared | McpMod.StateAllowlist.Generated.cs:127 | allowlist |
| `Vambrace._blockGainedThisCombat` | shared | McpMod.RelicCombatState.cs:55 | mod-scan |
| `Vambrace._triggeringCard` | shared | McpMod.StateAllowlist.Generated.cs:130 | allowlist |
| `VenerableTeaSet._gainEnergyInNextCombat` | shared | McpMod.RelicCombatState.cs:213 | mod-scan |
| `WingedBoots.DynamicVars.Rooms` | ancient | McpMod.RelicCombatState.cs:300（DynamicVars を丸ごと出す） | mod-scan |
| `WingedBoots._timesUsed` | ancient | McpMod.RelicCombatState.cs:229 | mod-scan |
| `WongosMysteryTicket.DynamicVars.RemainingCombats` | event-only | McpMod.RelicCombatState.cs:300（DynamicVars を丸ごと出す） | mod-scan |
| `WongosMysteryTicket._combatsFinished` | event-only | McpMod.RelicCombatState.cs:240 | mod-scan |
| `WongosMysteryTicket._gaveRelic` | event-only | IsUsedUp => GaveRelic。レリックの used_up に出ている（McpMod.StateBuilder.cs:1722） | manual |
| `Wuppy[relic].DynamicVars.CurrentHp` | event-only | McpMod.RelicCombatState.cs:300（DynamicVars を丸ごと出す） | mod-scan |
| `Wuppy[relic].DynamicVars.MaxHp` | event-only | McpMod.RelicCombatState.cs:300（DynamicVars を丸ごと出す） | mod-scan |
| `Wuppy[relic]._currentHp` | event-only | setter が DynamicVars（CurrentHp・MaxHp）に写す。レリックの vars に出ている（McpMod.RelicCombatState.cs:271） | manual |
| `Wuppy[relic]._maxHp` | event-only | setter が DynamicVars（CurrentHp・MaxHp）に写す。レリックの vars に出ている（McpMod.RelicCombatState.cs:271） | manual |

## static/derived（出す必要が無い）（130 件）

| クラス.メンバー | 型 | 範囲 | 何から決まるか |
|---|---|---|---|
| `AfflictionModel._card` | CardModel? | base | 他のモデルへの参照（所属）。state では入れ子・id で表す |
| `AbstractModel.CategorySortingId` | int | base | ModelDb の並び順（InitId）。ゲームの状態ではない |
| `AbstractModel.EntrySortingId` | int | base | ModelDb の並び順（InitId）。ゲームの状態ではない |
| `AbstractModel.IsMutable` | bool | base | インスタンスが可変（正規インスタンスでない）かの印。MOD の内部の検査に使うだけで、ゲームの状態ではない |
| `CardModel.HasBeenRemovedFromState` | bool | base | state から外れたモデルの印（RemoveFromState）。外れたモデルは state の一覧に出ない |
| `CardModel.IsRemovable` | bool | base | 恒久札のコピーで Eternal を検査し、map.event_context.deck の removable_count と Basic・タグ別の件数を算出する。 |
| `CardModel.IsTransformable` | bool | base | Deck に所属する札では IsRemovable と同じ。所属確認後に map.event_context.deck.transformable_count に反映する。 |
| `CardModel.Pile` | CardPile? | base | 札の所属参照。map.event_context.deck の対象と本人の恒久 Deck の参照を照合する。 |
| `CardModel.ShouldShowInCardLibrary` | bool | base | コンストラクタで決まる定数（図鑑の表示） |
| `CardModel._isUpgrading` | bool | base | UpgradeInternal の実行中だけ true の一時値。state を読む安定点では false |
| `CardModel._owner` | Player? | base | 他のモデルへの参照（所属）。state では入れ子・id で表す |
| `CardModel._pool` | CardPoolModel? | base | カードの定義から決まる（プール・CanonicalTags・星のコストの初期化の印） |
| `CardModel._starCostSet` | bool | base | カードの定義から決まる（プール・CanonicalTags・星のコストの初期化の印） |
| `CardModel._tags` | HashSet<CardTag>? | base | CardModel.Tags は CanonicalTags から作るキャッシュ。戦闘のカード詳細、タリスマン・湿布の deck_targets.rows と、対象の通常イベント・鍛冶・通常店の player.deck[].tags に enum 名を出す。map.event_context の Strike と Defend の件数と Spiral の対象有無にも使う（Amalgamator.IsValid、Spiral.CanEnchant）。戦闘外の専用 reader はコピーの上で Tags を読む。 |
| `Dowsing._roomsEntered` | int | event-only | setter が DynamicVars["Rooms"] = max(1, 4 - RoomsEntered) に写す。4 で変化するので 0〜3 の範囲で dynamic_vars.Rooms から一意に決まる |
| `GeneticAlgorithm._currentBlock` | int | other-character | CanonicalVars の初期値に使う写し（Update* で更新）。今の値は DynamicVars.Block として dynamic_vars に出る |
| `Guilty._combatsSeen` | int | curse | setter が DynamicVars["Combats"] = 5 - CombatsSeen に写す。dynamic_vars.Combats から決まる |
| `MadScience._mockedChaosCard` | CardModel? | event-only | テスト用の上書き（SetupForTests・Mock*・Set*Test* からだけ書く）。通常のランでは既定値のまま |
| `ShowOff._currentAim` | int | other-character | CanonicalVars の初期値に使う写し（Update* で更新）。今の値は DynamicVars（AimPower） として dynamic_vars に出る |
| `Splash._mockGeneratedCard` | CardModel? | colorless | テスト用の上書き（SetupForTests・Mock*・Set*Test* からだけ書く）。通常のランでは既定値のまま |
| `TheScythe._currentDamage` | int | other-character | CanonicalVars の初期値に使う写し（Update* で更新）。今の値は DynamicVars.Damage として dynamic_vars に出る |
| `EnchantmentModel.Props` | SavedProperties? | base | 保存用の SavedProperties の一時置き場（ToSerializable/FromSerializable）。mod-scan の検出（.Props）は戦闘履歴の別の型の誤検出 |
| `EnchantmentModel._card` | CardModel? | base | 他のモデルへの参照（所属）。state では入れ子・id で表す |
| `Slither._testEnergyCostOverride` | int | enchantment | テスト用の上書き（SetupForTests・Mock*・Set*Test* からだけ書く）。通常のランでは既定値のまま |
| `CardEnergyCost._card` | CardModel | entity | 他のモデルへの参照（所属） |
| `CombatRoom.CombatState` | CombatState | entity | 戦闘の専用 reader が CombatManager の進行中の戦闘実体と参照照合する。 |
| `CombatRoom.Encounter` | EncounterModel | entity | 現在室の CombatState が持つ遭遇。RoomType と ShouldGiveRewards の出典。 |
| `CombatState.RunState` | IRunState | entity | 他のモデルへの参照（所属）。state では入れ子・id で表す |
| `CombatState._allCards` | List<CardModel> | entity | 戦闘中の全カード（AddCard・RemoveCard）。各山と手札の和で、山は出ている |
| `CombatState._nextCreatureId` | uint | entity | 次に振る combat_id の番号（AttachCreature）。採番の内部 |
| `Creature.CombatState` | ICombatState? | entity | 他のモデルへの参照（所属）。state では入れ子・id で表す。読む側の getter のうち IsHittable と CanReceivePowers は、この参照の有無と Hook.ShouldAllowHitting（戦闘の hook listener の答え）から決まる計算値で、項目ではないのでこの表に行が無い。どちらも出来事の棚卸し（docs/event-inventory.md）の computed:Hook.ShouldAllowHitting で exposed（enemies[].hittable・enemies[].can_receive_powers）。CanReceivePowers は PowerCmd.Apply が付与の前に見る条件で、IsDead を見ないので戦闘に残る死亡個体では hittable と食い違う。この参照が static/derived でも、listener の答えは公開の項目から作れないので getter の値を出す（schema 1.11.0、sts2#1175） |
| `Creature.Monster` | MonsterModel? | entity | 他のモデルへの参照（所属）。state では入れ子・id で表す |
| `Creature.MonsterMaxHpBeforeModification` | int? | entity | 修飾前の最大 HP（SetUniqueMonsterHpValue）。修飾後の最大 HP は出ている |
| `Creature.Player` | Player? | entity | 他のモデルへの参照（所属）。state では入れ子・id で表す |
| `Creature._petOwner` | Player? | entity | PlayerCombatState.AddPetInternal が設定する所有者。オスティ以外のペットの行を所有者の pets に出す前の照合に使う（McpMod.PetsState.cs） |
| `CrystalSphereMinigame._completionSource` | TaskCompletionSource | entity | 占い完了通知の同期用。報酬・退出の準備は実際の画面とボタンで判定する。 |
| `CrystalSphereMinigame._owner` | Player | entity | Owner から本人と照合する。本人の ID は player.player_id に出ている。 |
| `CrystalSphereMinigame._revealed` | List<CrystalSphereItem> | entity | OnItemRevealed が蓄える完成品。公開セルの霧と公開矩形で完成を判定でき、報酬は表示後に報酬 UI から読む。 |
| `DollRoom._dolls` | DollChoice[] | entity | 固定の3種。初期行では抽選母集団、TAKE の後段では表示中の Title.LocTable・LocEntryKey を照合する辞書にだけ使う。後段の候補数・順序は現在のボタンから読む。 |
| `DollRoom.DollChoice.relic` | RelicModel | entity | OptionFromChoice に渡る正規レリック。表示中のタイトルキーとホバーの参照が一致する行の relic_offer.gain に使う。 |
| `EventModel.Owner` | Player? | entity | BeginEvent が結び付けるプレイヤー。通常イベントの候補と対象一覧、アーキテクトの input_ready で本人との参照照合に使う。 |
| `EventModel._canonicalInstance` | EventModel | entity | ToMutable が保存する作成元。CanonicalInstance を部屋の CanonicalEvent と照合する。 |
| `EventModel._currentOptions` | List<EventOption>? | entity | SetEventState が用意する現在の選択肢。CurrentOptions の遅延初期化を避け、通常イベントのプレビュー、アーキテクトの input_ready、水晶玉の初期二択の standard_solo、ダーヴの空っぽの檻とヴァクーの瓶詰めの霧の deck_targets で表示中のボタンと現在のページの参照を照合する。 |
| `EventModel._dynamicVars` | DynamicVarSet? | entity | DeepCloneFields が所有イベント用に複製した変数集合。選択肢の照合後、PushVigorousAmount と Cards の IntValue を付与量と要求枚数に使う。FieldOfManSizedHoles.Resist と Symbiote.KillWithFire は Cards.IntValue を deck_effect_targets の要求枚数に使う。 |
| `EventModel._isFinished` | bool | entity | IsFinished が立つと NEventRoom.SetOptions が続行ボタンを作る。付与先の読み取りは初期ページに限り、deck_effect_targets は照合済みの後続ページも扱う。 |
| `EventRoom.CanonicalEvent` | EventModel | entity | 部屋が保持する正規モデルの参照。event_id の出典で、通常イベントの付与先・デッキ効果候補と開いた対象一覧でローカル個体の作成元を照合する。 |
| `NCardHolder._isClickable` | bool | entity | NCardHolder._GuiInput と OnMouseReleased が参照する操作可否。取得時の choose では holder の可視性とともに受付状態に反映する。 |
| `NChooseACardSelectionScreen._cards` | IReadOnlyList<CardModel> | entity | ShowScreen が保持する提示列。_Ready が作った holder の実カードを保留中の FromChooseACardScreen の札と参照照合する。列自体は出さない。 |
| `NChooseACardSelectionScreen._openedTicks` | ulong | entity | AfterOverlayOpened が設定し SelectHolder が使うゲーム時計の起点。350 ms の境界は受付状態にだけ反映する。 |
| `NChooseACardSelectionScreen._skipButton` | NChoiceSelectionSkipButton | entity | _Ready が OnSkipButtonReleased を接続する実ボタン。従来の can_skip と同じノードか、可視か、有効かを guard が確かめる。 |
| `NCrystalSphereScreen._entity` | CrystalSphereMinigame | entity | ShowScreen が結び付けるミニゲーム。型確認して公開値だけ読む。 |
| `NEventLayout._optionsContainer` | VBoxContainer | entity | AddOptions と ClearOptions が入れ替える候補ボタンの親。OptionButtons で現レイアウトに属するボタンを照合する。 |
| `NEventOptionButton.Event` | EventModel | entity | Create が保持するローカルイベント。今回の部屋の個体と参照照合する。 |
| `NEventOptionButton.Index` | int | entity | Create で渡した選択位置。OnRelease が OptionButtonClicked に渡す位置と、アーキテクトの公開 index を照合する。 |
| `NEventOptionButton.Option` | EventOption | entity | Create が結び付ける選択肢の参照。公開行の出典で、現在の選択肢と同じ位置の個体かを照合する。 |
| `NEventRoom._eventContainer` | NSceneContainer | entity | Layout が現在のイベント画面を取得する参照。アーキテクトと DARV の候補ボタンの所属を照合する。 |
| `NHotkeyManager._blockingScreens` | List<Node> | entity | ActiveBlock と同じ順で表示中のブロックを探す。公開 getter のリスト整理を避け、room_input とパンドラの箱の入力可否を読む。 |
| `NMapScreen._map` | ActMap | entity | SetMap が画面に設定した幕地図。数値描画時に RunState.Map と参照照合する。 |
| `NMapScreen._runState` | RunState | entity | Initialize が画面に設定したラン。数値描画時に現在のランと参照照合する。 |
| `NOverlayStack._overlays` | List<IOverlayScreen> | entity | Push/Remove/Peek と同じ順で直下の実インスタンスを照合する。スタック自体は出さない。 |
| `NRestSiteRoom._room` | RestSiteRoom | entity | Create が保持する部屋モデルを run の現在室と参照照合して room_input.room_id を公開する。 |
| `NRewardsScreen._runState` | IRunState | entity | ShowScreen が設定する対象ラン。現在の取得対象と同一かを確かめ、画面の退出判定の出典として参照する。 |
| `NTreasureRoom._room` | TreasureRoom | entity | Create が対応する部屋を保持する。現在の部屋との参照照合だけに使う。 |
| `NTreasureRoomRelicCollection._openedTicks` | ulong | entity | PickRelic の時間ガードを照合する値。時刻は公開せず操作可否に反映する。 |
| `Player.BaseOrbSlotCount` | int | entity | オーブの枠の初期値（キャラクターの定義）。ディフェクト専用 |
| `Player.ExtraFields` | ExtraPlayerFields | entity | 他のモデルへの参照（所属） |
| `Player.IsActiveForHooks` | bool | entity | フックの対象かの印（ActivateHooks・DeactivateHooks。マルチプレイの切断など）。本人のポーション報酬の標準投影と map.event_context の公開条件に使う。 |
| `Player.PlayerCombatState` | PlayerCombatState? | entity | 他のモデルへの参照（所属）。state では入れ子・id で表す |
| `Player._runState` | IRunState | entity | 他のモデルへの参照（所属）。state では入れ子・id で表す。map.event_context の本人とランの照合に使う。 |
| `PlayerCombatState._player` | Player | entity | 他のモデルへの参照（所属） |
| `RunManager.NetService` | INetGameService | entity | セッションの参照。ボス報酬・アーキテクトの入力可否・地図のポーション報酬の投影・水晶玉の初期二択と球の standard_solo は Singleplayer を条件にする。 |
| `RunManager.debugAfterCombatRewardsOverride` | Action? | entity | NRewardsScreen.OnProceedButtonPressed が終端で優先するデバッグ処理。存在だけを調べて unknown にする。 |
| `RunState.Act` | ActModel | entity | Acts[CurrentActIndex] の Id.Entry を map.event_context.region_id に出す。 |
| `RunState.CurrentRoom` | AbstractRoom? | entity | 部屋スタックの末尾。ポーション報酬の専用 reader の対象室を進行中の戦闘と参照照合する。 |
| `RunState.IsCustomGame` | bool | entity | カスタムランの識別。標準ソロ向けのボス報酬とアーキテクトの公開範囲、水晶玉の初期二択と球の standard_solo に使う。 |
| `RunState.Map` | ActMap | entity | 現在の幕の地図。ボス報酬では BossMapPoint と SecondBossMapPoint を CurrentMapPoint と参照照合する。ポーション報酬の入力 ID には公開済みの地図の構造と種別だけを使う。 |
| `RunState.UnlockState` | UnlockState | entity | ランの解放状態。Event1Epoch、Event2Epoch、Event3Epoch の解放の真偽だけを map.event_context.epochs に出す。 |
| `RunState._currentRooms` | List<AbstractRoom> | entity | CurrentRoom は部屋スタックの末尾。報酬の部屋種別とイベントの現在の部屋の照合に使う。 |
| `RunState._visitedEventIds` | HashSet<ModelId> | entity | VisitedEventIds の裏付け。部屋の履歴とは別にラン全体で保持される。公開は map.event_context.visited_event_ids の ID 集合のみ。 |
| `SlipperyBridge._numberOfHoldOns` | int | entity | SlipperyBridge.HoldOn が進めるしがみついた回数。CurrentHpLoss（3 + 回数）として HOLD_ON 行の説明の HpLoss と ThatDoesDamage の値、ページの本文キー（HOLD_ON_0〜6・LOOP）に表れる。回数は表示中の HpLoss − 3 で決まる |
| `TreasureRoomRelicSynchronizer._rounds` | int | entity | BeginRelicPicking がモードから決める回数。公開する現在の回が有効範囲にあるか調べる。 |
| `UnlockState.CharacterCardPools` | IEnumerable<CardPoolModel> | entity | ColorfulPhilosophers.IsAllowed が読む本人の解放済みキャラクター札プール。FoolCardPool を除いた件数を map.event_context.non_fool_pool_count に出す。 |
| `UnlockState.Characters` | IEnumerable<CharacterModel> | entity | CharacterCardPools の取得元。map.event_context への公開は FoolCardPool を除いた件数のみ。 |
| `UnlockState.NumberOfRuns` | int | entity | RewardsSet.TryGenerateTutorialRewards が使う初回判定の入力。EpochUnlockCount と Ironclad の確認を合わせた標準投影条件だけを出す。 |
| `UnlockState._unlockedEpochIds` | HashSet<string> | entity | UnlockState.IsEpochRevealed の参照元。map.event_context.epochs に対象の3 Epoch の真偽を出す。全解放 ID の列は非公開。 |
| `CeremonialBeast._beastCryState` | MoveState | monster | 行動の状態機械の状態オブジェクトへの参照（GenerateMoveStateMachine で作る）。今の状態・遷移は move_state に出る |
| `Chomper._screamFirst` | bool | monster | 行動の状態機械の初期状態を選ぶだけ（GenerateMoveStateMachine）。選ばれた初期状態は move_state.initial_state_id に出る |
| `CorpseSlug._starterMoveIdx` | int | monster | 行動の状態機械の初期状態を選ぶだけ（GenerateMoveStateMachine）。選ばれた初期状態は move_state.initial_state_id に出る |
| `DecimillipedeSegment._deadState` | MoveState | monster | 行動の状態機械の状態オブジェクトへの参照（GenerateMoveStateMachine で作る）。今の状態・遷移は move_state に出る |
| `DecimillipedeSegment._starterMoveIdx` | int | monster | 行動の状態機械の初期状態を選ぶだけ（GenerateMoveStateMachine）。選ばれた初期状態は move_state.initial_state_id に出る |
| `Inklet._middleInklet` | bool | monster | 行動の状態機械の初期状態を選ぶだけ（GenerateMoveStateMachine）。選ばれた初期状態は move_state.initial_state_id に出る |
| `KinFollower._index` | int | monster | 行動の状態機械の初期状態を選ぶだけ（GenerateMoveStateMachine）。選ばれた初期状態は move_state.initial_state_id に出る |
| `MonsterModel._creature` | Creature? | base | 他のモデルへの参照（所属） |
| `PunchConstruct._startingHpReduction` | int | monster | AfterAddedToRoom で HP を減らすだけ（イベントの戦闘 PunchOffEventEncounter が設定）。減らした後の HP は出ている |
| `PunchConstruct._startsWithFastPunch` | bool | monster | 行動の状態機械の初期状態を選ぶだけ（GenerateMoveStateMachine）。選ばれた初期状態は move_state.initial_state_id に出る |
| `Queen._burnBrightForMeState` | MoveState | monster | 行動の状態機械の状態オブジェクトへの参照（GenerateMoveStateMachine で作る）。今の状態・遷移は move_state に出る |
| `Queen._enragedState` | MoveState | monster | 行動の状態機械の状態オブジェクトへの参照（GenerateMoveStateMachine で作る）。今の状態・遷移は move_state に出る |
| `ScrollOfBiting._starterMoveIdx` | int | monster | 行動の状態機械の初期状態を選ぶだけ（GenerateMoveStateMachine）。選ばれた初期状態は move_state.initial_state_id に出る |
| `TerrorEel._terrorState` | MoveState | monster | 行動の状態機械の状態オブジェクトへの参照（GenerateMoveStateMachine で作る）。今の状態・遷移は move_state に出る |
| `TestSubject._deadState` | MoveState | monster | 行動の状態機械の状態オブジェクトへの参照（GenerateMoveStateMachine で作る）。今の状態・遷移は move_state に出る |
| `ToughEgg._afterHatchedState` | MonsterState? | monster | 行動の状態機械の状態オブジェクトへの参照（GenerateMoveStateMachine で作る）。今の状態・遷移は move_state に出る |
| `ToughEgg._isHatched` | bool | monster | AfterAddedToRoom で孵化済みなら HatchPower を付けずに孵化後の状態へ飛ばす（部屋に入る時だけ）。孵化したかは HatchPower の有無と move_state で分かる |
| `TwoTailedRat._starterMoveIndex` | int | monster | 行動の状態機械の初期状態を選ぶだけ（GenerateMoveStateMachine）。選ばれた初期状態は move_state.initial_state_id に出る |
| `WaterfallGiant._aboutToBlowState` | MoveState | monster | 行動の状態機械の状態オブジェクトへの参照（GenerateMoveStateMachine で作る）。今の状態・遷移は move_state に出る |
| `Wriggler._startStunned` | bool | monster | 行動の状態機械の初期状態を選ぶだけ（GenerateMoveStateMachine）。選ばれた初期状態は move_state.initial_state_id に出る |
| `OrbModel.HasBeenRemovedFromState` | bool | base | state から外れたモデルの印（RemoveFromState）。外れたモデルは state の一覧に出ない |
| `PotionModel.HasBeenRemovedFromState` | bool | base | state から外れたモデルの印（RemoveFromState）。外れたモデルは state の一覧に出ない |
| `PotionModel._dynamicVars` | DynamicVarSet? | base | ポーションの DynamicVars を実行時に書き換える箇所が無く（dynamic_var_mutation 0 件）、定義の値のまま。mod-scan の検出（.DynamicVars）はカードの誤検出 |
| `PotionModel._owner` | Player? | base | 他のモデルへの参照（所属）。state では入れ子・id で表す |
| `SneckoOil._testEnergyCostOverride` | int | shared | テスト用の上書き（SetupForTests・Mock*・Set*Test* からだけ書く）。通常のランでは既定値のまま |
| `ConfusedPower._testEnergyCostOverride` | int | ancient | テスト用の上書き（SetupForTests・Mock*・Set*Test* からだけ書く）。通常のランでは既定値のまま |
| `PowerModel._owner` | Creature? | base | 他のモデルへの参照（所属）。state では入れ子・id で表す |
| `ShowOffPower._showOffInstance` | ShowOff? | other-character | 元のカード ShowOff への参照（AfterDeath で使う） |
| `SoulboundPower._isAddingSoul` | bool | other-character | AfterCardGeneratedForCombat の再入を防ぐ一時値。安定点では false |
| `ArchaicTooth._serializableAncientCard` | SerializableCard? | ancient | エンシェントが提示するとき（SetupForPlayer）に決め、取得時（AfterObtained）にだけ効く。取得後は表示（ホバー・タイトル）にしか使わない |
| `ArchaicTooth._serializableStarterCard` | SerializableCard? | ancient | エンシェントが提示するとき（SetupForPlayer）に決め、取得時（AfterObtained）にだけ効く。取得後は表示（ホバー・タイトル）にしか使わない |
| `DustyTome._ancientCard` | ModelId? | ancient | エンシェントが提示するとき（SetupForPlayer）に決め、取得時（AfterObtained）にだけ効く。取得後は表示（ホバー・タイトル）にしか使わない |
| `FakeSneckoEye._testEnergyCostOverride` | int | event-only | テスト用の上書き（SetupForTests・Mock*・Set*Test* からだけ書く）。通常のランでは既定値のまま |
| `LordsParasol.LastPurchaseEverythingTask` | Task? | ancient | 非同期処理の参照（AfterRoomEntered）。ゲームの状態ではない |
| `RelicModel.AddsPet` | bool | base | Player.HasEventPet が本人の所持レリックから読む。恒久 Deck の ByrdonisEgg と合わせて map.event_context.has_event_pet に反映する。 |
| `RelicModel.HasBeenRemovedFromState` | bool | base | state から外れたモデルの印（RemoveFromState）。外れたモデルは state の一覧に出ない |
| `RelicModel.IsTradable` | bool | base | RelicTrader.GetValidRelics と RanwidTheElder.GetValidRelics の条件。map.event_context.tradable_count に本人の交換可能なレリック数を出す。 |
| `RelicModel.StackCount` | int | base | IncrementStackCount の呼び出しが v0.114.0 のどこにも無く、常に 1 |
| `RelicModel._owner` | Player? | base | 他のモデルへの参照（所属）。state では入れ子・id で表す |
| `SeaGlass._characterId` | ModelId? | ancient | エンシェントが提示するとき（SetupForPlayer）に決め、取得時（AfterObtained）にだけ効く。取得後は表示（ホバー・タイトル）にしか使わない |
| `SneckoEye._testEnergyCostOverride` | int | ancient | テスト用の上書き（SetupForTests・Mock*・Set*Test* からだけ書く）。通常のランでは既定値のまま |
| `TouchOfOrobas._starterRelic` | ModelId? | ancient | エンシェントが提示するとき（SetupForPlayer）に決め、取得時（AfterObtained）にだけ効く。取得後は表示（ホバー・タイトル）にしか使わない |
| `TouchOfOrobas._upgradedRelic` | ModelId? | ancient | エンシェントが提示するとき（SetupForPlayer）に決め、取得時（AfterObtained）にだけ効く。取得後は表示（ホバー・タイトル）にしか使わない |
| `Wuppy[relic]._combatWuppy` | Creature? | event-only | Relics.Wuppy.SummonPet が設定する参照。通常の所持では CombatWuppy と PlayerCombatState.Pets のワッピーを照合し、同じ個体を pets に出す。参照自体は公開しない（McpMod.PetsState.cs、sts2#841） |
| `Wuppy[relic]._currentHpSet` | bool | event-only | CurrentHp の初期化済みの印（AfterObtained） |

