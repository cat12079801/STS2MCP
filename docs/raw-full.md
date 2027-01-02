# Full API Reference

HTTP API served by the STS2_MCP mod on `localhost:15526`. No authentication. Local use only.

**Endpoints:**
- `GET  /` — health check: `{ "message", "status", "version", "commit", "schema", "schema_version", "scenario_capabilities" }`
- `GET  /api/v1/singleplayer` — read current game state
- `POST /api/v1/singleplayer` — perform a game action
- `GET  /api/v1/multiplayer` — read multiplayer game state
- `POST /api/v1/multiplayer` — perform a multiplayer action
- `GET  /api/v1/overlay` — read the auto-combat overlay being displayed
- `POST /api/v1/overlay` — update or clear the auto-combat overlay
- `GET  /api/v1/profile` — read current profile progress
- `GET  /api/v1/compendium` — read Compendium-shaped profile progress
- `GET  /api/v1/wiki` — fuzzy-search discovered card/relic wiki entries
- `GET  /api/v1/profiles` — list profile slots
- `POST /api/v1/profiles` — switch or delete profile slots

Calling the singleplayer endpoint during a multiplayer run, or the multiplayer endpoint during a singleplayer run, returns HTTP 409.

## HTTP 要求の制限

HttpListener を通過した全ルート（ヘルスチェック・未知のパスを含む）で、本文の読み取り・ゲーム状態の参照・
メインスレッドへの配送より前に次を順番に検査する。

| 条件 | HTTP | エラー |
|---|---|---|
| `Origin` ヘッダーが存在する | 403 | `Requests with an Origin header are not allowed` |
| `Sec-Fetch-Site` / `Sec-Fetch-Mode` / `Sec-Fetch-Dest` のいずれか、または `Referer` が存在する | 403 | `Requests with Fetch Metadata or Referer headers are not allowed` |
| `Host` が `127.0.0.1:<port>` / `localhost:<port>` 以外 | 403 | `Host must be 127.0.0.1 or localhost with the configured port` |
| OPTIONS | 405 | `Method not allowed` |
| POST の Content-Type が `application/json` 以外 | 415 | `POST requests require Content-Type: application/json` |

`<port>` はサーバーの設定ポート（`STS2_MCP.conf` の `port`、既定 15526）。
Host の名前の大文字小文字は区別しないが、ポート省略・別ポート・別名・IPv6 は許可しない。
macOS（マネージド実装）で確認: `example.invalid:<port>`・`localhost.:<port>`・
`127.0.0.1.:<port>` は HttpListener が先に 404、`[::1]:<port>` や HTTP/1.1 の Host 未指定は
400 を返す。これらは HTML 応答で、MOD の JSON エラー形式ではない。
リスナーを通過するポート省略・別ポート・`127.1:<port>` などは MOD が 403 で拒否する。
Content-Type は大文字小文字を区別せず、`; charset=utf-8` などのパラメーターを許可する。
`application/jsonp` などの類似型、未指定、`text/plain`、フォーム形式は拒否する。
GET には Content-Type を要求しない。

MOD による拒否時は既存の JSON エラー形式（`status: "error"` と `error`）を返し、
`?pretty=1` に対応する。例:

```json
{"status":"error","error":"Requests with an Origin header are not allowed"}
```

`Access-Control-Allow-*` は成功・失敗とも一切返さない。Origin は値を問わず拒否するため、
`Origin: null`（`file://`）、空値、localhost の Origin も 403。
Fetch Metadata と Referer も値を問わず、空値や same-origin の要求でも拒否する。
これにより Origin のない `<img>` や no-cors fetch の GET も、これらのヘッダーがあれば
状態構築より前に 403 となる。OPTIONS を含む複数の
違反がある場合は先に該当する規則が優先される。ブラウザからの直接利用と CORS preflight は
サポートしない。Origin の許可リスト設定は設けない。既存の urllib・curl・Python MCP サーバーの
httpx はこれらのブラウザ用ヘッダーを送らず、POST に JSON の Content-Type を付けるため、そのまま利用できる。
これはブラウザ由来の要求と DNS rebinding への対策であり、ローカルクライアントの認証ではない。

---

## 自動戦闘オーバーレイ

単独・協力プレイ共通の `POST /api/v1/overlay` は表示用のデータを受け取る。ゲームの操作や状態変更は行わず、
アクションの解決待ちも行わない。本文は UTF-8 の JSON オブジェクトで、上限は 65,536 バイト。

```json
{
  "phase": "executing",
  "phase_id": "turn-5-execution",
  "elapsed_s": 12.3,
  "steps": ["脳天割り+ → <敵の名前>", "防御", "ターン終了"],
  "current_step": 1,
  "stale_after_s": 5
}
```

| 項目 | 型と制限 |
|---|---|
| `phase` | 必須の文字列。`searching`、`executing`、`waiting`、`clear` のいずれか。 |
| `phase_id` | `clear` 以外で必須。64 UTF-16 コード単位までの文字列。同じ状態の間は同じ値を送り、数え直すときは新しい値を送る。 |
| `elapsed_s` | 0〜86,400 の数値。省略時は 0。 |
| `budget_s` | 1〜86,400 の整数。探索中の見出しに出す。省略時は見出しの上限表示を省く。 |
| `title` | 160 UTF-16 コード単位までの文字列。判断待ちの理由を表示する。省略時は「端末で入力」。 |
| `steps` | 文字列の配列。1 件につき 160 UTF-16 コード単位まで。省略時は空配列。`executing` では 1 件以上が必要。各要素を検査し、画面には最大 4 件と省略件数を出す。 |
| `current_step` | 元の `steps` 内の位置を表す 0 始まりの整数。`executing` で省略した場合は 0。 |
| `stale_after_s` | 0 より大きく 86,400 以下の数値。省略時は 5 秒。 |

文字列は空や空白だけの値、制御文字と改行を含む値を拒否する。明示的な `null`、未知・重複キー、型や範囲が不正な本文は
HTTP 400 と既存の JSON エラー形式を返し、表示内容と受信時刻を保持する。`{"phase":"clear"}` で表示と計時を消せる。
`clear` に他の既知の項目を含めた場合も同じ型・範囲を検査する。

成功時は HTTP 200 と `{"status":"ok"}` を返す。受理した内容を主スレッドの次のフレームで反映する。
戦闘の外で受け取った内容は破棄し、戦闘が終わるとその戦闘の内容を破棄する。パネルの表示対象は進行中の
`monster`・`elite`・`boss` の戦闘画面。マップ、メニュー、カード選択、確認ポップアップなどの画面を開いている間は非表示になる。

表示秒数は、受信した `elapsed_s` に受信後の経過時間を足して小数点以下を切り捨てる。
同じ `phase_id` で受信した値が現在の計時より小さい場合は現在の計時を引き継ぎ、ID が変わると新しい値から数える。
最後の正常受信から `stale_after_s` に達すると「応答なし」に切り替わり、その期限を起点に 0 秒から数える。
計時には単調時計を使い、送り手の更新がなくても表示は毎秒進む。

右上の版・シード・MODDED の表示の実際の矩形の下にパネルを配置し、表示中のラベルがなければ右上の固定位置を使う。
横幅は画面幅に比例し、1080p 相当で約 280 px。横に重なる敵のインテントの固定範囲を避け、縮尺は 0.85 を下限とする。
文字は平文で描画し、マウスやキーの入力はゲームに渡る。
一般設定の `Auto-Combat Overlay` は既定オンで、切り替えを保存する。

| 状態 | 枠と見出し | 内容 |
|---|---|---|
| `searching` | 青、`探索中 47 秒 / 90` | 「暫定の推奨」と手順。 |
| `executing` | 緑、`実行中 2/3（12 秒）` | 完了した手順を薄くし、現在の手順に ▶ を付ける。手順番号は 1 始まり。 |
| `waiting` | 黄、`判断待ち 25 秒` | 判断の理由と推奨手。判断は端末で入力する。 |
| `stale` | 灰、`応答なし 8 秒` | 最後に表示対象だった手順を薄く出す。 |

手順が 4 件を超える場合は先頭 4 件を表示する。実行中の手がそこに収まらなければ、その手までの連続する 4 件を表示する。
枠の外にある件数を末尾の `…ほか N 手` で示す。画面の縦の空きが狭いときは実行中の手を残して表示行を減らし、
省いた数を足す。見出しと省略行の高さも確保できないときはインテントに重ねて表示する。長い行は画面で省略記号を付ける。

`GET /api/v1/overlay` は直近のフレームで確定した表示を JSON で返す。非表示時は
`{"status":"ok","visible":false,"overlay":null}`。表示時は `visible: true` と次の `overlay` オブジェクトを返す。

```json
{
  "phase": "executing",
  "phase_id": "turn-5-execution",
  "elapsed_s": 12,
  "heading": "実行中 2/3（12 秒）",
  "current_step": 1,
  "step_count": 3,
  "steps": [
    {"text": "脳天割り+ → <敵の名前>", "style": "completed"},
    {"text": "防御", "style": "current"},
    {"text": "ターン終了", "style": "pending"}
  ]
}
```

`steps` は最大 4 件で、画面上の縦の空きに応じて行を省く前の手順を返す。`text` は画面幅による省略前の文字列。 `style` は `completed`（済み）、
`current`（▶）、`pending`（通常）、`dimmed`（応答なし）のいずれか。 `step_count` は省略分を含む合計。
該当する場合は副見出しの `title`、探索中の `budget_s`、API の 4 件の上限を超えた件数を示す `omitted_steps` も返す。
`current_step` は実行中に返し、`stale` の `elapsed_s` は応答なしに切り替わってからの表示秒数を返す。

## GET — Read Game State

### Query Parameters

| Parameter | Values                                        | Default | Description                                                     |
|-----------|-----------------------------------------------|---------|-----------------------------------------------------------------|
| `format`  | `json`, `markdown`                            | `json`  | Response format                                                 |
| `pretty`  | `1`, `true`, `yes` (or present with no value) | off     | Indent the JSON. Off by default — compact output is ~32% smaller |
| `passive` | `1`, `true`, `yes`                            | off     | Read without UI side effects (no auto-opened merchant inventory, no fake-merchant / chest press; `shop.sellable_potions` is answered without closing the inventory — schema 11) |
| `scenario_setup_guard` | `1`, `true`, `yes`               | off     | With `passive` only: add [`scenario_setup_guard`](#戦闘外の準備の判定scenario_setup_guardschema-10) (verification runs) |
| `scenario_card_ids` | `1` | off | 単独プレイの passive GET で [シナリオ用のパイルの品目 ID](#シナリオ用のパイルの品目-id) を返す |
| `combat_log_since` | a `seq` (non-negative integer)               | —       | `battle.combat_log` carries every kept row from that `seq` on instead of the default window: the last `default_window` rows, or the whole current player turn when it is longer ([戦闘の出来事の通し列](#戦闘の出来事の通し列battlecombat_logschema-1100), schema 1.10.0) |

JSON responses are compact by default; `pretty` opts into indentation for that one request. It works on
every JSON-returning endpoint, on POST as well as GET (e.g. `POST /api/v1/singleplayer?pretty=1`), and on
error responses. It has no effect on `format=markdown`.

### Common Top-Level Fields

Every state response (anything with a `state_type`: `menu`, the multiplayer `error` state, and the `state` a
`wait: true` POST returns included) carries the build stamp below; `GET /` carries `version` / `commit` / `schema` /
`schema_version` / `scenario_capabilities`. Other responses do not: the 500 of a failed state read, the 503
`retry: true`, POST action results and errors, and the profile / compendium / wiki / overlay endpoints.

```jsonc
{
  "state_type": "...",      // Screen identifier (see sections below)
  "mod_version": "0.4.0",   // Mod version
  "mod_commit": "2de67cd",  // Git commit built from ("<sha>-dirty" from an edited tree); null if unknown
  "game_version": "v0.115.0", // release_info.json version; null if unavailable
  "game_commit": "5b7e59a8",  // release_info.json commit; null if unavailable
  "schema": "3.29.0",      // Contract version (semver) — see below
  "schema_version": 12,     // Deprecated integer, frozen at 12 — see below
  "scenario_capabilities": { "setup_guard": 1, "selection_uid": 1, "potion_availability": 1 }
}
```

`scenario_capabilities` names the verification contracts this build implements, as contract versions
(`0` = not implemented): `setup_guard` = the passive [`scenario_setup_guard`](#戦闘外の準備の判定scenario_setup_guardschema-10)
and the guarded `dev_console`; `selection_uid` = `hand_select` rows / `selected_cards` by uid at the holder index
and `expected_uid` on `combat_select_card` / `select_card`; `potion_availability` = the potion can-use-now contract
([`player.potions[]`](#ポーションをいま使えるかplayerpotionsschema-11) and `use_potion`'s `expected_potion_id`, `cat12079801/sts2#1012`). It is a build constant on every state (and `GET /`). A client gates
on it, not on the schema number: an older build ignores unknown request parameters, so a guard or `expected_uid`
sent to one would run unchecked.
The verification build adds `relic_select_setup: 1` for [the A/B relic selection capture](dev-console.md#レリック選択の採取ケース).
`-p:AncientDialogueVerification=true` adds `ancient_dialogue_setup: 1` for [the Ancient dialogue capture](dev-console.md#エンシェントの複数行会話の採取準備).

`schema` is the contract version as semantic versioning (`MAJOR.MINOR.PATCH`, currently `"3.29.0"`). This section is
the canonical statement of the rules; the other documents point here.

- **MAJOR** — a backward-incompatible change: an existing field's meaning, type or shape changes; a field, action, enum
  value or `state_type` is removed or renamed; or the structure changes (a field moves, an object becomes a list, a
  per-screen object is split or merged). A client requires only the MAJOR it was written against.
- **MINOR** — a backward-compatible addition: new fields, actions, optional parameters or `state_type`s, and new values
  of an existing enum-like field (`state_type`, `resolving_reasons`, `upgrade_preview.status`, `can_use_now_reason`,
  `unavailable_reasons` codes and the like). Clients detect added features by field presence and the existing
  `unavailable_reasons` / `warnings` conventions, not by comparing versions. **A client must treat a value it does not
  know as unobserved** — stop or fall back on the safe side — and never map it to a known value.
- **PATCH** — a fix that does not change the contract: a value that was wrong per the documented meaning becomes right,
  or a docs / formatting fix.

Partial contracts that carry their own version — `generation_pool.filter_version`, `choice_potion_context.version`,
`jack_observation_context.version`, `abundance_observation_context.version`, `discovery_observation_context.version`, each value of
`scenario_capabilities`, and the recorder's `sts2-mod-record/N` — are judged by that version, not by `schema`. A change
to one of them still moves `schema` by the ordinary rules for what changed: adding fields or a new capability is MINOR,
and changing the meaning or shape of an existing field is MAJOR.

`1.0.0` is exactly the contract of `schema_version` 12. The Markdown header shows both:
`mod 0.4.0+<commit> · schema 3.29.0 (schema_version 12)`. Since `1.0.0`:

- **1.1.0** — `battle.enemies[].combat_state` covers GremlinMerc (`has_spoken`) and KinPriest (`speech_used`)
  (`cat12079801/sts2#1065`). See [敵の台詞の印](#敵の台詞の印schema-110).
- **1.2.0** — rows carry `internal_state`, the internal state the state inventory classified as public, read through an
  allowlist generated from `docs/state-inventory-classification.json` (card, power, relic, player and battle rows). See
  [棚卸しから生成した内部状態](#棚卸しから生成した内部状態internal_stateschema-120).
- **1.3.0** — every power row's `internal_state` carries `applier_combat_id` (`PowerModel._applier`) and
  `target_combat_id` (`PowerModel._target`), whatever the power's subclass. The Hex row's own `applier_combat_id` /
  `applier_readable` are a copy of that value. See [棚卸しから生成した内部状態](#棚卸しから生成した内部状態internal_stateschema-120).
- **1.4.0** — every selection state (`state_type` ending in `_select`) shown while a fight is in progress carries
  `battle`, built the same way as the fight's own screen: the grid `card_select` (`NCombatPileCardSelectScreen` of
  Stratagem and the like), `bundle_select` and `relic_select` too, not only `hand_select` and the choose-a-card screen.
  See [戦闘中の選択画面の battle](#戦闘中の選択画面の-battleschema-140).
- **1.5.0** — the public inputs of four colorless cards (`cat12079801/sts2#1084`):
  `player.combat_history.card_plays_finished_this_combat` (Gold Axe), `player.other_character_attack_generation_pool`
  (Splash), `player.transformation_options` (Entropy; only in a fight with Entropy) and `choice_source` on the in-combat
  `hand_select` / `card_select` screens that `CardSelectCmd` opens (who opened the selection, the card play it belongs
  to, the hook the top model runs and the listeners left in it; Stratagem, Entropy, Splash). See
  [スプラッシュの生成候補](#スプラッシュの生成候補playerother_character_attack_generation_poolschema-150filter_version-2),
  [エントロピーの変化の候補](#エントロピーの変化の候補playertransformation_optionsschema-150) and
  [選択を開いた元](#選択を開いた元choice_sourceschema-150).
- **1.6.0** — `player.combat_history.card_resolution_events`: the owner's draw, play (started / finished) and
  generated-card entries of the whole combat, in History order, across the end of a turn, the enemy turn and the next
  turn's start (`cat12079801/sts2#1088`). See [札の解決の通し列](#札の解決の通し列card_resolution_eventsschema-160).
- **1.7.0** — `battle.enemies[].hp_display_is_infinite`: the game's `HpDisplayExtensions.IsInfinite` over
  `Creature.HpDisplay` on every enemy row (HellraiserPower's per-turn cap, HardenedShellPower reaching its cap,
  WaterfallGiant's death continuation; `cat12079801/sts2#1088`). See [HP の無限表示](#hp-の無限表示hp_display_is_infiniteschema-170).
- **1.8.0** — `card_resolution_events` に `CardPileCmd.AutoPlayFromDrawPile`（カスケード・荒廃・騒乱など）の予約を出す。
  呼出しごとの `auto_play_reservation`（呼出し ID・親の呼出し ID・親のモデル・親プレイの開始行の添字）、Play に移した札ごとの
  `auto_play_reserved`（確保の順の添字と uid）、`CardCmd.AutoPlay` に渡した札ごとの `auto_play_dispatch` の行と、play の行の
  `reservation`。単独の POST の応答には、その操作の間に終わった戦闘の最後の列を `ended_combat` で付ける（`cat12079801/sts2#1113`）。
  [自動プレイの予約](#自動プレイの予約card_resolution_events-の予約の行schema-180) と [戦闘を終えた操作の応答](#戦闘を終えた操作の応答ended_combatschema-180)。
- **1.9.0** — `choice_source.await_chain`: 開いている選択を待っている async の呼出しを、いま止まっている Task から内側から外へ
  読んだ鎖（`cat12079801/sts2#1115`）。`models[0]` を走らせている `Hook.AfterPlayerTurnStart` / `AfterShuffle` の段・その段が
  始まったときの列での位置と後ろに残る listener、シャッフルとそれを起こしたドロー（残りの枚数・手番の初めのドローか）または
  自動プレイの予約（`card_resolution_events` の `call_id`）、手番の初め（`SetupPlayerTurn`・`RunAutoPrePlayPhase`）と、
  それぞれの後に続く段（エントロピー・計略）。[選択を待つ処理の鎖](#選択を待つ処理の鎖choice_sourceawait_chainschema-190)。
- **1.10.0** — 出来事の棚卸し（[`docs/event-inventory.md`](event-inventory.md)）で public-missing だった 128 件を出す。`battle.combat_log`
  （戦闘の出来事の通し列: 通知と上書きしている listener・履歴の全種・山の移動・シャッフル・札／敵／HP／ブロック／エナジー／ポーション／
  パワーの命令・`Modify*` の結果と修正したモデル・光った効果・手番の段階・選択の結果。`?combat_log_since=`）、全選択画面の
  `decision_context`（入口・開いた元・開いた時点の seq・`choice_source`）、`player.potion_generation_pool`、手札の
  `energy_cost.x_value_if_played`、`ended_combat.combat_log`。[戦闘の出来事の通し列](#戦闘の出来事の通し列battlecombat_logschema-1100)・
  [選択の文脈](#選択の文脈decision_contextschema-1100)・[ポーションの生成候補](#ポーションの生成候補playerpotion_generation_poolschema-1100)。
- **1.11.0** — `battle.enemies[].can_receive_powers`: 敵のすべての行に本体の `Creature.CanReceivePowers`（`PowerCmd.Apply` が
  付与の前に見る条件）の bool を出す。クイーンの「燃え上がれ」が味方に筋力を付けるか（`cat12079801/sts2#1175`）。
  [パワーを付けられるか](#パワーを付けられるかcan_receive_powersschema-1110)。
- **1.12.0** — 戦闘の札の行（手札・4 パイル）の `internal_state.deck_version_id`（`CardModel._deckVersion`。戦闘の開始時にデッキから
  写した札は元の札のモデル id、戦闘中に作られた札は null）と、`draw_pile[]`・`discard_pile[]`・`exhaust_pile[]`・`play_pile[]` の
  行の `rarity`（手札と同じ `CardModel.Rarity` の列挙名）。泥棒バッタの窃盗（`ThievingHopper.ThieveryMove`）が盗む候補を決める入力
  （`cat12079801/sts2#1133`）。[棚卸しから生成した内部状態](#棚卸しから生成した内部状態internal_stateschema-120)・
  [戦闘カードの詳細](#戦闘カードの詳細追加schema-4)。
- **1.13.0** — エントロピー醸造の抽選前の候補・枠ごとの条件付き使用可否・通知の受け手を `player.entropic_brew_pool` に、使用履歴を `player.combat_history.potion_uses` に出す。パエルの歯を所持するランは `run.internal_state.modifier_ids` を持つ。
  [エントロピー醸造](#エントロピー醸造playerentropic_brew_poolschema-1130)・[ランの修飾子](#パエルの歯のあるランの修飾子runinternal_statemodifier_idsschema-1130)。
- **1.14.0** — `battle.attempt_identity` と戦闘中 choose の `decision_context.choice_identity`・確定行の
  `choice_identity` を出す。`choice_source.await_chain` は `Hook.BeforeHandDraw` の通常段・Late 段の停止位置と残りの listener を出す。
  [戦闘の試行と choose の識別](#戦闘の試行と-choose-の識別schema-1140)・
  [選択を待つ処理の鎖](#選択を待つ処理の鎖choice_sourceawait_chainschema-190)。
- **1.15.0** — `player.combat_history` の多段攻撃用の集計、戦闘の実カード個体の `star_cost_state` の星 X、
  `player.arrow_state` に矢の枠と刺突を出す（`cat12079801/sts2#1296`）。
  [履歴](#多段攻撃用の戦闘履歴schema-1150)・[星 X](#戦闘カード個体の星-xschema-1150)・[矢](#矢の枠と刺突schema-200)。
- **1.16.0** — 所有者の `pets` に戦闘中のワッピーを、生死・個体 ID・表示によらないパワー ID とともに出す（`cat12079801/sts2#841`）。
  [戦闘中のワッピー](#戦闘中のワッピーschema-1160)。
- **1.17.0** — 表示中のエンシェントの対象6候補に、恒久デッキの各札の判定を `deck_targets` として出す（`cat12079801/sts2#1348`）。
- **1.18.0** — 無色ポーション所持中の戦闘に抽選前の母集団を、三択ポーションに既存の介入源がある安定した戦闘入力に通知列を出す（`cat12079801/sts2#1353`）。
  [無色ポーションの母集団](#無色ポーションの母集団schema-1180)・[三択ポーションの飲用前通知](#三択ポーションの飲用前通知schema-1180)。
- **1.19.0** — 味方が 2 体以上いる戦闘では、戦闘中の選択画面も含めてローカルの `player.internal_state.combat_id` を出す（`cat12079801/sts2#1456`）。
- **1.20.0** — 何でも屋+ が手札にある安定した戦闘入力で `player.jack_observation_context` を出す（`cat12079801/sts2#1466`）。
  [本人の戦闘個体 ID](#本人の戦闘個体-idschema-1190)。
- **2.0.0** — [対象別のダメージプレビュー](#対象別のダメージプレビューschema-200)が v0.114.0 の試算結果を使う。
  [矢の枠](#矢の枠と刺突schema-200)から削除済みの項目・状態を外し、盤石用の `card_plays_with_block_gains_this_turn` を足す。
  旋律の `played_wah_this_turn` / `played_cho_this_turn` / `played_ki_this_turn` は当手番に所有者が開始した札を調べる（`MelodyCmd.PlayedThisTurn`、`CardPlaysStarted`）。
  選択・報酬候補の表示用 `upgrade_preview` は構築失敗時に null と `unavailable_reasons.upgrade_preview` を返す。
  wiki の強化版は構築失敗時に `preview_available: false` と `unavailable_reasons.preview` を返す。
  本物と偽物の花は `relics[].internal_state.grant_energy_this_turn` にエナジー付与の予約を出す。
  `combat_log` のワッピーの `added` 行に `hp`・`max_hp` を足し、試算中に呼ばれた `ModifyHpLost` の行を除外する。
  Markdown の対象別の行名は `resolved damage:` から `damage preview:` に変わる。
- **2.1.0** — 通常戦闘と戦闘中の選択に [戦闘個体の攻撃・行動の進行](#戦闘個体の攻撃行動の進行schema-210)
  を `battle.creature_activity` として出す（`cat12079801/sts2#1491`）。
- **2.2.0** — 手札の各対象プレビュー行に [ブロック前のダメージ入力](#ブロック前のダメージ入力schema-220)
  を `damage_input` として出す（`cat12079801/sts2#1483`）。
- **2.3.0** — ギャンブルチップの選択中に、戦闘の5パイルの該当行に
  [連続する強化結果](#連続する強化結果upgrade_preview_followupsschema-230)を `upgrade_preview_followups` として出す（`cat12079801/sts2#1528`）。
- **2.4.0** — 戦闘中、非溶融のあったか手袋を持つ本人の [パワー受取可否](#本人にパワーを付けられるかplayercan_receive_powersschema-240)を出す。
  あったか手袋の直接の手札選択も [連続する強化結果](#連続する強化結果upgrade_preview_followupsschema-230) の対象に加える（`cat12079801/sts2#1529`）。
- **2.5.0** — 安定した戦闘入力で [豊穣+ の使用前の観測](#豊穣-の使用前の観測schema-250)を
  `player.abundance_observation_context` として出す（`cat12079801/sts2#1553`）。
- **2.6.0** — 安定した戦闘入力で [発見の使用前の観測](#発見の使用前の観測schema-260)を出し、
  `select_card` / `cancel_selection` に任意の `expected_selection_id` を加える（`cat12079801/sts2#1559`）。
- **2.6.1** — 同じ所有者に非溶解のワッピーのレリックが複数ある場合の [読取失敗理由](#戦闘中のワッピーschema-1160)に個数を出す（`cat12079801/sts2#1396`）。
- **2.7.0** — [自動戦闘オーバーレイ](#自動戦闘オーバーレイ)の表示内容を `POST /api/v1/overlay` で受け取り、`GET /api/v1/overlay` で返す（`cat12079801/sts2#1583`）。
- **2.7.1** — 自動戦闘オーバーレイを読みやすい幅と縮尺で表示し、敵のインテントの揺れを配置に反映しない（`cat12079801/sts2#1597`）。
- **2.8.0** — 単独プレイの passive GET に [シナリオ用のパイルの品目 ID](#シナリオ用のパイルの品目-id) の指定を追加する（`cat12079801/sts2#1407`）。
- **2.9.0** — [通常ショップ](#shop--shop)の在庫札に、強化状態を含む共通の `card` オブジェクトを追加する（`cat12079801/sts2#1647`）。
- **2.9.1** — [イベントの本文](#event--event--ancient-encounter)をローカルプレイヤーの現在のページから読む（`cat12079801/sts2#1697`）。
- **2.10.0** — [通常店](#shop--shop)に購入ロック、退出経路、悪臭ポーションの売値を加え、[店の除去候補](#card_select--card-selection-overlay)に元のデッキ位置を加える（`cat12079801/sts2#1763`）。
- **2.10.1** — 店で購入中に出る報酬の `proceed` を退店より先に処理し、[通常店](#shop--shop)の Markdown に退出経路・購入ロック・売値を表示する（`cat12079801/sts2#1763`）。
- **2.11.0** — [レリック選択](#relic_select--relic-choice-overlay)に候補の完全性と選択開始時の部屋を出す。
  レリック選択と[宝箱](#treasure--treasure-room)の表示中の最大 HP 型候補に `vars.MaxHp` を出す（`cat12079801/sts2#1764`）。
- **2.12.0** — [宝箱](#treasure--treasure-room)に開封・選択・退出の段階と入力 ID を加える。
  GET による自動開封を廃止し、クライアントは `open_treasure_chest` で開ける（`cat12079801/sts2#1765`）。
- **2.13.0** — [クリスタル球](#crystal_sphere--crystal-sphere-minigame)に実効入力と入力 ID、由来付き最終盤、閉じた報酬の観測結果を加える。
- **2.14.0** — [らせんの渦巻きと水浸しの写字室](#通常イベントの付与先enchantment_targetsschema-2160)の初期選択肢に原語キーと、選択前の付与候補を加える（`cat12079801/sts2#1774`）。
- **2.15.0** — [標準ソロのキャラクター選択画面](#標準ソロで選択済みのキャラクターschema-2150)に `selected_character_id` を加える（`cat12079801/sts2#1787`）。
- **2.16.0** — [通常イベント9件](#通常イベントの付与先enchantment_targetsschema-2160)の初期行に原語キーを出し、付与候補に量と要求枚数を加える。[付与画面](#開いている付与画面schema-2160)に画面の付与 ID・量と候補のデッキ位置を加える（`cat12079801/sts2#1791`）。
- **2.17.0** — 単人で指定順にマスの中心を結ぶ [`draw_map_route`](#draw_map_route) を加える（`cat12079801/sts2#1834`）。
- **2.18.0** — `map` の本人の `player` に[ポーション報酬基礎率](#ポーション報酬基礎率schema-2180)を加える（`cat12079801/sts2#1835`）。
- **2.19.0** — 通常イベントの[デッキ効果対象](#通常イベントのデッキ効果対象schema-2190)、選択前のデッキ表示、イベント・鍛冶の一覧のデッキ位置を加える（`cat12079801/sts2#1847`）。
- **2.20.0** — 通常イベントの[無作為効果の入力](#通常イベントの無作為効果の入力schema-2200)と、確定時の札表示を加える（`cat12079801/sts2#1852`）。
- **2.21.0** — [レリック取得時のカード選択](#レリック取得時のカード選択schema-2210)に受付状態と入力 ID、選択・スキップ時の入力照合を加える（`cat12079801/sts2#1805`）。
- **2.22.0** — [ボス報酬の退出分岐](#ボス報酬の退出分岐boss_exitschema-2220)と[アーキテクトの選択肢の入力可否](#アーキテクトの選択肢の入力可否input_readyschema-2220)を加える（`cat12079801/sts2#1794`）。
- **2.23.0** — 単人の地図に[ポーション報酬の投影条件](#ポーション報酬の投影条件schema-2230)と数値表示の一括置換操作 `set_map_potion_labels`（2.25.0 で撤去）を加える（`cat12079801/sts2#1837`）。
- **2.24.0** — エンシェントを除く全通常イベントの照合できた行に[選択肢キー `text_key` と、全行に致死の印 `will_kill_player`](#通常イベントの選択肢キーと致死の印schema-2240)を加える。滑りやすい橋の乗り越える行の[無作為効果の入力](#通常イベントの無作為効果の入力schema-2200)に、失う札のデッキ位置を加える（`cat12079801/sts2#1879`）。
- **2.25.0** — 地図のペンと消しゴムでポーション報酬の数字を書く [`draw_map_potion_note`](#draw_map_potion_note)・消す [`erase_map_potion_note`](#erase_map_potion_note) を加え、MOD 独自の表示を出す `set_map_potion_labels` を撤去する（固定のエラーを返す）。state の項目は変えない（`cat12079801/sts2#1876`）。操作の撤去なので上の規則では MAJOR に当たるが、state を読む engine の契約に関わらない MOD 独自の表示の操作の撤去として、人間の承認のうえで MINOR とする例外（2026-12-09 に人間が承認）。
- **3.0.0** — ゲーム v0.115.0 に合わせる。既存の項目が消える・意味が変わるので MAJOR。
  [旋律](#多段攻撃用の戦闘履歴schema-1150)の `played_wah_this_turn` / `played_cho_this_turn` / `played_ki_this_turn` を消し、
  `has_wah_melody` / `has_cho_melody` / `has_ki_melody`（`MelodyCmd.HasWahMelody` / `HasChoMelody` / `HasKiMelody`）に置き換える。
  [プロファイルと図鑑の統計](#get-apiv1profile)のキャラクター別の勝敗・最速・連勝と全体の `fastest_victory` / `best_win_streak` は、
  標準ソロの統計（`CharacterStats.StandardStats`）を読む。キャラクター別に `highest_ascension_won` を足す。
  対象別のダメージプレビューはゲームのカードの試算と同じ `DamagePreviewTiming.Immediate` を渡す（値は v0.114.0 と同じ。範囲攻撃の印 `IsAoe` の変数は例外）。
  休憩所でワッピーの復活の演出（`NWuppyReviveVfx`）が出ている間は `overlay` でなく `rest_site` を返し、解決中の理由 [`rest_site_vfx`](#解決中の判定is_resolving--resolving_reasons) を付ける。
- **3.1.0** — 進行中の戦闘とその選択画面に本人のポーション報酬基礎率と[現在室の投影条件](#戦闘中のポーション報酬の投影条件schema-310)を加える。単人の地図と戦闘をラン実体 ID で照合できる（`cat12079801/sts2#1921`）。
- **3.2.0** — 束選択に前面性、選択可能な index、選択中の束の index、標準ソロの判定を加える。確定・取消の可否も束操作と同じ観測から判定する（`cat12079801/sts2#1924`）。
- **3.3.0** — パンドラの箱の変化結果に `overlay.pandoras_box` と画面個体に束縛した `close_pandoras_box` を加える（`cat12079801/sts2#1925`）。
- **3.4.0** — [エンシェントの複数行会話](#エンシェントの複数行会話schema-340)に現在行と祝福の入力可否を加える（`cat12079801/sts2#1926`）。
- **3.5.0** — パエルの歯の `deck_targets`、[通常店の取得時のデッキ観測](#通常店の取得時のデッキ観測schema-350)、[鏡・歯・クッキーの候補のデッキ位置](#取得時のデッキ選択の位置schema-350)を加える（`cat12079801/sts2#1927`）。
- **3.6.0** — [通常イベントのレリック取得・交換](#通常イベントのレリック取得交換schema-360)の候補と、交換で手放す本人の所持位置を加える（`cat12079801/sts2#1858`）。
- **3.7.0** — [レリックのホバー](#keyword-object)にモデル ID の `relic_id` を加える（`cat12079801/sts2#1889`）。
- **3.8.0** — [DARV と休憩所の部屋入力](#部屋入力room_inputschema-380)と、パンドラの箱の `return_room` を加える（`cat12079801/sts2#1925`）。
- **3.9.0** — [水晶玉の初期二択](#水晶玉の初期二択schema-390)に `event.standard_solo` を加える（`cat12079801/sts2#1949`）。
- **3.10.0** — [前面の水晶玉](#crystal_sphere--crystal-sphere-minigame)に `crystal_sphere.standard_solo` を加え、入力 ID の照合に使う（`cat12079801/sts2#1948`）。
- **3.11.0** — [戦闘中の局面の再構築](#戦闘中の局面の再構築)に恒久デッキ、盗まれた札、焦熱の契約の選択の続き、退場した敵を加える（`sts2#2105`）。
- **3.12.0** — [偽商人](#fake_merchant--fake-merchant-event)の入力観測と購入・退出ガードを加える（`sts2#2128`）。
- **3.13.0** — [満杯のポーション報酬](#満杯のポーション報酬と枠の準備)の観測と操作照合を加える（`sts2#2135`）。
- **3.14.0** — [戦闘中の局面の再構築](#戦闘中の局面の再構築)に、自分で山札の一番上に置いた札 `player.known_draw_top_uids`、
  カードのプレイの行の複製の印 `is_dupe`、恒久札のマッド・サイエンスと罪悪感の札ごとの値を加える（`sts2#2105`）。
- **3.14.1** — 画面なしのゲーム本体の戦闘中のカード選択 grid（`FromSimpleGrid`）の `card_select.screen_type` を、実機と同じ
  `simple_select` にする。実機の出力は変わらない（`sts2#2206`）。
- **3.15.0** — イベントか休憩所から開いた報酬一覧の戻り先 `rewards.return_room` / `card_reward.return_room` と、
  閉じた一覧の結果 `event.closed_rewards` / `rest_site.closed_rewards` を加える（`sts2#2136`）。
  [部屋へ戻る報酬](#部屋へ戻る報酬return_room--closed_rewardsschema-3150)。
- **3.15.1** — 画面なしのゲーム本体の[偽商人](#fake_merchant--fake-merchant-event)が、実機と同じ入力の欄を返す。実機の出力は変わらない（`sts2#2225`）。
- **3.15.2** — 画面なしのゲーム本体の報酬一覧でも、[満杯のポーション報酬](#満杯のポーション報酬と枠の準備)の観測と操作照合を使える。実機の出力は変わらない（`sts2#2135`）。
- **3.16.0** — ネオー・ダーヴ・タンクスの祝福のレリックで開く選択画面の[デッキ位置](#取得時のデッキ選択の位置schema-350)と、
  変化の公開結果 [`card_select.pickup_transform`](#エンシェントの祝福で開く変化の選択schema-3160) を加える（`sts2#2245`）。
- **3.16.1** — 画面なしのゲーム本体の、札 1 枚の付与のプレビューで、付与後の行の本文が付与の増分を含む数値になる。実機の出力は変わらない（`sts2#2307`）。
- **3.17.0** — 裁判の `NONDESCRIPT` の無罪の行の[デッキ効果対象](#通常イベントのデッキ効果対象schema-2190)に、今のデッキの変化元と
  `pending_additions`（選択の前に足される札）を、[無作為効果の入力](#通常イベントの無作為効果の入力schema-2200)に `transformations` を加える（`sts2#2335`）。
- **3.18.0** — `player.combat_history.card_resolution_events` の全行に記録した手番 `turn_number`・`round`・`side`（[札の解決の通し列](#札の解決の通し列card_resolution_eventsschema-160)）、
  悪夢の行に選んだ札 [`status[].selected_card`](#戦闘中の局面の再構築)、`player.combat_history` にこの戦闘で作ったオーブの種類ごとの数 `orbs_channeled_this_combat` を加える（`sts2#2379`）。
- **3.18.1** — 戦闘の山に無い付与済みの札の本文（`player.deck[]`・選択画面・報酬・通常店）と、その強化・降格の表示
  （`upgrade_preview`・`upgrade_after`・`downgrade_preview`・`reupgrade_after`）に、[付与の増分を含む数値](#札の本文の数値と付与)を出す。
  付与で数値が変わった札を持つと鏡の反射などの `random_effect_inputs` の候補が `null` になる不具合も直る。付与の無い札の出力は変わらない（`sts2#2392`）。
- **3.19.0** — ダーヴの空っぽの檻の祝福に [`deck_targets`](#エンシェントのデッキ対象deck_targetsschema-1170)、
  その祝福から開く削除一覧に [`cards[].deck_index`](#取得時のデッキ選択の位置schema-350) を加える（`sts2#2425`）。
- **3.20.0** — [戦闘の格子選択の確定行](#戦闘の格子選択の-uidschema-3200)の `offered[]`・`chosen[]` に
  登録済みの `uid` を出す。対応を確認できない札は `uid: null` と行に欠測理由を出す（`sts2#2477`）。
- **3.21.0** — 裁判の `MERCHANT` の無罪の行の[デッキ効果対象](#通常イベントのデッキ効果対象schema-2190)に、今のデッキの強化できる札と、
  選択の前に足される羞恥の `pending_additions` を加える（`sts2#2531`）。
  ヴァクーの瓶詰めの霧の祝福に [`deck_targets`](#エンシェントのデッキ対象deck_targetsschema-1170)、
  その祝福から開く削除一覧に [`cards[].deck_index`](#取得時のデッキ選択の位置schema-350) を加える（`sts2#2532`）。
- **3.22.0** — [`battle.combat_log`](#戦闘の出来事の通し列battlecombat_logschema-1100) の既定の窓を、今の本人側の手番の頭まで必ず含むように広げ、
  その頭の行の `turn_first_seq` を加える（`sts2#2538`）。プレイの行（`card_play_events_this_turn`・`card_resolution_events`・`combat_log`・
  `choice_source.card_play`）に `energy_value` を、野性（`FERAL_POWER`）の行の
  [`internal_state`](#棚卸しから生成した内部状態internal_stateschema-120) に `zero_cost_attacks_played` を加える（`sts2#2540`）。
  エンシェントの祝福を選ぶ画面の `player.deck[]` に[強化後の表示](#選択前のデッキ表示schema-2190) `upgrade_preview` を加える（`sts2#2545`）。
- **3.23.0** — 所有者の [`pets`](#戦闘中のペットschema-3230) に、オスティ・ワッピー以外のペットの行を `PlayerCombatState.Pets` の順で加え、
  オスティの行に `combat_id` を加える（`sts2#2580`）。
- **3.24.0** — ネオーの画面に[第 1 層の地図 `event.map`](#ネオーの地図schema-3240) を加える（`sts2#2731`）。
- **3.25.0** — ネオーの精密なハサミ・危険な大鋏の祝福に[札ごとの削除可否](#エンシェントのデッキ対象deck_targetsschema-1170)を、
  祝福から開く削除一覧に[デッキ位置](#取得時のデッキ選択の位置schema-350)を加える（`sts2#2783`）。
- **3.26.0** — [通常イベントのカード報酬](#通常イベントの無作為効果の入力schema-2200)に組ごとの生成経路とフックの対象・作用・判定根拠を加える（`sts2#2946`）。
- **3.27.0** — [通常イベントのカード報酬](#通常イベントの無作為効果の入力schema-2200)で、本人の有効な卵の対象になる候補に1段強化後の確定表示を加える（`sts2#2948`）。
- **3.28.0** — [休憩所の料理](#休憩所の料理schema-3280)の除去一覧に `cards[].deck_index` を加え、料理ボタンがある休憩所の `player.deck[]` に `tags` と `is_removable` を出す（`sts2#2294`）。
- **3.28.0** — [オーブの行](#orb-object)に、グラスの補正前の残りとダークの累積解放値を `internal_state` で加える（`sts2#2766`）。
- **3.28.0** — [通常イベントのデッキ追加](#通常イベントのデッキ追加フックschema-3280)で、変化・博物館の呪い・ガラクタの山の札に行ごとのフック検査を加える（`sts2#3032`）。
- **3.29.0** — [地図のイベント判定入力](#地図のイベント判定入力schema-3290)を `map.event_context` に加える（`sts2#3118`）。

`schema_version` is **deprecated**: the integer remains frozen at `12` for legacy clients and recorder metadata. Its history: it was bumped when an existing field or action changed meaning or
was removed, and also for **6**, **7**, **8**, **9**, **10**, **11** and **12**: additive contracts that a client treated as
required as a whole, gated on the version instead of probing each field. **10** (`cat12079801/sts2#1037`, the verification-capture
contract) also changes two `hand_select` meanings: `cards[].index` is now the `NPlayerHand.ActiveHolders` position that
`combat_select_card` presses (a holder without a card leaves a gap instead of shifting later rows), and `selected_cards`
is always present (`[]` when none, `null` when unreadable) and lists the hand's `_selectedCards` (the upgrade preview's card
included) instead of the selected-card container's holders.

`game_version` and `game_commit` come from the game's `ReleaseInfoManager`, which reads
`release_info.json` (`.app/Contents/Resources/release_info.json` on macOS). They identify the
running game's release, independently of the mod build. Singleplayer, multiplayer and menu
states carry them; markdown also shows the game stamp. Dump consumers should copy these
fields into their own `meta.json` (dump metadata is not written by this mod).

- **12** — the power / relic amount input contract (`cat12079801/sts2#1020`). Every status row (player, enemy, pet;
  `hidden_in_ui` and minimal rows too) carries `dynamic_vars`: the power's own `DynamicVars` as
  `{ name: BaseValue }` (`StringVar` left out; `{}` for a power without vars; `null` with a reason when the set
  cannot be read). Powers whose state lives in private Data / fields (Rupture, Calamity, Strangle, Hellraiser,
  Automation, Dark Embrace, Gigantification, Hardened Shell, Adaptable / Reattach / Illusion, Nemesis, Sloth,
  Tender, Beacon of Hope, Swipe) carry per-type keys. Relics: `combat_state` gains the per-turn counts of Kunai,
  Shuriken, Ornamental Fan, Kusarigama, Letter Opener and Pocketwatch and Orichalcum's `should_trigger`; saved
  counters that outlive a combat are `relics[].run_state`, in and out of combat. `relics[].vars` is read from
  `RelicModel._dynamicVars` and is now `null` with `unavailable_reasons.vars` when unreadable (it used to be
  omitted) — the one change of meaning. The per-type keys (`damage`, `self_damage`, `cards_left`,
  `block_base_value`, `stolen_gold`) keep their meaning. See [パワーの変数](#パワーの変数dynamic_varsschema-12),
  [レリックの保存カウンタ](#レリックの保存カウンタrun_stateschema-12).
- **11** — the potion can-use-now contract (`cat12079801/sts2#1012`). Every held `player.potions[]` row
  carries `can_use_now`, `valid_target_entity_ids` and `can_use_now_reason`; `use_potion` takes
  `expected_potion_id`; `scenario_capabilities.potion_availability` is `1`; a `?passive=1` read no longer
  closes the shop inventory to fill `shop.sellable_potions`. Existing fields keep their meaning (additive);
  the version is bumped so a client can require the whole contract. See
  [ポーションをいま使えるか](#ポーションをいま使えるかplayerpotionsschema-11).
- **10** — the verification-capture contract (`cat12079801/sts2#1037`, described above).
- **9** — the Rend input contract (`cat12079801/sts2#1034`). Every status row (player, enemy, pet;
  `hidden_in_ui` and minimal rows too) carries `type_for_current_amount` (`PowerModel.TypeForCurrentAmount`:
  a negative Strength / Dexterity / Focus reads `Debuff` while `type` stays `Buff`) and
  `is_temporary_power` (the instance implements `ITemporaryPower`). Existing fields keep their meaning
  (`type` is still `PowerModel.Type`); the version is bumped so a client can require the whole
  contract. See [破壊の入力](#破壊rendの入力schema-9).
- **8** — the Dampen input contract (`cat12079801/sts2#1031`). `DAMPEN_POWER` status rows carry
  `caster_combat_ids` (the casters in private `DampenPower.Data.casters`, as `enemies[].combat_id`)
  and `downgraded_cards` (Data's card → original upgrade level map, as combat uids; a card the uid
  registry has not seen is reported per row with `uid_known: false`, never given a new uid).
  Existing fields keep their meaning (additive); the version is bumped so a client can require the
  whole contract. See [弱化の入力](#弱化dampen_powerの入力schema-8).
- **7** — the card-effect input contract (`cat12079801/sts2#1019`). Every combat card row (hand, the
  four piles, choose rows) and the `ready` combat `upgrade_preview` carry `retain_this_turn`,
  `single_turn_retain`, `sly_this_turn`, `single_turn_sly`, `base_replay_count`,
  `extra_replay_this_turn` and `enchanted_replay_count` (Mad Science rows also `tinker_time_rider`);
  `enchantment` objects carry their `dynamic_vars`; The Bomb, Inferno, Crimson Mantle and Panache
  status rows carry `damage` / `self_damage` / `cards_left` and `already_applied`; in-combat selection
  rows (`card_select`, choose, `hand_select`, a `card_reward` during combat) carry `combat_instance`.
  Existing fields keep their meaning (additive); the version is bumped so a client can require the
  whole contract. See [札の効果の入力](#札の効果の入力schema-7) and
  [選択候補の個体](#選択候補の個体combat_instanceschema-7).
- **6** — the enemy-move input contract (`cat12079801/sts2#1018`). `battle.enemies[].move_state`
  gains the full move log, the state machine's current/initial state, the first-move and
  spawned-this-turn flags, the terminal-move flag and the `CreatureCmd.Stun` handler; every enemy
  row gains `slot_name`; `battle` gains `enemy_move_context`; `combat_state` covers more enemies;
  Ritual rows carry `was_just_applied_by_enemy`. Existing fields keep their meaning (additive);
  the version is bumped so a client can require the whole contract. See
  [敵の行動の入力](#敵の行動の入力schema-6).
- **5** — every combat card row (`player.hand[]` and the draw/discard/exhaust/play piles) always
  carries `upgrade_preview` with a `status` (`ready` / `not_upgradable` / `unavailable`).
  It used to be a hand-only display object attached only while an upgrade card was in reach,
  absent alike for "cannot upgrade" and "failed". `ready` now holds the upgraded clone's
  machine-readable absolute values. Out-of-combat previews keep their shape. See
  [戦闘の強化結果](#戦闘の強化結果upgrade_previewschema-5).
- **4** — `card_select.cards` and `select_card` indices cover all grid candidates in display order,
  independent of scrolling. `selected_outside_grid` was removed.
- **3** — `map.next_encounters` was removed because it exposed future rooms before the player
  could see them. `map.encounters_seen` reports only travelled encounters.
- **2** — `battle.enemies` is no longer "the living enemies": a corpse the game keeps in the
  fight (a Decimillipede segment waiting to reattach) is listed with `alive: false`. Filter on
  the new `alive` field instead of assuming every entry is a valid target.
- **1** — initial contract.

Every response except `menu` additionally includes these top-level fields alongside the
state-specific data:

```jsonc
{
  "state_type": "...",      // Screen identifier (see sections below)
  "run": {
    "act": 1,               // Current act (1-indexed)
    "floor": 3,             // Total floors visited
    "player_count": 1,
    "card_multiplayer_constraint": "SingleplayerOnly",
    "ascension": 0          // Ascension level
  },
  "player": { ... },        // Full player state (see Player Object below)
  // ... state-specific fields
}
```

### 解決中の判定（`is_resolving` / `resolving_reasons`）

単独プレイの state は `is_resolving`（bool）を必ず持ち、true のときだけ `resolving_reasons`（文字列の配列）を足す。
true の間の手札・エナジー・敵の HP・`combat_history` などは解決途中の値で、計画には false の snapshot を使う。
markdown では先頭に `STILL RESOLVING (理由)` の警告が出る。理由は次のとおり（複数が同時に出ることがある）。

| 理由 | 立つ条件（ゲーム側の値） |
|---|---|
| `action_queue_not_empty` | `ActionQueueSet` が空でない。ただし選択待ちで止まっている action だけなら立てない |
| `player_actions_disabled` | `CombatManager.PlayerActionsDisabled`。手番の終了（`PlayerCmd.EndTurn` → `OnEndedTurnLocally`）から、次の手番の `Phase` が `Start` になるまで |
| `combat_ending` | 戦闘中は `CombatManager.IsOverOrEnding`（敵が全滅して `EndCombatInternal` が走る前など）。戦闘が終わってから報酬画面などが出るまでの `battle` の無い state でも立つ（下の「戦闘の前後」） |
| `combat_starting` | 戦闘の部屋に入ってから戦闘が始まる（`CombatManager.IsInProgress` が立つ）までの `battle` の無い state（下の「戦闘の前後」） |
| `player_turn_starting` | 戦闘の画面（`monster` / `elite` / `boss`）で、手番の初め（ブロックの消去・エナジーの再設定・手札のドロー・手番開始時のフック）が終わっていない |
| `card_still_being_played` | `NPlayerHand.InCardPlay` |
| `reward_selection_resolving` | 報酬・カード報酬の選択を送った後、完了の合図が出るまで |
| `map_traveling` | `map` の state で、マップがノードへ移動している（下の「画面の遷移」） |
| `map_closing` | `map` の state で、閉じたマップが閉じる演出の間まだ見えている（下の「画面の遷移」） |
| `room_changing` | ラン中の `unknown` の state で、`RunManager.IsChangingRooms`（前の部屋を出て次の部屋に入るまで。再開したランが保存の部屋に入るときも） |
| `run_loading` | ラン中の `unknown` の state で、ランの状態はあるが部屋がまだ無い（`continue` や新しいランの読み込み中） |
| `rest_site_vfx` | `rest_site` の state で、ワッピーの復活の演出（`NWuppyReviveVfx`）が最上位の overlay にある（下の「休憩所の復活の演出」） |

**手番の初め（`player_turn_starting`）。** ゲームの `CombatManager.StartTurn` は、Player の手番に入ると
`PlayerCombatState.Phase` を `Start` にしてすぐ `PlayerActionsDisabled` を false に戻し、ドローを含む
`SetupPlayerTurn`（`ResetEnergy` → `BeforeHandDraw` → `CardPileCmd.Draw` → `AfterPlayerTurnStart`）を
action の列の外で進める。このため `action_queue_not_empty` と `player_actions_disabled` は、手札が増えている途中でも立たない。
`player_turn_starting` は、戦闘中（開始中・終了中を除く）で `CurrentSide` が Player のとき、次のどちらかで立つ。

- ローカルの Player（生きている）の `PlayerCombatState.Phase` が `None` / `Start` / `AutoPrePlay`。
  `RunAutoPrePlayPhase` の最後で `Play` になるまでで、手番の初めの選択に答えた後に残りのドローやフックが続く間も含む
- `ActionQueueSynchronizer.CombatState` が `NotPlayPhase`（ゲームの定義で「敵の手番と、Player の手番のドローの局面」）。
  `PlayPhase` へ戻るのは `StartTurn` の最後（選択で止まらなければ、全員の `AutoPrePlay` と `CheckWinCondition` の後）なので、`Phase` が `Play` になってから列が開くまでの間も覆う

`Phase` が `AutoPostPlay` / `End`（手番の終わり）のときは立てない（`player_actions_disabled` が受け持つ）。
死んだローカルの Player は `Phase` が `Start` のまま手番を過ごすので、`Phase` では判定せず同期器だけを見る。この判定は単独プレイの state 専用で、協力プレイ（自分が参加しない追加の手番など）は扱わない。
手番の初めのフックが開いた選択画面（`hand_select` / `card_select` など）は、下の規則で入力待ちとして false になる。
未対応のオーバーレイ（`overlay`）にはこの理由を付けない。

**戦闘の前後（`combat_starting` / `combat_ending`）。** 戦闘の部屋で `CombatManager.IsInProgress` が false で、
マップ・報酬・ゲームオーバー・選択画面などが前に出ていないとき、state は `state_type` が `monster` / `elite` / `boss` で
`battle` を持たず、`message` と次の理由で解決中（`is_resolving: true`）を返す。ゲームの値は公開のものだけを読む。

| 局面 | 理由 | `message` | ゲームの値（デコンパイル `sts2-ae309f85`） |
|---|---|---|---|
| 部屋に入ってから戦闘を組むまで | `combat_starting` | `Combat is starting. Waiting for the first turn...` | `RunManager.EnterRoomInternal` が部屋を積んだ後、`CombatRoom.StartCombat` が `CombatManager.SetUpCombat` を呼ぶ前。ターンの状態が無い（`CurrentCombatId` が null）で、部屋は終わっていない（`CombatRoom.IsPreFinished` が false） |
| 戦闘を組んでから始まるまで | `combat_starting` | 同上 | `CombatManager.IsStarting`（`SetUpCombat` で true、`StartCombatInternal` が `IsInProgress` と同時に false にする） |
| 勝ってから報酬画面が出るまで | `combat_ending` | `Combat ended. Waiting for rewards...`（報酬の無い戦闘では `Combat ended. This encounter gives no rewards; waiting to leave the fight...`） | `EndCombatInternal` が `IsInProgress` を false にし、後で `CombatRoom.MarkPreFinished`。`NCombatUi.OnCombatWon` が死亡の演出を待って `NRewardsScreen` を出す（`EncounterModel.ShouldGiveRewards` が false なら `ProceedWithoutRewards` で 1 秒後にマップか元のイベントへ） |
| 保存から再開した終わった戦闘で、報酬画面が出るまで | `combat_ending` | 同上 | `CombatRoom.StartPreFinishedCombat`。ターンの状態を作らず、報酬を出し直す |

ターンの状態があって、開始中でも戦闘中でもなければ、その戦闘は終わっている（`CombatManager.CancelCombat` がターンの状態を消すのは
部屋を出るとき〔`RunManager.ExitCurrentRoom` が部屋を降ろした後〕だけ）。負けたとき（`ProcessPendingLoss`）は、
`CreatureCmd.Kill` が先にゲームオーバーの画面を積むので `game_over`（入力待ち）が返る。
行き先（報酬・カード報酬・マップ・元のイベント・ゲームオーバー）はどれも入力待ちの画面で、この分岐より前で判定するので、
ゲーム側の遷移が例外で止まった場合（ゲーム自体が進まない）を除き、理由がそのまま残って待つ側が行き詰まることはない。読み手は待ちに時間の上限を持つ。
戦闘中（`IsInProgress` が true）の判定に `IsStarting` は使わない（`StartCombatInternal` が `IsInProgress` と同時に `IsStarting` を false にするので立たない）。
`message` は協力プレイの state でも同じ文言を返す（協力プレイの state は `is_resolving` を持たない）。

**休憩所の復活の演出（`rest_site_vfx`）。** v0.115.0（デコンパイル `sts2-370a9fc5`）では、休憩所でワッピーの `RESTORE`（`RestoreRestSiteOption`）を選んだとき、
選ぶ前のワッピーの HP が 0 なら、`RestoreRestSiteOption.DoLocalPostSelectVfx` が `NWuppyReviveVfx.ShowScreen()` で復活の演出を `NOverlayStack` に積む。
ワッピーは共有イベント `WuppyInTrouble` で手に入るので、アイアンクラッドでも起きる。演出は `NRestSiteRoom.AfterSelectingOptionAsync` が action の列の外で待ち、
tween（約 3 秒。クリックは最後の場面へ早送りするだけ）の終わりに自分で overlay から外れる。
現在の部屋が `RestSiteRoom` で最上位の overlay が `NWuppyReviveVfx` のとき、state は未対応のオーバーレイ（`overlay`）でなく `rest_site`
（マップが開いていれば `map`）を返し、`rest_site` には `rest_site_vfx` を付ける。演出が外れると理由は消える。

**画面の遷移（`map_traveling` / `map_closing` / `room_changing` / `run_loading`）。** 入力を受け付けない遷移の途中を、
入力待ちの画面や落ち着いた state と取り違えないための理由。ゲームの値（デコンパイル `sts2-ae309f85`）は次のとおり。

| 局面 | 理由 | ゲームの値 |
|---|---|---|
| `choose_map_node` の後、移動の演出と暗転の間（`map` のまま約 1.2 秒） | `map_traveling` | `NMapScreen.OnMapPointSelectedLocally` が `VoteForMapCoordAction` を積み、その実行（`MapSelectionSynchronizer.PlayerVotedForMapCoord` → `MoveToMapCoord`）が `MoveToMapCoordAction` を積む。後者が `NMapScreen.TravelToMapCoord` を待ち、そこで `IsTraveling = true` と `IsTravelEnabled = false` を同時に立て、経路の演出と暗転の後に `RunManager.EnterMapCoord` → `EnterMapPointInternal` へ進む。`IsTraveling` が true で `IsTravelEnabled` が false の間か、この 2 つの action が実行中か（戦闘の外で）列にある間 |
| マップを戻る矢印・トップバーのボタンで閉じた直後（約 0.35 秒） | `map_closing` | `NMapScreen.Close(animateOut: true)` は `IsOpen` をすぐ false にし、`AnimClose` の tween（遅延 0.1 秒＋0.25 秒）が終わってから `Visible` を false にする。`IsOpen` が false で画面が見えている間 |
| 移動・部屋の切り替えで、前の部屋を出てから次の部屋の画面が出るまで（`unknown`） | `room_changing` | `RunManager.IsChangingRooms`（`EnterMapPointInternal` などの開始から `finally` まで。`ExitCurrentRooms` の後は部屋が無い） |
| 再開（`continue`）・新しいランの読み込み中（`unknown`・`room_type: null`。約 2 秒） | `run_loading`（保存の部屋に入る段階は `room_changing`） | `NMainMenu.OnContinueButtonPressedAsync` が `RunManager.SetUpSavedSingleplayer` でランの状態を先に置き（`IsInProgress` が true になる）、暗転・`NGame.LoadRun`（資源の読み込み・`NRun` の生成・地図の生成）の後で `LoadIntoLatestMapCoord` が部屋に入る。`RunState.CurrentRoom` が null で `IsChangingRooms` でない間 |

- 移動が部屋に入ると、`EnterMapPointInternal` が `ClearScreens` でマップを演出なしで閉じ、`EnterRoom` の後に `IsTraveling = false` にする。
  その後は部屋の state（戦闘の開始中なら `combat_starting`、イベントなら入力待ち）になる
- 理由が残って行き詰まらないための条件: `map_traveling` は `IsTravelEnabled` が false の間だけ `IsTraveling` を数える。
  次の部屋の終わり（`RunManager.Proceed` → `SetTravelEnabled(true)`）で移動が有効に戻ったマップは、人がクリックで移動できる
  （`NMapPoint.IsTravelable` は `IsTravelEnabled` と点の状態だけを読む）ので、移動が途中で止まって `IsTraveling` が残っても、そのマップを解決中にしない。
  戦闘中は `MoveToMapCoordAction`（`NonCombat`）が戦闘の終わりまで待つ（`ActionQueueSet.GetReadyAction`）ので、列にあるだけでは数えない。
  `map_closing` は `Open` が tween を止めて `IsOpen` を戻すか、tween の終わりで画面が消えるので続かない。
  `run_loading` は読み込みに失敗すると `RunManager.CleanUp` がランの状態を消す（`menu` に戻る）
- 部屋の終わりに開いたマップ（入力待ち）と、トップバーで開いたマップ（部屋が終わっていない）には付けない。選択画面・イベント・報酬・メニュー・
  ゲームオーバーなどほかの入力待ちの画面にも付けない。マップに隠れた選択画面（`card_select` の `hidden_by: "map"`）は、矢印で表に戻した直後も
  overlay の判定がマップより先なので `card_select` で返る。選択が終わって画面が閉じ、マップの閉じる演出がまだ続いていれば `map`（`map_closing`）になる

**入力待ちの画面。** `card_select` / `hand_select` / `bundle_select` / `relic_select` / `card_reward` / `rewards` /
`event` / `rest_site` / `shop` / `fake_merchant` / `treasure` / `crystal_sphere` / `map` / `menu` / `game_over` では、
上の理由をすべて消して false にする（ゲームは呼び出し側の答えを待っていて、解決中と返すと待つ側が行き詰まるため）。
`reward_selection_resolving` と、`map` の `map_traveling` / `map_closing` だけはその後に足す（どちらも入力を受け付けない間だけ立つ）。
`unknown` は入力待ちの画面ではない（理由が無ければ従来どおり false）。メニュー（ランの外）の state は `is_resolving` を持たない。

POST の `wait: true` は、`is_resolving` が false で、戦闘なら `battle.is_play_phase` も true の state が
3 回続くまで待つ（[Waiting for the Game to Settle](#waiting-for-the-game-to-settle)）。
`player_turn_starting` は既存の `is_resolving` の意味（解決途中の値を返している）に沿って理由を足したものなので、版は上げていない（schema 4 のときの追加）。
戦闘の前後の `combat_starting` / `combat_ending` も、既にあった理由の名前を同じ意味（戦闘の開始中・終了中で、ゲームが自分で先へ進む）で
`battle` の無い state に付けたものなので、版は上げていない（schema 4 のときの追加）。この state は `battle` が無いので、`wait: true` は以前から落ち着いたとみなさない。
`map_traveling` / `map_closing` / `room_changing` / `run_loading` も、既存の `is_resolving` の意味（ゲームが自分で先へ進む途中で、入力を受け付けない）に沿って
理由を足したもので、版は上げていない（schema 4 のときの追加）。これまで `is_resolving: false` で返っていた移動中の `map`・読み込み中の `unknown` が true になり、
`wait: true` もそこで落ち着いたとみなさなくなる（`choose_map_node` は次の部屋の state、`continue` は再開した部屋の state まで待つ）。ただし待ちの「3 秒変化なし」の打ち切りは `is_resolving` を見ないので、演出が 3 秒を超えて state が変わらないとき（協力プレイの投票の演出など）は、`is_resolving: true` のまま `settled: true, changed: false` で返り得る。読み手は応答の state の `is_resolving` も確かめる。

### 解放済みの戦闘生成 pool（追加、schema 3）

`player.generation_pool` は単独プレイとマルチのローカル `player` に入る。
`BuildPlayerState` と同じ snapshot で、その Player 自身の `UnlockState` と `RunState` を使う。
対象の照合用に `player.character_id` / `player.player_id`、`run.player_count` /
`run.card_multiplayer_constraint` も追加した。ID は表示名や配列添字ではない。

```jsonc
"generation_pool": {
  "character_id": "IRONCLAD",
  "player_id": "1", // Player.NetId.ToString()
  "players": 1,
  "multiplayer_constraint": "SingleplayerOnly",
  "known": true,
  "cards": [ { "id": "UPPERCUT", "type": "Attack" } ], // 例示。実際には全候補
  "game_assembly_sha256": "370a9fc5e3067839d4007b17d976cdb27a4f6ae9f9aa6714471c1ca5db77f76d",
  "filter_version": 2,
  "filter_source": "CardPoolModel.GetUnlockedCards(Player.UnlockState,IRunState.CardMultiplayerConstraint);CardFactory.FilterForRun;CardFactory.FilterForCombat;OrobicAcid.OnUse:Attack,Skill,Power"
}
```

オロビックの酸液（`OrobicAcid.OnUse`）は、キャラの解放済み pool を型ごとに
`CardFactory.GetDistinctForCombat` へ渡す。v0.114.0 の `GetDistinctForCombat` は
private な `CardFactory.FilterForRun`（`c.IsAllowedInRun(runState)`）→ `FilterForCombat` の順に絞ってから抽選する。
この欄は `GetUnlockedCards` の結果に、本体の public な `CardModel.IsAllowedInRun(player.RunState)`、
`CardFactory.FilterForCombat`、Attack/Skill/Power の型 filter を適用し、ID の昇順で出す。
`IsAllowedInRun` は人数（2 人以上で SingleplayerOnly、1 人以下で MultiplayerOnly を除く）と、
`GameMode.Blitz` のとき `IsAllowedInBlitz` が false の札を除く。MOD は条件を写さず本体の判定を呼ぶので、
state にゲームモードが無くても Blitz の除外は反映される。
抽選、戦闘カード作成、RNG の読み取りはしない。ID と型だけを載せ、本文・コストは複製しない。
`game_assembly_sha256` は実際にロードした `CardModel` の assembly ファイルから初回に計算して保持する。

`filter_version` はこの pool 契約の版であり、state の schema とは別。
**版 2 は候補の条件の意味を変えた**（版 1 は人数の条件だけを MOD に写し、`filter_source` に
`CardFactory.FilterForPlayerCount` と書いていた。v0.114.0 の本体の `FilterForRun` とは Blitz の条件が違う）。
利用側は `filter_version` と `filter_source` の完全一致で契約を判定し、版 1 の観測を版 2 として扱わない。
利用側はこの契約を `filter_version` で判定する。`filter_version` が変わる更新でも、state の `schema` は
[通常の規則](#common-top-level-fields)で動かす（項目の追加は MINOR、既存の項目の意味・形の変更は MAJOR）。
非推奨の整数 `schema_version` は 12 で固定している（版 2 のときも上げなかった）。

取得中に例外が出た場合は `known: false, cards: []` と `reason`（例外の型とメッセージ）、
state の `warnings` を返す。取得前に失敗したメタデータは欠落しうる。部分一覧を known=true にしない。
旧 MOD にはこの欄が無い。取得不能と空一覧を同一視せず、欄の存在を検出すること。
Markdown は単独・マルチのローカル player について件数・人数、または unknown と理由の1行だけを出す。

出典は v0.114.0 のデコンパイル `sts2-ae309f85` の `OrobicAcid.OnUse`、`CardPoolModel.GetUnlockedCards`、
`CardFactory.GetDistinctForCombat` / `FilterForRun` / `FilterForCombat`、`CardModel.IsAllowedInRun` / `IsAllowedInBlitz`。
これは discovered_cards とは別の情報。
`NCardLibraryGrid.GetCardVisibility` は profile の解放条件と発見条件を分け、解放済みでも未発見なら
NotSeen にする。図鑑がこのラン固有の候補ID一覧をそのまま見せるとは言えない。
解放対象札は各 Epoch の `QueueUnlocks` → `NTimelineScreen.QueueCardUnlock` →
`NUnlockCardsScreen.Open` で表示される。保存ランの `Player.UnlockState` は profile の現在値と
異なりうる（`UnlockState` の契約、`Player.FromSerializable`）。未来の抽選結果・山札順は含まない。

#### 何でも屋の生成候補（`player.colorless_generation_pool`、追加。filter_version 2）

戦闘中の単独・マルチのローカル `player` に、何でも屋（`JackOfAllTrades.OnPlay`）の抽選前の候補を出す。
戦闘外・旧 MOD では省略する。形は `generation_pool` と同じ（`character_id` / `player_id` / `players` /
`multiplayer_constraint` / `known` / `cards` / `game_assembly_sha256` / `filter_version` / `filter_source`、失敗時 `reason`）。

```jsonc
"colorless_generation_pool": {
  "known": true,
  "cards": [ { "id": "FLASH_OF_STEEL", "type": "Attack" } ], // 例示。実際には全候補
  "filter_version": 2,
  "filter_source": "ColorlessCardPool.GetUnlockedCards(Player.UnlockState,IRunState.CardMultiplayerConstraint);CardFactory.FilterForRun;CardFactory.FilterForCombat;JackOfAllTrades.OnPlay:ExcludeSelf"
  // character_id / player_id / players / multiplayer_constraint / game_assembly_sha256 も同じ
}
```

`ModelDb.CardPool<ColorlessCardPool>().GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint)`
から `JackOfAllTrades` 自身を除き（`OnPlay` の `where !(c is JackOfAllTrades)`）、
`CardModel.IsAllowedInRun` → `CardFactory.FilterForCombat` を通した ID の昇順。何でも屋は型で絞らないので
型の filter はかけない。通常モードでは解放済みの `MY_SHINIES` を含み、Blitz では本体の判定で除かれる。
失敗時の契約・抽選をしないことは `generation_pool` と同じ（warning のパスは `player.colorless_generation_pool`）。
Markdown は `Colorless generation pool: N cards` または unknown と理由の 1 行。
解放済み一覧の `unlocked_pools.colorless_cards`（後段の filter 前）は従来どおり残す。
出典は `sts2-ae309f85` の `JackOfAllTrades.OnPlay`、上記の `CardFactory` / `CardModel` のメソッド。

#### 何でも屋+ の使用前の通知元（schema 1.20.0）

`player.jack_observation_context` はローカルの実手札に強化済みの `JackOfAllTrades` があり、
`monster` / `elite` / `boss` で本人が入力できるタイミングのスナップショット。
手番の段階、行動キュー・実行中の行動、手札の操作・選択、オーバーレイを三択ポーションと同じガードで確認する。
主敵の生存を確認してから `CombatManager.ShouldSkipCombatEffect` を読み、true なら省略する。
主敵の生存が確認できない場面では、戦闘終了を判定する hook に入る可能性があるため、この getter を読まずに未観測を返す。

| キー | 値 |
|---|---|
| `version` | `1` |
| `known` / `unavailable_reasons` | 両列を取得・照合できたときは `true` と空配列。取得不能なら `false` と理由コードの配列 |
| `owner_player_id` | ローカルの `player.player_id` と同じ NetId 文字列 |
| `attempt_id` | 同じ戦闘の `battle.attempt_identity.attempt_id`。取得不能は null |
| `game_assembly_sha256` | 本体 DLL の SHA-256。取得不能は null |
| `should_skip_combat_effect` | `false`、または読んでいない場合は null |
| `combat` / `run` | それぞれ `{listener_count, models}`。未観測では両方 null。既知の空列は `{listener_count: 0, models: []}` |

`models[]` の各行は `{category, id, concrete_type, count}`。同じ具象型・同じ `AbstractModel.Id` をまとめ、
`id` に実モデルの `Id.Entry`、`concrete_type` に完全修飾型名、`count` に列内の出現数を出す。
`category` は `power`、`monster`、`relic`、`potion`、`orb`、`card`、`affliction`、
`enchantment`、`modifier`、`badge`、`run_model`、`dominion` のいずれか。
行は `category`、`id`、`concrete_type` の ordinal 昇順。各行の `count` の和が `listener_count` になる。

`CombatState.IterateHookListeners / Contains` が集める、戦闘中のパワー・モンスターと、活動中のプレイヤーの
溶けていないレリック・瓶・オーブ・5 パイルの札と付加、適用中の修飾子等が `combat` に入る。
`RunState.IterateHookListeners(combat) / Contains` が集める恒久デッキの有効な札とエンチャント、および
その後に列挙される戦闘側の全個体が `run` に入る。空き瓶枠は列に入らない。段に対応するスコープを参照する。
既知は現在の列の完全性を表す。プレイ中に加わるモデルや個々の通知の実行・結果は、
`battle.combat_log` と `player.combat_history.card_resolution_events` に記録された実行後の観測で確認する。

監査済み DLL と本人・戦闘・ランの所属を照合する。主な欠測理由は次の通り。どの失敗でも両列を null にする。

| 理由コード | 条件 |
|---|---|
| `unaudited_game_assembly` / `combat_attempt_unavailable` | 未監査の DLL、または同じ戦闘の試行を確認できない |
| `no_living_primary_enemy` | 生存中の主敵がいない |
| `owner_or_hand_mismatch` / `run_or_combat_players_mismatch` | 所有者・手札・戦闘・ランの所属に不一致がある |
| `external_hook_subscribers` | `CountModHookSubscribers` が run / combat の外部購読を検出した |
| `external_listener_model` / `unclassified_listener_model` | ゲーム assembly 外のモデル、または分類できないモデルがある |
| `listener_identity_mismatch` / `run_combat_listeners_mismatch` | 型と ID、または両スコープの戦闘個体が一致しない |
| `*_read_failed` | 読取中の例外。列挙は `combat_listener_read_failed` / `run_listener_read_failed` で区別する |

ゲームの通知・生成・抽選を実行せず、個体順・位置・UID・山札順・将来の生成結果は公開しない。

#### 豊穣+ の使用前の観測（schema 2.5.0）

`player.abundance_observation_context` は `monster` / `elite` / `boss` の安定したプレイヤー入力で、
実手札に強化済みの `Abundance` 個体があるときに出る。未強化札、プレビュー、手札外の札は対象外。
本人のプレイ段階、行動キュー、実行中の行動、手札の操作・選択、オーバーレイを何でも屋+ と同じガードで確認する。
入力待ちの条件を満たさないときや、`CombatManager.ShouldSkipCombatEffect` が true のときはキーを省略する。
安定入力の判定やその後の照合・読取に失敗した場合は、理由付きの未観測を返す。

| キー | 値 |
|---|---|
| `version` | `1` |
| `known` / `unavailable_reasons` | 全項目を読めたときは `true` と空配列。読取・照合に失敗したときは `false` と理由コードの配列 |
| `owner_player_id` | `player.player_id` と同じ所有者の NetId 文字列 |
| `attempt_id` | 同じ戦闘の `battle.attempt_identity.attempt_id`。取得できなければ null |
| `game_assembly_sha256` | ゲーム DLL の SHA-256。取得できなければ null |
| `should_skip_combat_effect` | `false`、または未読なら null。生存中の主敵を確かめてから読む |
| `combat` / `run` | 何でも屋+ と同じ `{listener_count, models}`。各行は `{category, id, concrete_type, count}` |
| `parent_costs` | 実手札の UID をキーにした `{energy_to_spend, stars_to_spend}` の辞書。各費用は非負整数 |
| `normal_selection_path` | 通常のローカル選択経路なら `true`、迂回する条件が確認できたときは `false` |

`CombatState.IterateHookListeners()` が返す戦闘の列には、適用中の修飾子、バッジ、ランモデル、支配も含まれる。
`RunState.IterateHookListeners(combat)` が返すランの列には、戦闘側の全個体と恒久デッキの札・エンチャントが入る。
集計から個体の列挙順、恒久デッキ内の位置、山札順は分からない。`ModHelper._combatHookSubscribers` /
`_runHookSubscribers` から外部購読数を検査してから列を読む。列にゲーム DLL 外の型があれば未観測になる。

`parent_costs` は手札行の UID が付いた同一参照について、`CardEnergyCost.GetAmountToSpend()` と
`CardModel.GetStarCostWithModifiers()` を読む。星支払いは 0 未満を 0 に丸める。
エナジーの通常段・Late 段と星の補正は、ゲーム DLL と各実効実装を照合してから読む。
値は超過エナジーの星払いへの換算前で、初版の先行判定に使えるのは非 X で両方 0 の場合に限る。
使用や支払いの可否と通知の影響は、費用とは別に確認が要る。

`normal_selection_path` は `LocalContext.IsMe(player)` が true、`RunManager.Instance.NetService.Type` が
Singleplayer / Host / Client のいずれかで、プレイヤーの selector スタック、test selector、
local selector、および `TestRngInjector._combatCardGenerationOverride` に設定がないときに true になる。
既存のスタックスロットだけを調べる。未作成のスロットは空で、照会で作成しない。
override は有無だけを読み、内容・seed は公開しない。実際に開いた画面と提示札は使用後の `card_select` で確認する。

`known=false` では `combat`、`run`、`parent_costs`、`normal_selection_path` がすべて null になり、
部分的に読めた集計や費用は返さない。何でも屋+ と共通の理由コードに加え、
`parent_uid_unavailable`（同一個体に登録済みの UID がない、または重複）、
`x_cost_unsupported`（X 費用）、`unaudited_cost_modifier`（未監査の費用補正）、
`parent_cost_read_failed`、`selection_path_read_failed`（各読取中の例外）がある。
読取時に支払い、再演の計算や通知、札の作成・強化・選択・抽選は行わない。

#### 発見の使用前の観測（schema 2.6.0）

`player.discovery_observation_context` は `monster` / `elite` / `boss` の安定したプレイヤー入力で、
手札に実物の mutable な `Discovery` があるときに出る。基本版も強化版も対象で、プレビューと手札外の個体は除く。
対象なし、選択画面、安定入力の条件を満たさないとき、`ShouldSkipCombatEffect` が true のときはキーを省略する。
安定入力の判定やその後の照合・読取に失敗した場合は、理由付きの未観測を返す。

| キー | 値 |
|---|---|
| `version` | `1` |
| `known` / `unavailable_reasons` | 観測できたときは `true` と空配列。失敗時は `false` と理由コードの配列 |
| `owner_player_id` | `player.player_id` と同じ NetId 文字列 |
| `attempt_id` | `battle.attempt_identity.attempt_id`。未読または取得できないときは null |
| `game_assembly_sha256` | ゲーム DLL の SHA-256。未読または取得できないときは null |
| `should_skip_combat_effect` | `false`。生存中の主敵を確かめてから読み、未読なら null |
| `combat` / `run` | 何でも屋+・豊穣+ と同じ `{listener_count, models}`。各行は `{category, id, concrete_type, count}` |
| `parents` | 実手札の登録済み UID ごとの `{energy_to_spend, stars_to_spend, normal_selection_path}` |

通知元は `CombatState.IterateHookListeners()` と `RunState.IterateHookListeners(combat)` の実列から集計する。
ラン側に戦闘側の全個体が含まれることを参照と多重度で照合する。恒久デッキの個体順や山札順は公開しない。
試行・所有者・DLL の照合、外部購読者・モデルの検査は何でも屋+・豊穣+ と共通。同じ状態読取内で集計を共有する。

費用は手札での参照の一意性、戦闘への登録と既登録 UID、非 X、費用補正の実装を検査してから、
`CardEnergyCost.GetAmountToSpend()` と `max(0, CardModel.GetStarCostWithModifiers())` を読む。
値は超過エナジーの星払いへの換算前の非負整数。ゲームへの支払い・再演回数の計算・結果パイルの試算は行わない。

`normal_selection_path` は豊穣+ と同じ共有条件に加え、その親の `Discovery._mockSelectedCard` が null のときに true。
共有条件はローカル所有者、Singleplayer / Host / Client の入力サービス、プレイヤー・test・local selector と
生成 override の不在。条件が判明して偽なら該当する UID の値は false。mock は個体ごとに評価する。
上書きの有無だけを読み、上書き先やリストの要素、乱数、次の提示札は公開しない。
候補が存在するか、実際に画面が開いたか、表示された候補と skip の可否は別途確認する。

`known=false` では `combat` / `run` / `parents` はすべて null。部分的に読めた費用や選択経路は返さない。
理由コードは何でも屋+・豊穣+ と共通で、UID 未登録・重複は `parent_uid_unavailable`、X 費用は
`x_cost_unsupported`、未監査の費用補正は `unaudited_cost_modifier`、費用・選択経路の読取失敗は
`parent_cost_read_failed` / `selection_path_read_failed`。
出典は `sts2-ae309f85` の上記列挙と `CombatManager.ShouldSkipCombatEffect / IsCombatEnding`、
`AbstractModel.Id / ModelDb.GetId`、`JackOfAllTrades.OnPlay`、`CardPileCmd.AddGeneratedCardsToCombat / Add`。

#### 無色ポーションの母集団（schema 1.18.0）

`player.colorless_potion_generation_pool` は、ローカル `player` が `COLORLESS_POTION` を持つ戦闘中に付く。
形・欠測時の `known: false, cards: [], reason` と warning は `generation_pool` と同じ。warning のパスは
`player.colorless_potion_generation_pool`。正常時は `known: true` と ID の ordinal 昇順の `cards`（`id` と `type`）を返し、
候補ゼロは `known: true, cards: []`。

- `filter_version` は `2`。照合用の `filter_source` は
  `ColorlessCardPool.GetUnlockedCards(Player.UnlockState,IRunState.CardMultiplayerConstraint);CardFactory.FilterForRun;CardFactory.FilterForCombat;ColorlessPotion.OnUse`。
- `ColorlessPotion.OnUse` の対象がこの player の場合の母集団。対象 player の `UnlockState` と人数制約で
  `ColorlessCardPool.GetUnlockedCards` を呼び、`CardModel.IsAllowedInRun` → `CardFactory.FilterForCombat` を適用する。
  解放済みで本体の条件を通る `JACK_OF_ALL_TRADES` を含む。型は全型。利用側は `player_id`・`character_id`・
  `players`・`multiplayer_constraint`・`game_assembly_sha256` とフィルターの版・出典を照合する。
  マルチで別人を対象とする使用の母集団はその対象本人の解放状態に依存する。
- 出典は `sts2-ae309f85` の `ColorlessPotion.OnUse`、`ColorlessCardPool.FilterThroughEpochs`、
  `CardPoolModel.GetUnlockedCards`、`CardFactory.GetDistinctForCombat / FilterForRun / FilterForCombat`。

#### 三択ポーションの飲用前通知（schema 1.18.0）

`player.choice_potion_context` はローカル `player` が `ATTACK_POTION`、`SKILL_POTION`、`POWER_POTION`、
`COLORLESS_POTION` のいずれかを持つ安定した戦闘の Play 入力で、既存の介入源がある場合、またはその有無の観測に失敗した場合に付く。
欄の欠落を空列と解釈できるのは、固定 DLL と公開状態を使って利用側が無作用を確認できた場合に限る。
対象の使用可否は同じ state の `potions[].can_use_now`・`valid_target_entity_ids` で確認する。

- `version: 1`、`known`（全 slot で既存の列を扱えるか）、`owner_player_id`、
  `game_assembly_sha256`、`should_skip_combat_effect`、`slots` を返す。対象全体の読取に失敗すると
  `known: false, slots: null` と `unavailable_reasons`、warning を返す。失敗段より後のメタデータは省略される。
  固定 DLL と異なる場合、owner を照合できない場合、未識別の `ModHelper` 購読がある場合もこの契約に従う。
  購読を検出したこの reader は購読関数を実行せずに戻る。
- `slots[]` は現物の `slot` 昇順。各行は `slot`、`potion_id`、`known`、`pick_known`、`skip_known`、
  `notifications`、`unavailable_reasons` を持つ。瓶の所有者は `owner_player_id`。候補を受け取る対象は
  `use_potion` の対象で決まる。各列は `PotionModel.RemoveBeforeUse` が空ける当該 slot の現物だけを除いた時点の
  既存の列で、他の所持瓶は同じ ID でも列に残る。
- `notifications[]` は下表の順。各段は `notification`、`scope`（`run` / `combat`）、`pick_only`、
  `listener_count`（その範囲の全モデル数）、`listeners` を持つ。 `run` は
  `RunState.IterateHookListeners(combat)`、`combat` は `CombatState.IterateHookListeners()`。
  `CombatManager.ShouldSkipCombatEffect` が true のときは combat 側だけを空列とする。
- `listeners[]` は既存の有効な override の個体。 `model_id`、`model_type`、`declared_by`、`kind`、
  既存の `continuation_context` と同じ所有者・戦闘 ID・札の UID と pile 等を持つ。0 始まりの
  `order` は、候補個体が加わる前の列の位置。山札の個体は `order: null` と `order_group: "draw_pile"`、
  `order_group_start`、`order_group_owner_player_id` を持ち、UID の ordinal 昇順で並ぶ。コスト補正の
  問い合わせを避けるため、この欄の山札の行は UID だけで並べる。
- 既存のポーション handler に結べる行は `supported: true` と `owner_index`（レリック列またはパワー列の添字）を持つ。
  `BeltBuckle.AfterPotionUsed` はベルト残数と既存の `relics[].combat_state.dexterity_applied`、
  `ReptileTrinket.AfterPotionUsed` は瓶の所有者、`SurroundedPower.BeforePotionUsed` は既存の向きと対象のパワーを参照する。
  未対応・照合不能・山札内の順が欠測の行は `supported: false` と段・ID を含む理由を返し、該当する pick / skip の
  `*_known` を false にする。pick 専用の欠測だけなら skip の値は維持する。
- `*_known` は既存の介入源の契約。候補自身の override、前段の効果による追加・除去・並べ替え、再帰的な通知は
  枝ごとに解決する。後続列が確定できない枝は未評価とし、安定入力で読んだ列をそのまま後続に適用しない。
  提示後の候補と実際の解決は `card_select.continuation_context`・`choice_source.await_chain`・
  `decision_context`・`battle.combat_log`・`player.combat_history.card_resolution_events` から読む。

| `notification` | 範囲 | 条件 |
|---|---|---|
| `before_potion_used` | run | 瓶が消費された後、本文の前 |
| `after_card_entered_combat` | combat | pick の入場 |
| `after_card_changed_piles` | run | pick の Hand / Discard への追加 |
| `after_card_changed_piles_late` | run | 通常段に続く pick の Late |
| `after_card_generated_for_combat` | combat | pick の生成 |
| `after_potion_used` | run | 本文が終わり所有者が生存している場合 |
| `after_hand_emptied` | combat | 同じ戦闘で処理が終わり所有者の手札が空の場合 |

固定 DLL の override の監査対象を下表に示す。テストは `AbstractModel` の各シグネチャの実装宣言元が
表の集合と一致することを DLL に対して検査する。既存の同一個体に限る効果、Deck に置いたときの効果、
音楽更新は三択の直接の介入源から外す。型指定の3本と固定版の `ColorlessCardPool.GenerateAllCards` が扱う札は
Attack / Skill / Power。 `TokenCardPool` の `Soul`・`SovereignBlade` と `StatusCardPool` の `Wither`・`Sadness` は候補外。

| メソッド | 宣言元と発動条件の根拠 |
|---|---|
| `BeforePotionUsed` | `SurroundedPower` は瓶の所有者と対象の `BackAttackLeftPower` / `BackAttackRightPower` を見る |
| `AfterCardEnteredCombat` | `BansheesCry`・`Flatten`・`Midnight`・`Pinpoint`・`Stomp` は自身、`Hexed` は親の札の入場を判定。 `GhostSeed`・`HexPower`・`RingingPower`・`SmoggyPower`・`TangledPower` は所有者や札の条件に従って効果を付ける。 `GalvanicPower` は Power、`VitalSparkPower` は Skill、`SwordSagePower` は `TryAddReplays` で対象札を判定 |
| `AfterCardChangedPiles` | `SovereignBlade`・`SpoilsMap` は自身の移動。 `BingBong`・`BookOfFiveRings`・`DarkstonePeriapt`・`Hoarder`・`LuckyFysh` は Deck への移動。 `MockRecordCardChangedPilesPower`・`MockResetCombatOnShufflePower` は試験用モデル |
| `AfterCardChangedPilesLate` | `SoulFysh` は `Beckon` が手札にあるかで音楽を変える |
| `AfterCardGeneratedForCombat` | `Aeonglass` は `Wither`、`AllIsWellPower` と `Fertilizer` は `Sadness`、`SoulboundPower` は `Soul`。 `ArsenalPower`・`PillarOfCreationPower`・`Regalite` は生成者を確認する（`Regalite` は手番中の使用済み判定も持つ）。 `RocketPunch`・`SmokestackPower`・`TrashToTreasurePower` は Status と生成者を判定 |
| `AfterPotionUsed` | `BeltBuckle` はベルトが空のとき、`ReptileTrinket` は自身の所有者が使ったとき |
| `AfterHandEmptied` | `UnceasingTop` は自身の所有者と手番の段階を判定 |

出典は `sts2-ae309f85` の表にあるモデルの各メソッド、`PotionModel.OnUseWrapper / RemoveBeforeUse`、
`CardPileCmd.AddGeneratedCardsToCombat / Add`、`Hook` の各通知、`CombatManager.CheckForEmptyHand /
ShouldSkipCombatEffect / IsCombatEnding`。新しい reader はゲームの通知・カード生成・抽選を実行せず、
山札の引く順、RNG、将来提示される札の個体を公開しない。

#### スプラッシュの生成候補（`player.other_character_attack_generation_pool`、schema 1.5.0。filter_version 2）

戦闘中の単独・マルチのローカル `player` に、スプラッシュ（`Splash.OnPlay`）の抽選前の候補を出す。
戦闘外・旧 MOD では省略する。形は `generation_pool` と同じ（`character_id` / `player_id` / `players` /
`multiplayer_constraint` / `known` / `cards` / `game_assembly_sha256` / `filter_version` / `filter_source`、失敗時 `reason`）。

```jsonc
"other_character_attack_generation_pool": {
  "known": true,
  "cards": [ { "id": "SWEEPING_BEAM", "type": "Attack" } ], // 例示。実際には全候補
  "filter_version": 2,
  "filter_source": "UnlockState.CharacterCardPools(Character.CardPool removed when Count>1).GetUnlockedCards(Player.UnlockState,IRunState.CardMultiplayerConstraint);CardFactory.FilterForRun;CardFactory.FilterForCombat;Splash.OnPlay:Attack"
}
```

`Splash.OnPlay` と同じく `player.UnlockState.CharacterCardPools` を列挙し、2 つ以上あれば自キャラの
`player.Character.CardPool` を除く（1 つだけなら除かない）。各 pool の
`GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint)` から `Type == Attack` の札を、
`CardFactory.GetDistinctForCombat` と同じく `CardModel.IsAllowedInRun`（= private の `FilterForRun`）→
`CardFactory.FilterForCombat` に通した ID の昇順。スプラッシュはここから 3 枚を `Rng.CombatCardGeneration` で
抽選し、強化版なら 3 枚とも強化して choose-a-card に出す。その抽選・強化・結果は出さない（候補の集合だけ）。
解放済みのキャラは図鑑・キャラ選択で見え、各 pool の解放済みの札も公開の情報なので、集合は人間が見える範囲で決まる。
失敗時の契約・抽選をしないことは `generation_pool` と同じ（warning のパスは `player.other_character_attack_generation_pool`）。
Markdown は `Other-character attack pool: N cards` または unknown と理由の 1 行。
出典は `sts2-ae309f85` の `Splash.OnPlay`、`UnlockState.CharacterCardPools`、`CardFactory.GetDistinctForCombat` /
`FilterForCombat`、`CardModel.IsAllowedInRun`。契約試験は [`tests/GenerationPoolContract`](../tests/GenerationPoolContract/README.md)。

#### エントロピーの変化の候補（`player.transformation_options`、schema 1.5.0）

戦闘中の単独・マルチのローカル `player` に、エントロピー（`EntropyPower`）が手番の初めに変化させうる札ごとの、
変化先の候補を出す。**エントロピーの戦闘だけ**（`player.Creature.Powers` に `EntropyPower` がある、または
戦闘のパイルのどれかに `Entropy` の札がある）。それ以外の戦闘・戦闘外・旧 MOD では省略する。

```jsonc
"transformation_options": {
  "known": true,
  "source": "EntropyPower.AfterPlayerTurnStart;CardCmd.TransformToRandom;CardTransformation(original).IsInCombat=original.CombatState!=null;CardFactory.GetDefaultTransformationOptions(original,isInCombat)",
  "cards": [
    { "id": "DEFEND_IRONCLAD", "uids": ["DEFEND_IRONCLAD#1", "DEFEND_IRONCLAD#3"], "options": ["ANGER", "ASHEN_STRIKE", "..."] },
    { "id": "BURN", "uids": ["BURN#9"], "options": null, "reason": "InvalidOperationException: All transformation options provided are invalid! …" }
  ]
}
```

- 経路: `EntropyPower.AfterPlayerTurnStart` → `CardSelectCmd.FromHand`（手札から `Amount` 枚）→ 選んだ札ごとに
  `CardCmd.TransformToRandom(item, Rng.CombatCardGeneration)` → `CardTransformation(original)`（候補の指定なし、
  `IsInCombat = original.CombatState != null`）→ `CardFactory.CreateRandomCardForTransform` →
  `GetDefaultTransformationOptions(original, isInCombat)` から 1 枚。MOD はこの `GetDefaultTransformationOptions` を
  各札に対して同じ引数で呼んだ結果（ID）を出す。条件（元の札の pool、Quest・Event・Ancient・Token なら無色の pool、
  元が Status・Curse でなければ Common・Uncommon・Rare だけ、戦闘中は `CanBeGeneratedInCombat`、自分と同じ ID を除く、
  `FilterForRun`）は本体のメソッドの中にあり、MOD には写さない。
- 対象は所有者の戦闘のパイル（`PlayerCombatState.AllPiles`: 手札・山札・捨て札・廃棄札・Play）のすべての札。
  手番の初めの手札は引くまで分からないので、引きうる札をすべて出す。同じ ID で候補も同じ札は 1 行にまとめ、
  `uids` はその個体の uid の**序数順**（山札の順は出さない）。同じ ID でも候補が違えば別の行。行は ID の昇順。
- `options` は重複を除いた ID の昇順。本体が候補なしで例外を投げる札は `options: null` と `reason`
  （本体の変化もその札では例外になる）。これは正常な状態なので warning にしない。
- 列挙そのものの失敗は `known: false`・`cards: []`・`reason`、warning `player.transformation_options`。
- 抽選・`CardCmd.Transform`・乱数は呼ばない。候補の集合は元の札の pool・解放状態・ランから決まる公開の情報で、
  どの札に変わるか（抽選の結果）は出さない。
- Markdown は `Transformation options (Entropy): DEFEND_IRONCLAD 70, …`（ID と候補の数）の 1 行。
出典は `sts2-ae309f85` の `EntropyPower.AfterPlayerTurnStart`、`CardCmd.TransformToRandom` / `Transform`、
`CardTransformation`、`CardFactory.CreateRandomCardForTransform` / `GetDefaultTransformationOptions` /
`GetFilteredTransformationOptions`、`PlayerCombatState.AllPiles`。契約試験は [`tests/ChoiceSourceContract`](../tests/ChoiceSourceContract/README.md)。

#### ポーションの生成候補（`player.potion_generation_pool`、schema 1.10.0）

単独・マルチのローカル `player` に、ランダムなポーションを作るときの候補を出す（戦闘の内外とも）。
`PotionFactory.GetPotionOptions(player)`（キャラのポーションの pool と共有の pool の解放済み）を本体の public static
メソッドでそのまま呼び、条件を MOD に写さない。`CreateRandomPotionsOutOfCombat` はこの一覧から、`CreateRandomPotionInCombat` は
さらに `CanBeGeneratedInCombat` のものから、レアリティの抽選（`PotionFactory` の確率）で選ぶ（錬金術・エントロピーの醸造など）。

```jsonc
"potion_generation_pool": {
  "known": true,
  "source": "PotionFactory.GetPotionOptions(Player)=Character.PotionPool.GetUnlockedPotions(UnlockState)+SharedPotionPool.GetUnlockedPotions(UnlockState)",
  "character_id": "IRONCLAD",
  "player_id": "1",
  "potions": [
    { "id": "ATTACK_POTION", "rarity": "Common", "can_be_generated_in_combat": true },
    { "id": "BLOOD_POTION", "rarity": "Common", "can_be_generated_in_combat": false }
  ]
}
```

- `potions` は ID の序数順。抽選の結果・乱数・重みの値は出さない。読めなければ `known: false` と `reason`（warning は
  `player.potion_generation_pool`）。
- 出典は `sts2-ae309f85` の `PotionFactory.GetPotionOptions` / `CreateRandomPotionsOutOfCombat` / `CreateRandomPotionInCombat`、
  `PotionModel.CanBeGeneratedInCombat`。

#### エントロピー醸造（`player.entropic_brew_pool`、schema 1.13.0）

戦闘中にローカルプレイヤーが `ENTROPIC_BREW` を所持するときに出す。マルチでもその `player` のベルトと抽選候補を表す。別のプレイヤーを対象にしたときの抽選元はそのプレイヤー自身の pool（`EntropicBrew.OnUse`）。

| キー | 意味 |
| --- | --- |
| `known`, `unavailable_reasons` | 抽選母集団と抽選規則の検査結果。読めない入力があれば `false` と項目別の理由。候補の本文、枠の可否、listener の読取結果は各行や各欄で確認する |
| `filter_version`, `filter_source`, `game_assembly_sha256` | 生成契約の版 1、使用する本体メソッド、実際に読み込んだ DLL の SHA-256。規則を照合済みの DLL は v0.114.0 の `sts2-ae309f85` |
| `player_id`, `character_id`, `players` | 候補の所有者・キャラ・参加人数。所有者は `RunState.Players` の同一参照で、同じ `NetId` の参加者が一人であることを確かめる |
| `rarity_thresholds` | `Rare: 0.1`, `Uncommon: 0.35`, `Common: 1` の累積上限。 `order: ["Rare", "Uncommon", "Common"]`、`comparison: "first_upper_bound_inclusive"`、`precision: "float32"`。 `within_rarity: "uniform_by_occurrence"`、`between_slots: "with_replacement"` |
| `options` | `PotionFactory.GetPotionOptions(player)` の全要素を ID の序数順で出す。同一 ID の複数要素も残し、`unlocked_pools.potions.character` と `shared` の連結と多重集合で照合する。解放済み 0 件の群は空列。読取不能な列は `null`。正の質量を持つレアリティに候補がなければ、候補列を残して `known: false` |
| `options[]` | `id`・`rarity`・`usage`・`target_type`・`name`・`description`・`vars`・`slot_verdicts`。レアリティ・使用区分・対象は本体の列挙名。表示は所有者を設定した分離済みの `PotionModel.ToMutable` で読み、`vars` は所持行と同じ `DynamicVars` の数値 `BaseValue`（文字列変数を除く）。項目の失敗は当該項目の `null` と理由を残す |
| `preview` | 仮定の適用範囲と `combat_id`（出来事の通し列と同じ戦闘 ID）・`floor`・`round`・所有者の `turn_number`、`slots[]`。空き枠と所持枠を全て列挙する。各枠の `current_potion_id` は空なら `null`、`requires` は `empty` または `remove_used_potion`。前提を読めない場合は `unavailable_reason` または pool の項目別理由 |
| `options[].slot_verdicts[]` | 同じ判定の物理枠を `slots: [番号, ...]` でまとめる。各判定は `can_use_if_generated`・`can_use_if_generated_reason`・`valid_target_entity_ids`・`target_optional`。可否は `true` / `false` / `null`（未観測）。不許可と対象不要の可に空列、未観測には `null` と `unavailable_detail` |
| `listeners` | `known`・`unavailable_reasons` と `notifications`。通知は `before_potion_used`・`should_procure_potion`・`after_potion_procured`・`after_potion_used`。各列は観測時点の `RunState.IterateHookListeners(combatState)` に含まれる override を実順に並べたもの。空列は有効な override がない通知 |

`EntropicBrew.OnUse` は戦闘中も `PotionFactory.CreateRandomPotionOutOfCombat` を 1 枠ずつ呼ぶ。群分けは `PotionFactory.CreateRandomPotions` の単精度の比較と
`Rng.NextItem` が使う要素の添字に従う。公称の群質量は Rare 0.10、Uncommon 0.25、Common 0.65。実際の取得は `PotionCmd.TryToProcure` と `Player.AddPotionInternal` が行う。
MOD が読むのは抽選前の入力と公開済みの値。乱数器・抽選結果の先読み・取得操作は契約の対象外。

枠の可否は、同じ戦闘と所有者のプレイ段階で、新品が指定枠に入り、解決後も権限と対象条件が観測時点と同じ場合に使える。
`NPotionHolder.RemoveUsedPotion` が占有枠の無効化を解除し、`AddPotion` は枠のフラグを維持する。空き枠には現在のフラグを使う。
新品は未キューで、旧瓶の popup の判定は引き継がない。権限・ロック・使用区分・対象判定は所持行と同じ読取
（`Player.CanUseOrRemovePotions`、`RunManager.IsPotionUseLocked`、`NPotionPopup.CanEnableUseButton`、
`PotionModel.PassesCustomUsabilityCheck` / `IsValidTarget`、`NTargetManager` の対象規則、`Hook.ShouldAllowTargeting` と `Creature.IsHittable`）。
一時停止中、解決中、選択中、未知の listener、空手札で有効な `UnceasingTop` の追加ドローがありうる場合は、可否が未観測になる。
枝で対象・ノードの操作可否・所有者の権限・手番等が変わった場合は再観測が必要。実送信は現物の holder と照合する `use_potion(expected_potion_id=...)` を使う。

通知列の各行には `model_id`・`model_type`・`declared_by`・`kind`・所有者の ID と `owner_index`（所有者のレリック列またはパワー列の添字）が入る。
`order` は観測時の本体の列挙位置。既知の override は `SurroundedPower.BeforePotionUsed`、`Sozu.ShouldProcurePotion`、
`BeltBuckle.AfterPotionProcured / AfterPotionUsed`、`ReptileTrinket.AfterPotionUsed`。溶融レリックは本体の `CombatState.IterateHookListeners` が除く。
`ShouldProcurePotion` は最初の拒否で止まる。列は発火前の入力で、発火後の事実は既存の `battle.combat_log` に残る。
未同定の override や外部購読があれば `known: false` と理由を出す。山札の listener には `order: null` と公開順を使う。

### 戦闘中の解放済み pool（追加、schema 3）

戦闘中のローカル `player.unlocked_pools` に、解放済みのモデル ID (`Id.Entry`) の一覧を追加する。
単独・マルチとも同じ Player Object に出し、戦闘外・旧 MOD では省略する。

```jsonc
"unlocked_pools": {
  "colorless_cards": [ /* 無色カードの ID */ ],
  "character_cards": [ /* 所有キャラのカード ID */ ],
  "potions": {
    "character": [ /* 所有キャラのポーション ID */ ],
    "shared": [ /* 共有 pool のポーション ID */ ]
  }
}
```

すべての配列は ID の ordinal 昇順。解放条件や multiplayer の条件は MOD に写さず、
ゲームの以下の関数の結果を列挙する。出典はデコンパイル `sts2-9cb4f1ad`。

| 項目 | 呼び出すゲーム関数と引数 | 生成処理の出典（デコンパイルのファイル） |
|---|---|---|
| `colorless_cards` | `ModelDb.CardPool<ColorlessCardPool>().GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint)` | `MegaCrit.Sts2.Core.Models.Cards/JackOfAllTrades.cs` の `OnPlay` |
| `character_cards` | `player.Character.CardPool.GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint)` | `MegaCrit.Sts2.Core.Models.Cards/Jackpot.cs` の `OnPlay` |
| `potions.character` | `player.Character.PotionPool.GetUnlockedPotions(player.UnlockState)` | `MegaCrit.Sts2.Core.Factories/PotionFactory.cs` の `GetPotionOptions` |
| `potions.shared` | `ModelDb.PotionPool<SharedPotionPool>().GetUnlockedPotions(player.UnlockState)` | 同上 |

何でも屋が実際に呼ぶのは `GetUnlockedCards`。この関数
（`MegaCrit.Sts2.Core.Models/CardPoolModel.cs`）が `AllCards` と `FilterThroughEpochs` を使い、
無色 pool の `GenerateAllCards` / `FilterThroughEpochs`
（`MegaCrit.Sts2.Core.Models.CardPools/ColorlessCardPool.cs`）を経由する。
multiplayer 制約は札の `Owner.RunState.CardMultiplayerConstraint` と同じ取り方で、
`MegaCrit.Sts2.Core.Runs/IRunState.cs` の getter は人数が 1 以下なら `SingleplayerOnly`、
それ以外なら `MultiplayerOnly` を返す。solo 固定にはしない。
UnlockState も札の `Owner.UnlockState` と同じものを使う。
現在の profile や全プレイヤーの解放状態の和集合で置き換えない。
`MegaCrit.Sts2.Core.Unlocks/UnlockState.cs` の説明と
`MegaCrit.Sts2.Core.Entities.Players/Player.cs` の `FromSerializable` によれば、
保存ランの解放状態は現在の profile と異なる場合がある。

この欄は**解放済み pool**であり、各札の最終的な抽選候補一覧ではない。
何でも屋の自己除外、ジャックポットの 0 コスト・非 X 条件、後段の
`CardFactory.GetDistinctForCombat` / `GetForCombat` による戦闘生成 filter は適用しない。
錬金術は `MegaCrit.Sts2.Core.Models.Cards/Alchemize.cs` の `OnPlay` から
`PotionFactory.CreateRandomPotionInCombat(Owner, Owner.RunState.Rng.CombatPotionGeneration)`
を呼び、その関数が `GetPotionOptions` に `CanBeGeneratedInCombat` の条件を追加してから抽選する。
この欄のポーション一覧には、その追加条件を適用しない。
抽選・RNG・モデルの mutable 化や戦闘カード作成は行わない。
既存の `generation_pool` は別の filter を持つため、同一視しない。
何でも屋の抽選前の最終候補は `player.colorless_generation_pool`（上記）を読む。

各配列の読み取り・遅延列挙中に例外が出た場合、その配列だけを `null` にし、
`warnings` に `player.unlocked_pools.colorless_cards` / `character_cards` /
`potions.character` / `potions.shared` の該当パスと例外を記録する。
他の配列は取得を続ける。`[]` は解放済み項目なし、`null` は取得不能なので区別する。
戦闘 state のオブジェクト参照と Player の参照ごとに結果と失敗情報をキャッシュし、
次の戦闘・別 Player では作り直す。キャッシュされた失敗も state 取得ごとに警告へ載せる。
Markdown は `Unlocked pools: colorless cards N | character cards N | potions character N, shared N`
の 1 行のみで、取得不能は該当件数を `unknown` とし、ID 一覧は出さない。
schema 3 で追加した項目であり、その追加時には `schema_version` を変更していない。

### Player Object

Always present at the top level (except `menu`). Contains everything about the local player.

```jsonc
{
  "character": "The Ironclad",
  "character_id": "IRONCLAD", // Stable model ID (not localized)
  "player_id": "1",          // Player.NetId as a string
  "hp": 72,
  "max_hp": 80,
  "block": 0,
  "gold": 99,
  "internal_state": {
    "card_shop_removals_used": 0,
    "combat_id": 0 // 現在の戦闘で味方が 2 体以上の場合。失敗時は下記の契約を参照
  },

  // --- Combat-only fields (present only when CombatManager.IsInProgress) ---
  "unlocked_pools": { // 解放済み pool。最終的な抽選候補ではない。上記の契約を参照
    "colorless_cards": [ /* IDs */ ],
    "character_cards": [ /* IDs */ ],
    "potions": { "character": [ /* IDs */ ], "shared": [ /* IDs */ ] }
  },
  "combat_history": { /* Combat History Object below; unavailable values are null */ },
  "energy": 3,
  "max_energy": 3,
  "stars": 2,               // Regent only; omitted if 0 and character doesn't always show stars
  "hand": [ /* Card Objects */ ],
  "draw_pile_count": 15,
  "discard_pile_count": 3,
  "exhaust_pile_count": 1,
  "play_pile_count": 0,
  "draw_pile": [ /* Pile Card Objects (Rarity, CardModel.CompareTo, opaque uid) */ ],
  "known_draw_top_uids": ["STRIKE_IRONCLAD#1"], // 自分で山札の一番上に置いた札。先頭が次に引く札（schema 3.14.0）
  "discard_pile": [ /* Pile Card Objects */ ],
  "exhaust_pile": [ /* Pile Card Objects */ ],
  "play_pile": [ /* Pile Card Objects; temporary, during play resolution */ ],
  "orbs": [ /* Orb Objects */ ],   // In combat when orb capacity is positive, for any character
  "orb_slots": 3,
  "orb_empty_slots": 1,
  "pets": [                        // Osty, Wuppy, then the other pets; see availability rules below
    {
      "id": "OSTY",
      "name": "Otsy",
      "combat_id": 1,              // Creature.CombatId (schema 3.23.0)
      "alive": true,
      "hp": 12,
      "max_hp": 12,
      "block": 0,
      "status": [ /* Power Objects */ ]
    }
  ],

  // --- Always present ---
  "status": [ /* Power Objects */ ],
  "relics": [
    {
      "id": "BURNING_BLOOD",
      "name": "Burning Blood",
      "description": "At the end of combat, heal 6 HP.",
      "vars": { "Heal": 6 }, // DynamicVar name -> numeric BaseValue (decimals preserved); null if unreadable (schema 12)
      // "run_state": { "attacks_played": 7 } — saved counters of some relics, in and out of combat (schema 12)
      // "combat_state": { ... } — in-combat internal values of allowlisted relics
      "counter": null,       // Number if relic shows a counter, null otherwise
      "used_up": false,      // RelicModel.IsUsedUp: the relic has been used up
      "melted": false,       // RelicModel.IsMelted: a separate melted-wax state
      "keywords": [ /* Keyword Objects */ ]
    }
  ],
  "potions": [
    {
      "id": "SWIFT_POTION",
      "name": "Swift Potion",
      "description": "Draw 3 cards.",
      "slot": 0,             // Potion slot index (use this for use_potion action)
      "can_use_in_combat": true,
      "target_type": "None", // None, Self, AnyEnemy, AnyAlly, AnyPlayer, etc.
      "keywords": [ /* Keyword Objects */ ],
      "can_use_now": true,                       // schema 11: true / false / null (unreadable)
      "valid_target_entity_ids": ["player:1"],   // enemy entity_ids, "player:<player_id>", [] or null
      "can_use_now_reason": null                 // null / ban code / "unobserved:<stage>"
    }
  ],
  "max_potion_slots": 3      // Belt capacity. Default 3, grows with belt-expanding relics (e.g. Potion Belt: +2). Use to detect a full belt: len(potions) >= max_potion_slots.
}
```

Owned relics always include boolean `used_up` and `melted`, in singleplayer and the
multiplayer local `player` object (both use `BuildPlayerState`). Markdown marks true
values with `(used)` and `(melted)` in singleplayer outside combat, and during combat.
Multiplayer outside combat does not list relics in Markdown. These fields are additive:
feature-detect their presence; they were added under schema 3 without a bump. Older builds omit them.
`melted` is separate from consumption: `RelicModel.HoverTip` exposes the melted
notice, and `UpdateTexture` gives it a dark-red tint. The grey inventory tint comes
from `RelicStatus.Disabled` in `NRelicInventoryHolder.RefreshStatus`; for example,
`LizardTail.WasUsed` sets that status when consumed. These booleans do not claim to
encode every reason a relic can be disabled.

### 戦闘中のワッピー（schema 1.16.0）

ワッピーの行をローカル所有者の `player.pets[]`、協力プレイの仲間は `players[i].pets[]` に出す。
`PlayerCombatState.Pets` から `Models.Monsters.Wuppy` を列挙して `Creature.PetOwner` と現在戦闘の味方側への所属を照合する。
`Player.Relics` の `Relics.Wuppy` のうち `RelicModel.IsMelted` が偽のものを所有者ごとに数える。
非溶解のレリックが1個なら `CombatWuppy` の参照も照合し、0個ならペットの所属で判定する。
溶解したレリックは `CombatState.IterateHookListeners` の対象外で、協力プレイでは各所有者を個別に照合する。
オスティの行は先頭に置く。残りのペットは[次の節](#戦闘中のペットschema-3230)。

| ワッピー行の項目 | 出典と値 |
|---|---|
| `id`, `name` | `Creature.Monster.Id.Entry`（`WUPPY`）と `Creature.Name`（ローカライズしたモンスター名） |
| `combat_id` | `Creature.CombatId`（uint。0 も実在する ID）。同じ戦闘の `battle.combat_log.rows[]` の `damage_received.result.receiver.combat_id` と `attacked.hits[].receiver.combat_id` に対応 |
| `hp`, `max_hp`, `alive`, `block` | `Creature.CurrentHp` / `MaxHp` / `IsAlive` / `Block`。HP 0 でも個体が戦闘に残っていれば同じ ID の行に `hp: 0`、`alive: false` を出す |
| `status`, `power_ids` | `status` は既存の [Power Object](#power-object-status-effects) の配列。`power_ids` は `Creature.Powers` の全 `Id.Entry` を列挙順で並べた文字列配列。忠誠 `WUPPYS_LOYALTY_POWER` の有無は `power_ids` で読む |

`WuppysLoyaltyPower.ShouldCreatureBeRemovedFromCombatAfterDeath` と `ShouldPowerBeRemovedAfterOwnerDeath` により、通常は
死亡後も `PlayerCombatState.OnPetDied` が個体を残し、`Creature.RemoveAllPowersAfterDeath` が忠誠を残す。
現在の戦闘に個体が登録されていない時点では、レリックを所持し他に対象ペットがいなければ `pets: []`。
`Relics.Wuppy.SummonPet` は `CombatWuppy` の設定後に `PlayerCmd.AddPet` で登録する。

- 対象ペットの列挙に失敗した場合や、所有者・所属・レリック参照の照合が食い違う場合は `pets: null` と、所有者行の `unavailable_reasons.pets`。
- ペット列の照合時に同じ所有者の非溶解のレリックが2個以上あれば `pets: null` を出す。`unavailable_reasons.pets` と `warnings` の理由には、WUPPY が同じ所有者に重複していることと非溶解の個数が入る（schema 2.6.1）。
- 個体の項目だけが読めなければ当該項目が `null` になり、個体行に `unavailable_reasons.<key>` が付く。`power_ids: []` はパワーが無いことを示す。
- `warnings` は `player.pets`、`player.pets[0].power_ids`、`players[1].pets` など、失敗した欄のパスを含む。
- ワッピーのレリックを持たず表示対象のペットもいない場合と、戦闘外では `pets` を省く。戦闘外の持ち越し値はレリック行の `counter` と `vars.CurrentHp` / `vars.MaxHp` で読む（`Relics.Wuppy.CurrentHp` / `MaxHp` / `DisplayAmount`）。

### 戦闘中のペット（schema 3.23.0）

`PlayerCombatState.Pets` の個体を全部、1 体 1 行で所有者の `pets[]` に出す。並びは、オスティ、ワッピー、残り（`Pets` の順）。
残りは種類で選ばない。v0.115.0（デコンパイル `sts2-370a9fc5`）で `PlayerCmd.AddPet` を呼ぶのは `OstyCmd.Summon` と 4 つのレリックで、
残りに当たるのは次の 3 つ。どれも `BeforeCombatStart` で召喚し、個体は HP 9999（`MinInitialHp` / `MaxInitialHp`）。

| レリック | 個体のモデル |
|---|---|
| `Relics.PaelsLegion` | `Monsters.PaelsLegion` |
| `Relics.Byrdpip` | `Monsters.Byrdpip` |
| `Relics.Byrdine` | `Monsters.ByrdineMonster`（`id` は `BYRDINE_MONSTER`） |

- 残りの行の欄は、上の表のワッピーの行と同じ（`id`・`name`・`combat_id`・`hp`・`max_hp`・`alive`・`block`・`status`・`power_ids`）。
  レリックの内部の値（肉兵の眠りの残りなど）は、レリックの行で読む。
- `combat_id` は、`battle.internal_state.ally_combat_ids` と `battle.creature_activity[]`（`kind: "pet"`）の同じ個体の ID と一致する。
- オスティの行の欄は `id`・`name`・`combat_id`・`alive`・`hp`・`max_hp`・`block`・`status`。`power_ids` は無い。
- 出す前に、ワッピーと同じく `Creature.PetOwner` と現在戦闘の味方側への所属を照合する。外れたら `pets: null` と `unavailable_reasons.pets`。
  `PlayerCmd.AddPet` が `Pets` に登録してから `CreatureCmd.Add` が味方に加えるまでの間も、この扱いになる。

### ポーションをいま使えるか（`player.potions[]`、schema 11）

`cat12079801/sts2#1012`。単独・マルチのローカル `player` の所持行すべて（空き枠の行は作らない。戦闘中・戦闘外とも）に、
ベルトの使用ボタンをいま押せるか・押したらどこへ使えるかを出す。ゲームの判定を読むだけで、popup の生成・`RefreshButtons`・
対象選択の開始・拒否の VFX・enqueue・在庫の開閉は呼ばない（`McpMod.PotionUsability.cs` が判定、`McpMod.PotionUsabilityLive.cs` が読取）。

| 読取の結果 | `can_use_now` | `valid_target_entity_ids` | `can_use_now_reason` |
|---|---|---|---|
| 使用可、creature の宛先あり | `true` | 許可された安定 ID の重複の無い配列（本体の列挙順） | `null` |
| 使用可、creature を指定しない | `true` | `[]`（全体効果、商人宛ての悪臭ポーション） | `null` |
| 既知の使用不可 | `false` | `[]` | 最初に確定した禁止の理由 |
| 判定に要る読取の失敗・未知の形式 | `null` | `null` | `unobserved:<段>`。行の `unavailable_reasons.can_use_now` とトップレベルの `warnings`（`player.potions.<slot>.can_use_now`）にも出す |

`null` を `false` や `[]` として扱わないこと。1 本の読取の失敗はその行だけに留まり、別の瓶・プレイヤー・戦闘の情報は返る。
既存の `can_use_in_combat`（`Usage` が CombatOnly / AnyTime）と `target_type`（いまの `TargetType`）は意味を変えない。
それらの getter が例外を投げても、その項目だけ `null` と `unavailable_reasons` にして行と `player` を残す。

**ID の形。** 敵は `battle.enemies[].entity_id` と同じ registry（`RefreshEntityIdRegistry` / `GetStableEntityId`）の ID。
CombatId か monster が無い敵、2 体が同じ ID になった場合は、許可される敵に限らず `unknown_0` や位置で代用せず `unobserved:entity_id` /
`unobserved:entity_id_duplicate`。プレイヤーはこの配列の中だけ `player:<player_id>`（`Player.NetId` の 10 進）で表す。商人には ID を振らない。

**判定の順（最初の禁止が理由になり、それより後の読取はしない）。** 出典は v0.114.0（sts2-ae309f85）。

| 順 | 読むもの（出典） | 理由 |
|---|---|---|
| 1 | ローカルのベルト `NRun.GlobalUi.TopBar.PotionContainer.Holders[slot].Potion.Model` がこの個体と同一（`NPotionContainer.Add`） | 違えば・UI が無ければ `unobserved:holder_model` / `unobserved:holder`（禁止と断定しない） |
| 2 | `PotionModel.IsQueued`（`NPotionPopup._Ready`） | `queued` |
| 3 | 所有者の `Creature.IsDead`（同） | `owner_dead` |
| 4 | `RunState.IsGameOver`（`NPotionHolder.OpenPotionPopup`） | `game_over` |
| 5 | `Player.CanUseOrRemovePotions`（`_Ready` / `RefreshButtons`） | `owner_locked` |
| 6 | `RunManager.IsPotionUseLocked`（部屋の切り替え中か戦闘の開始中。同） | `room_locked` |
| 7 | holder の private `_isUsable`（`NPotionHolder.OnRelease`。型を確かめて読む） | `holder_not_usable` |
| 8 | holder の private `_disabledUntilPotionRemoved`（`OpenPotionPopup`） | `holder_disabled` |
| 9 | 公開 static の `NPotionPopup.CanEnableUseButton(Usage, canUseInCombatNow, PassesCustomUsabilityCheck)` をそのまま呼ぶ | 個別条件の false は `custom_check_failed`、Automatic は `automatic`。`None`・未知の使用区分は本体が例外を投げるので `unobserved:can_enable_use_button` |
| 9a | CombatOnly の `canUseInCombatNow`（`RefreshButtons` の式を本体の順に）: `CombatManager.IsInProgress` → `CombatState.CurrentSide == Side` → `IsAlive` → `InACardSelectScreen`（`NPlayerHand.IsInCardSelection` か `NOverlayStack.Peek() is ICardSelectionScreen`）→ `PlayerActionsDisabled` | `outside_combat` / `not_player_turn` / `owner_dead` / `card_selection` / `actions_disabled`。AnyTime にはかけない |
| 10 | 生きた popup（holder の private `_popup` が有効で `IsMarkedForRemoval` でない）が開いていれば `IsUsable` と照合。閉じた holder の `IsPotionUsable` は `_popup` を参照するので呼ばない。1〜9 で禁止が決まったときは popup を見ない（古いまま有効な popup が開いていても `false` と理由を返す） | 規則が許すのに popup が無効なら `unobserved:popup` |
| 11 | 対象（下） | `targeting_blocked` / `no_valid_target` |

**対象（`NPotionHolder.UsePotion` の分岐）。** AnyEnemy・TargetedNoCreature・`PotionModel.CanThrowAtAlly()`（AnyPlayer かつ複数人かつ戦闘中）は対象の選択へ、それ以外は直接使う。

- 直接使う: Self は所有者、他は null を `EnqueueManualUse` に渡し、所有者が `IsValidTarget` なら null を所有者に置き換える（ソロの AnyPlayer）。
  所有者になるなら `["player:<自分>"]`（`use_potion` は `target` を省ける）。null のままなら `UsePotionAction.ExecuteAction` が、戦闘中は
  単体型でない限り null のまま `IsValidTarget(null)` を、戦闘外は TargetedNoCreature 以外に所有者を当てて判定するので、戦闘中で `IsValidTarget(null)` なら `[]`、
  そうでなければ `no_valid_target`。
- 選択を伴う場合、戦闘中は `NPotionHolder.ShouldCancelTargeting`（`NOverlayStack.ScreenCount > 0` か `NCapstoneContainer.InUse`）で選択がすぐ終わるので `targeting_blocked`。
- AnyEnemy（戦闘中）: 所有者の `CombatState.Enemies` を本体の順に走査し、`NTargetManager.AllowedToTargetCreature`（敵側・死んでいない）、`PotionModel.IsValidTarget`、
  `NCombatRoom.GetCreatureNode` が有り `NCreature.IsInteractable`（ホバーには操作できるノードが要る。`SetIsInteractableInternal` が hitbox のマウス入力を切る。例: `ThievingHopper.EscapeMove` / `FatGremlin.FleeMove`）、`Hook.ShouldAllowTargeting`（`OnCreatureHovered`。拒否の VFX は呼ばない）、`Creature.IsHittable`
  （`NTargetManager._Process` がホバー中の当てられない敵で選択を取り消す）をすべて通った敵だけ。0 体なら `no_valid_target`。戦闘外の AnyEnemy は `unobserved:target_type`。
- TargetedNoCreature: 悪臭ポーション（戦闘外）だけ。`FoulPotion.GetFoulPotionMerchantTarget` が商人のボタンを返し `IsValidTarget(null)` なら `[]`、無ければ `no_valid_target`
  （在庫を開いていると的は無い。そもそも `PassesCustomUsabilityCheck` が false になり `custom_check_failed`）。それ以外は `unobserved:target_type`。
- マルチで味方に投げる（AnyPlayer）: `RunState.Players` を順に、`AllowedToTargetCreature`（AnyPlayer）と `IsValidTarget` を満たし、`NMultiplayerPlayerStateContainer` の
  private `_nodes` にその player のノードがあるか、creature のノードが `IsInteractable` で `Hook.ShouldAllowTargeting` と `IsHittable` を通る player を `player:<player_id>` で。

可否は加算値・強化段階・同名の瓶の数と関係しない（同名 2 本も別スロットで別に判定する）。予約に成功しても消費は確定しない
（`UsePotionAction.ExecuteAction` が空き・無効な対象で cancel し、`PotionModel.AfterUsageCanceled` が予約を外す）。

**ゲームのボタンと MOD の受付は別。** 例えば AnyTime の瓶は手札の選択中・敵の手番でもボタンが有効（`can_use_now: true`）だが、
MOD は戦闘中の `PlayerActionsDisabled` の間は `use_potion` を受けない。拒否は `expected_potion_id` 付きなら `potion_check.stage: "mod_acceptance"` で区別できる。

**passive と非 passive。** 判定そのものは常に読むだけだが、非 passive の読み取りはショップの在庫を自動で開き（`NMerchantRoom.OpenInventory`）、
`sellable_potions` のために閉じることもある（`CanSellPotionToMerchant`）。`player` はその後に組むので、非 passive の `player.potions[]` の可否は
同じ読み取りが行った在庫の開閉の後の状態を表す（悪臭ポーションの `custom_check_failed` / `true` がそれで変わりうる）。在庫に触れない答えは `?passive=1` で読む。

Markdown はポーションの行の末尾に ` | Use now: yes → ID, …` / ` | Use now: yes (no target)` / ` | Use now: no (理由)` / ` | Use now: unobserved (段: 理由)` を付ける（旧 state の行には付けない）。

### ポーションの使用履歴（`player.combat_history.potion_uses`、schema 1.13.0）

戦闘中、ローカルプレイヤーが醸造を持つか、その戦闘で本人の醸造の使用が記録されているときに付く。
`CombatManager.History.Entries` の `PotionUsedEntry` を `Actor == owner.Creature` で絞り、戦闘開始からの記録順にすべて出す。
各行は `potion_id` と `target_entity_id`。対象がプレイヤーなら `player:<player_id>`、敵なら戦闘の安定 `entity_id`、
ほかのクリーチャーなら `combat:<combat_id>`、対象なしは `null`。同じ枠が同じ ID で補充されても 1 回の使用につき 1 行増える。
初回使用前の `[]` と読取失敗時の `null`（`unavailable_reasons.potion_uses` と warning）を区別する。
記録時点は `PotionModel.OnUseWrapper` が効果実行後、所有者が生存し同じ戦闘が有効な場合に呼ぶ `CombatHistory.PotionUsed`。
解決後の在庫と合わせて読み、終端を含む出来事は `battle.combat_log` / `ended_combat.combat_log` の契約に従う。

### 戦闘履歴の要約（追加・schema 4）

戦闘中の単独・マルチのローカル `player` に `combat_history` を出す。
条件は既存の戦闘用フィールドと同じ `PlayerCombatState != null && CombatManager.IsInProgress`。
戦闘外・旧 MOD では省略し、欠落は未観測として扱う。
各 snapshot で `CombatManager.Instance.History` を読み直す。`turn_number` だけは
`PlayerCombatState.TurnNumber` を直接読む。操作ログ・パイルの差分・レリックの表示値から復元せず、
未発生の出来事や山札の順序は含めない。公開された戦闘中の出来事の要約である。

```json
{
  "turn_number": 2,
  "card_plays_started_this_turn": {
    "total": 3,
    "by_type": { "None": 0, "Attack": 2, "Skill": 1, "Power": 0, "Status": 0, "Curse": 0, "Quest": 0 }
  },
  "card_plays_finished_this_turn": {
    "total": 2,
    "by_type": { "None": 0, "Attack": 1, "Skill": 1, "Power": 0, "Status": 0, "Curse": 0, "Quest": 0 }
  },
  "any_manual_cards_played_this_turn": true,
  "card_plays_finished_this_combat": 7,
  "card_plays_finished_this_turn_card_uids": ["THRUMMING_HATCHET#0", "THRUMMING_HATCHET#0"],
  "card_play_events_this_turn": [
    { "phase": "started", "uid": "HAVOC#10", "is_auto_play": false, "is_dupe": false, "target": null, "play_index": 0, "play_count": 1, "energy_value": 1 },
    { "phase": "started", "uid": "TAUNT#20", "is_auto_play": true, "is_dupe": false,
      "target": { "combat_id": 12, "entity_id": "WRIGGLER_1" }, "play_index": 0, "play_count": 1, "energy_value": 1 },
    { "phase": "finished", "uid": "TAUNT#20", "is_auto_play": true, "is_dupe": false,
      "target": { "combat_id": 12, "entity_id": "WRIGGLER_1" }, "play_index": 0, "play_count": 1, "energy_value": 1 },
    { "phase": "finished", "uid": "HAVOC#10", "is_auto_play": false, "is_dupe": false, "target": null, "play_index": 0, "play_count": 1, "energy_value": 1 }
  ],
  "card_resolution_events": [
    { "kind": "draw", "uid": "STRIKE_IRONCLAD#1", "from_hand_draw": false, "turn_number": 1, "round": 1, "side": "player" },
    { "kind": "generated", "card_id": "BURN", "uid": "BURN#g1182", "creator": null, "turn_number": 1, "round": 1, "side": "enemy" },
    { "kind": "draw", "uid": "CASCADE#10", "from_hand_draw": true, "turn_number": 2, "round": 2, "side": "player" },
    { "kind": "play", "phase": "started", "uid": "CASCADE#10", "is_auto_play": false, "is_dupe": false, "target": null, "play_index": 0, "play_count": 1, "energy_value": 3, "reservation": null, "turn_number": 2, "round": 2, "side": "player" },
    { "kind": "auto_play_reservation", "call_id": 1, "parent_call_id": null,
      "parent": { "kind": "card", "model_id": "CASCADE", "uid": "CASCADE#10", "hidden_reason": null },
      "parent_play_started_index": 3, "requested_count": 2, "position": "top", "force_exhaust": false, "turn_number": 2, "round": 2, "side": "player" },
    { "kind": "auto_play_reserved", "call_id": 1, "reserve_index": 0, "uid": "TAUNT#20", "turn_number": 2, "round": 2, "side": "player" },
    { "kind": "auto_play_reserved", "call_id": 1, "reserve_index": 1, "uid": "BURN#g1182", "turn_number": 2, "round": 2, "side": "player" },
    { "kind": "auto_play_dispatch", "call_id": 1, "reserve_index": 0, "uid": "TAUNT#20", "turn_number": 2, "round": 2, "side": "player" },
    { "kind": "play", "phase": "started", "uid": "TAUNT#20", "is_auto_play": true, "is_dupe": false,
      "target": { "combat_id": 12, "entity_id": "WRIGGLER_1" }, "play_index": 0, "play_count": 1, "energy_value": 1,
      "reservation": { "call_id": 1, "reserve_index": 0 }, "turn_number": 2, "round": 2, "side": "player" }
  ],
  "last_player_turn_card_uids": ["BOLAS#0", "BOLAS#0", "STRIKE_IRONCLAD#1"],
  "cards_exhausted_this_turn": 1,
  "bound_afflictions_this_turn": 2,
  "unblocked_damage_events_this_turn": 1,
  "unblocked_damage_events_this_combat": 3,
  "block_gains_this_turn": 2,
  "card_plays_with_block_gains_this_turn": 1,
  "orbs_channeled_this_combat": {},
  "unavailable_reasons": {}
}
```

`owner` はローカル Player、`creature` は `owner.Creature`、`combat` は
`creature.CombatState`。以下は v0.113.0 のデコンパイル `sts2-d009478a` を出典とする。
件数は entry の数であり、札の個体数・ダメージ量・ブロック量ではない。

| 項目 | 絞り込みとゲーム側の出典（クラス・メソッド／getter） |
|---|---|
| `turn_number` | `owner.PlayerCombatState.TurnNumber`。`StoneCalendar.DisplayAmount` / `AfterSideTurnStart` / `BeforeSideTurnEnd`、`MrStruggles.AfterPlayerTurnStart`。追加ターンでは `battle.round` と一致しない。 |
| `card_plays_started_this_turn` | `History.CardPlaysStarted` で `e.HappenedThisTurn(combat) && e.CardPlay.Player == owner`。型は `e.CardPlay.Card.Type`。`NostalgiaPower.ModifyCardPlayResultLocation` の Attack + Skill、`JugglingPower.AfterApplied` の Attack、`VelvetChoker.GetCardsPlayedThisTurn` の全型と同じ。 |
| `card_plays_finished_this_turn` | `History.CardPlaysFinished` で同じターン・Player 条件。`RippleBasin.BeforeSideTurnEnd` の Attack、`LunarBlast.CanonicalVars` の Skill と同じ。 |
| `card_plays_finished_this_combat` | int（schema 1.5.0）。`History.CardPlaysFinished.Count()`。戦闘全体・**全 Player**（ターン・Player の条件なし）。v0.114.0 `sts2-ae309f85` の `GoldAxe.CanonicalVars`（`CalculatedDamageVar.WithMultiplier` の式そのもの）。完了（`CardModel.OnPlayWrapper` の `CardPlayFinished`）だけを数えるので、解決中の金の斧自身や、本文の途中の親の札は入らない。リプレイ・自動プレイ・スキップした選択の札も完了の entry の数だけ数える。 |
| `any_manual_cards_played_this_turn` | bool。v0.114.0 `sts2-ae309f85` の `PaelsEye.AnyCardsPlayedThisTurn` の履歴条件。`History.CardPlaysFinished.Any(e => e.Actor == creature && e.HappenedThisTurn(combat) && !e.CardPlay.IsAutoPlay)`。空履歴は false。 |
| `card_plays_finished_this_turn_card_uids` | `History.CardPlaysFinished.Where(e => e.HappenedThisTurn(combat))` の `CardPlay.Card` を既存の `GetStableCardUid` で変換する。次手番の `Bolas.BeforeHandDraw` / `ThrummingHatchet.BeforeHandDraw` の個体判定用。`CardPlay.Player == owner` を追加しない。 |
| `card_play_events_this_turn` | `History.Entries` を元の順のまま走査し、`CardPlayStartedEntry` / `CardPlayFinishedEntry` のうち `e.HappenedThisTurn(combat) && e.CardPlay.Player == owner` のもの（開始・完了の集計と同じ条件）。各要素は下記。v0.114.0 `sts2-ae309f85` の `CombatHistory.CardPlayStarted/CardPlayFinished`、`CardPlay.IsAutoPlay/Target/PlayIndex/PlayCount/Resources`、`CardModel.OnPlayWrapper`。 |
| `card_resolution_events` | schema 1.6.0。`History.Entries` を元の順のまま走査し、所有者の `CardDrawnEntry`・`CardPlayStartedEntry` / `CardPlayFinishedEntry`・`CardGeneratedEntry` を戦闘全体（手番の条件なし）で出す。下の「[札の解決の通し列](#札の解決の通し列card_resolution_eventsschema-160)」。schema 1.8.0 で、山札からの自動プレイの予約の行と play の行の `reservation` を足した（「[自動プレイの予約](#自動プレイの予約card_resolution_events-の予約の行schema-180)」）。schema 3.18.0 で、全行に記録した手番 `turn_number`・`round`・`side` を足した。 |
| `last_player_turn_card_uids` | `History.CardPlaysFinished.Where(e => e.HappenedLastPlayerTurn(owner))` の `CardPlay.Card` を既存の `GetStableCardUid` で変換する。`Bolas.BeforeHandDraw` / `ThrummingHatchet.BeforeHandDraw` がこの集合の札との個体一致を調べる。両クラスと同じく `CardPlay.Player == owner` を追加しない。 |
| `cards_exhausted_this_turn` | `History.Entries.OfType<CardExhaustedEntry>()` で `e.HappenedThisTurn(combat) && e.Actor == creature`。`ForgottenRitual.WasCardExhaustedThisTurn` / `EvilEye.WasCardExhaustedThisTurn` の Any と同じ集合の件数。 |
| `bound_afflictions_this_turn` | `History.Entries.OfType<CardAfflictedEntry>()` で `e.HappenedThisTurn(combat) && e.Actor == creature && e.Affliction is Bound`。`ChainsOfBindingPower.AfterCardDrawn` と同じ集合の件数。 |
| `unblocked_damage_events_this_turn` | `History.Entries.OfType<DamageReceivedEntry>()` で `e.HappenedThisTurn(combat) && e.Receiver == creature && e.Result.UnblockedDamage > 0`。`Spite.LostHpThisTurn` の Any と同じ集合の件数。 |
| `unblocked_damage_events_this_combat` | 同じ DamageReceivedEntry の Receiver・UnblockedDamage 条件で、ターン条件なし。`TearAsunder.CanonicalVars` の CalculatedHits の `1 + Count(...)` の Count 部分。 |
| `block_gains_this_turn` | `History.Entries.OfType<BlockGainedEntry>()` で `e.HappenedThisTurn(combat) && e.CardPlay != null && e.CardPlay.Player.Creature == creature && e.Props.IsCardOrMonsterMove()` に合う履歴の件数。同じ CardPlay の複数件を含む。 |
| `card_plays_with_block_gains_this_turn` | 同じ履歴を `DistinctBy(e => e.CardPlay).Count()` で数える。v0.114.0 の `UnmovablePower.ModifyBlockMultiplicative` に `cardPlay = null`（次のプレイ）を渡したときの集計。盤石はこの欄を使う。 |

開始・完了は独立に読むため、解決中には差が出る。`by_type` は `CardType` の全 enum 名をキーにし、
未発生の型も 0。`total` は全型の合計。リプレイ・自動プレイも entry の数だけ数え、
重複を除かない。本体と同じく現在の `CardPlay.Card.Type` を読み、過去の型の snapshot は作らない。

`card_play_events_this_turn` は本体が記録した開始・完了の entry の明細で、MOD は蓄積・並べ替え・重複除去をしない。各要素:

| キー | 値 |
|---|---|
| `phase` | `"started"`（`CardPlayStartedEntry`）/ `"finished"`（`CardPlayFinishedEntry`） |
| `uid` | `CardPlay.Card` を手札・各パイルと共通の `GetStableCardUid` で変換。山から消えた Power・生成札・同じ札の再プレイも記録する |
| `is_auto_play` | `CardPlay.IsAutoPlay`（bool）。荒廃・カスケード・騒乱などの自動プレイが true |
| `is_dupe` | `CardPlay.Card.IsDupe`（bool、schema 3.14.0）。`CardModel.CreateDupe` が作った複製のプレイが true。`HistoryCourse.AfterAutoPrePlayPhaseEntered` は複製を飛ばして、前の手番に最後に完了した自分のアタックを選ぶ。リプレイ（`play_index` が増える同じ個体）は false |
| `target` | `CardPlay.Target` が null のときだけ `null`。非 null は `{combat_id, entity_id}`。`combat_id` は `Creature.CombatId`、`entity_id` は敵（`Creature.IsEnemy`）なら `battle.enemies[]` と共通の安定 ID（死んで戦闘から消えた敵も最初に割り当てた ID）、敵でなければ `null` |
| `play_index` / `play_count` | `CardPlay.PlayIndex` / `PlayCount`。リプレイの各回は別の要素（同じ uid で index が増える） |
| `energy_value` | `CardPlay.Resources.EnergyValue`（int、schema 3.22.0）。このプレイが数えられるコスト。手で打った札は `CardModel.SpendResources` が払った量（`PlayCardAction.ExecuteAction`）、自動プレイは払わずに札のコスト `EnergyCost.GetAmountToSpend()`（`CardCmd.AutoPlay`。X コストの札は今のエナジー全部。`EnergySpent` は 0）。`FeralPower.AfterApplied` は、この手番に開始した自分のアタックのうちこの値が 0 のものを数える |

順序は `CardModel.OnPlayWrapper` が記録したとおり（`BeforeCardPlayed` → 開始の記録 → 本文 → enchantment → affliction → 完了の記録 → `AfterCardPlayed`）。
本文の中で自動プレイを待つ札（荒廃 `Havoc.OnPlay` → `CardPileCmd.AutoPlayFromDrawPile` → `CardCmd.AutoPlay`）では
「親の開始 → 子の開始 → 子の完了 → 親の完了」になり、完了の順は予約の順ではない。
`CardCmd.AutoPlay` が `ShouldPlay` 偽・Unplayable・対象なしで本文を実行せず結果の山へ送った札（`MoveToResultPileWithoutPlaying`）は
`OnPlayWrapper` に入らないので、開始・完了のどちらにも出ない（プレイされずに動いた札はパイルの差分で読む）。
読取（History・entry の判定・`CardPlay` の各値・対象の `CombatId`）のどれかに失敗したら、配列全体を `null` にし、
`unavailable_reasons.card_play_events_this_turn` と warning `player.combat_history.card_play_events_this_turn` を出す。
未知の対象を `null` に化けさせない（`target: null` は「対象なし」だけを意味する）。
既存の集計・完了 uid 列は残す。`card_plays_finished_this_turn_card_uids` は全 Player の完了を含むので、マルチではこの配列の完了と同一視しない。
Markdown の History 行に `play events=[start HAVOC#10, start auto TAUNT#20 -> WRIGGLER_1, …]` と出す（リプレイは `(2/2)`）。

`any_manual_cards_played_this_turn` は記録済み Actor が所有者である手動プレイ完了の有無を公開する。
各 snapshot で本体の履歴を再読取する。札の開始だけでは false のまま、手動プレイ完了後は true。
履歴の持ち主である `CombatHistory` に合わせて `combat_history` に置く。
`CardPlayFinishedEntry` のコンストラクタは `cardPlay.Card.Owner.Creature` を Actor に記録するため、
MOD も記録済み Actor と `CardPlay.IsAutoPlay` を読む。
`HappenedThisTurn` は本体のラウンド・side・全 Player の TurnNumber 判定に委譲する。

パエルの眼の `AnyCardsPlayedThisTurn()` は、先に
`owner.PlayerCombatState?.TurnNumber == 1` かつ `owner.Relics` に `WhisperingEarring` がある場合に true を返す。
その局面では手動プレイがなくてもこの履歴値は false を保ち、レリックの判定値は true になる。
利用側は公開された `turn_number`・所持レリックとこの履歴値からその条件を評価できる。
`PaelsEye.ShouldTakeExtraTurnEarly` は未使用・判定値 false・所有者の前回参加・対象 Player が所有者の条件を使い、
`BeforeSideTurnEndEarly` は所有者が participants に含まれる条件も検査して手札を廃棄する。
既存の `PAELS_EYE.combat_state.used_this_combat` と `was_owner_part_of_last_player_turn` も合わせて読む。
参照元は v0.114.0 `sts2-ae309f85` の `MegaCrit.Sts2.Core.Models.Relics.PaelsEye`、
`MegaCrit.Sts2.Core.Combat.History.CombatHistory.CardPlaysFinished`、
`CardPlayFinishedEntry` のコンストラクタ、`CombatHistoryEntry.HappenedThisTurn`、`CardPlay.IsAutoPlay`。
副作用のあるフックを呼ばず、trace の履歴の保持期間にも依存しない。
追加手番の開始後も本体の手番判定に従う。行動計画には Player の play phase かつ
`is_resolving: false` の snapshot を使う。
所持の判定は `player.relics` に `WHISPERING_EARRING` があるかで行い、`melted` は見ない（本体は `Relics.Any(r => r is WhisperingEarring)` で、溶けたレリックも `_relics` に残る）。

開始数の Attack は `JugglingPower.AfterApplied` の初期化式とは一致するが、
ジャグリングの実際の判定は private な `Data.attacksPlayedThisTurn` を使う。
その後は `BeforeCardPlayed` が `cardPlay.Card.Owner == Owner.Player` の条件で加算し、
`AfterSideTurnEnd` がリセットするため、`CardPlay.Player` で絞る履歴とは
所有者が変わる札などで一致しない。この履歴をジャグリングの内部値の代用にしない。
正確な値は `JUGGLING_POWER` の `status[].attacks_played_this_turn` を読む。

`bound_afflictions_this_turn` は`Bound`（札の状態）の付与 entry 数で、手札や各パイルに
現在残る Bound の枚数ではない。同じ札への複数回付与も別件として数え、
その札が移動したり Affliction が解除されたりしても当該手番の履歴は減らさない。
パワーの有無・Amount で絞ったり上限に丸めたりせず、未発生なら 0 を明示する。
使用済み状態は別の値であり、`CHAINS_OF_BINDING_POWER` の `status[].bound_card_played` を読む。

このターンと前手番の uid 配列はどちらも履歴順で重複を保つ。他 Player のプレイも含む。
これは札の所有者がプレイ後に変わり得るため、Bolas / ThrummingHatchet が
`CardPlay.Player` ではなく札の個体を調べる式に合わせている。
`CardPlay` の注釈もプレイ時の Player と現在の `Card.Owner` の違いを明記している。
uid は手札・各パイル・grid と共通の戦闘単位の registry を使い、履歴にしか残らない札にも
同じ uid を割り当てる。`HappenedLastPlayerTurn` は Player の TurnNumber が
現在値−1である entry を返すため、単純な前ラウンドや前の player side の意味に置き換えない。
`HappenedThisTurn` もラウンド・side・記録された全 Player の TurnNumber を検査する本体の関数を使う
（`CombatHistoryEntry.HappenedThisTurn` / `HappenedLastPlayerTurn`）。
`*_this_turn` は state を読んだ時点の side の手番を指すため、敵の手番の snapshot では
敵の手番の出来事を数え、Player の手番の件数は含めない。計画は Player の play phase の snapshot で読む。

Player 側の play phase で読む `card_plays_finished_this_turn_card_uids` は、
次手番の `BeforeHandDraw` で `HappenedLastPlayerTurn(owner)` が見る集合のうち、
これまでに起きた分と一致する。このターンに手斧などを撃ったあと観測が途切れても、
次手番で回収する個体をこの配列から判定できる。前手番の配列だけでは、現在の手番に
完了した個体は分からない。`PaelsEye` による追加ターンも Player の TurnNumber で区別する
（`CombatManager.SwitchSides` の `IncrementTurnNumber` 呼出し、`PlayerCombatState.IncrementTurnNumber`）。
敵の手番の snapshot のこの配列は、次の Player 手番の回収の判定には使わない。

両方の集計に、別の対象にブロックを与えた自分のカードも含む。Receiver・Amount の条件は無い。
別 Player のカードや `CardPlay` の無い獲得は集計から外れる。
本体が実行中のプレイに対して補正するときは、同じ CardPlay の entry を除く。
次のプレイを判断するときは `is_resolving: false` の snapshot を使う。

正常な空履歴は 0 と `[]` と空の `unavailable_reasons`。
読取・列挙・型や getter の変更等で取得できない項目は、その**項目全体を `null`** にし、
`unavailable_reasons[項目名]` に `ExceptionType: message`、state の `warnings` に
`player.combat_history.<項目名>: ...` を出す。部分的な合計・配列や代用の 0 は返さない。
他の取得可能な値と state は保持する。特に combat state が無ければターン判定を false として扱わず
該当項目を null にする。private フィールドは不要であり、本体の public API を使う。

Markdown は手動プレイの bool・正の件数・非空の uid 配列・取得失敗を短い History 行に出す。
手動プレイは false も `manual card played=no`、true は `manual card played=yes` と表示する。
このターンの非空 uid は `this turn=[...]`、前手番の非空 uid は `last turn=[...]` と区別する。
`Bound` の正の付与件数は `bound afflictions=2` のように表示する。
既知の 0 と空配列は省略し、TurnNumber 単独では行を増やさない。
失敗時は null と理由を表示する。既存の意味の変更・削除を伴わない追加なので
版は上げていない（schema 4 のときの追加）。利用側は `combat_history` と必要な各項目の有無で検出する。
`Bound` の付与件数を出さない旧 MOD の欠落を 0 と解釈しない。
手動プレイの項目も旧 MOD では欠落し、欠落・null は unknown として扱う。
読取不能時は `any_manual_cards_played_this_turn: null` と同名の `unavailable_reasons`、
`player.combat_history.any_manual_cards_played_this_turn` の warning を出す。

#### 多段攻撃用の戦闘履歴（schema 1.15.0）

`player.combat_history` の次の項目は、戦闘中の選択画面を含む各 snapshot でローカル所有者について出す。
当手番は `CombatHistoryEntry.HappenedThisTurn` が round・現在の側・記録時の各プレイヤーの `TurnNumber` で判定する。
戦闘全体の集計には手番条件を付けない。`CombatManager.Reset` / `EndCombatInternal` が履歴を消す。

| キー | 型 | 読取元 |
| --- | --- | --- |
| `energy_spent_this_turn` | int | 当手番の `EnergySpentEntry` のうち `Actor.Player == owner` の `Amount` の和。`HelixDrill.CanonicalVars` の自己支払い減算前の値 |
| `unfinished_energy_spent_by_uid_this_turn` | object（uid → int） | `HelixDrill.CanonicalVars` と同じく、当手番・`Actor.Player == owner` の開始履歴で、カード実参照ごとの最新の `CardPlay` を選ぶ。同じ手番・Actor 条件の完了履歴にその `CardPlay` 実参照が無い場合だけ、既存 uid に `Resources.EnergySpent` を対応付ける |
| `stars_gained_this_turn` | int | `Radiate.CanonicalVars` と同じく、当手番・`Actor == owner.Creature` の `StarsModifiedEntry` の正の `Amount` の和。`PlayerCombatState.Stars` は実際の増減差を記録する |
| `ethereal_plays_finished_this_combat` | int | `PullFromBelow.CanonicalVars` と同じく、当戦闘・`CardPlay.Player == owner` の完了のうち、`CardPlayFinishedEntry` が完了時に保存した `WasEthereal` が真の件数。同じ uid で完了を繰り返せばその都度数える |
| `osty_attacks_this_turn` | int | `Rattle.CanonicalVars` と同じく、当手番で `Actor == owner.Osty` の `CreatureAttackedEntry` の件数。`AttackCommand.Execute` の攻撃履歴を数える。現参照が死亡個体ならその履歴を数え、不在なら 0。生死は `player.pets` を併読する |
| `orbs_channeled_this_combat` | object（オーブの ID → int） | schema 3.18.0。当戦闘・`Actor.Player == owner` の `OrbChanneledEntry` を `Orb.Id.Entry`（`LIGHTNING_ORB` など）ごとに数える。手番の条件は無い。`LIGHTNING_ORB` の値は `Voltaic.CanonicalVars` の `CalculatedChannels` の倍率と同じ（v0.115.0、`sts2-370a9fc5`）。記録は `OrbCmd.Channel` がオーブを枠に入れた後なので、レリックや自動で作ったオーブも入り、既に発動して枠に無いオーブも残る。キーは ID の順、作っていない種類のキーは無い（全キャラで出し、無ければ `{}`） |
| `has_wah_melody` / `has_cho_melody` / `has_ki_melody` | bool（各項目） | `MelodyCmd.HasWahMelody` / `HasChoMelody` / `HasKiMelody` の戻り値。`MelodyCmd.HasMelody` が当手番に所有者が開始した札（`CardPlaysStarted`）のうち、最後の `MelodiesLostEntry`（`MelodyCmd.LoseAll` が記録）より後のもののタグを調べる（v0.115.0、`sts2-370a9fc5`）。複合タグはそれぞれ真、同じタグは繰り返しても真のまま |

正常な空の集計は `0`・`false`・`{}`。未完了の 0 支払いは `{"<uid>": 0}`。
最新の開始が完了済みなら古い未完了には遡らない。正常に取得した表に uid が無ければその札の減算量は 0。
取得失敗は項目ごとに `null`、`combat_history.unavailable_reasons` に理由、トップレベルの `warnings` に項目パスを出す。
表の行を一つでも読めなければ表全体を `null` にする。旧版のキー欠落は未観測として扱う。
既存の被害・完了種類別件数、`card_resolution_events`、`combat_log` は各契約のまま併読できる。
Markdown の History 行には正の集計値と取得失敗を出す。未完了表と旋律の真偽は JSON で読む。

#### 札の解決の通し列（card_resolution_events、schema 1.6.0）

`card_play_events_this_turn` は今の手番のプレイだけなので、前の手番の終わり（闇の抱擁のエセリアルのドローと、そこで引いた札の
ヘルレイザーの自動プレイ）・敵の手番（敵が捨て札に入れる火傷）・次の手番の初め（通常のドロー、その中の自動プレイ、鉄の棍棒のドロー）が
どの順に起きたかは、次の入力の state の 4 山の最終位置からは決まらない（同じ札が引かれ、自動プレイで捨て札に行き、シャッフルでまた引かれると、
最終位置には 1 回しか現れない）。`card_resolution_events` は、プレイヤーが画面で見たこれらの出来事を、本体が記録した順のまま 1 本の列で出す
（`cat12079801/sts2#1088`）。

- **範囲**: `CombatManager.Instance.History.Entries` の全件を元の順のまま走査する。手番の条件は付けない（戦闘全体）。
  本体の履歴は戦闘の終わり（`CombatManager.EndCombatInternal`）と戦闘の破棄（`CombatManager.CancelCombat`）で `History.Clear()` され、
  `combat_history` 自体も戦闘中だけ出るので、列は 1 つの戦闘の中だけで続き、次の戦闘は空の列から始まる。
- **選ぶ entry と所有者**:
  - ドロー: `CardDrawnEntry` で `Actor == owner.Creature`。`CardPileCmd.DrawInternal` が札を手札に移した直後、`Hook.AfterCardDrawn` の前に
    `CombatHistory.CardDrawn` で記録する。entry の Actor はコンストラクタが `card.Owner.Creature` を入れる。
  - プレイ: `CardPlayStartedEntry` / `CardPlayFinishedEntry` で `CardPlay.Player == owner`（`card_play_events_this_turn` と同じ条件）。
  - 生成: `CardGeneratedEntry` で `Actor == owner.Creature`。`CardPileCmd.AddGeneratedCardsToCombat` が山に入れる直前に記録する（戦闘中の変化
    `CardCmd.Transform` の置き換え後の札も `CombatHistory.CardGenerated` を通る）。Actor は札の持ち主なので、敵の行動が作った火傷
    （`Creator == null`）も、それが入った山の持ち主の列に出る。
  - それ以外の entry（廃棄・捨てる・ダメージ・ブロックなど）は出さない。
- **各行**（`kind` で種類を分ける）:

  | `kind` | キー | 値 |
  |---|---|---|
  | `draw` | `uid` | `CardDrawnEntry.Card` を手札・各パイルと共通の `GetStableCardUid` で変換 |
  | | `from_hand_draw` | `CardDrawnEntry.FromHandDraw`（bool）。手番の初めの通常のドロー（`CombatManager.SetupPlayerTurn` の `fromHandDraw: true`）なら true、札・レリック・パワーが引かせたドローは false |
  | `play` | `phase` ほか | `card_play_events_this_turn` の要素と同じ `phase`・`uid`・`is_auto_play`・`is_dupe`・`target`・`play_index`・`play_count`・`energy_value`（同じ `BuildCardPlayEvent` で作る） |
  | | `reservation` | schema 1.8.0。このプレイが山札からの自動プレイの予約の消化（`auto_play_dispatch`）から始まったなら `{ call_id, reserve_index }`、それ以外は null。下の「自動プレイの予約」 |
  | `auto_play_reservation` ほか | | schema 1.8.0。下の「自動プレイの予約」 |
  | `generated` | `card_id` | `CardGeneratedEntry.Card.Id.Entry` |
  | | `uid` | 同じく `GetStableCardUid`（生成札は `#g<number>` の空間） |
  | | `creator` | `CardGeneratedEntry.Creator`（`Player?`）。所有者なら `"owner"`、ほかのプレイヤーなら `"other_player"`、プレイヤーでない（敵の行動など）なら `null` |
  | 全行 | `turn_number` | schema 3.18.0。記録した時点の所有者の `PlayerCombatState.TurnNumber`（`CombatHistoryEntry._playerTurnNumbers`） |
  | | `round` | 記録した時点の `RoundNumber`（`CombatHistoryEntry.RoundNumber`）。`battle.round` と同じ数え方 |
  | | `side` | 記録した時点の手番の側 `"player"` / `"enemy"`（`CombatHistoryEntry.CurrentSide`）。`battle.turn` と同じ綴り |

- **この手番の行の選び方**: `turn_number == combat_history.turn_number && round == battle.round && side == battle.turn`。
  本体の `CombatHistoryEntry.HappenedThisTurn` と同じ比較で、`DeathMarch.CanonicalVars`（`draw` で `from_hand_draw` が false の行の数）と
  `IterationPower.AfterCardDrawn`（`draw` で札の種類が状態異常の行の数）がこの条件で数える（v0.115.0、`sts2-370a9fc5`）。
  追加の手番では `round` は変わらず `turn_number` だけが進み、敵の手番では `side` だけが変わるので、3 つとも比べる。
  本体は全 Player の `TurnNumber` を比べるが、行が持つのは所有者の分だけ。マルチで他の Player だけが追加の手番を取ったときは、この条件では区別できない。

- **接頭部が変わらない**: entry は追加されるだけで、各行の値（entry・`CardPlay`・戦闘の uid / entity id の registry）は記録の後に変わらない。
  したがって同じ戦闘の後の snapshot の列は、前の snapshot の列で始まる。差分は「前の列の長さ以降」で取れる。
  手番の 3 つの値も記録した時点のもので、変わらない。読むたびに変わる「この手番か」の印は付けない。
- **出さないもの**: 山札の順・まだ引いていない札・乱数・次の対象。ドローの行は手札に入った札（画面に表を向けて出た札）だけで、
  生成の行は札の ID と uid だけ（山の中の位置は出さない。生成札は `draw_pile` などの一覧にもすでに出ている）。
  また、この列は札の移動のすべてではない。シャッフル（`CardPileCmd.Shuffle`）と、ドローでない山の移動（`CardPileCmd.Add` で
  山札・捨て札・廃棄札から手札へ、または山札の上へ動かす効果。`Wish`・`LockedIn`・`SeekerStrike` などの札）は `CardDrawnEntry` を作らないので行にならない。
  手札に入った経路のすべて・山の中身の変化のすべてとして読まず、山の中身は 4 山の一覧（`hand` / `draw_pile` / `discard_pile` / `exhaust_pile`）で読む。
- **重複・順序**: 同じ札の再ドロー・同じ札の複数回のプレイ（自動プレイ・リプレイ）は行ごとに残す。並べ替え・重複除去・要約をしない。
  入れ子（親の開始 → 子のドローと自動プレイ → 親の完了）も記録の順のまま。
- **失敗**: 読取（History・entry の判定・各 getter・対象の `CombatId`）のどれかに失敗したら配列全体を `null` にし、
  `unavailable_reasons.card_resolution_events` と warning `player.combat_history.card_resolution_events` を出す。1 行を飛ばした短い列は返さない。
  正常な空の戦闘履歴は `[]`。行は戦闘の終わりまで消えずに残るので、ある行が読めなくなったら、その戦闘の後の snapshot も
  `null` のままになりうる（v0.114.0 では起きる経路を確認していない。`CombatId` は消されず、uid は必ず振れる）。
  利用側はこれを未観測として扱い、止まる側に倒す（短い列や空の列に読み替えない）。
- **戦闘の終わり**: 勝利の後の state（報酬・マップ）・敗北の後の state には `combat_history` が無く、勝利では本体の履歴も消える。
  戦闘を終えた単独の POST の応答には、戦闘が終わった時点の列を `ended_combat` で付ける（下の「戦闘を終えた操作の応答」。schema 1.8.0）。
  終局の HP などは報酬の画面の公開値で読む。
- **Markdown**: 列が長いので、History 行に `resolution events=13 (draw:4, play:5, generated:4)` のように種類ごとの件数だけを出す
  （`play` は開始・完了の行の数）。行そのものは JSON で読む。

出典は v0.114.0 `sts2-ae309f85` の `CombatHistory.CardDrawn / CardGenerated / CardPlayStarted / CardPlayFinished / Clear`、
`CardDrawnEntry.Card / FromHandDraw`、`CardGeneratedEntry.Card / Creator`、`CombatHistoryEntry.Actor`、
`CardPileCmd.DrawInternal / AddGeneratedCardsToCombat`、`CardCmd.Transform`、`CombatManager.EndCombatInternal / CancelCombat`。

契約試験と実機確認の観点は [`tests/CombatHistoryContract`](../tests/CombatHistoryContract/README.md)。

#### 自動プレイの予約（card_resolution_events の予約の行、schema 1.8.0）

カスケード（`Cascade.OnPlay`）・荒廃（`Havoc.OnPlay`）・悪魔（`TheDevil.OnPlay`）・騒乱（`MayhemPower.AfterAutoPrePlayPhaseEntered`）・
`IAmInvincible.AfterAutoPostPlayPhaseEntered`・`DistilledChaos.OnUse`・`LostLutePower` は、どれも
`CardPileCmd.AutoPlayFromDrawPile` の 6 引数の版（5 引数の版はそのまま 6 引数の版を呼ぶ）を通る。この版は 2 段で動く:

1. **確保**: `CombatManager.IsOverOrEnding` なら何もせずに戻る。そうでなければ、最大 `count` 回、`ShuffleIfNecessary` の後に
   山札の先頭（`CardPilePosition.Top`）の札を選び、`cardModification` を呼んでゲームの一覧 `cards` に積み、`CardPileCmd.Add(card, PileType.Play)` で
   Play に移す。山札と捨て札が両方とも空になると、そこで確保を打ち切る。
2. **消化**: `cards` の順に、所有者が死んでいれば打ち切り（残りの札は Play に残る）、そうでなければ `ExhaustOnNextPlay = forceExhaust` を付けて
   `CardCmd.AutoPlay(choiceContext, card, null)` を呼ぶ。`AutoPlay` は `IsOverOrEnding` か所有者の死亡で何もせずに戻り（子が戦闘を終わらせると、
   後ろの札は Play に残ったまま消化されない）、プレイ不可（`CardKeyword.Unplayable`）・`Hook.ShouldPlay` の拒否・対象が無いときは、開始の履歴を作らずに
   `CardCmd.MoveToResultPileWithoutPlaying` → `CardModel.MoveToResultPileWithoutPlaying` で結果の山（廃棄〔`ExhaustOnNextPlay`・廃棄のキーワード〕・
   捨て札・複製は戦闘から除外）に送る。それ以外は `CardModel.OnPlayWrapper` で普通にプレイする（開始・完了の行が出る）。

**プレイヤーに見えるもの**: 確保の 1 枚ごとに、`CardPileCmd.Add` が札の node を作って表を向けて描き（`CreateCardNodeAndUpdateVisuals` →
`NCard.UpdateVisuals`。絵・名前・本文。`NCard.Visibility` は戦闘中つねに `Visible`）、山札の位置から画面中央の Play の位置
（`PileType.Play.GetTargetPosition`）へ飛ばす tween（`AppendPlayPileLerpTween`）の終わりを待ってから次の札に進む。したがって確保した札と、
その確保の順は、移した時点で画面に表で出る（後の札が前の札に重なる）。既存の `play_pile` の一覧も、同じ時点の `PlayPile.Cards` を同じ順で出している。
まだ移していない札（山札の残りの順）・選ぶのに使う乱数（`CardPilePosition.Random` の `CombatCardSelection`。いまの呼び手はどれも `Top`）は出さない。

**行**（`card_resolution_events` の中に、記録した時点の `History.Entries` の件数の後ろ、つまりその時点までの entry の後・その後に記録された entry の前に置く。
同じ位置の行は記録の順。記録の後に変わらないので、接頭部の性質はそのまま保たれる。どの行にも、ほかの行と同じ `turn_number`・`round`・`side` が付く）:

| `kind` | キー | 値 |
|---|---|---|
| `auto_play_reservation` | `call_id` | 戦闘ごとの呼出しの通し番号（1 から。全 Player の呼出しで数える） |
| | `parent_call_id` | 親のプレイが別の呼出しの消化から始まったなら、その呼出しの `call_id`（カスケードで出た荒廃の確保など）。それ以外は null |
| | `parent` | 呼出しの時点の `PlayerChoiceContext.LastInvolvedModel`。札の `OnPlay` なら、`CardModel.OnPlayWrapper` が札を積んだ `BranchingPlayerChoiceContext` の先頭がその札。フックなら `Hook` が積んだ listener（騒乱など）、ポーションなら `PotionModel.OnUseWrapper` が積んだポーション。`{ kind, model_id, uid, hidden_reason }`。`kind` は `card` / `potion` / `power` / `relic` / `other`、`uid` は札のときだけ。親の札が山札にある（`IAmInvincible` の自分のフック）ときは、移す前の山札の先頭を明かさないよう `kind`・`model_id`・`uid` を null、`hidden_reason: "draw_pile"`（その手のフックを持つ札は 1 種類なので、`kind` だけでも、確保が失敗して確保の行が続かないときに山札の先頭が推せる。行は記録の後に変えないので、確保の行が続いても伏せたまま）。context にモデルが無ければ `parent` 自体が null |
| | `parent_play_started_index` | 親の札の、まだ完了していないプレイ（`CardPlayStartedEntry` があって同じ `CardPlay` の `CardPlayFinishedEntry` が無い、最後のもの）の開始の行の、この配列での添字。親が札のプレイでない・そのプレイが別の Player の列にあるときは null |
| | `requested_count` | 引数 `count`（カスケードは X〔強化で +1〕、荒廃は 1） |
| | `position` | 引数 `position` の小文字（`top` / `bottom` / `random`） |
| | `force_exhaust` | 引数 `forceExhaust`（荒廃は true） |
| `auto_play_reserved` | `call_id`・`reserve_index`・`uid` | 札が所有者の Play に入った（`CardPile.AddInternal`）時点。`reserve_index` はゲームの一覧 `cards` での位置（0 から）。`Add` が失敗した札（戦闘の山への移動で `CombatManager.IsEnding`・`!CombatManager.IsInProgress`、札ごとに `HasBeenRemovedFromState`・所有者の死亡）は Play に入らず、表にも出ないので行を作らない（そのとき `reserve_index` が飛ぶ） |
| `auto_play_dispatch` | `call_id`・`reserve_index`・`uid` | 消化のループが `CardCmd.AutoPlay` を呼び、`AutoPlay` が冒頭で戻らなかった（戦闘が続いていて所有者が生きている）時点。この後に `reservation` の付いた開始の行が無ければ、札はプレイされずに結果の山に送られた（プレイ不可など）か、開始の前に戦闘が終わった |

- **子のプレイ**: 消化から始まったプレイ（リプレイで複数回になるものも）の開始・完了の行には `reservation: { call_id, reserve_index }` が付く。
  対象は既存の `target`。消化の外の自動プレイ（予約を通らないもの）は `reservation: null`。
- **残った予約**: `auto_play_reserved` があって `auto_play_dispatch` が無い札は、まだ消化されていない（解決の途中の snapshot）か、
  所有者の死亡・終戦で Play に残った。戦闘が続いているあいだ、消化されない札は残らない。
- **入れ子**: 子の荒廃の確保は、子の開始の行の後に、`parent_call_id` を親の呼出しにした `auto_play_reservation` として出る。
  `parent_call_id` は親が札のプレイのときだけ決まる。フックが呼ぶ予約（子のプレイの `AfterCardPlayed` から呼ぶ `LostLutePower` など）は、
  親が札でないので `parent_call_id: null` になり、どの子のプレイの中で起きたかは行の位置（その子の開始と完了の間）からしか読めない。
  アイアンクラッドの範囲（カスケード・荒廃・悪魔・騒乱）では、フックの呼出しが子のプレイの中で起きることはない。
- **読めないとき**: 下の読取専用の patch が入らなかったとき（版の更新で名前が変わったなど）と、この戦闘で記録に 1 回でも失敗したときは、
  予約の無い短い列を返さず、配列全体を null・理由・warning にする（記録の失敗は次の戦闘で消える）。
- **ゲームへの影響**: Harmony の patch はすべて読み取りで、ゲームの呼出しを飛ばさず・順を変えず・乱数を引かない。
  `AutoPlayFromDrawPile` の前置（呼出しの記録と、`cardModification` を「元の delegate を同じ札で呼んでから札を控える」delegate に包む）・
  後置（`Task` の完了で呼出しを閉じる）、`CardPile.AddInternal` の後置、`CardCmd.AutoPlay` の前置・後置、`CombatHistory.CardPlayStarted` の前置
  （開始の entry に予約を結ぶ）、`CombatHistory.Clear` の前置・後置（戦闘の終わりの列を取ってから予約を捨てる）、`CombatManager.ProcessPendingLoss` の前置。
- **Markdown**: 既存の History 行の件数に `auto_play_reservation:1, auto_play_reserved:3, auto_play_dispatch:3` のように種類ごとに足される。

出典は v0.114.0 `sts2-ae309f85` の `CardPileCmd.AutoPlayFromDrawPile`（5・6 引数）/ `ShuffleIfNecessary` / `Add` / `GetTweenForCardsChangingPiles` /
`CreateCardNodeAndUpdateVisuals` / `AppendPlayPileLerpTween`、`PileTypeExtensions.GetTargetPosition`、`NCard.UpdateVisuals`、
`CardCmd.AutoPlay` / `MoveToResultPileWithoutPlaying`、`CardModel.OnPlayWrapper` / `MoveToResultPileWithoutPlaying`、`CardPile.AddInternal`、
`PlayerChoiceContext.LastInvolvedModel`、`BranchingPlayerChoiceContext`、`Hook.AfterCardPlayed` などの `PushModel` / `PopModel`、
`Cascade.OnPlay`、`Havoc.OnPlay`、`TheDevil.OnPlay`、`MayhemPower`、`IAmInvincible`、`DistilledChaos`、`LostLutePower`。

#### 戦闘を終えた操作の応答（ended_combat、schema 1.8.0）

戦闘の勝利では `CombatManager.EndCombatInternal` が `History.Clear()` を呼び、敗北では `CombatManager.ProcessPendingLoss` が `IsInProgress` を下ろすので、
戦闘を終えた操作の後の state には `combat_history` が無い。最後の子のプレイで戦闘が終わったカスケードの予約・子の解決を同じ操作から読めるように、
戦闘が終わった時点のローカル Player の `card_resolution_events` を取っておき、**その間に戦闘が終わった単独の POST の応答**に付ける:

```jsonc
{
  "status": "ok",
  "...": "...",
  "ended_combat": {
    "outcome": "victory",
    "card_resolution_events": [ /* 戦闘が終わった時点の列。行は上と同じ */ ],
    "combat_log": { /* 戦闘が終わった時点の battle.combat_log（seq 0 から保持している全行。schema 1.10.0） */ },
    "unavailable_reasons": {}
  }
}
```

- 取る時点: 勝利は `CombatHistory.Clear` の前（`EndCombatInternal` の中。turn state がまだある）で `outcome: "victory"`、敗北は
  `ProcessPendingLoss(turnState)` の前で、引数の turn state の `PendingLoss` があるときにその `State` から `outcome: "loss"`
  （現在の turn state でなく引数を読むので、古い turn state が再開して自分の戦闘を終えるときに別の戦闘を取らない）。
  戦闘の破棄（`CancelCombat`。turn state を先に捨てる）では取らない。
- 敗北の取得は別の patch（Harmony ID `com.sts2mcp.endedcombatloss`）。これが入らなくても失うのは敗北の `ended_combat` だけで、
  `card_resolution_events` は出る（ゲームのログに `Ended combat capture of a loss unavailable`）。敗北の応答に `ended_combat` が無いことを、
  列が空だった証拠にしない。
- 付ける応答: 操作の前に控えた取得の通し番号より後に取ったものがあれば付ける。`wait: true` なら落ち着くまでの間に終わった戦闘も入る。
  `wait` なしの応答は、メインスレッドでの操作の実行の中で終わった戦闘だけ（ふつうは後で終わるので付かない）。後の操作には繰り返さない。マルチの POST には付けない。
- **engine は `wait: true` で落ち着いた（`settled: true`）応答の `ended_combat` だけを信じる。** `wait` なし・待ちの上限（`settled: false`）では、
  `EndCombatInternal` の `History.Clear` より前に応答が返ることがあり、そのときの取得は応答に付かず、戦闘の終わりと期間が重なっただけの
  次の POST に付くことがある（その POST の操作の結果ではない）。
- 列が読めなければ `card_resolution_events: null` と `unavailable_reasons.card_resolution_events`。
- `combat_log`（schema 1.10.0）は同じ時点の [戦闘の出来事の通し列](#戦闘の出来事の通し列battlecombat_logschema-1100) を `combat_log_since=0` で
  読んだもの（保持している全行。捨てた行があれば `since_truncated: true`）。勝利では `AfterCombatEnd` の通知までの行が入り、
  その後の `AfterCombatVictory` の行は入らない。読めなければ `null` と `unavailable_reasons.combat_log`。

出典は v0.114.0 `sts2-ae309f85` の `CombatManager.EndCombatInternal` / `ProcessPendingLoss` / `CancelCombat` / `DebugOnlyGetState` / `IsAboutToLose`、
`CombatHistory.Clear`、`LocalContext.GetMe`。試験は [`tests/DevConsoleContract`](../tests/DevConsoleContract/README.md)（応答への付け方）。

### 戦闘の出来事の通し列（`battle.combat_log`、schema 1.10.0）

戦闘中の `battle`（戦闘の画面と、戦闘中の選択画面の `battle`）に、その戦闘で起きたことを起きた順に並べた列を出す。
棚卸し（[`docs/event-inventory.md`](event-inventory.md)）で public-missing だった、通知の順・履歴の各種・山の移動・
手番の段階・選択の結果などを 1 本にしたもの。`card_resolution_events` はそのまま残す（同じドロー・プレイの行がこちらにも入る）。

```jsonc
"combat_log": {
  "version": 1,
  "known": true,
  "combat_id": "3",            // CombatManager.CurrentCombatId
  "capacity": 2000,            // 1 戦闘で保持する行数（超えたら古い行から捨てる）
  "default_window": 100,       // combat_log_since が無いときに返す最少の行数（最後の N 行。今の手番の頭まで広がる）
  "first_seq": 0,              // 保持している最も古い行の seq
  "next_seq": 182,             // 次の行の seq（= この戦闘で書いた行数）
  "window_first_seq": 82,      // rows[0] の seq
  "turn_first_seq": 139,       // 今の本人側の手番の頭の seq（schema 3.22.0。手番 1 は 0）
  "since_truncated": false,    // combat_log_since が first_seq より古かった（間の行は捨てた）
  "rows": [
    { "seq": 140, "kind": "turn_phase", "round": 2, "side": "player", "phase": "setup_player_turn", "player_id": "1" },
    { "seq": 141, "kind": "energy", "round": 2, "side": "player", "player_id": "1", "before": 0, "after": 3 },
    { "seq": 142, "kind": "modify", "round": 2, "side": "player", "hook": "ModifyHandDraw", "player_id": "1",
      "original": 5, "result": 5, "modifiers": [] },
    // CardPileCmd.DrawInternal は札を手札へ移して（pile_move と AfterCardChangedPiles）から履歴に書く（draw）
    { "seq": 143, "kind": "pile_move", "round": 2, "side": "player",
      "card": { "card_id": "BASH", "uid": "BASH#9" }, "owner_player_id": "1",
      "from": "Draw", "to": "Hand", "requested_to": "Hand", "position": "bottom", "via": "card_pile_cmd_add", "cloned_by": null },
    { "seq": 144, "kind": "draw", "round": 2, "side": "player", "source": "history", "entry": "CardDrawnEntry",
      "actor": { "combat_id": 1, "player_id": "1" },
      "card": { "card_id": "BASH", "uid": "BASH#9", "pile": "Hand" }, "from_hand_draw": true },
    { "seq": 145, "kind": "hook", "round": 2, "side": "player", "hook": "AfterCardDrawn", "scope": "combat",
      "args": { "card": { "card_id": "BASH", "uid": "BASH#9", "pile": "Hand" }, "from_hand_draw": true },
      "passes": [
        { "method": "AfterCardDrawnEarly", "listeners": [] },
        { "method": "AfterCardDrawn", "listeners": [
          { "model_type": "ChainsOfBindingPower", "model_id": "CHAINS_OF_BINDING_POWER", "kind": "power",
            "owner_combat_id": 1, "owner_player_id": "1", "declared_by": "ChainsOfBindingPower", "order": 3 } ] } ] },
    { "seq": 146, "kind": "flash", "round": 2, "side": "player", "model": { "model_id": "CHAINS_OF_BINDING_POWER", "kind": "power", "...": "..." } },
    { "seq": 160, "kind": "shuffle", "round": 2, "side": "player", "player_id": "1", "reason": "draw_pile_empty", "discard_count": 31, "draw_count": 0 },
    { "seq": 161, "kind": "hidden_rows", "round": 2, "side": "player", "reason": "shuffle_order", "count": 31 }
  ]
}
```

- 行は記録したら変わらない（`seq` の順。同じ戦闘の後の読みは、前の読みの行を同じ `seq` で含む）。行の順はゲームが
  その処理を行った順で、対になる行が隣り合うとは限らない（例: ドローは `pile_move` → `AfterCardChangedPiles` の `hook` →
  `draw` → `AfterCardDrawn` の `hook`）。対は `seq` の隣でなく札の `uid` で結ぶ。新しい戦闘（`CombatState` が
  替わる）で空になり `seq` は 0 から。戦闘の外・戦闘の始まる前には行を書かない。
- `?combat_log_since=<seq>`（GET の state だけ）: その `seq` から、保持している全行を返す。無ければ少なくとも最後の `default_window` 行
  （100 行。state と dump を重くしないため。全行は `combat_log_since=0` と `ended_combat.combat_log` で取る）。
  今の本人側の手番がそれより前から始まっていれば、窓は手番の頭まで広がる（`window_first_seq <= turn_first_seq`。schema 3.22.0）。
- `turn_first_seq`（schema 3.22.0）は、本人側の手番の始まりの行（`kind: "turn_phase"`・`phase: "start_turn"`・`side: "player"`。
  `CombatManager.StartTurn`。追加の手番も含む）のうち最後のものの `seq`。手番 1 は戦闘の開始の行も含めて 0 で、2 つ目の手番から動く。
  敵の手番の間は直前の本人側の手番の頭のまま。その行が上限で捨てられた手番では `first_seq > turn_first_seq` になり、
  窓は保持している先頭（`first_seq`）から始まる。このとき手番の初めの行は欠けている。`combat_log_since` を渡した読みの窓は広げない。
  捨てた行より前を求めたら `since_truncated: true` で、保持している先頭から返す。読み取りのたびに戻す（次の要求に持ち越さない）。
- 共通の項目: `seq`・`kind`・`round`（`CombatState.RoundNumber`）・`side`（`CurrentSide`）。札は `{card_id, uid, pile}`
  （uid は state の他の行と同じ登録簿）、生き物は `{combat_id, entity_id | player_id | monster_id}`、モデル（listener・修正した
  モデル・光ったもの・`cloned_by`）は `choice_source` の listener の行と同じ形（`BuildHookListenerRow`）。
- `known: false` と `unavailable_reasons`: patch の群を当てられなかった（`install: <群>: …`。その群の行は出ない）、または行を
  作れなかった（`<kind>: …`。その戦闘の列に穴がある）。穴のある列を完全な列として読まない。群は history・hooks・modify・
  piles・cards・creatures・energy・potions・powers・flash・phases で、それぞれ独立に当てる。どの群が当たったかは
  この `unavailable_reasons` だけで分かる（棚卸しの `--check` は文字列があるかしか見ない）。当て先が本物の `sts2.dll` で
  解決するかは [`tests/PatchTargetsContract`](../tests/PatchTargetsContract/README.md) が確かめる。

`kind` の一覧（出典は v0.114.0 `sts2-ae309f85`）:

| kind | いつ（patch） | 主な項目 |
|---|---|---|
| `draw` `generated` `play` `card_discarded` `card_exhausted` `card_afflicted` `block_gained` `damage_received` `attacked` `energy_spent` `monster_move` `potion_used` `power_received` `history` | 履歴に記録したとき（`CombatHistory` の公開の記録メソッド 19 件〔`CardPlayStarted` … `Summoned`。v0.115.0 で `MelodiesLost` が増え、その行は汎用の `history`（`entry: "MelodiesLostEntry"`）。それぞれ *Entry を 1 つ作って private の `Add` に渡す〕の prefix・postfix。呼出しで記録が 1 件増えたときだけ行にする。`IsLiveCombat` で捨てられた記録は出さない。private の `Add` には当てない: 先に別の patch で作られた `CardPlayStarted` の置き換えには `Add` がインライン化されていて、`Add` の patch を通らなかった） | `source: "history"`・`entry`（*Entry の型）・`actor`。`play` は `phase`（started / finished）と `card_play_events_this_turn` と同じ項目、`damage_received.result` と `attacked.hits[]` は `receiver`・`original_target`（`Hook.ModifyPreBlockDamageTarget` / `ModifyUnblockedDamageTarget` の差し替えの前）・`blocked`・`unblocked`・`overkill`・`block_broken`・`fully_blocked`・`killed`・`props`、`monster_move` は `move_id`（`MoveState.StateId`）・`targets`、`power_received` は `power`・`amount`・`applier` |
| `hook` | 通知 53 件（`Hook.After*` / `Before*` のうち棚卸しで public-missing だったもの）の始まり（static メソッドの prefix） | `hook`・`scope`（`combat` = `IterateCombatHookListeners`〔`ShouldSkipCombatEffect` の間は空〕、`combat_all`、`run`）・`args`（引数。札・生き物・パワー・ポーション・プレイ・ダメージの結果・修正したモデルの列・数値・列挙）・`passes`（巡ごと〔Early・通常・Late〕の、その巡のメソッドを上書きしている listener） |
| `modify` | `Hook.ModifyHandDraw`（毎回）、`ModifyHpLost` / `ModifyPowerAmountGiven` / `ModifyPowerAmountReceived` / `ModifyCardPlayResultLocation`（修正したモデルがあるときだけ）の postfix | `hook`・`original`・`result`・`modifiers`。`CreatureCmd.GetDamageResultsPreview` 中の HP 補正は除外する。v0.115.0 の `CreatureCmd.Damage` は 1 ヒットごとに `GetDamageResults` を `Hook.BeforeDamageReceived` の前と後の 2 回呼び（どちらも `DamagePreviewTiming.None`）、適用するのは後の結果なので、`ModifyHpLost` の行は 1 ヒットに 2 組出うる（1 回の `GetDamageResults` が段〔`HpLossHookPhase` の BeforeWuppy・BeforeOsty・AfterOsty〕ごとに `Hook.ModifyHpLost` を呼ぶので、1 組は複数行。後の組が適用された値。適用されない前の組を見分ける欄は無い）。パワーの量は `PowerCmd` が渡す可変のパワーのときだけ（カードの説明の `PowerVar` のプレビューは正準のモデルを渡すので出来事にしない） |
| `pile_move` | 札が山に入ったとき（`CardPile.AddInternal` の prefix。`CardPileCmd.Add` が渡された札を置くときと、手動のプレイの Hand → Play。Add の listener の中で別の命令〔`CardCmd.Transform` など〕が置いた札は Add の行にしない） | `card`・`from`（直前の `RemoveInternal`）・`to`（手札が満杯なら捨て札）・`requested_to`・`position`（`top` / `bottom` / `random`）・`via`・`cloned_by` |
| `shuffle` `hidden_rows` | `CardPileCmd.Shuffle` の prefix | `reason`（`draw_pile_empty` = `ShuffleIfNecessary` が呼んだシャッフル、`explicit` = それ以外〔`AfterShuffle` の listener の中のシャッフルも〕）・`discard_count`・`draw_count`。シャッフル自身の `CardPileCmd.Add` の間の行（山の移動・`AfterCardChangedPiles`・その listener の行）は新しい山札の順に並ぶので書かず、Add が終わったときに件数を `hidden_rows`（`reason: "shuffle_order"`・`count`）で出す。その後の `AfterShuffle` の listener がする移動（計略の Draw → Hand など）は通常どおり行になる |
| `removed_from_combat` `exhaust` `discard_and_draw` `card_change` | `CardPileCmd.RemoveFromCombat`・`CardCmd.Exhaust`（`caused_by_ethereal`）・`CardCmd.DiscardAndDraw`（`cards`・`draw_count`）の prefix、`CardTransformation.GetReplacement` の postfix（`change: "transform"`・`pile`・`from`・`to`） | `CardCmd.Discard` は `DiscardAndDraw(…, 0)` に渡すので、ただの捨て札も `discard_and_draw`（`draw_count: 0`）の行になる |
| `creature` `hp` `block` | `CreatureCmd.Add`（`added`）/ `Kill`（`kill`・`force`）/ `Escape`、`Heal` / `SetCurrentHp` / `GainMaxHp` / `LoseMaxHp` / `SetMaxHp` / `SetMaxAndCurrentHp` / `LoseBlock` の prefix | `action`・`target`・`amount`・`hp_before`・`max_hp_before`・`block_before`（変わった後の値は次の行・state）。ワッピーの `added` 行には `hp`・`max_hp` が入る。`Relics.Wuppy.SummonPet` が内部 setter で HP を設定した後、`PlayerCmd.AddPet` が呼ぶ `CreatureCmd.Add` の入口で読む。 |
| `energy` | `PlayerCombatState.Energy` の setter（変わったときだけ。どの命令でも） | `player_id`・`before`・`after` |
| `potion` | `PotionCmd.TryToProcure`（`procure`）・`Player.AddPotionInternal`（`added`・`success`・`failure_reason`）・`PotionCmd.Discard` | |
| `power` | `PowerCmd.Apply`（`apply`・要求した `amount`）/ `ModifyAmount` / `Decrement` / `TickDownDuration`（`skipped` = `SkipNextDurationTick`）/ `Remove` の prefix | 与えた後の量は `power_received` の行 |
| `flash` | `RelicModel.Flash` / `PowerModel.Flash`（効果が働いた合図） | `model` |
| `turn_phase` | `CombatManager` の手番の段階 12 件（表の並びは宣言の順。実際の順は下の注）（`StartCombatInternal`・`StartTurn`・`RunAutoPrePlayPhase`・`SetupPlayerTurn`・`EndPlayerTurnPhaseOneInternal`・`DoTurnEnd`・`ResolveTurnEndCardEffects`・`FlushPlayerHand`・`EndPlayerTurnPhaseTwoInternal`・`SwitchFromPlayerToEnemySide`・`EndEnemyTurnInternal`・`EndCombatInternal`）の始まり | `phase`（snake_case）・`player_id`・`card` |
| `selection` | `CardSelectCmd` / `RelicSelectCmd` の Task が同じ生きた試行で成功したとき（内側の入口だけ） | `selector`・`outer_selectors`・`opener`・`opened_at_seq`（開いたときの `next_seq`）・`offered`・`offered_from`・`chosen`・`skipped`。`offered` は入口に渡された札（`offered_from: "arguments"`）か、札の列を取らない入口では開いたときの手札・戦闘の山の札をその順で（`offered_from: "Hand"` / `"Discard"` など。選べるかはゲームが決める〔`FromHandForUpgrade` は強化できる札、`filter` の引数〕）。山札からの選択は `offered: null` と `offered_hidden_reason: "draw_pile"`、どちらも記録が無ければ `offered: null` と `offered_unavailable_reason` |

戦闘中 choose の `selection` 行に付く `choice_identity`・`chooser_player_id`・`screen_observed` と UID の契約は
[戦闘の試行と choose の識別](#戦闘の試行と-choose-の識別schema-1140) を参照。
schema 1.14.0 から、`FromChooseACardScreen` の確定行の `offered` / `chosen` に `uid` が入るのは、画面で照合した呼出しの候補実体について登録済みの UID を確認できた場合に限る。
戦闘中の `FromSimpleGrid` の UID は [戦闘の格子選択の UID](#戦闘の格子選択の-uidschema-3200) を参照。

行にならないもの・順の注:

- 手番の段階の実際の順（プレイヤーの手番の終わりから）: `end_player_turn_phase_one_internal` → `do_turn_end`（→ 終了時の効果の札ごとに
  `resolve_turn_end_card_effects`）→ `end_player_turn_phase_two_internal` → `flush_player_hand`（`EndPlayerTurnPhaseTwoInternal` の中で
  呼ぶ）→ 手札の `pile_move` → `switch_from_player_to_enemy_side` → 敵の `start_turn` … → `end_enemy_turn_internal`。行は各メソッドの入口で書く。
- 手番の初めのブロックの消失（`Creature.ClearBlock`）は行にならない。`block` の行は `CreatureCmd.LoseBlock` だけ（消えたことは
  `AfterBlockCleared` の通知〔上書きする listener があるとき〕と state で見る）。
- 戦闘を終わらせる一撃（とどめ）には `damage_received` の行が無い。ゲームが `CreatureCmd.Damage` で `!CombatManager.IsEnding` のときだけ
  `History.DamageReceived` を書くため。`attacked` と `creature`（`kill`）の行はある。
- 戦闘の初めに山札へ札を入れる処理（`Player.PopulateCombatState`）と初回のシャッフルは行にならない。

隠すもの（山札の順・乱数・敵の非公開の情報には触らない）:

- 山札の中の移動（Draw → Draw）の `pile_move` は `card: null`・`hidden_reason: "draw_pile"`。`removed_from_combat` の山札の札も同じ。
- 置いた位置の添字は出さない（`CardPilePosition.Random` の添字は乱数から決まる）。`position` は呼出しの引数だけ。
- シャッフルの間の行は上のとおり件数だけ。
- 山札から選ぶ選択（`FromCombatPile` の Draw）の `offered` は `null`・`offered_hidden_reason: "draw_pile"`（渡された順が山札の順）。
  ゲームが自分で決めた選択（候補が `MinSelect` 以下）の `chosen` も山札の順で返るので、山札の表示順に並べ替える。
- `modify` の `modifiers` と通知の引数のモデルの列は listener の順なので、山札の札が 2 つ以上あればその枠の中を山札の表示順に並べ替える。
- 通知の listener のうち山札の札は `order: null` で、山札の表示順に並べる（`BuildHookListenerRows`、`choice_source` と同じ）。
- どの patch も読むだけ（呼出しを飛ばさない・引数と戻り値を変えない・乱数を引かない）。

`listeners` は通知が始まった時点の列で、巡（Early・通常・Late）ごとに、その巡のメソッドを上書きしているもの（上書きの無い
listener は AbstractModel の何もしない既定を走る）。ゲームは巡ごとに列を作り直すので、前の巡で増えた・減った listener は
違うことがある。上書きしていても何もしないことがある（働いたかは `flash` と後の行で見る）。上書きしている listener が 1 つも無い
通知は行にしない。

Markdown は `battle` の末尾に `### Combat Log (last 15 of seq A-B)` と 1 行ずつの要約（詳細は JSON）。

契約試験は [`tests/CombatLogContract`](../tests/CombatLogContract/README.md)。行が実機の順で出るか・patch が当たるかは実機で確かめる。

#### 戦闘の格子選択の UID（schema 3.20.0）

`battle.combat_log.rows[]` の `kind: "selection"`、`selector: "FromSimpleGrid"` の行は、
`offered[]` と `chosen[]` の各札に `{card_id, pile, uid}` を出す。候補の引数と同じ参照で、
戦闘の UID 登録簿に載っている札には、`card_select.cards[]` と同じ UID を出す。`pile` は行を作る時点の
`CardModel.Pile` を読み、山に属さない札では `null` になる。照合は参照で行うため、同名の札や画面と候補引数の並び順の違いを扱える。

候補外の札と未登録の札は `uid: null` になり、行の `unavailable_reasons`（文字列の配列）に理由が付く。
候補が無い場合にも行に理由が付く。結果が空なら `chosen: []` と `skipped: true` を返す。`skipped` は結果の件数だけを表す。

出典は v0.115.0 のデコンパイル `sts2-370a9fc5` の `CardSelectCmd.FromSimpleGrid`、
`NSimpleCardSelectScreen.Create` / `CompleteSelection`、`CardModel.Pile` / `CombatState`。

### レリックの数値変数（追加、schema 3）

`player.relics[]` の各所有レリックに `vars`（変数名 → JSON 数値）を追加する。
戦闘中・戦闘外、単独・マルチのローカル player に共通の `BuildPlayerState` から出す。
例: 骨付き肉は `"vars": {"HpThreshold": 50, "Heal": 12}`、
バーニングブラッドは `{"Heal": 6}`、ブラックブラッドは `{"Heal": 12}`。
変数名はゲームの `DynamicVars` のキーをそのまま使い、ローカライズしない。

カードの `vs_targets[].values` と同じ名前 → 数値のオブジェクトだが、
レリックではプレビューの整数値ではなく、現在の `DynamicVar.BaseValue`（decimal）を
丸めずに読む。例えば `BowlerHat` の `GoldIncrease` は `1.25`、
`UndyingSigil` の `DamageDecrease` は `0.5`。本文では百分率などに整形されることがある。
残り回数などゲームが更新する値も含み、初期定数だけの一覧ではない
（例: `WingedBoots.TimesUsed` が更新する `Rooms`）。数値を読むために
プレビュー更新・ゲームのフック・RNG・setter を呼ばない。集合は private `RelicModel._dynamicVars` をそのまま読み、
null なら作る `DynamicVars` の getter は呼ばない（schema 12、`cat12079801/sts2#1020`）。

`StringVar` は表示文字列で、継承した `BaseValue` の 0 はダミーのため除く。
数値変数がない、または文字列だけなら `vars: {}`。
集合が null・列挙の失敗のときは `vars` を null にし、レリック行の `unavailable_reasons.vars` と
`warnings` の `player.relics.<ID>.vars` に理由を書く（schema 12。それより前はキーごと省略していた）。
1 つの変数が読めなければその名前を null にし、`unavailable_reasons["vars.<名前>"]` と `warnings` の
`player.relics.<ID>.vars.<名前>` に理由を書いて、他の変数は残す。代用の 0 は返さない。null は unknown と扱い、空オブジェクトと区別する。
項目は schema 3 のときの追加。Markdown は読めた `vars` を出さず、失敗だけ `(vars: null (理由))` / `(vars: 名前=null (理由))` を付ける。

出典（sts2-9cb4f1ad）: `RelicModel.DynamicVars / CanonicalVars / DynamicDescription`、
`DynamicVar.BaseValue / IntValue / PreviewValue`、`DynamicVarSet.GetEnumerator / InitializeWithOwner`、
`StringVar` のコンストラクタと `ToString`、各レリックの `CanonicalVars`。
回復量と条件は `MeatOnTheBone.WillHealOnCombatFinished / AfterCombatVictoryEarly`、
`BurningBlood.AfterCombatVictory`、`BlackBlood.AfterCombatVictory`、
倍率は `BowlerHat.ModifyGoldGained`、`UndyingSigil.ModifyDamageMultiplicative` を参照。

### レリックの戦闘中状態（追加、schema 3）

`player.relics[]` の対象レリックに `combat_state` を追加する。
生きた戦闘と PlayerCombatState がある間だけ出し、戦闘外・対象外では省略する。
単体とマルチのローカル player は共通の実装。例えば百年パズルは
`"combat_state": {"used_this_combat": false}` が、初回の非ブロックダメージ後に true になる。
戦闘単位の消費は、ラン単位の `used_up` から独立している。

クラス別の許可リストにある bool / int / decimal だけを読み、false / 0 も出す。
公開 getter を優先し、private フィールドは名前・型を指定して読む。
private フィールドが読めなければキーを省略し、`warnings` に
`player.relics.<ID>.combat_state.<key>` を記録する。欠落は unknown と扱うこと。
ペン先 `attacks_played`、冥銭 `cards_exhausted` / `ethereal_count`、毛皮のコート
`affects_current_room` は、失敗時にキーを `null` にし、`combat_state.unavailable_reasons`
にもキーごとの理由を出す。成功した他の値は保持する。
追加項目なので版は上げていない（schema 4 のときの追加）。旧 MOD・旧 dump は追加項目を持たない。
Markdown にも `(used this combat: yes)`、`(used this turn: no)` 等を付ける。
虹の指輪は各種別の枚数と発動数、肉兵は cooldown、脈打つ亡骸は HP 損失累積を表示する。

schema 12（`cat12079801/sts2#1020`）で、手番ごとの数（苦無・手裏剣・扇子・鎖鎌の `attacks_played_this_turn`、
レターオープナーの `skills_played_this_turn`、懐中時計の `cards_played_this_turn`）と、オリハルコン（偽物も）の `should_trigger` を足した。
これらは失敗時にキーを `null` にし、`combat_state.unavailable_reasons` に理由を出す。`counter` は表示値（数 % 閾値、発動演出の間は閾値）なので、数そのものはこれを読む。

全項目名・意味・戻る時機と、出す／出さない判断のソース出典は
[レリックの戦闘中の内部状態](relic-combat-state.md) を参照。

### レリックの保存カウンタ（`run_state`、schema 12）

戦闘をまたいで残る `[SavedProperty]` の数・印を、戦闘中・戦闘外とも `player.relics[].run_state` に出す（`cat12079801/sts2#1020`）。
次の発動が次の戦闘・休憩所・報酬画面にあり得るため、`combat_state`（戦闘中だけ）とは分ける。
private の裏のフィールドを名前・宣言型で読み、getter・setter・フック・乱数は呼ばない。読めなければキーを `null` にし、
`run_state.unavailable_reasons.<key>` と `warnings` の `player.relics.<ID>.run_state.<key>` に理由を書く。対象外のレリックには付かない。
組み立て全体が失敗したら（型の読み込み・JIT など）`run_state: null` とレリック行の `unavailable_reasons.run_state`・`warnings` の
`player.relics.<ID>.run_state`。`combat_state` も schema 12 から同じ形（以前はキーごと省略）。

| レリック | 項目 ← private フィールド |
|---|---|
| ヌンチャク `Nunchaku` | `attacks_played` ← `_attacksPlayed` |
| 音叉 `TuningFork` | `skills_played` ← `_skillsPlayed` |
| `IronClub` | `cards_played` ← `_cardsPlayed` |
| `HappyFlower`・`FakeHappyFlower`・`Pendulum`・`PollinousCore` | `turns_seen` ← `_turnsSeen` |
| `Girya` | `times_lifted` ← `_timesLifted` |
| `LastingCandy` | `combat_rewards_seen` ← `_combatRewardsSeen` |
| `BookOfFiveRings` | `cards_added` ← `_cardsAdded` |
| `VenerableTeaSet`・`FakeVenerableTeaSet` | `gain_energy_in_next_combat` ← `_gainEnergyInNextCombat` |
| `PumpkinCandle` | `kindle_count` ← `_kindleCount` |
| `SwordOfStone` | `elites_defeated` ← `_elitesDefeated` |
| `WingedBoots` | `times_used` ← `_timesUsed` |
| `SilverCrucible` | `times_used` ← `_timesUsed`、`treasure_rooms_entered` ← `_treasureRoomsEntered` |
| `FishingRod` | `combats_seen` ← `_combatsSeen`（`RoomType.Monster` の戦闘だけ。エリート・ボスは数えない） |
| `ToyBox` | `combats_seen` ← `_combatsSeen`（使い切るまでのすべての戦闘） |
| `WongosMysteryTicket` | `combats_finished` ← `_combatsFinished` |
| `PaelsWing` | `rewards_sacrificed` ← `_rewardsSacrificed` |
| `LavaRock` | `has_triggered` ← `_hasTriggered` |

`HappyFlower` / `FakeHappyFlower` は `BeforeSideTurnStart` で所有者の `turns_seen` を進め、
0 なら付与を予約する。`AfterPlayerTurnStartEarly` は所有者の予約を解除してエナジーを付与する。
付与の予約は `player.relics[].internal_state.grant_energy_this_turn` に private フィールドの実値を bool で出す。
`CombatManager.SetupPlayerTurn` の初手ドローの途中では予約が残り得る。

閾値・量は `vars`（例: ヌンチャクの `Cards`・`Energy`）にある。Markdown は `combat_state` と同じ形で `(attacks played: 7)` を足す。
各項目の意味・リセットの時機・出典は [レリックの戦闘中の内部状態](relic-combat-state.md#保存カウンタrun_stateschema-12) を参照。
解決中のフック間では過渡的な値が見え得るため、行動計画は解決後の snapshot を使う。

### Card Object (in hand)

```jsonc
{
  "index": 0,
  "uid": "STRIKE_IRONCLAD#0",
  "id": "STRIKE_IRONCLAD",
  "name": "Strike",
  "type": "Attack",          // Attack, Skill, Power, Status, Curse
  "cost": "1",               // Energy cost as string ("X" for X-cost)
  "star_cost": null,         // Regent star cost as string, null if N/A
  "description": "Deal 6 damage.",
  "target_type": "AnyEnemy", // None, Self, AnyEnemy, AllEnemies, etc.
  "affliction": null,
  "enchantment": null,
  "dynamic_vars": { "Damage": 6 }, // Current decimal BaseValue, by game variable name
  "unavailable_reasons": {}, // Card detail read failures, by field path
  "can_play": true,
  "unplayable_reason": null, // UnplayableReason flag names, e.g. "EnergyCostTooHigh"; null if playable
  "exhaust_on_next_play": false, // Combat-only CardModel.ExhaustOnNextPlay; see below
  "energy_cost": { /* Energy Cost Object below; combat only */ },
  "is_upgraded": false,
  "is_upgradable": true,
  "upgrade_level": 0,        // CardModel.CurrentUpgradeLevel
  "max_upgrade_level": 1,    // CardModel.MaxUpgradeLevel
  "local_keyword_ids": [],   // CardKeyword names on the card itself; see 戦闘の強化結果
  "keyword_ids": [],         // Effective in combat (local + Hex, Phantom Blades ...)
  "retain_this_turn": false, // CardModel.ShouldRetainThisTurn
  "single_turn_retain": false,
  "upgrade_preview": { "status": "ready", /* see 戦闘の強化結果 */ },
  "tags": ["Strike"],        // CardTag enum names; [] if none
  "keywords": [ /* Keyword Objects */ ]
}
```

#### 対象別のダメージプレビュー（schema 2.0.0）

- `vs_targets[].damage` は、手札の対象付き `values.CalculatedDamage`、無ければ `values.Damage` の値。
  `CardModel.UpdateDynamicVarPreview` を対象ごとに実行し、各変数の `PreviewValue` を整数にして載せる。
  v0.115.0 の `DamageVar.UpdateCardPreview` / `CalculatedDamageVar.UpdateCardPreview` は、
  `Hook.ModifyDamage` の後に `CreatureCmd.GetDamageResultsPreview(…, DamagePreviewTiming.Immediate)` を呼び、全結果行の
  `BlockedDamage + UnblockedDamage + OverkillDamage` を足す。`UnblockedDamage` は補正後の HP 減少。
  肩代わりの結果行も合計に含む。`values.OstyDamage` も `OstyDamageVar.UpdateCardPreview` が同じ試算を使う。
  `DamagePreviewTiming` を読むのは `HardenedShellPower.ModifyHpLostBeforeOstyLate` の `Poison`（毒の試算）だけなので、
  `Immediate` の値は v0.114.0 の試算と同じ。MOD の観測は呼び出し元の `timing` をそのまま渡す。
  例外: v0.115.0 の `DamageVar.UpdateCardPreview` は、`Props` に範囲攻撃の印 `ValueProp.IsAoe`（0x40）がある変数では対象を null にして、
  対象別の試算（`GetDamageResultsPreview`）をしない。使う札は Fool の `Timber`（`OnKillDamage`）だけで、アイアンクラッドには関係しない。
  `damage_input.props` に 0x40 が立つことがある。
- `damage` には現在のブロックと、ゲームが試算で適用する上限・HP 補正が反映済み。
  `SlipperyPower.ModifyHpLostAfterOsty`、`HardenedShellPower.ModifyHpLostBeforeOstyLate`、
  `HardToKillPower.ModifyHpLostBeforeOstyLate`、`TheBoot.ModifyHpLostAfterOstyLate` を再適用しない。
  例えば単一の結果行で、ブロックが 5、HardToKill が 3、補正前の攻撃が 10、HP が十分なら、値は 8（吸収 5 と HP 減少 3）。
  `damage_cap` は対象にある最初の該当パワーの説明。HardToKill の `per_hit_max` はブロックを引いた後、
  Osty へ転送する前の HP 減少の上限を表す。`damage_cap.effective_damage` は schema 2.0.0 で削除。
  霊体は `IntangiblePower.ModifyDamageCap` でブロック前のダメージを、`ModifyHpLostAfterOsty` で Osty 処理後の HP 減少を、それぞれ 1 に制限する。
- `hits` は `HitCount`、無ければ `CalculatedHits`。明示された 0・1 も出す。`Repeat` は攻撃回数に含めない。
  解体は対象に弱体（Vulnerable）が無いとき、悪意は所有者が当手番に HP を失っていないときに 1 回とする。
  条件を満たす場合は本体のプレビュー回数を使う（`Dismantle.OnPlay`、`Spite.OnPlay` / `LostHpThisTurn`）。
- `total_damage` は両方の欄が読めた場合の `damage * hits`。同じ現在の状態で試算した値の積なので、
  連続ヒットでブロックが減る、Slippery の回数を消費する、HardenedShell の手番内残量を使う、
  ランダムな攻撃が別の対象に当たる、といった変化は反映しない。対象の HP 減少や撃破の判定には、ヒットごとの観測と別の計算が必要。

##### ブロック前のダメージ入力（schema 2.2.0）

`player.hand[].vs_targets[]` の各対象行に、同じ行の `damage` に使う動的変数の `damage_input` を返す。
敵を対象とする実手札で、`CalculatedDamage` または `Damage` があるときが対象。`damage` と同じ優先順で選ぶ。

| 項目 | 型と読取元 |
| --- | --- |
| `var_name` | 文字列。`CalculatedDamage` または `Damage` |
| `base_for_target` | JSON 数値。`Hook.ModifyDamage` の入力。通常変数は `BaseValue`、計算変数は `CalculatedVar.Calculate(target)` の結果 |
| `before_block` | JSON 数値。`CreatureCmd.GetDamageResultsPreview` の入力。ダメージ補正と前段の上限を経た量 |
| `props` | 整数のビットマスク。両段に共通する実引数の `ValueProp`（`Unblockable=2`、`Unpowered=4`、`Move=8`、`SkipHurtAnim=16`、`FromArrow=32`） |
| `modifier_dealer_combat_id` | `Hook.ModifyDamage` の dealer の `Creature.CombatId`（uint） |
| `preview_dealer_combat_id` | `CreatureCmd.GetDamageResultsPreview` の dealer の `Creature.CombatId`（uint） |

量は C# の `decimal` の精度のまま出す。利用側も JSON 数値を十進数として読み取る。
各 dealer の実引数が null のときは対応する ID が null になり、理由は付かない。
引数を観測できない場合、計算段の組合せが一致しない場合、個体の `CombatId` が欠ける場合は、対象行を保持し、
該当項目を null にして `damage_input.unavailable_reasons.<項目>` と `warnings` に理由を出す。
プレビュー自体が途中で例外終了した場合は、変数名を宣言から選び、`values: null` と対象行の
`unavailable_reasons.values` を返す。

出典は v0.114.0 の `CardModel.UpdateDynamicVarPreview`、`DamageVar.UpdateCardPreview`、
`CalculatedDamageVar.UpdateCardPreview` と、上表のクラス・メソッド。
カード・動的変数・対象の参照を照合し、同じ変数呼出し内の引数を取る。
`CalculatedDamageVar.UpdateCardPreview` で `IsFromOsty` が真の場合、補正段の dealer は `card.Owner.Osty`、
試算段の dealer は `card.Owner.Creature`。既存の `damage`、`values`、`hits`、`total_damage` は同じ対象プレビューから読む。

### Pile Card Object (draw/discard/exhaust/play piles)

```jsonc
{
  "uid": "STRIKE_IRONCLAD#0",
  "name": "Strike",
  "type": "Attack",
  "rarity": "Basic",         // CardModel.Rarity enum name, as on hand rows (schema 1.12.0)
  "target_type": "AnyEnemy",
  "is_upgraded": false,
  "is_upgradable": true,
  "tags": ["Strike"],
  "affliction": null,
  "enchantment": null,
  "dynamic_vars": { "Damage": 6 },
  "unavailable_reasons": {},
  "can_play": true,          // CardModel.CanPlay at the card's current pile (not "playable from here")
  "unplayable_reason": null,
  "cost": "1",               // Energy cost as string ("X" for X-cost)
  "star_cost": null,          // Regent star cost as string, null if N/A
  "exhaust_on_next_play": false,
  "energy_cost": { /* Energy Cost Object below */ },
  "description": "Deal 6 damage.",
  "upgrade_level": 0,
  "max_upgrade_level": 1,
  "local_keyword_ids": [],
  "keyword_ids": [],
  "retain_this_turn": false,
  "single_turn_retain": false,
  "upgrade_preview": { "status": "ready", /* see 戦闘の強化結果 */ }
}
```

### 戦闘カードの詳細（追加、schema 4）

`player.hand[]` / `draw_pile[]` / `discard_pile[]` / `exhaust_pile[]` /
`play_pile[]` は同じ読取処理で次の項目を出す。
単体・マルチのローカル player は共通の `BuildPlayerState` を通る。
対象は戦闘中の手札と4パイルで、各行は既存の `uid` で照合できる。

- `type` / `target_type` は `CardModel.Type` / `TargetType` の enum 名。
- `rarity` は `CardModel.Rarity`（`CardRarity`）の enum 名（`Basic` / `Common` / `Uncommon` / `Rare` / `Ancient` / `Event` /
  `Curse` / `Status` / `Quest` など、ゲームの `ToString()` のまま）。手札の行は共通の表示項目（`BuildCardInfo`）で
  同じ値を出し、4 パイルの行も同じ値を出す（schema 1.12.0）。札の表に描かれている（帯の色）公開の値。
  泥棒バッタの窃盗（`ThievingHopper.ThieveryMove`）は山札と捨て札の札から `Rarity != Quest` と `_stealPriorities`
  （アンコモン → コモン・レア・イベント → ベーシック → エンシェントかインビュード）で盗む札を絞る。
  4 パイルの行では読取失敗を null と `unavailable_reasons.rarity`・`warnings` にする。山札の行の並びは変えない（表示順のまま）。
- `is_upgraded` / `is_upgradable` は `CardModel.IsUpgraded`（`CurrentUpgradeLevel > 0`）/
  `IsUpgradable`（`CurrentUpgradeLevel < MaxUpgradeLevel`）の bool。手札では既存の値と同じ。
- `tags` は `CardModel.Tags` の `CardTag` enum 名の配列（`Strike` / `Defend` / `Minion` /
  `OstyAttack` / `Shiv` / `Wah` / `Cho` / `Ki` / `Shoot`）。ゲームは HashSet で持つので、
  enum の数値順に並べる。タグの無い札は `[]`。キーワード（`keywords`）とは別物で、
  `PerfectedStrike` や `PandorasBox` などが他の札を探すための目印（`CardTag` のコメント）。
- `can_play` / `unplayable_reason` は手札と同じ読取（`CardModel.CanPlay(out reason, out _)`）を
  4パイルの札にも行う。`unplayable_reason` は `UnplayableReason`（Flags）の enum 名で、
  複数なら `"HasUnplayableKeyword, EnergyCostTooHigh"` のようにゲームの `ToString()` のまま。
  値は `HasUnplayableKeyword` / `BlockedByHook` / `BlockedByCardLogic` / `EnergyCostTooHigh` /
  `StarCostTooHigh` / `NoLivingAllies`。
- `affliction` は `CardModel.Affliction` の `{ id, amount }`。
  `id` は `Id.Entry`、`amount` は現在の `Amount`（整数）。
- `local_ethereal` は災禍が呪詛（`Hexed`）の札だけに付く bool。札自身のエセリアル
  （`CardModel.GetKeywordsWithSources(KeywordSources.Local).Contains(CardKeyword.Ethereal)`。
  正準のキーワードと `CardCmd.ApplyKeyword` で付いたもの。オルゴール・幽霊の種など）。
  `HexPower.TryModifyKeywordsInCombat` は所有者の Hexed の札に Ethereal を Global として足すので、
  札のキーワード・本文にはこの寄与が混ざり、札自身の分と区別できない。呪術が外れると
  （`HexPower.AfterRemoved` が Hexed を消す）Global の分は無くなり、Local の分は残る。
  false も出す。災禍が無い・別の災禍の札にはキーが無い（呪詛の札で読めたときだけ bool）。
  災禍の読取に失敗した札にもキーは無い（`affliction` が null と理由になるので、呪詛かどうかが未確認）。
  `local_ethereal` 自体の読取失敗は null と `unavailable_reasons.local_ethereal`・`warnings`。
  `Local` だけを指定するので `Hook.ModifyKeywordsInCombat` は呼ばれず、キーワードの付け外しもしない
  （戦闘中の札は変更可能なモデルで、Local の集合は `MutableClone` → `CardModel.DeepCloneFields` で作成済みなので、この読取は何も作らない）。
  例は `{ "affliction": { "id": "HEXED", "amount": 2 }, "local_ethereal": false }`。
  Markdown は災禍の行に `affliction HEXED (amount 2, local ethereal no)`。
- `enchantment` は `CardModel.Enchantment` の `{ id, amount, status }`。
  `status` は `EnchantmentModel.Status` の enum 名（`Normal` / `Disabled`）。
  例は `{ "id": "VIGOROUS", "amount": 3, "status": "Disabled" }`。
  モメンタム（`Momentum`）だけ `extra_damage`（整数）を足す。`Momentum.EnchantDamageAdditive` が
  PoweredAttack に返す private の `_extraDamage` で、`Momentum.OnPlay` がプレイのたびに `Amount` を足す。
  現在値は、次のプレイ（再演の 1 回目）で PoweredAttack の各ダメージに加わる値。`CardModel.OnPlayWrapper` は再演の各回で札の `OnPlay` の後に `Momentum.OnPlay` を呼ぶので、増えるのは各回のダメージの後（1 回目のプレイには、そのプレイの増分は乗らない）。
  手札の `vs_targets` のプレビュー値（`DamageVar.UpdateCardPreview` / `Hook.ModifyDamage`）には、この加算が既に含まれる。足し直さない。
  宣言されたフィールドを読むだけで、getter・setter（`AssertMutable`）・フックは呼ばない。
  未プレイの 0 も出す。例は `{ "id": "MOMENTUM", "amount": 5, "status": "Normal", "extra_damage": 10 }`。
  読めない（フィールドの欠落・型違い）ときは null とし、`enchantment.extra_damage` の理由と `warnings` を付け、
  `id` / `amount` / `status` は保持する。他のエンチャントと災禍にはこのキーが無い。
- `dynamic_vars` は `CardModel.DynamicVars` の変数名から現在の `BaseValue` への辞書。
  小数・0・負数をそのまま JSON 数値で出す。`StringVar` は文字列用のため除外する。
  数値変数が0件なら `{}`。成長・強化を反映した現在値を毎回読む。
  EnchantedValue / PreviewValue ではない。CalculatedVar は計算前の基底値。
- `unavailable_reasons` は読取失敗のパスから理由への辞書。正常時は `{}`。

災禍・エンチャントの getter が正常に null を返したときは、その項目を null とし、
理由の辞書は空。読取例外が出たときは該当値を null にし、理由と `warnings` を付ける。
例として `affliction.amount`、`enchantment.status`、`enchantment.extra_damage`、`dynamic_vars.Damage` の失敗では、
同じオブジェクト内の読めた項目を保持する。変数一覧の取得・列挙の失敗は
`dynamic_vars` 全体を null にする。手札の `CanPlay` の例外も局所化し、
`can_play` / `unplayable_reason` を null と理由にする（パイルの札も同じ）。
項目の欠落がある旧 snapshot は未観測として扱う。

パイルの札の `can_play` は手札と同じ名前・同じ関数の値だが、「いまその札を出せるか」ではない。
`CardModel.CanPlay` は札の場所を見ない（`UnplayableReason` に「手札に無い」に当たる値は無い）。
手で出すには手札にあることが別に要る（MOD の `play_card` は手札の札だけを受け付ける）。
パイルの値は、その札の**いまの場所のまま**、いまの戦闘状態で `CanPlay` を評価した結果で、
次の点で「引いたときに出せるか」とも一致しない:

- エネルギー・星は**いま**の値で比べる（`PlayerCombatState.HasEnoughResourcesFor`）。
  引いた時点のエネルギーとは違い得るので、`EnergyCostTooHigh` / `StarCostTooHigh` は将来の予測に使えない。
  コストも札の**いまの場所**で評価する。手札・Play pile にある札だけに効くコストの修正（`FreeAttackPower` / `FreeSkillPower` / `FreePowerPower` / `FreeCardPower` / `VoidFormPower` / `EnsemblePower` / `VeilpiercerPower` の `TryModifyEnergyCostInCombat(Late)`、`BrilliantScarf`）は、山札・捨て札・廃棄札の札には効かない。パイルの行の `energy_cost.with_all_modifiers` も同じ。
- 札自身のロジック（`IsPlayable`）は札の場所を前提にしない。`GrandFinale.IsPlayable` は
  山札が0枚のときだけ真なので、山札にある間は自分が数に入り、必ず `BlockedByCardLogic` になる。
  `Clash.IsPlayable` は手札の全札を見るので、パイルにある間は自分を含まない手札で判定される。
- フック（`Hook.ShouldPlay`）は戦闘全体のリスナーを回す。`Normality` / `Enthralled` は
  **止める側の札自身が手札にあるとき**だけ他の札を止め、評価される札の場所は見ない。
  `ChainsOfBindingPower` / `RingingPower` / `SmoggyPower` は災禍の付いた札を、それぞれの条件のもとで場所に関係なく止める。
  `SlothPower` / `EncorePower` / `VelvetChoker` の枚数の制限も、場所に関係なく `BlockedByHook` にする。
- Play pile の札は解決中の snapshot なので、支払い済みのエネルギー・使用回数を反映した値になり得る。

ゲーム側の札の場所に依存しない理由（`HasUnplayableKeyword`、災禍による `BlockedByHook` など）は、
パイルでもそのまま読める。戦闘外は `CanPlay` が理由なしで false を返すが、パイルの行は戦闘中だけ出る。

山札の表示順は `Rarity` → `CardModel.CompareTo` → `uid`（ordinal 文字列比較）。
一次・二次比較にゲームの `NCardPileScreen.OnPileContentsChanged` の
`OrderBy(Rarity).ThenBy(card => card)` を使う。同順位は uid 順にして引く順を意図して隠す。
ゲームの安定ソートが同順位に残す格納順を、MOD はこの区間で正規化する。`CardModel.CompareTo` は
ID → 強化段階 → エンチャント ID → 災禍 ID → 解決後のエネルギーコスト →
BaseReplayCount → キーの ordinal 順で各 DynamicVar.BaseValue を比較する。
比較中の例外は `draw_pile.order` の warning とし、`Rarity` → `Id.Entry`（ordinal）→
`uid`（ordinal）の順に並べて返す。通常・例外時とも同順位の引く順を隠す。
捨て札・廃棄札は、ゲームと同じ格納順を保つ（`NCardGrid.SetCards` の `Ascending` は
入力順を保つ）。`play_pile` も格納順を保つ。
Markdown はパイルの札の本行末尾に `[Attack/AnyEnemy]` の形で型・対象を付ける。
存在する災禍・エンチャントと読取失敗の理由は短い子行で表示する。
モメンタムは `enchantment MOMENTUM (amount 5, extra damage 10)` の形で同じ子行に出す。
エンチャントは `status` が `Disabled` のときだけ `(disabled)` を付ける。
基底値は `base Damage 6, Vulnerable 2` の形で札ごとに1行にまとめる。
手札の型・対象は既存の行に表示し、プレイ可否が読めなければ `?` を付ける。
パイルの札は `can_play` が false のときだけ `  - can_play false (HasUnplayableKeyword)` の子行を付ける。
タグがあれば手札・パイルとも `  - tags Strike` の子行を付ける。強化済みは札名の `+` で分かる。
`energy_cost.unavailable_reasons` はコスト専用、行の `unavailable_reasons` は本節の項目用。

本節の項目は schema 4 で追加した（追加時に版は上げていない）。
同じ行の `upgrade_preview` の意味を変えたので schema 5 に上げた（次々節）。

出典（v0.113.0、`sts2-d009478a` デコンパイル）は `CardModel.Type` / `TargetType` /
`Affliction` / `Enchantment` / `DynamicVars` / `CanPlay`、`AfflictionModel.Amount`、
`EnchantmentModel.Amount` / `Status`、`EnchantmentStatus`、`DynamicVar.BaseValue`、`DynamicVarSet.GetEnumerator`、
`StringVar`。契約試験は詳細の取得・失敗・表示を検査する。
`extra_damage` の出典（v0.114.0、`sts2-ae309f85` デコンパイル）は `Momentum._extraDamage` /
`ExtraDamage` / `OnPlay` / `EnchantDamageAdditive`。
パイルの `can_play`・`is_upgraded` / `is_upgradable`・`tags` の出典（v0.114.0、`sts2-ae309f85` デコンパイル）は
`CardModel.CanPlay(out UnplayableReason, out AbstractModel)` / `IsPlayable` / `IsUpgraded` / `IsUpgradable` / `Tags`、
`UnplayableReason`、`CardTag`、`PlayerCombatState.HasEnoughResourcesFor`、`Hook.ShouldPlay`、
`Clash.IsPlayable`、`GrandFinale.IsPlayable`、`Normality.ShouldPlay`、`Enthralled.ShouldPlay`、
`ChainsOfBindingPower.ShouldPlay`、`RingingPower.ShouldPlay`、`SmoggyPower.ShouldPlay`。
[CardDetailsContract](../tests/CardDetailsContract/README.md)

### 札の効果の入力（schema 7）

戦闘中の札の行（`player.hand[]` と4パイル、戦闘中の choose の候補行、`upgrade_preview` の `ready`、
選択候補の `combat_instance.values`）は、[戦闘カードの詳細](#戦闘カードの詳細追加schema-4)と同じ読取で
次の項目も出す（`cat12079801/sts2#1019`）。本文・キーワードの表示からは分からない、その個体のプレイの入力。
どのキーも**全行に必ずあり**、読めた false・0 は実値、読取失敗は null と行の `unavailable_reasons.<key>`・`warnings`
（`ready` では失敗が1つでもあれば `unavailable`）。

| キー | 型 | 出典（v0.114.0、`sts2-ae309f85`） |
|---|---|---|
| `retain_this_turn` | bool | `CardModel.ShouldRetainThisTurn`（Retain キーワード〔実効〕、または単ターン保留） |
| `single_turn_retain` | bool | private `CardModel._hasSingleTurnRetain`（`GiveSingleTurnRetain` が立てる） |
| `sly_this_turn` | bool | `CardModel.IsSlyThisTurn`（Sly キーワード〔実効〕、または単ターンの Sly） |
| `single_turn_sly` | bool | private `CardModel._hasSingleTurnSly`（`GiveSingleTurnSly`。`CardCmd.ApplySingleTurnSly`〔`HandTrick`〕が呼ぶ） |
| `base_replay_count` | int | `CardModel.BaseReplayCount`（`SoldiersStew`・`Transfigure`・`HiddenGem`・`SwordSagePower` が足す。ターン終わりに戻らない） |
| `extra_replay_this_turn` | int | `CardModel.ExtraReplayThisTurn`（今ターンだけの追加。v0.114.0 の本体での代入は `CardModel.EndOfTurnCleanup` の 0 へのリセットのみ） |
| `enchanted_replay_count` | int | `CardModel.GetEnchantedReplayCount()` = `Enchantment?.EnchantPlayCount(BaseReplayCount + ExtraReplayThisTurn)`、付与が無ければその和 |
| `tinker_time_rider` | enum 名 | `MadScience.TinkerTimeRider`（`TinkerTime.RiderEffect`: `None` / `Sapping` / `Violence` / `Choking` / `Energized` / `Wisdom` / `Chaos` / `Expertise` / `Curious` / `Improvement`）。Mad Science（`MAD_SCIENCE`）の行だけ |

- 単ターンの2つは private フィールドをそのまま読む（getter の `AssertMutable`・setter・フックを呼ばない）。
  `EndOfTurnCleanup` が両方を false に戻し、`ExtraReplayThisTurn` を 0 にする。`BaseReplayCount` は戻らない。
  キーワードの Sly / Retain による実効の true と、単ターンだけの true は `single_turn_*` で区別する。
- `enchanted_replay_count` は、`CardModel.OnPlayWrapper` の再演の回数（`GetEnchantedReplayCount() + 1` 回のうち追加分）のうち、
  札自身と付与の分。他のモデルの `ModifyCardPlayCount`（パワー・レリック）は含まない。
  `Glam.EnchantPlayCount`は `Status` が `Disabled` でなければ `Times` を足す。`Glam.AfterCardPlayed` が
  その札の最初のプレイの後に `Disabled` にするので、同じ戦闘の2回目以降は足さない。`Spiral.EnchantPlayCount` は常に `Times` を足す。
  付与の数値変数を読む前に private `EnchantmentModel._dynamicVars` が作成済みか確かめ、未作成なら getter で作らずに失敗とする
  （戦闘中の付与は `EnchantmentModel.DeepCloneFields` で必ず作成済み）。
- `enchantment` の行に `dynamic_vars` を足す: 付与自身の数値変数の名前から現在の `BaseValue` への辞書
  （`StringVar` を除く。変数の無い付与は `{}`）。`GLAM` / `SPIRAL` の `Times` は、上の回数に足される値で、
  公開の `status`（`Normal` / `Disabled`）と合わせて読む（`GLAM` の `Disabled` は `Times` が残っていても足されない）。
  private `_dynamicVars` を読み、未作成なら null と `enchantment.dynamic_vars` の理由。1変数の失敗は
  `enchantment.dynamic_vars.<名前>`。例は `{ "id": "GLAM", "amount": 1, "status": "Normal", "dynamic_vars": { "Times": 1 } }`。
- `tinker_time_rider` は、Mad Science の `dynamic_vars` が全ライダーの変数（`ViolenceHits`・`SappingWeak` など）を持つので、
  どれが効くかを決めるために出す（`MadScience.OnPlay` / `ExecuteAttack` / `ExecutePower` がこの値で分岐する）。
  型は既存の `type`（`TinkerTimeType`）。他の札にはキーが無い。
- 複製（`ready`）は `MemberwiseClone` で単ターンのフラグ・リプレイ回数・ライダーを写し、`DeepCloneFields` で付与の変数も複製する。
  強化が変えるのは `OnUpgrade` が変える分だけ。
- Markdown は、単ターンの付与があれば `  - this turn only: retain, sly`、リプレイのどれかが 0 でなければ
  `  - replays: base 1, extra this turn 0, with enchantment 2`、Mad Science は `  - tinker time rider Violence`、
  付与の行に `Times 1` を付ける。読取失敗は理由付きの子行。

出典: `CardModel.ShouldRetainThisTurn` / `HasSingleTurnRetain` / `_hasSingleTurnRetain` / `IsSlyThisTurn` / `HasSingleTurnSly` /
`_hasSingleTurnSly` / `GiveSingleTurnRetain` / `GiveSingleTurnSly` / `BaseReplayCount` / `ExtraReplayThisTurn` /
`GetEnchantedReplayCount` / `EndOfTurnCleanup` / `OnPlayWrapper` / `DeepCloneFields`、`CardCmd.ApplySingleTurnSly`、
`EnchantmentModel.DynamicVars` / `_dynamicVars` / `DeepCloneFields` / `EnchantPlayCount`、`Glam.EnchantPlayCount` / `AfterCardPlayed`、
`Spiral.EnchantPlayCount`、`MadScience.TinkerTimeRider` / `OnPlay` / `CanonicalVars`、`TinkerTime.RiderEffect`、
`SoldiersStew.OnUse`、`Transfigure`、`HiddenGem`、`SwordSagePower`。
[CardDetailsContract](../tests/CardDetailsContract/README.md)・[CombatUpgradePreviewContract](../tests/CombatUpgradePreviewContract/README.md)

### 戦闘の強化結果（`upgrade_preview`、schema 5）

戦闘中の `player.hand[]` / `draw_pile[]` / `discard_pile[]` / `exhaust_pile[]` / `play_pile[]` の
**すべての行**に、その札の強化の状態と、その札そのものを1段強化した結果を出す（sts2#1003）。
強化の手段（神格化・武装・鍛冶の祝福・剃刀の歯・闘争心など）が手札にあるかどうかに関わらず出す。
単体・マルチのローカル player は共通の `BuildPlayerState` を通る。

行に足す項目（行の `unavailable_reasons` に読取失敗の理由が入る）:

- `upgrade_level` / `max_upgrade_level`: `CardModel.CurrentUpgradeLevel` / `MaxUpgradeLevel`。
  手札の行は以前から持っていた。上限は通常1、傷・めまい・アセンダーの災厄は0、汚れた短剣は 999999999。
- `local_keyword_ids`: `CardModel.GetKeywordsWithSources(KeywordSources.Local)`。札そのものの
  キーワード（印刷＋ `AddKeyword` − `RemoveKeyword`）。`CardKeyword` の enum 名を enum の数値順に並べる。
- `keyword_ids`: `CardModel.Keywords`（`KeywordSources.All`）。戦闘中の `Hook.ModifyKeywordsInCombat`
  （呪術の付いた札の Ethereal、ファントムブレードの Shiv の Retain など）を含む実効のキーワード。
  hover tips（`keywords`）とは別物で、関連札の説明に出る「保留」「廃棄」を対象札に付けない。
- `retain_this_turn` / `single_turn_retain` と Sly・リプレイの項目は、詳細と同じ読取で全行に出る
  （[札の効果の入力](#札の効果の入力schema-7)）。

`upgrade_preview` はどの行にも必ずあり、`status` が次の3値のどれかになる。
`from_level` は強化の始点（親の段階）、`unavailable_reasons` はプレビュー自身の失敗理由（正常時 `{}`）。

| `status` | 条件 | 中身 |
|---|---|---|
| `ready` | 親の `IsUpgradable` が真で、複製の段階が親＋1、上限・ID が親と一致 | 強化後の絶対値（下記） |
| `not_upgradable` | 親の `IsUpgradable` が偽で、段階が上限（上限0を含む）。複製しない | `status` / `from_level` / `unavailable_reasons` だけ |
| `unavailable` | 複製の失敗、必須の getter の例外、不整合（段階・上限・ID）、親の段階・可否が読めない | `status` / `from_level`（読めなければ null）/ `unavailable_reasons`（失敗した項目のパス）。部分的な値は出さない |

`unavailable` は「強化できない」ではなく「観測できなかった」。他の札と state の残りはそのまま返す。
多段の札（汚れた短剣）も `upgrade_preview` には**次の1段**を出す。
条件を満たすギャンブルチップ・あったか手袋の選択中は、さらに先の段を下記の `upgrade_preview_followups` で読める。

`ready` の項目（すべて強化後の複製の値）:

```jsonc
"upgrade_preview": {
  "status": "ready",
  "from_level": 0,
  "id": "STRIKE_IRONCLAD",
  "name": "Strike+",            // 表示名（段階の付いた名前）
  "description": "Deal 9 damage.", // 親のパイルでの通常表示の本文（「強化前→後」の比較表示ではない）
  "type": "Attack", "target_type": "AnyEnemy", "tags": ["Strike"],
  "upgrade_level": 1, "max_upgrade_level": 1,
  "is_upgraded": true, "is_upgradable": false,   // 次の強化ができるか（強化後の getter）
  "dynamic_vars": { "Damage": 9 },              // 全数値変数の BaseValue（StringVar を除く）
  "local_keyword_ids": [], "keyword_ids": [],
  "affliction": null, "enchantment": null,      // 戦闘カードの詳細と同じ形
  "retain_this_turn": false, "single_turn_retain": false, // 札の効果の入力（schema 7）
  "sly_this_turn": false, "single_turn_sly": false,
  "base_replay_count": 0, "extra_replay_this_turn": 0, "enchanted_replay_count": 0,
  "energy_cost": { "base": 1, "with_local_modifiers": 1, "with_all_modifiers": null,
                   "unavailable_reasons": { "with_all_modifiers": "detached_preview_context", ... }, ... },
  "star_cost_state": { "base": -1, "current": -1, "temporary_costs": [], ... },
  "cost": "1", "star_cost": null,               // 表示用（下記）
  "unavailable_reasons": {}
}
```

- 機械が読むのは `dynamic_vars`・`type`・`target_type`・`tags`・`local_keyword_ids`・`keyword_ids`・
  `energy_cost`・`star_cost_state`・`affliction`・`enchantment`・段階と可否と、schema 7 の単ターンの期限・リプレイ回数
  （Mad Science は `tinker_time_rider`）。どれも複製の現在値で、差分ではない。
  `dynamic_vars` は空の `{}` も正常（数値の無い強化、たとえば幻影の Ethereal を外す強化）。
- `energy_cost` は [Energy Cost Object](#energy-cost-object追加schema-4) と同じ形・同じ読取。
  `CardEnergyCost.UpgradeBy` による基礎の低下と、Absolute の修正の切り詰めが入った値になる。
  ただし複製はパイルに居ないので、パイルで決まる大域の修正（手札・Play pile だけに効く `FreeAttackPower` など）は
  分からない。`with_all_modifiers` は常に null で、理由は `detached_preview_context`。
  実際に払う額は、強化後に読み直した親の行で確かめる。X コストの `base` の欠落（`x_cost`）、
  エネルギーコストの無い札（`no_energy_cost`）、X 以外の `captured_x_value`（`not_x_cost`）は正常。
  `costs_x` / `base_raw` / `canonical` / `local_modifiers`（と、通常の札の `with_local_modifiers`、
  X の札の `captured_x_value`）が読めなければ `unavailable` になる。
- `star_cost_state` は [Star Cost State Object](#star-cost-state-object追加schema-4) と同じ。
  `CardModel.UpgradeStarCostBy` が基礎の低下で外す一時コストも反映される。読取失敗は `unavailable`。
- `name` / `description` / `cost` / `star_cost` は表示用。`cost` / `star_cost` はゲーム自身の強化プレビューの
  カード（`NUpgradePreview`）と同じく、パイルの無い複製で計算した表示値で、読めなくても `ready` のまま
  （理由は `unavailable_reasons.cost` などに残る）。`description` は数値変数の基底値で書いた本文で、
  所有者の筋力などの補正は入らない。読めなければ `unavailable`（代替の本文で埋めない）。
- `cost` は戦闘の文脈（`UpgradePreviewType=Combat`）で計算するので、パイルを見ない大域のコストの修正
  （`CorruptionPower`・`SpikedGauntlets`・`TangledPower`・`CuriousPower`・`VoidFormPower`・`ChoLimbs`・`Coda` など）が入る。
  パイルを見る修正（`FreeAttackPower`・`BrilliantScarf` など）は入らない。schema 4 までの手札のプレビューの
  `cost` は大域の修正が入らない値だったので、同じ札でも値が違い得る。
- 戦闘の `ready` には表示用の `keywords`（hover tips）を出さない（schema 4 までの手札のプレビューにはあった）。
  強化後のキーワードは `local_keyword_ids` / `keyword_ids` で読む。
- 戦闘の `ready` の `description`（と `name`）も、パイルの無い複製の素の本文で、筋力・脱力・札自身のエンチャント（例: テスカタラの残り火）の加算を含まない。強化後に読み直した手札の行の本文とは違い得る。機械が読む値は `dynamic_vars` を使う（2026-11-18 の実機確認で 85 組中 11 組がこの差）。
- 戦闘外の画面（報酬・鍛冶の `card_select`・`hand_select` の `upgrade_select`・図鑑）の `upgrade_preview` は
  従来どおり `{ name, cost, star_cost, description, keywords }` で、`status` を持たない。
  戦闘中の `hand_select` の候補行も同じ従来の形のまま（同じ札の機械向けの値は `player.hand[]` にある。
  候補とその行は `combat_instance` で結ぶ。[選択候補の個体](#選択候補の個体combat_instanceschema-7)）。

**複製と隔離。** ゲームの `CardCmd.Upgrade` と同じ順序で、強化1段ごとに複製へ
`CardModel.UpgradeInternal(silent: true)` → `FinalizeUpgradeInternal()` を適用する。現物には何もしない（`CardCmd.Upgrade`・
`ICardScope.CloneCard`〔`AddCard` をする〕は使わない）。複製は `AbstractModel.MutableClone` で作るが、
`CardModel.DeepCloneFields` は付与を貼り直す（`EnchantInternal` / `AfflictInternal`）ときに、
まだ現物から浅くコピーされたままの購読（`EnchantmentChanged` / `AfflictionChanged`。
`CombatStateTracker.Subscribe` や `NCard` が付ける）を呼ぶ。`CardModel.AfterCloned` が購読を外すのはその後。
そこで、登録されていない浅いコピーを作り、そのコピーの event の欄だけを空にしてから、
コピーに対してゲームの `MutableClone` を呼ぶ。現物と、現物と共有する集合（キーワード・数値変数・コストと修正・
一時スターコスト・付与）には書き込まない。`DeepCloneFields` が強化前にそれらを複製に置き換える。
event に同名の delegate の欄が無い（独自の add/remove）型では隔離できないので、`unavailable`（理由 `clone`）にする。
複製には UID を振らず、パイル・戦闘履歴・乱数・パイルの順序に触れない。
読取の文脈は、複製の `UpgradePreviewType` を `Combat` にし（`NUpgradePreview.Reload` と同じ）、
本文は親のパイルの種類で `GetDescriptionForPile` を呼ぶ。戦闘外の `upgrade_preview` も、
現物の札から作るときは同じ隔離した複製を使う（出力の形は変えない）。

Markdown は `ready` の行を出さない（値は JSON にある。1 枚ごとに 1 行増えるのを避ける）。
`unavailable` は手札・パイルとも `→ upgrade preview unavailable (理由)` を出す。`not_upgradable` は何も出さない。
行の段階・キーワードの読取失敗は、パイルの子行（`  - upgrade_level null (理由)` など）に出す。

**計測。** `GET /api/v1/singleplayer?perf=1`（マルチは `/api/v1/multiplayer?perf=1`）で、state に
`state_build_perf: { build_ms, upgrade_preview: { rows, clones, ready, not_upgradable, unavailable, elapsed_ms } }`
を足す。`build_ms` は state 全体の構築時間、`elapsed_ms` はその内のプレビュー（複製と読取）の時間、
`clones` は作った複製の数（`ready` と、複製後に失敗した `unavailable`）。既定では出さない。
raw JSON のバイト数は、`perf` を付けない通常の読取の応答の大きさで測る。

#### 連続する強化結果（`upgrade_preview_followups`、schema 2.3.0）

本人の初手番で、ギャンブルチップの手札交換またはあったか手袋による手札の廃棄（schema 2.4.0 以降）を選択している間に出る。
手袋では本人が所有者かつ選択者で、`choice_source` が直接の `FromHand`（`outer_selectors: []`）を示し、
通常段 `Hook.AfterPlayerTurnStart` の実フレームが選択元の `ToastyMittens.AfterPlayerTurnStart` を待っていることを確認する。
両方の選択で、停止中の実フレームのカーソルより後ろの `remaining_listeners` から本人のふいご（`BELLOWS`）・
骨茶（`BONE_TEA`）の行を数える。使用済みの骨茶の行も上限に含む。
各レリックの発動判定には、既存の `player.relics[]` の `used_up` と `vars.Combats` を使う。

残り行数とカードの強化余地がともに2以上なら、`player.hand[]`・`draw_pile[]`・`discard_pile[]`・
`exhaust_pile[]`・`play_pile[]` の該当行に `upgrade_preview_followups` を出す。
配列の各要素は `upgrade_preview` と同じ形で、直前段の結果をさらに1段強化した値。
親の行の `uid` に属し、成功した段の `id`・`max_upgrade_level` は共通で、前段の `upgrade_level` が次段の `from_level` になる。
例えば残り2行なら、段階0の汚れた短剣は `upgrade_preview` に 0→1（Damage 11）、配列の1要素に 1→2（Damage 16）を返す。
同じ隔離済み複製を進め、各段の変数・付与・キーワード・期限付きエナジーおよびスター修正を値として保存する。
複製にはパイルがないため、各段の大域コストも従来の detached 契約に従う。

処理は、残り行数と上限までの段数の小さい方で止まる。途中で読めなければ、その段の
`status: "unavailable"`・`from_level`・`unavailable_reasons` を配列の末尾に返す。それ以前の段は有効。
最初の段が読めなければ `upgrade_preview` の理由を返し、配列を省略する。適用条件から外れる場合や残りが1段以下の場合も配列を省略する。
初手番の手札選択の出所、または該当する選択の停止中のフレームや残りの列を確認できなければ、配列を省略し、
`hand_select.unavailable_reasons.upgrade_preview_followups` に理由を返す。読取失敗は `warnings` にも出す。
連続する強化結果の各段は raw JSON で読める。山札の行は通常の表示順で返す。
候補の holder 行の表示用 `upgrade_preview` は従来の形で、読む対象 UID は `combat_instance` で5パイルの行に結ぶ。

デッキ強化候補、強化モードの `hand_select`、`card_reward` の `upgrade_preview` は表示用。
強化上限の札では省略し、生成に失敗した札では `null` とその行の `unavailable_reasons.upgrade_preview` を返す。
戦闘の手札・パイルのプレビューは `status: "unavailable"`、wiki の強化版は `preview_available: false` と理由で失敗を表す。

出典（v0.114.0、`sts2-ae309f85` デコンパイル）は `CardCmd.Upgrade(IEnumerable<CardModel>, CardPreviewStyle)`。
複製の強化は `CardModel.UpgradeInternal(silent: true)` を使い、`Upgraded` イベントの通知を抑える。
そのほかの出典は `FinalizeUpgradeInternal` / `DeepCloneFields` / `AfterCloned` / `EnchantInternal` /
`AfflictInternal` / `CurrentUpgradeLevel` / `MaxUpgradeLevel` / `IsUpgradable` / `GetKeywordsWithSources` /
`Keywords` / `ShouldRetainThisTurn` / `UpgradePreviewType` / `CombatState` / `GetDescriptionForPile` /
`UpgradeStarCostBy`、`AbstractModel.MutableClone`、`EnchantmentModel.DeepCloneFields` / `ApplyInternal`、
`AfflictionModel.AfterCloned` / `Amount`、`CardEnergyCost.UpgradeBy` / `Clone` / `GetWithModifiers`、
`DynamicVar.Clone` / `UpgradeValueBy`、`CombatStateTracker.Subscribe`、`NCard.SubscribeToModel`、
`NUpgradePreview.Reload`、`HexPower.TryModifyKeywordsInCombat`、`PhantomBladesPower.TryModifyKeywordsInCombat`、
`FreeAttackPower.TryModifyEnergyCostInCombatLate`、`DingyDagger.MaxUpgradeLevel` / `OnUpgrade`、
`Apparition.OnUpgrade`、`Wound` / `Dazed` / `AscendersBane.MaxUpgradeLevel`。
全札の `OnUpgrade` は数値変数・エネルギーコスト・キーワード（と `ShowOff.UpdateAim` の自分の欄）だけを変える。
[CombatUpgradePreviewContract](../tests/CombatUpgradePreviewContract/README.md)

### 戦闘中の局面の再構築

schema 3.11.0。単独・協力プレイのローカル `player` と、進行中の `battle` に、通常戦闘と戦闘中の選択で同じ情報を返す。

- **`player.deck[]`** は、戦闘中のデッキ画面（`NDeckViewScreen`）も表示する `Player.Deck.Cards` の現在の内容と順序。各行の 0 始まりの `index`、`id`、
  `upgrade_level` と従来の表示項目に加え、`floor_added_to_deck: int|null` と `enchantment: {id, amount, status}|null` を返す。戦闘中の
  `combat_uids: string[]` は、元の恒久札を `CardModel.DeckVersion` で参照していた登録済みの戦闘個体の UID を文字列順に並べたもの。
  札の ID や現在のデッキ位置での推測はしない。同名の恒久札は別行になり、プレイ済みパワーなどパイルから消えた戦闘個体への対応も戦闘中は残る。
  `[]` は登録済みの対応がないことを示す。戦闘外の既存のデッキ項目はそのまま使える。戦闘外では新規の直下3項目を省略する。
- **恒久札の札ごとの値**（schema 3.14.0）。戦闘中の `player.deck[]` と `stolen_card.deck_card` の行に、札の本文に出る値を足す。
  マッド・サイエンスは `type`（`MadScience.TinkerTimeType`）と `tinker_time_rider`（`TinkerTime.RiderEffect` の名前。戦闘の札の行と同じ形）、
  罪悪感は `dynamic_vars: {"Combats": n}`（消えるまでの残りの戦闘数。`Guilty.CombatsSeen` の setter が `5 - CombatsSeen` を写す）。
  ほかの札ではこれらの項目を省略する（`player.deck[].type` は従来どおり全札にある）。
- **`player.known_draw_top_uids`**（schema 3.14.0、`string[]`）は、自分の操作で山札の一番上に置き、今も一番上から続けて並んでいると
  人間に分かる札の uid。**先頭が次に引く札**、2 番目がその次。後から置いた札ほど前に来る。分かる札が無ければ `[]`。
  `draw_pile` と同じく戦闘中だけ出る。シャッフルの結果など、画面で分からない順は出さない。
  - **入る札**: 手札・捨て札・廃棄札・プレイ中の山から、`CardPileCmd.Add` の `CardPilePosition.Top` で 1 枚だけ山札に動いた札。
    `Headbutt`・`WahKi`・`CosmicIndifference`・`ThinkingAhead`・`Glimmer`・`PhotonCut` の `OnPlay` で選んだ札と、
    `ShiningStrike.GetResultLocationForCardPlay`・`ReboundPower` / `NostalgiaPower.ModifyCardPlayResultLocation` で山札の上に行くプレイした札。
  - **入らない札**: 生成されて上に入る札（`AeonglassDominionPower.BeforeHandDraw`）、山札の中での移動（`KiChant.OnPlay`）、
    手番 1 の天賦（`CombatManager.SetupPlayerTurn` の `MoveToTopInternal`）、シャッフルの並べ替え（`PerfectFit.ModifyShuffleOrder`）、
    一度に 2 枚以上置いた札。これらが山札の上に入ると、下の札の記録も `[]` に戻す。
  - **記録を全部消す場面**: シャッフル、無作為の位置への挿入（`CardPilePosition.Random`）、位置を指定した挿入（`CardCmd.Transform` の置き換え）、
    `MoveToTopInternal`・`MoveToBottomInternal`・`RandomizeOrderInternal`、実際の山札の先頭との食い違い。次の戦闘と、やり直した戦闘は `[]` から始まる。
  - **その札だけ消す場面**: ドロー、自動プレイ、廃棄、盗難、山札からの選択などで山札を離れたとき。山札の一番下への追加では変わらない。
  - **見分けのつかない札**: 札の ID・種類・強化・リプレイ回数・固有のコスト・エンチャント・付与・固有のキーワードが同じ札が山札にほかにもあると、
    ドロー以外で片方が抜けたとき（`Uproar`・`Catastrophe`・`ThievingHopper` など）と、片方だけが変わったとき（`HiddenGem`）に、
    上に置いた方かどうかは人間に分からない。その札から下を消す。
  - 観測用のパッチを入れられなかったときは `null` で、`player.unavailable_reasons.known_draw_top_uids` に理由を出す（`[]` と区別する）。
- **`status[].stolen_card`** は、泥棒バッタの表示中の `SWIPE_POWER` が保持する `SwipePower.StolenCard`。
  既存の `uid`、`uid_known`、`card_id` に加え、`deck_card` はデッキから除かれた `DeckVersion` の `id`・`upgrade_level`・
  `floor_added_to_deck`・`enchantment`。対応する恒久札がなければ `deck_card: null`。戦闘個体の `combat_card` には同じ `uid` と、
  選択のパイル外カードと同じ強化・エンチャント・付与・カード固有のコスト状態（`energy_cost`・`star_cost_state`）を返す。
  パイルに依存する総エナジーコストは `null`。ゲームが実際に倒したバッタから返す報酬は `deck_card` のほう（`SwipePower.BeforeDeath`）。
  `stolen_card_readable: true` の `stolen_card: null` は保持札がない状態。
- **`status[].selected_card`**（schema 3.18.0）は、悪夢（`NIGHTMARE_POWER`）で選んだ札。`NightmarePower.SetSelectedCard` は選んだ手札の札の
  複製（付与〔`Affliction`〕と手番限りの変更を外したもの）を持ち、次の手番の `BeforeHandDraw` がその複製を `amount` 枚に増やして手札に入れる。
  - `uid`・`uid_known`・`card_id` は、選んだ手札の札（複製の `CloneOf`）。`copy` は複製の中身で、選択のパイル外カードと同じ強化・エンチャント・
    キーワード・`dynamic_vars`・カード固有のコスト状態と `internal_state` を返す。複製はどの山にも無いので uid を持たない。
  - 次の手番に入るのは `copy` の内容で、選んだ札をその後に強化・変化・廃棄しても変わらない。元の札の今の行で代用しない。
  - 悪夢は使うたびに別の行になる（`PowerInstanceType.Instanced`）。行ごとに自分の `selected_card` を持つ。
  - `selected_card_readable: true` の `selected_card: null` は、パワーが付いてから札を入れるまでの間だけ。読取失敗は `false` と理由・warnings。
- **`hand_select.continuation`** は `BurningPact.OnPlay` の `FromHand` が開いている間に出る。
  `version: 1`、`known`、`attempt_id`、`selection_id` と `card_play`。後者は `uid`、`stage: "awaiting_selection"`、0 始まりの
  `play_index`、`play_count`、`result_pile`、`result_position`、`result_player_id`、`resources: {energy_spent, energy_value, stars_spent, star_value}`、
  `remaining_hooks` からなる。行き先は `OnPlayWrapper` が受け取った `Hook.ModifyCardPlayResultLocation` の結果。位置は `Top`、`Bottom`、`Random`、
  `None` という挿入方式。`Random` の実際の挿入位置は返さない。支払いは進行中の `CardPlay.Resources` の実値。
  `remaining_hooks[]` の `{name, model_id, conditional}` は現在のプレイの本文終了後のラッパーが通る通知段階。
  札のエンチャント・付与の個別通知には `model_id` が付く。後続リプレイ開始、行き先への移動、手札枯渇などは条件付き。
  焦熱の契約の本文は選択した札を廃棄してからドローする。通知の listener は実行時点で本体が選ぶ。
  元のプレイや行き先の観測が欠ければ `known: false` と `unavailable_reasons` を返し、取得できた値は残す。
- **`battle.departed_creatures[]`** は `{combat_id: uint, entity_id: string, monster_id: string, departure: "killed"|"escaped"}` を
  `combat_id` 順で返す。`CreatureCmd.Kill`・`CreatureCmd.Escape` から生じた `CombatState.RemoveCreature` の完了を観測する。
  行動中の死亡で除去が遅れた個体は、一覧から外れた時点で載る。復活待ちなど戦闘に残る個体は引き続き `battle.enemies` 側で扱う。
  退場記録は combat log の表示窓が進んでも同じ試行中は残り、次の戦闘でリセットされる。`[]` は退場なし、`null` は取得不能。

自分で上に置いた札を除く山札順、未提示の盗難候補、次のドローや抽選の結果、乱数はこの契約の公開対象外。構造化された値は JSON で参照する。

### 戦闘カードの uid とパイル順序

`uid` は `<card_id>#<suffix>` 形式の戦闘内の個体識別子。
デッキ由来の札は `CardModel.DeckVersion` で元の札を照合し、`Player.Deck.Cards` の
0 始まりの位置を suffix にする（例 `STRIKE_IRONCLAD#2`）。位置はカード ID ごとでなく
デッキ全体で数える。マルチは Player の NetId を添えた `<位置>p<NetId>`
（例 `STRIKE_IRONCLAD#2p17`）を使う。
戦闘の最初の registry 更新時に全 Player のデッキから対応を作る。
デッキ位置は、ゲームのデッキ画面の初期表示・入手順の昇順で見える情報である。

生成札・複製札（DeckVersion が無い札）の suffix は `g<乱数>`
（例 `STRIKE_IRONCLAD#g900`）。乱数は OS の暗号学的乱数から選ぶ
0 以上 `Int32.MaxValue` 未満の10進整数で、衝突時に引き直す。
発行済みの uid は消えた札も含めて戦闘終了まで予約する。

各 CardModel インスタンスの uid は初回参照時に一度だけ付け、手札・山札・捨て札・
廃棄札・プレイ中・grid・戦闘履歴・`play_card.card_uid` で共有する。
強化・コスト変更・所有者変更・パイル移動や同じ戦闘内の state 再取得では変わらない。
戦闘中に生成された札、手札に直接入る札、複製された札も `#g<乱数>` で個別に識別する。
registry は combat state のインスタンスが変わったときに初期化する。
保存して終了 → continue で新しい combat state とカードを作り直しても、
デッキ由来の札は同じデッキ位置から同じ uid を再現する。
旧 MOD は初回観測順の連番で採番していたため、戦闘開始時に生成される札の uid も
再ロード後に同じ番号を再現していた。この版では、その札の乱数 uid は再ロードで変わる。
開始時の生成札が手札にある場合のやり直し検出は後退している。
engine 側は sts2 #873 で、uid に依らないやり直し検出に修正する。

engine の `tools/turnplan/cli.py` の `turn_sig` は手札 uid の集合を署名に含める。
round 1 の途中から保存して終了 → continue したとき、初手の署名への復帰を
外からのやり直しとして検出するため、デッキ由来の uid の再現が必要である。
デッキ由来の札だけの初手では、その前提をデッキ位置による採番で満たす。

利用側は uid を不透明な文字列として照合する。旧 fixture・dump の具体的な番号は
新しい MOD と異なる場合があるため、必要な観測は新しい MOD で取り直す。
この採番は schema 4 で入れた（追加時に版は上げていない）。

出典は v0.113.0（`sts2-d009478a`）の `NCardPileScreen.OnPileContentsChanged`、
`CardModel.CompareTo`、`NCardGrid.SetCards`。戦闘開始時は
`CombatManager.SetUpCombat` → `Player.PopulateCombatState` がデッキ順に複製した後で
`DrawPile.RandomizeOrderInternal` を呼ぶ。
`NDeckViewScreen` は `PileType.Deck.GetPile(_player)` の `Cards` を表示し、
初期状態と `OnObtainedSort` の昇順で `SortingOrders.Ascending` を使う。
`Player.ToSerializable` / `SyncWithSerializedPlayer` はデッキの順序を保存・復元する。
契約試験は `tests/CardIdentityContract`、共有 registry と履歴の照合は
`tests/CombatHistoryContract` で確認する。

### Energy Cost Object（追加、schema 4）

戦闘中の `player.hand[]` / `draw_pile[]` / `discard_pile[]` / `exhaust_pile[]` /
`play_pile[]` と、戦闘中の `card_select.cards[]` の grid 行に `energy_cost` を出す。
grid は `uid` と同じ条件（`CombatManager.IsInProgress` と取得可能な combat state）。
単独・マルチのローカル player は共通の `BuildPlayerState` を通る。
戦闘中の choose-a-card の候補にも出す（[戦闘中の choose-a-card](#戦闘中の-choose-a-card追加schema-4)）。
戦闘外のデッキ・選択、戦闘外の choose-a-card、`hand_select.cards[]`、各 preview には出さない。
手札選択中も同じ札は `player.hand[]` で読む。

```jsonc
{
  "costs_x": false,
  "base": 2,
  "base_raw": 2,
  "canonical": 2,
  "captured_x_value": null,
  "with_local_modifiers": 1,
  "with_all_modifiers": 1,
  "local_modifiers": [
    { "amount": -1, "type": "Relative", "expiration": "WhenPlayed", "reduce_only": false }
  ],
  "unavailable_reasons": { "captured_x_value": "not_x_cost" }
}
```

- `base_raw` は `CardEnergyCost.GetWithModifiers(CostModifiers.None)` の整数をそのまま返す。
  X・負の sentinel・0 も保持し、強化や `SetCustomBaseCost` 後の基礎値を読む。
  `costs_x` の読取に失敗しても独立して取得する。
- `canonical` は `CardEnergyCost.Canonical` の整数。ゲームが保持する印刷時の開始コスト。
  強化・カスタム基礎値変更の前の値を保持し、X の Canonical はゲームの定義で 0。
- `captured_x_value` は `costs_x=true` のときだけ `CardEnergyCost.CapturedXValue` を読む。
  `SpendEnergy` での支払額、`AutoPlay` 時点のエナジー（`skipXCapture=true` では書き込まない）、
  `Clone` での元の値の引き継ぎを保持し、0 に戻す処理はない。
  `AutoPlay` はエナジーを支払わずにその時点の値を保存し、初期値の 0 も保持する。
  X の効果量への補正を含めるときはゲームが別途 `ResolveEnergyXValue` を使う。
  非 X では `null` と理由 `not_x_cost`、X 種別が読めない場合は `null` と
  `costs_x_unavailable`。いずれも CapturedXValue getter を呼ばず、警告を追加しない。
- `x_value_if_played`（schema 1.10.0。`player.hand[]` の X の札だけ）: いま手札から撃ったときに効果が読む X。手動のプレイは
  `CardEnergyCost.GetAmountToSpend()`（X は現在のエナジー全部）を `CardModel.SpendEnergy` で `CapturedXValue` にし、効果は
  `CardModel.ResolveEnergyXValue()` = `Hook.ModifyXValue(CombatState, card, CapturedXValue)`（ケミカルX が `Increase` を足す）を読む。
  同じ純粋な計算を現在のエナジーで行う（何も記録・支払いしない）。手札に無い・戦闘中でないときは `null` と
  `unavailable_reasons.x_value_if_played`。非 X の札・手札以外の行には付けない。
- `base` は固定コスト用の現在の基礎コスト。通常は `base_raw` と同じ値を使う。
  X・負コストでは既存契約どおり理由付き `null`。
- `with_local_modifiers`: `GetWithModifiers(Local)`。local のみ適用した値。
- `with_all_modifiers`: `GetWithModifiers(All)`。global のフックも含む現在の値。
  この2値は MOD で再計算せず、ゲームの適用順・reduceOnly・最終 clamp に従う。
- `local_modifiers`: private の `CardEnergyCost._localModifiers` をリフレクションで読む。
  各要素は public の `Amount` / `Type` / `Expiration` / `IsReduceOnly`。
  `amount` は整数、`reduce_only` は bool、`type` / `expiration` はゲームの enum の
  `ToString()`。リストの適用順・重複を保持し、効果名やプレイ履歴から補完しない。
  空リスト `[]` は「修正なし」、`null` は「読取失敗」。X やコストなしの札でも
  実リストは読む（修正が保持されていても固定コスト計算に適用されるとは限らない）。
- `expiration` は `EndOfCombat`（enum 値 0）、`EndOfTurn`、`WhenPlayed`、または
  `"EndOfTurn, WhenPlayed"`。複合はどちらか先に到来した時点で消える。
  `EndOfTurnCleanup` は EndOfTurn の旗だけ、`AfterCardPlayedCleanup` は WhenPlayed の旗だけを除去する。
  `WhenPlayed` だけの修正はターンをまたいで残る。MOD は期限の推測・削除を行わない。
- `reduce_only: true` は、適用時に現在の値より上げない修正。
  現在は値を変えていない要素も、別の修正が失効すると効く場合があるのでリストに残す。
- `unavailable_reasons`: `null` のキー名 → 理由の文字列。正常な固定コストでは `captured_x_value: "not_x_cost"` を含む。
  X は `base` / `with_local_modifiers` / `with_all_modifiers` を `null` にして各理由を `x_cost`、`None` が負（エナジーコストなし）は
  `no_energy_cost` とする。カードの Curse/Status 種別や Unplayable keyword からは判断しない。
  `costs_x` 自体の読取失敗は `costs_x: null`、数値側は `costs_x_unavailable`。
  基礎値の読取失敗は `base_raw` と固定コストの `base` に例外の理由、修正後の数値は `base_unavailable`。
  基礎値の失敗は `warnings` の `card.energy_cost.base_raw` に記録する。
  その他の読取・計算失敗も該当値だけ `null` と例外の理由にし、`warnings` に
  `card.energy_cost[.<key>]` を出す。private リストが読めなくても public のコストは読む。
  `EnergyCost` 自体が取得できない場合もオブジェクトを残し、8項目を `null` と理由にする。
  通常の X / コストなしには警告を出さない。

`player.play_pile` / `play_pile_count` は戦闘中の一時的な Play pile。
行は他のパイルと同じ形（`uid`、`exhaust_on_next_play` も含む）。
プレイの合間には通常空で、解決中には過渡的な値が見えるため、計画は `is_resolving: false` の
snapshot を使う。山札は既存どおり表示用のソート順で、内部のドロー順を出さない。

Markdown は local modifier が非空、修正後のコストが基礎値と異なる、X、
`base_raw` と `canonical` が異なる、または通常の適用対象外以外の理由で `null` がある場合に、
手札・各パイル・grid 行の下に base / local / all、raw / canonical / captured X と
非空の修正一覧（値・種別・期限・reduce_only）を適用順で表示する。
通常の適用対象外の理由は `x_cost` / `no_energy_cost` / `not_x_cost`。
`null` には理由を添える。Play Pile の節は `play_pile_count` が1以上の場合だけ表示する。
既存の `cost`（文字列、X は `"X"`、それ以外は `GetAmountToSpend()`）と `star_cost` は変更しない。
スターコストの一時値は別の `star_cost_state`（下記）で出す。
既存フィールドの意味・削除・action の変更がないため版は上げていない（schema 4 のときの追加）。
利用側は `energy_cost` と各追加キーの有無で検出する。古い state の欠落は「修正なし」ではなく未観測。

出典（v0.113.0、ローカルの `sts2-d009478a` デコンパイル）:

- `MegaCrit.Sts2.Core.Entities.Cards/CardEnergyCost.cs`: `_localModifiers`（25行）、
  `Canonical` / `CapturedXValue`、`Clone`、`GetWithModifiers`（94–121行）、`SetThisTurnOrUntilPlayed`（197–203行）、
  `SetThisCombat`（238–244行）、`AddUntilPlayed`（258–264行）、
  `EndOfTurnCleanup` / `AfterCardPlayedCleanup`（333–347行）、`UpgradeBy` / `SetCustomBaseCost`。
- 同ディレクトリの `LocalCostModifier.cs` の各 getter（48–76行）と `Modify`（89行）、
  `LocalCostType.cs` / `LocalCostModifierExpiration.cs` / `CostModifiers.cs` の enum。
- `MegaCrit.Sts2.Core.Models.Cards/ExpectAFight.cs` の `OnPlay`（31–36行）は
  X 以外の手札アタックへ `AddUntilPlayed(-Energy.IntValue)`。
  `Enlightenment.cs` の `OnPlay`（16–24行）は通常 `SetThisTurnOrUntilPlayed(1, true)`、
  強化後 `SetThisCombat(1, true)`。
- `MegaCrit.Sts2.Core.Entities.Players/PlayerCombatState.cs` の `PlayPile` / `AllPiles`（71–85行）。
- `MegaCrit.Sts2.Core.Models/CardModel.cs` の `SpendEnergy`（1984–1995行）、
  `MegaCrit.Sts2.Core.Commands/CardCmd.cs` の `AutoPlay`（99–101行）。

契約試験は [`tests/CardEnergyCostContract`](../tests/CardEnergyCostContract/README.md)。
効果適用・ターン遷移の実機検証とは区別する。

### Star Cost State Object（追加、schema 4）

戦闘中の `player.hand[]` / `draw_pile[]` / `discard_pile[]` / `exhaust_pile[]` / `play_pile[]` と、
戦闘中の choose-a-card の候補に、次の形の `star_cost_state` を出す（`energy_cost` と同じ行）。

```jsonc
"star_cost_state": {
  "costs_x": false,          // CardModel.HasStarCostX
  "canonical": -1,           // CardModel.CanonicalStarCost（-1 はスターコストなし）
  "base": -1,                // CardModel.BaseStarCost
  "current": -1,             // CardModel.CurrentStarCost（最後の一時値。負の基底に 0 の一時値は基底のまま）
  "temporary_costs": [       // private CardModel._temporaryStarCosts を順に（最後が有効）
    { "cost": 0, "clears_when_turn_ends": true, "clears_when_card_is_played": true }
  ],
  "unavailable_reasons": {}
}
```

- 値は本体の getter をそのまま読む。`BaseStarCost` の getter（`CurrentStarCost` からも呼ばれる）は、未設定なら
  `CanonicalStarCost`（各札の定数）を private の `_baseStarCost` に写して `_starCostSet` を立てる遅延初期化をする。
  写す値は定数（`CanonicalStarCost` の override はすべて定数）で、`_starCostSet` を読むのはこの getter と setter だけなので、
  外から見える状態は変わらない（冪等）。`IsMutable` が偽の札では初期化せず `CanonicalStarCost` を返す。
- `temporary_costs` は `TemporaryCardCost.Cost` / `ClearsWhenTurnEnds` / `ClearsWhenCardIsPlayed` を順序・重複ごと出す。
  `SetToFreeThisTurn` は `SetStarCostThisTurn(0)`（`TemporaryCardCost.ThisTurn(0)`）を末尾に足す。
  `[]` は一時値なし、`null` は読取失敗。効果名やプレイ履歴から補わない。
- 読取失敗はその項目だけ `null`、`unavailable_reasons` に理由、warning `card.star_cost_state.<key>`。
- Markdown には出さない（既存の `star_cost` 表示は変えない）。追加だけなので版は上げていない（schema 4 のときの追加）。

出典は `sts2-ae309f85` の `CardModel.BaseStarCost` / `CanonicalStarCost` / `HasStarCostX` / `CurrentStarCost` /
`_temporaryStarCosts` / `SetToFreeThisTurn` / `SetStarCostThisTurn`、`TemporaryCardCost`。

#### 戦闘カード個体の星 X（schema 1.15.0）

戦闘中の手札・ドロー・捨て・廃棄・プレイ山の実カード行で、`star_cost_state.costs_x: true` のときに次を出す。
戦闘外デッキ・生成候補・選択候補の表示用の行・切り離した強化プレビューにこの追加項目は付かない。

| キー | 型 | 読取元 |
| --- | --- | --- |
| `last_stars_spent` | int | 実個体の `CardModel.LastStarsSpent`。`SpendStars` が保存し、`CardCmd.AutoPlay` は `skipXCapture` が偽なら現在の星を保存する。真なら保存値を保持する |
| `resolved_x_value` | int | 同じ個体の `CardModel.ResolveStarXValue()`。保存値を `Hook.ModifyXValue` で補正した X |
| `stars_if_played` | int \| null | 手札から今手動で使う場合の支払要求額。`CardModel.SpendResources` の計算に従い、`GetStarCostWithModifiers()` を 0 以上にし、現在の Energy と `EnergyCost.GetAmountToSpend()` の差に対し `Hook.ShouldPayExcessEnergyCostWithStars` が成立すれば不足 1 につき星 2 を足す |
| `x_value_if_played` | int \| null | 手札からの支払要求額に `Hook.ModifyXValue` を一度適用した効果用 X。`ChemicalX.ModifyXValue` は所有者の X に補正を加える |

プレイ可否は既存の `can_play` / `unplayable_reason` の契約に従う。取得時に実際の支払い・プレイ・保存値の代入は行わない。
自動プレイの実支払い `Resources.StarsSpent` は 0。保存値は初期値 0 を含め、星残高が 0 になった後にも取得できる。
非手札の `stars_if_played` と `x_value_if_played` は `null`、理由は各 `not_in_hand`。
`costs_x: false` なら四項目を省略する。`costs_x` の読取失敗は `null` と理由・警告を保持する。
`costs_x: null` のときも四項目を省略し、`star_cost_state.unavailable_reasons.costs_x` の理由で未観測と判断する。
個別の読取失敗は項目の `null`・`star_cost_state.unavailable_reasons`・トップレベルの `warnings` で示す。
`stars_if_played` が読めなければ `x_value_if_played` も欠測になる。`current` は従来の `CardModel.CurrentStarCost`。

### 次回プレイ時の廃棄フラグ（追加、schema 3）

`exhaust_on_next_play` は `CardModel.ExhaustOnNextPlay` の現在の bool 値。
戦闘中の `player.hand[]`、`draw_pile[]` / `discard_pile[]` / `exhaust_pile[]` / `play_pile[]`、
および `card_select.cards[]` の grid 行に出す。grid は `uid` と同じ条件、
すなわち `CombatManager.IsInProgress` が true で combat state が取得できる場合だけ。
戦闘中の choose-a-card 行にも同じ条件で出す。戦闘外のデッキ・選択画面・choose-a-card 行、`preview_cards` / `upgrade_preview` には出さない。
共通の `BuildCardInfo` には追加せず、`BuildCardState` / `BuildPileCardList` /
`BuildCardSelectState` / `BuildChooseCardRows` の戦闘用の行で読む。正常時は false も出し、
読み取り例外時は既存の `SafeGetBool` により `null` と `warnings` を返す（false と区別）。
Markdown は手札・パイル・grid の行で true の場合だけ `[exhaust-next]` を付ける。
false・null・項目なしでは印を付けない。schema 3 で追加した項目であり、その追加時には `schema_version` を変更していない。

出典はローカルの `sts2-9cb4f1ad` デコンパイル：

- `MegaCrit.Sts2.Core.Models/CardModel.cs:560-571` の getter は
  `_exhaustOnNextPlay` を返すだけで、副作用はない。
- `MegaCrit.Sts2.Core.Commands/CardPileCmd.cs:1145-1182` の
  `AutoPlayFromDrawPile` が AutoPlay 直前に `ExhaustOnNextPlay = forceExhaust` を設定する。
  この版で `forceExhaust: true` を渡す呼び出し元は
  `MegaCrit.Sts2.Core.Models.Cards/Havoc.cs:19-21` の `Havoc.OnPlay` だけ。
- `CardModel.EndOfTurnCleanup`（1613 行）は false に戻す。
  `GetResultLocationForCardPlay`（2090-2093 行）はこのフラグまたは Exhaust keyword を判定し、
  false に戻して Exhaust pile を返す。ただし、その前に IsDupe / Power の分岐がある。
  `MoveToResultPileWithoutPlaying`（2112-2114 行）も廃棄判定に使うが、
  この箇所には false の代入はない。`CreateClone`（2191 行）は複製側を false にする。

フラグ値そのものを返し、Exhaust keyword の有無や最終的な移動先から値を推定しない。

**true がプレイの合間に残るのは `exhaust_pile[]` だけ。** 荒廃の自動プレイが拒否された札
（`CardKeyword.Unplayable` の状態異常・呪い、`Hook.ShouldPlay` の拒否〈凡庸・怠惰・苦難など〉、
攻撃できる敵がいない。`CardCmd.AutoPlay` の `CardCmd.cs:58-96`）は、
`MoveToResultPileWithoutPlaying` → `CardCmd.Exhaust` で廃棄札に入り、旗は true のまま残る。
消えるのはプレイヤーの手番の終わりの `PlayerCombatState.EndOfTurnCleanup`
（`CombatManager.FlushPlayerHand`、`CombatManager.cs:1813`）。これは手番終了の AutoPostPlay の段
（`AfterAutoPostPlayPhaseEntered`、`CombatManager.cs:1543-1545`）より後なので、
その段で廃棄札の札が自分をプレイするとき（彼方からの遠吠え）に旗が効く。
普通にプレイされた札は、`OnPlay` より前の `GetResultLocationForCardPlay` で false に戻る。
実機（0.4.0+3fd74e0）: 凡庸を手札に持って荒廃を 3 枚目に撃つと、拒否された山札の一番上の防御が
`exhaust_on_next_play: true` で廃棄札に入り、Markdown に `[exhaust-next]` が出た。

`hand_select.cards[]` には出さない（`uid` と同じ。同じ札は `player.hand[]` で読む）。

### 矢の枠と刺突（schema 2.0.0）

戦闘中のローカル `player` に `arrow_state` を出す。通常の入力と戦闘中の選択画面は同じ形を使う。
戦闘外では省略する。枠や刺突が無ければ `slots: []`、`available_count: 0`、`impalements: []` で表す。

```json
{
  "slots": [
    { "slot": 0, "status": "Retrieved", "is_available": true },
    { "slot": 1, "status": "Away", "is_available": false }
  ],
  "available_count": 1,
  "impalements": [
    { "target_combat_id": 5, "target_entity_id": "WRIGGLER_0", "hit_counter": 2, "slot_indices": [1] }
  ],
  "unavailable_reasons": {}
}
```

- `slots` は `PlayerCombatState.Arrows` 順。`slot` は所有者・当戦闘内だけの 0 始まりの添字。
  `ArrowSlot.Status` は `Retrieved` / `Away`。使用可否は `ArrowSlot.IsAvailable`、使用可能数は
  `PlayerCombatState.AvailableArrowCount`。v0.114.0 の `ArrowStatus` と `ArrowSlot` から
  `Destroyed` と `DestroyAfterImpaled` が削除されたため、schema 2.0.0 では `destroy_after_impaled` 欄も削除。
- `impalements` は戦闘の対象上で `Applier == owner.Creature` の `ImpaledPower` ごとの行。
  `target_combat_id` は対象の戦闘 ID、敵には既存の安定 `target_entity_id`、回収までの値は `ImpaledPower.HitCounter`。
  `slot_indices` は `ImpaledPower.Arrows` の格納順の実参照を枠添字に変換する。
  `CombatState.CreatureEscaped` で戦闘から外れた対象に刺さった矢は `impalements` に出ない。
  `ImpaledPower.RemoveFirstArrow` は先頭を回収対象にする。`AfterDamageReceived` / `AfterDeath` と
  `ArrowCmd.DislodgeArrow` / `RetrieveArrow` が射撃後の枠に影響する。
  `ImpaledPower.AfterDamageReceived` は対象が自身の所有者で、攻撃者があり、
  攻撃元の札の所有者の Creature が `Applier` と同じ powered attack のときにカウンタを減らす。
- `ArrowCmd.ShootArrowAtTarget` は生きた対象に対し `TryGetNextArrowToShoot` で配列末尾から最初の使用可能枠を選ぶ。
  `TryShootArrow` が枠を Away にした後、射撃後の hook と攻撃・刺突が続くため、Away でまだ刺さっていない枠もありうる。
  空撃ちでは渡した攻撃コマンドは実行されず、`AfterArrowShot` には null が渡る。札の使用可否は既存の判定を使う。
- 不明な enum、他の所有者の枠、解決できない参照や getter の失敗は、該当する項目を `null` にする。
  残りの独立に読めた項目は保持する。枠の使用可能数と `available_count` が矛盾したら両方を `null` にする。
  `unavailable_reasons` の項目名に理由を入れ、トップレベルの `warnings` に `player.arrow_state.<key>` を出す。
  旧版のブロック欠落は未観測として扱う。

### Orb Object

```jsonc
{
  "id": "LIGHTNING",
  "name": "Lightning",
  "description": "Passive: Deal 3 damage to a random enemy. Evoke: Deal 8 damage.",
  "passive_val": 3,
  "evoke_val": 8,
  "keywords": [ /* Keyword Objects */ ]
}
```

`player.orbs[]` は本人のキューの個体順。戦闘中でオーブ枠が正のときに `orbs`・
`orb_slots`・`orb_empty_slots` を返す。schema 3.28.0 から、許可リストに該当する個体の行には
次の `internal_state` を返す。

| オーブ | `internal_state` のキー | 値と出典 |
|---|---|---|
| グラス | `passive_value` | 補正前の残り（数値）。`GlassOrb._passiveVal`。負の集中力との和が 0 以下なら、残りが正でも表示の `passive_val`・`evoke_val` は 0（`GlassOrb.PassiveVal/EvokeVal`、`FocusPower.ModifyOrbValue`）。 |
| ダーク | `evoke_value` | 累積解放値（数値）。`DarkOrb._evokeVal`。自動効果ごとにその時点の `PassiveVal` を足す。表示の `evoke_val` と同じ値（`DarkOrb.Passive/EvokeVal`）。 |

グラスの残り 0 は数値の `0` を返す。フィールドの読み取りや所有者の照合に失敗した場合は
該当欄を `null` とし、同じ行の `internal_state.unavailable_reasons` に理由を、トップレベルの
`warnings` に `player.orbs[<index>].internal_state.<key>` を返す。型を解決できない場合は
該当欄を省き、警告を返す。フロスト・ライトニング・プラズマは `internal_state` の対象外。

### Power Object (status effects)

Used for both player `status` and enemy `status`.
Pets also share the same builder.

```jsonc
{
  "id": "STRENGTH",
  "name": "Strength",
  "amount": 3,
  "type": "Buff",            // PowerModel.Type: "Buff", "Debuff" or "None"
  "type_for_current_amount": "Buff", // PowerModel.TypeForCurrentAmount (schema 9; negative Strength → "Debuff")
  "is_temporary_power": false,       // implements ITemporaryPower (schema 9)
  "dynamic_vars": {},                // the power's DynamicVars { name: BaseValue } (schema 12; {} = none)
  "description": "Increases attack damage by 3.",
  "keywords": [ /* Keyword Objects */ ]
}
```

画面に見えるパワーには次の内部状態を追加する（schema 4）。
可視性が不明、または `hidden_in_ui` のパワーには追加しない。
ただし `THIEVERY_POWER` / `HEIST_POWER` の項目、`VIGOR_POWER` の `vigor_attack`、`HEX_POWER` の付与元、`RITUAL_POWER` の印と、
schema 7 の `THE_BOMB_POWER` / `INFERNO_POWER` / `CRIMSON_MANTLE_POWER` / `PANACHE_POWER` の項目、schema 8 の `DAMPEN_POWER` の項目、
schema 9 の全パワーの `type_for_current_amount` / `is_temporary_power`、schema 12 の全パワーの `dynamic_vars` と下表の schema 12 の項目は、`status[]` に出る行なら可視性によらず付ける。
各項目の意味・人間が知りうる根拠・非公開の範囲は
[パワーの内部状態](power-internal-state.md) を参照。

| 対象 | 追加項目 | JSON の型 |
|---|---|---|
| 全パワー | `type_for_current_amount` | enum 名 `None` / `Buff` / `Debuff` / null（schema 9。可視性によらず付ける） |
| 全パワー | `is_temporary_power` | bool（schema 9。同上） |
| 全パワー | `dynamic_vars` | `{"SelfDamage": 2}`（変数名 → decimal。変数が無ければ `{}`、読めなければ null。schema 12。同上） |
| 全可視パワー | `skip_next_duration_tick` | bool |
| `TORIC_TOUGHNESS_POWER` | `block_base_value` | decimal |
| `SURROUNDED_POWER` | `facing` | enum 名 `Right` / `Left` |
| `POSSESS_STRENGTH_POWER` | `stolen_strength` | `[{"player_id":"17","amount":-2.75}]` |
| `POSSESS_SPEED_POWER` | `stolen_dexterity` | 同上 |
| `SKITTISH_POWER` | `has_gained_block_this_turn` | bool |
| `CHAINS_OF_BINDING_POWER` | `bound_card_played` | bool |
| `JUGGLING_POWER` | `attacks_played_this_turn` | int |
| `JUGGLING_POWER` | `card_to_clone_uid` | string / null |
| `JUGGLING_POWER` | `card_to_clone_readable` | bool |
| `CURL_UP_POWER` | `played_card_uid` | string / null |
| `CURL_UP_POWER` | `played_card_readable` | bool |
| `THIEVERY_POWER` | `stolen_gold` | int |
| `THIEVERY_POWER` | `target_player_id` | string（`player.player_id` と同じ） |
| `HEIST_POWER` | `target_player_id` | string（同上） |
| `VIGOR_POWER` | `vigor_attack` | `{"readable":true,"has_command":false,"attacker_is_owner":null,"amount_when_started":0}` |
| `HEX_POWER` | `applier_combat_id` | uint / null（`enemies[].combat_id` と同じ。`internal_state.applier_combat_id` の写し） |
| `HEX_POWER` | `applier_readable` | bool |
| `THE_BOMB_POWER` | `damage` | decimal（schema 7。可視性によらず付ける） |
| `INFERNO_POWER` / `CRIMSON_MANTLE_POWER` | `self_damage` | decimal（schema 7。同上） |
| `PANACHE_POWER` | `cards_left` | int（schema 7。同上） |
| `PANACHE_POWER` | `already_applied` | bool（schema 7。同上） |
| `DAMPEN_POWER` | `caster_combat_ids` | uint の配列（昇順）/ null（schema 8。可視性によらず付ける） |
| `DAMPEN_POWER` | `downgraded_cards` | `[{"uid","uid_known","card_id","original_upgrade_level"}]` / null。uid が無い行だけ `uid_unavailable_reason`（schema 8。同上） |
| `RUPTURE_POWER` | `played_cards` | `[{"uid","uid_known","card_id","pending_strength"}]` / null（schema 12。可視性によらず付ける。uid は弱化と同じ扱い） |
| `CALAMITY_POWER` / `STRANGLE_POWER` | `amounts_for_played_cards` | `[{"uid","uid_known","card_id","amount"}]` / null（schema 12。同上） |
| `HELLRAISER_POWER` | `infinite_auto_plays_this_turn` | int（schema 12。同上） |
| `HELLRAISER_POWER` | `auto_playing_cards` | `[{"uid","uid_known","card_id"}]` / null（schema 12。同上） |
| `AUTOMATION_POWER` | `cards_left` | int（schema 12。同上。引きの残り。`dynamic_vars.BaseCards` は本文の 10） |
| `DARK_EMBRACE_POWER` | `ethereal_count` | int（schema 12。同上） |
| `GIGANTIFICATION_POWER` | `has_command_to_modify` | bool（schema 12。同上） |
| `HARDENED_SHELL_POWER` | `damage_received_this_turn` | decimal（schema 12。同上） |
| `ADAPTABLE_POWER` / `REATTACH_POWER` / `ILLUSION_POWER` | `is_reviving` | bool（schema 12。同上） |
| `ILLUSION_POWER` | `follow_up_state_id` / `follow_up_state_readable` | string / null と bool（schema 12。同上。readable=true の null は記録なし。v0.114.0 では代入箇所が無く常に null で、復活の行き先は復活の行動の `move_state` から読む） |
| `NEMESIS_POWER` | `should_apply_intangible` | bool（schema 12。同上） |
| `SLOTH_POWER` / `TENDER_POWER` | `cards_played_this_turn` | int（schema 12。同上） |
| `BEACON_OF_HOPE_POWER` | `has_already_been_given_block` | bool（schema 12。同上） |
| `NIGHTMARE_POWER` | `selected_card` / `selected_card_readable` | `{"uid","uid_known","card_id","copy"}` / null と bool（schema 3.18.0）。[契約](#戦闘中の局面の再構築)。 |
| `SWIPE_POWER` | `stolen_card` / `stolen_card_readable` | `{"uid","uid_known","card_id"}` / null と bool（readable=true の null は保持札なし）。schema 3.11.0 から表示中は `deck_card`・`combat_card` も付く。[契約](#戦闘中の局面の再構築)。 |

拘束の鎖（`CHAINS_OF_BINDING_POWER`）の `bound_card_played` は private `ChainsOfBindingPower.Data.boundCardPlayed`。
`BeforeCardPlayed` は IsDupe を除き、所有者の Bound 札が使用されると true にする
（自動プレイも対象）。`ShouldPlay` が参照し、所有者が participants に含まれる
`BeforeSideTurnEnd` で false に戻る。`PowerModel._internalData` を読み、Data を初期化せず、
履歴・手札からフラグを再構成しない。読取不能は null と理由・warnings。
付与件数の `player.combat_history.bound_afflictions_this_turn` とは独立した値である。

ジャグリングの `card_to_clone_uid` は private `Data.cardToClone` の参照を既存の
手札・パイル・grid・履歴共通の uid registry に通した値。3 回目のアタックの
`BeforeCardPlayed` で予約し、対象の `AfterCardPlayed` で参照を消して複製する。
解決後の snapshot では通常 `null`。`null` でない値が見えるのはその札の解決中
（プレイ途中の選択を含む）だけ。
読取成功は `card_to_clone_readable=true`。待ちがなければ uid は `null` で理由なし。
読取失敗は `card_to_clone_readable=false`、uid は `null` とキー別理由・warnings。
Data を初期化せず、アタック数から予約を再構成しない。画面に出たプレイと複製の
出来事に対応する過渡状態で、解決後の snapshot を計画に使う。

まるくなる（`CURL_UP_POWER`）の `played_card_uid` は private `CurlUpPower.Data.playedCard` の参照を
同じ uid registry に通した値。`AfterDamageReceived` が所有者への `IsPoweredAttack` かつ
`cardSource` ありの被弾で、未記録か同じ札なら記録し（別の札が記録済みなら無視）、
`AfterCardPlayed` が `cardPlay.Card` と一致したときに参照を消して Amount のブロックを得、パワーを外す。
解決後の snapshot では通常 `null`。読取成功・失敗と Markdown の扱いは
`card_to_clone_uid` / `card_to_clone_readable` と同じ（`played_card_readable`）。
デッキに無い札も registry が `CARD_ID#g<番号>` を割り当てるので、札が分からない null は無い。

泥棒（`THIEVERY_POWER`）の `stolen_gold` は `ThieveryPower.DynamicVars.Gold.IntValue`。
`GoldVar(0)` から始まり、`ThieveryPower.Steal` が実際に盗んだ額（`min(Amount, 所持金)`）を足す。
`amount` は 1 回に盗む上限で、累計ではない。0 も実値として出す。
`target_player_id` は `PowerModel.Target.Player.NetId` の文字列。泥棒は対象 player ごとの
別インスタンス（`Instanced`）で、行ごとに対象を持つ。`SurprisePower.AfterDeath` が各インスタンスの
`Target` と `stolen_gold` を強奪（`HEIST_POWER`）の `Target` と `amount` へ写し、
強奪の `BeforeDeath` がその player へ `amount` のゴールドを返す。強奪には `target_player_id` だけを足す。
`stolen_gold` が 0 のインスタンスからは強奪を付与しない（`PowerCmd.Apply` が amount 0 を無視して返る）ので、強奪の行は盗んだ額が正の対象だけに出る。
同じ対象の行も合算しない。他の player が対象の行は `hidden_in_ui` だが、この 2 項目は付ける。
`Target` が無い・player でない場合と読取失敗は null・理由・warnings で、0 や自分の ID で補わない。

```json
{ "id": "THIEVERY_POWER", "amount": 20, "stolen_gold": 0, "target_player_id": "1", "skip_next_duration_tick": false }
```

（行の一部を抜粋。Markdown は `(stolen gold: 0; target player id: 1)`。0 も表示する。）

活力（`VIGOR_POWER`）の `vigor_attack` は private `VigorPower.Data` の攻撃との結合。
`has_command` は `commandToModify` が非 null か、`attacker_is_owner` は結合先の `Attacker == Owner`（未結合と読取失敗は null）、
`amount_when_started` は `amountWhenAttackStarted` の実値（未結合でもそのまま）。`readable` は必要な項目をすべて読めたとき true。
`BeforeAttack` が所有者の powered attack の開始で未結合なら結合して開始時の `Amount` を記録し、
`ModifyDamageAdditive` は結合先の `Attacker` が dealer と違う攻撃には足さず、
`AfterAttack` は同じコマンドのときだけ開始時の量を引く。参照は null に戻らないので、
攻撃の後に活力が残った行は結合したままになる。player・敵の行、`hidden_in_ui`、最小行のいずれにも付ける。
player の札の攻撃では、結合先の `ModelSource` と札の一致も加算の条件になる。この一致は出さないので、結合済み（`has_command=true`）の player の活力では、札の攻撃に足すかどうかは決まらない。敵の攻撃（`cardSource` が null）には `attacker_is_owner` で足りる。
読取失敗は `readable=false`、項目は null、理由は行の `unavailable_reasons.vigor_attack.<項目>`、
`warnings` は `status.VIGOR_POWER.vigor_attack.<項目>`。未結合（`has_command=false`）と区別し、
履歴・ラベル・解決値との差から補わない。Data の初期化やフックの呼び出しはしない。

```json
{ "id": "VIGOR_POWER", "amount": 6, "vigor_attack": { "readable": true, "has_command": false, "attacker_is_owner": null, "amount_when_started": 0 } }
```

（行の一部を抜粋。Markdown は `(vigor attack: has command: no, attacker is owner: none, amount when started: 0)`。）

呪術（`HEX_POWER`）の行の直下の `applier_combat_id` は、全パワーの行の `internal_state.applier_combat_id`（`PowerModel._applier` の `Creature.CombatId`。
`enemies[].combat_id` と同じ識別子で、0 も実在する ID）を写したもの。付与元を読むのは許可リストの 1 回だけで、ここでは読み直さない。
`PowerCmd.Apply` が新規のインスタンスにだけ設定し、既存の呪術への再付与（`InstanceType` が `None`。`FindExistingInstanceForStacking` → `ModifyAmount`）は付与元を差し替えない。
`HexPower.AfterDeath` は死んだ creature が `Applier` で除去が防がれなければ呪術を外し、`AfterRemoved` が所有者の全戦闘札から Hexed を消す。
付与元なし（読めた null）は `applier_readable=true` と null で理由なし。参照があるのに `CombatId` が null のとき（許可リストの読取失敗）は
`applier_readable=false`、null、行の `unavailable_reasons.applier_combat_id`（`internal_state.unavailable_reasons` と同じ理由）、
`warnings` の `status.HEX_POWER.internal_state.applier_combat_id`（1 件だけ）。
`hidden_in_ui`・最小行にも付ける。付与元の生死は `enemies[]` との照合で判断し、MOD は補わない。

```json
{ "id": "HEX_POWER", "amount": 2, "applier_readable": true, "applier_combat_id": 3 }
```

（行の一部を抜粋。Markdown は `(applier combat id: 3)`。付与元なしは `none`、読取失敗は `null (理由); applier readable: no`。）

`stolen_strength` / `stolen_dexterity` の盗んだ量はゲームの符号付き値（減少なので負数）。`player_id` は既存の player と同じ
文字列 ID。空の配列は盗んだ記録なしを表し、合算・正数化・既定値補完はしない。
読めない項目は `null`、同じ status 行の `unavailable_reasons.<key>` に理由、
トップレベル `warnings` に `status.<POWER_ID>.<key>` を出す。他項目・説明失敗時の
最小行でも内部状態の読取を続ける。false / 0 と不明を区別する。
Markdown は既存行に短く追記し、通常の skip=false と空の盗難配列は省略する。
`card_to_clone_readable=true` / `played_card_readable=true` も Markdown では省略し、JSON に保持する。false は表示する。
例は `(facing: Left)`、`(stolen strength: 17: -2.75)`。
拘束の鎖の使用済みフラグは false も `(bound card played: no)`、true は `yes` と表示する。
失敗は `null (理由)` と表示する。解決中はフック間の値なので行動計画は解決後に行う。
既存項目の意味を変えない追加のため版は上げていない（schema 4 のときの追加）。

#### パワーの変数（`dynamic_vars`、schema 12）

パワーの量のうち `amount` に無いもの（インフェルノ・深紅の衣の自傷、爆弾の威力、脆弱・脱力の倍率、プレートアーマーの減り方など）を、
説明文から読まずに済むように、player・敵・ペットのすべての `status[]` の行（`hidden_in_ui` の行・説明失敗時の最小行も）に
パワー自身の `DynamicVars` を付ける（出典は v0.114.0 `sts2-ae309f85`、`cat12079801/sts2#1020`）。

- `dynamic_vars` — `{変数名: BaseValue}`。変数名は `CanonicalVars` の名前のまま（`SelfDamage`・`DamageIncrease` など。snake_case にしない）、
  並びは集合の順、値は decimal。`PowerModel.DynamicVars` は `CanonicalVars`（既定は空）から作られ、生きたパワーには `DeepCloneFields` が複製を持たせる。
  効果が読み書きするのは `DynamicVar.BaseValue`（ただのフィールド）なので、その値を出す。数値の意味を持たない `StringVar`
  （バリケードの `ApplierName`、`CoveredPower` などの `Applier`）は出さない（札・エンチャントの `dynamic_vars` と同じ）。変数を持たないパワーは `{}`。
- private `PowerModel._dynamicVars` をそのまま読み、null なら作る getter は呼ばない。フィールドが null なら `dynamic_vars` を null にし、
  行の `unavailable_reasons.dynamic_vars` と `warnings` の `status.<POWER_ID>.dynamic_vars` に理由を書く（`{}` にしない）。
  1 つの変数が読めなければ、その名前を null にして `unavailable_reasons["dynamic_vars.<名前>"]`・`warnings` の
  `status.<POWER_ID>.dynamic_vars.<名前>` に理由を書き、他の変数は残す。
- 型ごとの既存の項目（`damage`・`self_damage`・`cards_left`・`block_base_value`・`stolen_gold`）は同じ変数から読んだ値として残す。
  パワーの量が private `Data` にあるもの（活力の結合・弱化の記録など）は型ごとの項目で出し、`dynamic_vars` には入らない。
- Markdown は変数がある行だけ `(vars: SelfDamage=2)` を足す（空の `{}` は JSON だけ）。読取失敗は `vars: null (理由)`、
  変数ごとの失敗は `名前=null (理由)`。

```json
{ "id": "INFERNO_POWER", "amount": 12, "type": "Buff",
  "type_for_current_amount": "Buff", "is_temporary_power": false,
  "dynamic_vars": { "SelfDamage": 2 }, "self_damage": 2 }
```

#### 破壊（`Rend`）の入力（schema 9）

破壊（`Rend`）の倍率は対象の `Creature.Powers` のうち `Rend.ShouldCountPower` を満たすパワーの数
（`power.TypeForCurrentAmount == PowerType.Debuff && !(power is ITemporaryPower)`。出典は v0.114.0 `sts2-ae309f85`、
`cat12079801/sts2#1034`）。その 2 つの入力を、player・敵・ペットのすべての `status[]` の行（`hidden_in_ui` の行・説明失敗時の最小行も）に付ける。
`status[]` が `Creature.Powers` から落とす行は、`IsVisible` が false・`Amount` が 0・`TypeForCurrentAmount` が `Debuff` でない、の 3 つがそろう行だけ
（`TypeForCurrentAmount` が読めない行も落とさない）。破壊が数えるパワーは、HUD に出なくても必ず `status[]` に出る。

- `type_for_current_amount` — `PowerModel.TypeForCurrentAmount`（`GetTypeForAmount(Amount)`）の enum 名。
  `GetTypeForAmount` は、`StackType` が `Counter` で `AllowNegative` のパワーの負の量を `Debuff`、`AllowNegative` でない
  `Debuff` 型のパワーの負の量を `Buff` とし、それ以外は `Type`。v0.114.0 で `AllowNegative` なのは `StrengthPower`・
  `DexterityPower`・`FocusPower`（`Type` は `Buff`）と `ShriekPower`・`ShrinkPower`（`Type` は `Debuff`）なので、
  `type` と食い違うのは負の筋力・敏捷・集中（`Debuff`）。`AllowNegative` でないパワーは量が 0 以下になると外れる（`ShouldRemoveDueToAmount`）。
  既存の `type` は `PowerModel.Type` のままで意味を変えない（負の筋力も `Buff`）。
- `is_temporary_power` — インスタンスが `ITemporaryPower` を実装するか。v0.114.0 では `TemporaryStrengthPower`・
  `TemporaryDexterityPower`・`TemporaryFocusPower`・`TemporaryThornsPower` とその派生。一時パワーは付与の前（`BeforeApplied`）に
  内部の筋力などを別の行（`STRENGTH_POWER` など。こちらは一時パワーではない）として付ける。

getter は `_amount` と `Type` / `StackType` / `AllowNegative` を読むだけで、フック・乱数・書き込みは無い
（`MonologuePower.StackType` は生きたパワーが持つ `DynamicVars` を読む）。`is_temporary_power` は型の検査。
読取失敗は `type` で補わず、項目を null・行の `unavailable_reasons.type_for_current_amount`・
`warnings` の `status.<POWER_ID>.type_for_current_amount` にする。Markdown は `type` と違うときと失敗のときだけ
`(type for current amount: Debuff)` / `null (理由)`、一時パワーは `(is temporary power: yes)` を足す（`type` と同じ値・false は JSON だけ）。

```json
{ "id": "STRENGTH_POWER", "amount": -2, "type": "Buff",
  "type_for_current_amount": "Debuff", "is_temporary_power": false }
```

#### 弱化（`DAMPEN_POWER`）の入力（schema 8）

マギナイト（`MagiKnight`）の `DAMPEN_MOVE` が付ける弱化の private `DampenPower.Data`（出典は v0.114.0 `sts2-ae309f85`、
`cat12079801/sts2#1031`）。`PowerModel._internalData` を `ReadPowerData` で読み、`GetInternalData` / `InitInternalData`・フック・乱数は呼ばない。

- `caster_combat_ids` — `Data.casters`（`HashSet<Creature>`）の各 `Creature.CombatId`（`enemies[].combat_id` と同じ。0 も実在する ID）を昇順にした配列。
  `CombatId` の無い caster が居れば項目全体を読取失敗にする（ID を補わず、caster を落とさない）。
- `downgraded_cards` — `Data.downgradedCardsToOldUpgradeLevels`（`Dictionary<CardModel, int>`）の各組を
  `{ uid, uid_known, card_id, original_upgrade_level }` の行にした配列。`uid` は戦闘の uid registry が既に振った値
  （パイルの行は status の行より先に組むので、戦闘のパイルにある札は振られている）。registry に無い札は新たに採番せず、
  `uid: null`・`uid_known: false`・`uid_unavailable_reason` とし、`warnings` に `status.DAMPEN_POWER.downgraded_cards.uid` を出す。
  `card_id` は `CardModel.Id.Entry`。行は `uid` の順（uid の無い行は後ろで `card_id`・段階の順）。辞書の挿入順は
  `PlayerCombatState.AllCards`（山札の順を含む）なので出さない。

ゲーム側の意味:

- `MagiKnight.DampenMove` は対象ごとに、既存の弱化があればその `AddCaster(base.Creature)` だけを呼び（`PowerCmd.Apply` はしない）、
  無ければ新しいインスタンスに `AddCaster` してから `PowerCmd.Apply`（amount 1）する。`StackType` は `None`。
- `DampenPower.AfterApplied` は所有者の `PlayerCombatState.AllCards`（手札・山札・捨て札・廃棄札・プレイ中）のうち `IsUpgraded` の札ごとに、
  `CurrentUpgradeLevel` を記録して `CardCmd.RemoveAllUpgrades` を呼ぶ。
  `CardModel.RemoveAllUpgradesInternal` は `DowngradeInternal(CurrentUpgradeLevel)` を呼び、強化をすべて外す。
  `CardCmd.Downgrade` は `DowngradeInternal()` の既定引数で 1 段だけ戻す。
  付与後に手に入った札・付与後に強化された札は記録されない。
- `DampenPower.AfterDeath` は死んだ creature が caster で、除去が防がれていなければ caster から外し、caster が空になれば弱化を外す。
- `DampenPower.AfterRemoved` は記録した各札を元の段階の回数だけ `CardCmd.Upgrade` する（`IsUpgradable` でない札は飛ばす）。
- `CombatManager.IsEnding` の間は `RemoveAllUpgrades`・`Downgrade`・`Upgrade` が処理を見送る。

空の配列は読めた空（理由・警告なし）。Data が無い・型違い・フィールドの欠落は、項目を null・行の `unavailable_reasons.<key>`・
`warnings` の `status.DAMPEN_POWER.<key>` にする。Markdown は
`(caster combat ids: 3; downgraded cards: BASH#1 from +1, STRIKE_R#0 from +1)` の形で、空は `none`、
registry に無い札は `CARD_ID (uid unknown) from +1`、読取失敗は `null (理由)`。

```json
{ "id": "DAMPEN_POWER", "amount": 1, "caster_combat_ids": [3],
  "downgraded_cards": [ { "uid": "BASH#1", "uid_known": true, "card_id": "BASH", "original_upgrade_level": 1 } ] }
```

### パエルの歯のあるランの修飾子（`run.internal_state.modifier_ids`、schema 1.13.0）

ランの参加者に `PAELS_TOOTH` の所持者がいるとき、戦闘・選択・報酬を含む run 行に適用中の `ModifierModel.Id.Entry` を並べる。
所持は溶融中や保管札 0 枚を含む。順序と重複は `RunState.Modifiers` のまま。空列 `[]` は修飾子なし。
読取不能は `null` と `run.internal_state.unavailable_reasons.modifier_ids`・`warnings`。

`RunState.IterateHookListeners(null)` は `Hook.AfterCardChangedPiles` の Deck 追加通知にこのランの列を使う。
`Hoarder.AfterCardChangedPiles` が受け手の一つで、`RunState.AddModifierDebug` で列が差し替わった場合も現在の列を読む。
読み元は `RunState.Modifiers` の backing field。パエルの歯の `stored_cards` は `PaelsTooth._serializableCards` の候補列で、
重複を保持し、実際の空列は `[]`、異常な null は `null`・理由・warning を出す。
五輪書の通算は既存の `player.relics[].run_state.cards_added`（`BookOfFiveRings.AfterCardChangedPiles`）を読む。

### 棚卸しから生成した内部状態（`internal_state`、schema 1.2.0）

ゲームのモデルが持つ内部状態の棚卸し（[`state-inventory.md`](state-inventory.md)）で `public`（人間に見える、または見たものから確定できる）と分類し、
分類表（`docs/state-inventory-classification.json`）で `section` を付けた項目を、行ごとの `internal_state` に出す。
項目の一覧は分類表から `tools/state_inventory.py --write-allowlist` が生成する `McpMod.StateAllowlist.Generated.cs` で、項目ごとに分類の根拠（分類表の備考）を持つ。
生成物が分類表と一致するかは `--check-allowlist` で確かめる。読む処理は `McpMod.StateAllowlist.cs`。
分類表の `reader_key` を持つ項目も同じ許可リストから公開キーを生成する。戦闘個体の活動、星 X、矢などは、専用 reader でそれぞれの公開パスに出す。

付く行:

| section | 行 | 読むモデル |
| --- | --- | --- |
| `card` | `hand[]`・`draw_pile[]`・`discard_pile[]`・`exhaust_pile[]`・`play_pile[]` の行と、恒久デッキ `player.deck[]` の行 | `CardModel`（派生の項目は派生の行だけ） |
| `power` | 全員の `status[]` の全行（`hidden_in_ui` の行・説明を読めない最小行を含む） | `PowerModel`（`InterceptPower` は private `Data`） |
| `relic` | `player.relics[]` | `RelicModel` |
| `player` | ローカルの `player` 本体 | `Player.ExtraFields`（`ExtraPlayerFields`）と `Player`（本人の戦闘個体 ID） |
| `battle` | `battle` 本体 | `CombatState` |
| `run` | パエルの歯を所持するランの `run` 本体 | `RunState` |
| `orb` | 戦闘中の本人の `player.orbs[]`（グラスとダークの行だけ） | `GlassOrb`・`DarkOrb` |

形と読み方:

- `internal_state` は `{キー: 値}`。行のモデルに当てはまる項目が無ければ `internal_state` を省く。
- 読むのは、宣言した型の宣言フィールド（`DeclaredOnly`）だけ。自動実装プロパティも getter を呼ばず、コンパイラが作る backing field（`<Name>k__BackingField`）を読む（無ければ null と理由）。getter・フック・遅延初期化・乱数は呼ばない。
  パワーの `Data` は private `PowerModel._internalData` をそのまま読み、型が入れ子の `Data` と違えば読まない。
- 宣言の型が値の変換の前提と違う（版が上がって型が変わった）とき、メンバーが無いときは、その項目を `null` にし、`internal_state.unavailable_reasons` に理由、`warnings` に `<行>.internal_state.<キー>` を出す。ほかの項目は残す。
  `null` で理由が無いのは、参照が無い・未設定という実値。型そのものが見つからない版では、`warnings` に出してその項目を付けない。
- 参照型は既存の id にする。カードは戦闘の uid（この読み取りで採番済みのもの。まだなら、持ち主の戦闘の山〔手札・山札・捨て札・廃棄・プレイ中〕にあって同じ読み取りの山の行に出るカードに限って採番する。山に無いカードには新たに振らず、`null` と理由）。
  クリーチャーは `combat_id`、カードのモデルは id（`Id.Entry`）、`CardPlay` はそのカードの uid、パワーは `{id, owner_combat_id}`。
- 人間に見えない情報は載せない。山の順番・これから出るレリックの袋（`RelicGrabBag`）・報酬の出現率のオフセット（`PlayerOdds`）・エンシェントが提示する前に決めた中身は、許可リストに入れない（契約試験が名前で検査する）。
  リストは並びに意味を持たせない順にそろえる（`combat_id` の昇順、id の順、キーワードは列挙の値の順）。

| section | キー | 型 | 読取元 | 意味 |
| --- | --- | --- | --- | --- |
| `card` | `clone_of_uid` | string \| null | `CardModel._cloneOf` | 複製元のカード（`CreateClone` が入れる。`IsClone`・`DupeOf` の判定） |
| `card` | `current_play_index` | int | `CardModel._currentPlayIndex` | 解決中の繰り返しプレイの何回目か（`OnPlayWrapper` が入れる。`LethalityPower` が読む） |
| `card` | `current_target_combat_id` | uint \| null | `CardModel._currentTarget` | 解決中の対象（`OnPlayWrapper`） |
| `card` | `deck_version_id` | string \| null | `CardModel._deckVersion` | 戦闘の札の元になったデッキ側の札のモデル id（schema 1.12.0）。入れるのは戦闘の開始時の `Player.PopulateCombatState`（デッキの各札を写した戦闘の札に元の札を入れる）だけで、`CardModel.AfterCloned`（複製・生成）と `DeprecatedCard.OnPlay` は null にする。戦闘中に作られた札（生成・複製・変化）と恒久デッキ `player.deck[]` の行は null（理由なし）。参照先に uid は振らない。`ThievingHopper.ThieveryMove` が盗む候補（`DeckVersion != null`）に、`SwipePower.Steal` がデッキからの除去に、`SwipePower.BeforeDeath` が返す報酬に使う |
| `card` | `floor_added_to_deck` | int \| null | `CardModel._floorAddedToDeck` | デッキに入った階（`CardPileCmd`・`CardCmd` が `TotalFloor` を入れる。効果に読む箇所は無く、保存と履歴に使う） |
| `card` | `is_dupe` | bool | `CardModel._isDupe` | 複製（Dupe）の印（`CreateDupe`）。結果の山（`GetResultLocationForCardPlay`）と `ChainsOfBindingPower`・`FeralPower` が読む |
| `card` | `keywords_added` / `keywords_removed` | string[] | `CardModel._keywordsAddedFromOutside` / `_keywordsRemovedFromOutside` | 効果が後から付けた・外したキーワード（`AddKeyword`・`RemoveKeyword`）。強化の取り消し（`DowngradeInternal`）で残すかを決める |
| `card` | `transform_into_after_play_id` | string \| null | `CardModel._transformIntoAfterPlay` | プレイの後に変化する先のモデル id（`MourningBlow` が `SADNESS` を入れる） |
| `card` | `extra_damage` | decimal | `Rampage._extraDamageFromPlays`・`Thrash._extraDamage`・`TheBall._extraDamageFromPlays`・`Maul._extraDamageFromMaulPlays` | プレイ・効果で `DynamicVars.Damage` に足した累計。`AfterDowngraded`（弱化などの強化の取り消し）で基礎値に足し戻す |
| `card` | `spoils_act_index` | int | `SpoilsMap._spoilsActIndex` | 宝の地図が印を付ける幕（`AfterCreated` で入れる。未設定は -1） |
| `card` | `cards_in_hand_at_turn_end` | int | `Regret._cardsInHand` | 後悔（呪い）がターン終了時に写した手札の枚数（`BeforeSideTurnEnd`）。`OnTurnEndInHand` がその量のダメージを与えて 0 に戻す |
| `power` | `amount_on_turn_start` | int | `PowerModel._amountOnTurnStart` | ターンの開始の前（`Creature.BeforeTurnStart`）に `Amount` を写した値。その後に付いたパワーは 0 のまま。`DrawCardsNextTurnPower.ModifyHandDraw` は 0 なら引く枚数を増やさない |
| `power` | `covered_creature_ids` | uint[] | `InterceptPower.Data.coveredCreatures` | かばっている味方の `combat_id`（マルチプレイ） |
| `power` | `zero_cost_attacks_played` | int | `FeralPower.Data.zeroCostAttacksPlayed` | 野性（`FERAL_POWER`）が数えた、この手番の 0 コストのアタックの数（schema 3.22.0）。付いたとき（`AfterApplied`）はその手番に開始した自分の 0 コストのアタックの全数、その後は手札に戻した札の数を足し、`AfterSideTurnStart` で 0 に戻る。`Amount` 以上なら次の札は戻らない（`ModifyCardPlayResultLocation`）。`display_amount` は `Max(0, Amount - この値)` なので、`Amount` を超えた分はこの欄だけに出る |
| `power` | `applier_combat_id` | uint \| null | `PowerModel._applier` | パワーを付けた creature（schema 1.3.0。全パワー）。`PowerCmd.Apply` が新しい個体にだけ入れ、既存の個体に足すときは最初の付与元のまま。付与元の死で外れる（`ShrinkPower`・`ConstrictPower`・`HexPower`・`CoveredPower`・`GuardedPower`・`MagicBombPower` の `AfterDeath`）、付与元の攻撃だけに効く（`FlankingPower`・`KnockdownPower` の `ModifyDamageMultiplicative`、`ImpaledPower.AfterDamageReceived`）、付与元の札だけ数える（`StranglePower`・`OblivionPower` の `BeforeCardPlayed`、`TagTeamPower.ModifyCardPlayCount`）。付与元なしは null（理由なし） |
| `power` | `target_combat_id` | uint \| null | `PowerModel._target` | インスタンスごとの対象のプレイヤーの creature（schema 1.3.0。全パワー）。付けるとき（`GremlinMerc`→泥棒、`TheInsatiable`→砂地獄、`Aeonglass`→`WitheringPresencePower`）か `SwipePower.Steal`・`SurprisePower` が入れる。`ThieveryPower.Steal`・`HeistPower.BeforeDeath`・`SwipePower.BeforeDeath`・`SandpitPower`・`WitheringPresencePower.AfterCardPlayed`・`PowerModel.IsVisible` が読む。対象なしは null（理由なし） |
| `relic` | `status` | string | `RelicModel._status` | `Normal` / `Active` / `Disabled`（画面ではレリックの光り方）。`PaelsFlesh` が条件に使う |
| `relic` | `is_wax` | bool | `RelicModel._isWax` | 蝋のレリック（`ToyBox` が作る。溶けたかは既存の `melted`） |
| `relic` | `floor_added_to_deck` | int | `RelicModel._floorAddedToDeck` | 取得した階（`RelicCmd`。保存と履歴に使う） |
| `relic` | `golden_path_act` | int | `GoldenCompass._goldenPathAct` | 黄金の道を引いた幕（`AfterObtained`）。その幕の地図と不明マスの部屋の種類（`ModifyUnknownMapPointRoomTypes`）を変える |
| `relic` | `card_being_played_uid` | string \| null | `MusicBox._cardBeingPlayed` | このターン最初の自分のアタックで、解決中のもの（`BeforeCardPlayed` で入れ、`AfterCardPlayed` で複製を手札に加えて null に戻す） |
| `relic` | `affected_card_uid` | string \| null | `PaelsLegion._affectedCardPlay`（の `Card`） | ブロックを 2 倍にする解決中のカード |
| `relic` | `stored_cards` | `[{id, upgrade_level, enchantment_id}]` | `PaelsTooth._serializableCards` | 預けたカード（人間が選んだもの）。戦闘の終わりに乱数で 1 枚を返すので、並びは id・強化段階・エンチャント ID の順。空列は `[]`、読取失敗は `null` と理由 |
| `relic` | `attack_to_double_uid` | string \| null | `PenNib._attackToDouble` | 2 倍にする解決中のアタック |
| `relic` | `triggering_card_uid` | string \| null | `UnsettlingLamp._triggeringCard`・`Vambrace._triggeringCard` | 戦闘で最初にデバフを付けた（UnsettlingLamp）・ブロックを得た（Vambrace）カード。そのカードの解決中だけ 2 倍にする。消すのは `BeforeCombatStart`・`AfterCombatEnd` だけなので、安定した state でも戦闘の終わりまで残る。効くかは `combat_state` の `used_this_combat`（UnsettlingLamp）・`block_gained_this_combat`（Vambrace）で決まる |
| `relic` | `doubled_power_ids` | `[{id, owner_combat_id}]` | `UnsettlingLamp._doubledPowers` | 2 倍にしたパワー（一時パワーの内側を二重に倍にしないため）。リストが未作成なら空 |
| `player` | `card_shop_removals_used` | int | `ExtraPlayerFields.CardShopRemovalsUsed` | ショップでカードを除去した回数（除去の値段が上がる） |
| `player` | `combat_id` | uint \| null | `Player.Creature` → `Creature.CombatId` | 現在の戦闘で味方が 2 体以上いるときの [本人の戦闘個体 ID](#本人の戦闘個体-idschema-1190) |
| `run` | `modifier_ids` | string[] \| null | `RunState.Modifiers` | 適用中の修飾子 ID。適用順と重複を保持（schema 1.13.0） |
| `orb` | `passive_value` | decimal | `GlassOrb._passiveVal` | グラスの補正前の残り（schema 3.28.0）。集中力で表示が 0 でも実値を出す。[オーブの行](#orb-object) |
| `orb` | `evoke_value` | decimal | `DarkOrb._evokeVal` | ダークの累積解放値（schema 3.28.0）。[オーブの行](#orb-object) |
| `battle` | `ally_combat_ids` | uint[] | `CombatState._allies` | 味方側のクリーチャー（プレイヤー・ペット・マルチプレイの味方） |
| `battle` | `escaped_creature_ids` | uint[] | `CombatState._escapedCreatures` | 逃げた敵（`CreatureEscaped`） |

解決中の印（`current_play_index`・`current_target_combat_id`・`transform_into_after_play_id`・`cards_in_hand_at_turn_end`・`card_being_played_uid`・`affected_card_uid`・`attack_to_double_uid`・`doubled_power_ids`）は、
カードのプレイ・攻撃・ターン終了の解決の途中でだけ値を持ち、安定した state では既定値（null・0・空）が多い。
解決の途中で値を観測できるのは、戦闘中の選択画面（`hand_select`・`card_select` の grid と choose-a-card など。
[`battle` を付ける](#戦闘中の選択画面の-battleschema-140)）だけ。
`triggering_card_uid` は解決の途中でなくても戦闘の終わりまで残る（上の表）。

Markdown は既定値（false・0・空・理由の無い null・`Normal`）を省き、`(internal: is dupe yes, extra damage 5)` の形で行に足す。
カードは詳細の行（`  - internal: …`）、レリック・パワーは行の末尾、player はステータスの行、battle は `Round` の行。
`floor_added_to_deck`・`deck_version_id`（デッキ由来の全札に値がある）・`applier_combat_id`・`target_combat_id`（ほぼ全パワーの行に値がある）は読めたときは出さず、`amount_on_turn_start` は `amount` と違うときだけ出す。`golden_path_act`・`spoils_act_index` は 0（第 1 幕）も -1（未設定）も実値なので常に出す。読めなかった値は `null (理由)`。
デッキの markdown は同じ札を束ねて表示するので、デッキの行の `internal_state` は JSON だけ。

```json
{ "uid": "RAMPAGE#4", "internal_state": { "clone_of_uid": null, "current_play_index": 0, "current_target_combat_id": null,
  "deck_version_id": "RAMPAGE", "floor_added_to_deck": 6, "is_dupe": false, "keywords_added": [], "keywords_removed": [],
  "transform_into_after_play_id": null, "extra_damage": 5 } }
```

#### 本人の戦闘個体 ID（schema 1.19.0）

`CombatManager.IsInProgress` の間、`CombatManager.DebugOnlyGetState()` が返す現在の戦闘の
`CombatState.Allies` が 2 体以上なら、ローカルの `player.internal_state.combat_id` に本人の ID を出す。
通常の戦闘と戦闘中の選択画面は、単独・協力プレイとも共通の player 行を使う。
対象になるかは `Allies` の個体数で決まる。味方が 1 体以下と確認できたときと戦闘外では `combat_id` を省く。

`Player.Creature` の backing field から本人の個体を読み、個体の `CombatState` が現在の戦闘、
`Player` がローカルのプレイヤーを参照し、個体そのものが `Allies` に含まれることを確認してから `Creature.CombatId` を出す。
値は uint で、0 も有効。これは `player.player_id`（`Player.NetId`）と別の識別子。
戦闘中に公開条件を判定できない場合や、公開対象で本人の参照・所属・ID を確認できない場合は、
`combat_id: null`、`player.internal_state.unavailable_reasons.combat_id`、パス `player.internal_state.combat_id` の warning を返す。
`card_shop_removals_used` と各項目の欠測理由は同じ `internal_state` に入る。Markdown にも ID 0 を含む値と読取失敗の理由を表示する。

出典（v0.114.0、`sts2-ae309f85`）は `Player` のコンストラクタ、`CombatState.AddPlayer`・
`CombatState.AttachCreature`・`CombatState.AddCreature`・`CombatState.Allies`、`CombatManager.DebugOnlyGetState`。

### Keyword Object

`keywords` の各要素は表示名 `name`、効果文 `description` と、取得できた場合はホバー固有の `id` を持つ。
効果文をホバーとモデルのどちらからも取得できない場合は `description_missing: true` が付く。

schema 3.7.0 から、`HoverTip.CanonicalModel` が `RelicModel` の場合に `relic_id` が付く。
値は、その公開ホバーが指すレリックのモデル ID（`RelicModel.Id.Entry`）。カード・パワー・静的なホバーでは欄を省略する。
イベントの選択行、デッキ行、報酬などで共通の契約を使う。既存の `id` はホバー固有の識別子として引き続き返す。
Markdown の用語集は表示名と効果文を載せる。両 ID は JSON で取得する。

巨大な花の最深部（`REACH_DEEPER_2`）の [1]「中心へ」のホバーは次の形になる。
同じ行で `relic_offer.known` が真なら `relic_offer.gain.id` も `POLLINOUS_CORE` になる。

```jsonc
{
  "name": "花粉の核",
  "description": "4ターンごとに、追加でカードを2枚引く。",
  "id": "LocString with Title=relics.POLLINOUS_CORE.title and Description=relics.POLLINOUS_CORE.description",
  "relic_id": "POLLINOUS_CORE"
}
```

---

### シナリオ用のパイルの品目 ID

`GET /api/v1/singleplayer?passive=1&scenario_card_ids=1` の成功応答には、トップレベルに整数の
`"scenario_card_ids": 1` が出る。パイルが空でも、準備画面で戦闘のパイルがなくても、受理の印は出る。
`scenario_setup_guard=1` と併用できる。採取では前後の state を同じ指定で取得し、受理の印を確認する。

戦闘のパイルが出る画面では、`player.draw_pile`・`player.discard_pile`・`player.exhaust_pile`・`player.play_pile` の
各行に、その時点のカード実個体の品目 ID（`CardModel.Id.Entry`）を `id` として返す。
読取に失敗した行は `"id": null` となり、同じ行の `unavailable_reasons.id` に理由が出る。
手札は従来どおり行に `id` を持つ。UID とパイルの表示順は既存の方式を使い、山札は表示順で返す。

指定を省略した場合、値が `1` 以外の場合、または passive でない場合は、受理の印と4パイルの行の `id` を省略する。
Markdown では `scenario_card_ids: 1` を表示する。各行の `id` と読取失敗理由は JSON で取得する。

### 戦闘外の準備の判定（`scenario_setup_guard`、schema 10）

検証用の GET（`?passive=1&scenario_setup_guard=1`）だけで、state に戦闘外で準備（開発コンソール）してよいかの根拠を足す。
`passive` の無い GET には付けない。state と同じメインスレッドの呼び出しの中で読む。

```jsonc
"scenario_setup_guard": {
  "version": 1,
  "screen": "map",              // 判定した state_type
  "room": "MapRoom",            // RunState.CurrentRoom の実型名。部屋なしは null
  "combat_starting": false,     // CombatManager.IsStarting
  "combat_in_progress": false,  // CombatManager.IsInProgress
  "run_over": false,            // RunState.IsGameOver
  "allowed": true,
  "reason": null                // allowed が false のときの理由（下表）。true なら null
  // 読めない値は null にし、"unavailable_reasons": ["<項目>: <例外>"] を付ける
}
```

`allowed` が true になるのは、ランが進行中で終わっておらず、戦闘の開始中でも進行中でもなく、解決中（`is_resolving`）でもなく、
前面の画面とその部屋が次の組のどれかのときだけ: `map` と `MapRoom`、`event` と Neow（`EventRoom.CanonicalEvent is Neow`）の `EventRoom`、
`rest_site` と `RestSiteRoom`。選択・報酬・ショップ・メニュー・`game_over`・未対応の画面、戦闘や別の部屋に重なった `map` は許さない。
値が読めないときは許さない。true 以外は準備不可として扱う。

| `reason` | 意味 |
|---|---|
| `no_run` | ランが進行していない（メニュー） |
| `unreadable` | 判定に要る値が読めない（`unavailable_reasons`） |
| `run_over` | `RunState.IsGameOver` |
| `combat_in_progress` / `combat_starting` | 戦闘の進行中 / 開始中 |
| `screen_not_setup` | 前面が `map` / `event` / `rest_site` 以外 |
| `resolving` | `is_resolving` が true |
| `no_current_room` | `CurrentRoom` が無い（移動中など） |
| `room_not_setup` | 部屋が `MapRoom` / `EventRoom` / `RestSiteRoom` 以外（戦闘・ショップ・宝箱の部屋に重なった map など） |
| `screen_room_mismatch` | 準備用の部屋だが、前面の画面がその部屋のものでない（Neow の部屋に重なった map など） |
| `event_not_neow` | Neow 以外のイベント |

同じ判定を、`scenario_setup_guard` 付きの `dev_console` がコマンドを実行する直前にも行う（[検証用の開発コンソール](#検証用の開発コンソール既定は無効)）。
出典（v0.114.0、`sts2-ae309f85`）: `RunState.CurrentRoom` / `IsGameOver`、`CombatManager.IsStarting` / `IsInProgress`、`EventRoom.CanonicalEvent`、`Neow`。
GET は何も押さず、乱数・hook を使わない。

## State Types

### `menu`

No run in progress, or a blocking menu/popup shown during a run.

```jsonc
{
  "state_type": "menu",
  "message": "No run in progress. Player is in the main menu.",
  "menu_screen": "main",
  "options": ["continue", "singleplayer", "multiplayer", "compendium", "timeline", "settings", "quit"]
}
```

Use `menu_select` with one of the advertised options. Options are accepted case-insensitively.
If a visible option is intentionally withheld from automation, the state may also include `blocked_options` with a reason. For example, Timeline can be blocked while obtained epochs still need manual reveal because opening that game state through automation can trigger invalid unlock-state errors.

Menu sub-screens expose their own options:

- `singleplayer`: `standard`, `daily`, `custom`, `back`
- `multiplayer`: `host`, `join`, `load`, `abandon`, `back`
- `multiplayer_host`: `standard`, `daily`, `custom`, `back`
- `multiplayer_join`: `refresh`, `back`, `join_<index>`, `join_<player_id>`
- `multiplayer_load_lobby`: `confirm` / `embark`, `unready`, `back`
- `profile_select`: `profile_1`, `profile_2`, `profile_3`, `back`
- `character_select`: character IDs/names, `back`, `confirm` / `embark`, `unready` (MP, after readying)
- `tutorial_prompt`: `no`, `yes`
- `popup`: advertised popup button labels, normalized to lowercase words such as `ignore` or `back`
- `timeline`: `advance`, `back`

The `multiplayer` submenu is gated on whether a multiplayer save exists: with no save, `host` is shown and `load` / `abandon` are hidden; with a save, those are shown and `host` is hidden. `abandon` opens a vertical popup — the next state turn surfaces the popup's `confirm` / `cancel` options, not a transition.

#### `popup` — 確認ポップアップの表示文言（schema 3）

`NVerticalPopup` の画面上のタイトルを `message`、本文を `body` に返す。
ゲームの現在の言語・書式展開後のラベルから読み、リッチテキストのタグを除去する。
Markdown もタイトル、本文、選択肢の順で表示する。

```jsonc
{
  "state_type": "menu",
  "menu_screen": "popup",
  "message": "ゲーム終了",
  "body": "本当に終了しますか？",
  "options": [
    { "name": "はい", "enabled": true },
    { "name": "いいえ", "enabled": true }
  ]
}
```

これは日本語の終了確認の文言例で、実機取得の fixture ではない。
`message` / `body` は省略されることがあるため、存在を確認して読むこと。
縦型ポップアップの読み取りが失敗した場合、その項目だけを省略し、
`warnings` に `menu.popup.message` または `menu.popup.body` を記録する。
もう一方の文言と選択肢は維持する。空文字列を正常に読めた場合はそのまま返す。
`NVerticalPopup` を特定できずボタンだけを見つけた場合は、従来どおり
`message: "Popup active."` / `body: null` を返す。この場合も確認の種類は不明と扱う。
選択肢は表示ラベルを正規化した名前なので、現在の `options` を使う。
肯定の選択肢を自動で押すことはない。

出典: `NVerticalPopup.EnsureNodesAreSet` は private の `TitleLabel` / `BodyLabel` に
`Header` / `Description` を設定し、`SetText(LocString, LocString)` は
`GetFormattedText()` の結果をラベルに設定する。
終了確認は `NMainMenu.ConfirmAndQuit` → `NGenericPopup.WaitForConfirmation`、
ラン放棄の確認は `NPauseMenu.OnGiveUpButtonPressed` → `NAbandonRunConfirmPopup._Ready`。
終了確認の上記文言は `localization/jpn/main_menu_ui.json` の
`QUIT_CONFIRM_POPUP.header` / `.body`、ボタンは `GENERIC_POPUP.confirm` / `.cancel` に基づく。
既存の文言欄の取得修正と Markdown への表示追加なので版は上げていない（schema 3 のときの追加）。

#### `multiplayer_join` — Friend list / FastMP

```jsonc
{
  "state_type": "menu",
  "menu_screen": "multiplayer_join",
  "message": "Pick a friend to join, or 'refresh' to update the list.",
  "fast_mp": false,             // true when --fastmp / Steam not initialized; auto-joins 127.0.0.1:33771
  "loading": false,             // true while refreshing or while a join handshake is in flight
  "no_friends": false,          // true when refresh returned an empty list
  "friends": [
    { "index": 0, "name": "Bob", "player_id": "76561198000000000", "enabled": true }
  ],
  "options": [
    { "name": "join_0",  "enabled": true },
    { "name": "refresh", "enabled": true },
    { "name": "back",    "enabled": true }
  ]
}
```

`menu_select` accepts either `join_<index>` (e.g. `join_0`) or `join_<player_id>` (e.g. `join_76561198000000000`) — both click the same button. With `fast_mp: true`, the screen auto-joins localhost on open; you typically won't need to issue a join action in that mode.

#### `multiplayer_load_lobby` — Resume saved MP run

Reached via the `multiplayer` submenu's `load` option (host) or by joining a host that already loaded a save (client). Mirrors the standard MP character-select ready/unready flow but on a fixed (saved) party.

```jsonc
{
  "state_type": "menu",
  "menu_screen": "multiplayer_load_lobby",
  "message": "Multiplayer load lobby. Confirm to ready up; ...",
  "lobby": {
    "type": "host",                // or "client"
    "game_mode": "standard",       // or "daily" / "custom"
    "ascension": 0,
    "act": 2,
    "floor": 13,
    "character_id": "REGENT",      // local player's saved character
    "current_hp": 64,
    "max_hp": 80,
    "gold": 240,
    "expected_player_count": 3,
    "connected_player_count": 2,
    "players": [
      {
        "id": "76561198000000000",
        "is_local": true,
        "character_id": "REGENT",
        "is_connected": true,
        "is_ready": false,
        "platform_name": "Alice"
      }
    ]
  },
  "options": [
    { "name": "confirm", "enabled": true },
    { "name": "embark",  "enabled": true },   // alias of confirm
    { "name": "back",    "enabled": true },
    { "name": "unready", "enabled": false }   // becomes enabled after confirm/embark
  ]
}
```

#### 標準ソロで選択済みのキャラクター（schema 2.15.0）

`state_type: "menu"` / `menu_screen: "character_select"` で標準ソロと確認できた場合、トップレベルの
`selected_character_id` に出発処理が参照するローカルプレイヤーの非ローカライズ ID を返す（例 `"IRONCLAD"`）。
ローカル行やキャラクターが未登録、ID が空、読み取りが失敗した場合は JSON `null`。ID 読み取りの例外は
`warnings` の `menu.character_select.selected_character_id` に記録する。ロビーや通信種別を取得できずソロと確認できない場合、
マルチプレイや Blitz、他画面ではキーを省略する。

画面を開いた時点でゲームが選んだ ID も返る。同じキャラクターを再選択すると ID は同じ値になりうる。
GET はロビーの現在値を読み取るだけで、選択と出発は `menu_select` で行う。

出典（v0.114.0、`sts2-ae309f85`）は、標準ソロのロビーを作る `NCharacterSelectScreen.InitializeSingleplayer`、
画面を開くときの `NCharacterSelectScreen.OnSubmenuOpened` と `NCharacterSelectButton.Select`、
選択を反映する `NCharacterSelectScreen.SelectCharacter` → `StartRunLobby.SetLocalCharacter` → `ChangeCharacter`。
MOD は `NCharacterSelectScreen.Lobby.LocalPlayer.character.Id.Entry` を読む。
`StartRunLobby.LocalPlayer` は `NetService.NetId` で行を探し、`NCharacterSelectScreen.StartNewSingleplayerRun` が呼ぶ
`StartRunLobby.GeneratePlayers` はロビーの `character` を `Player.CreateForNewRun` に渡す。
Blitz では `NSingleplayerSubmenu.OpenBlitzScreen` が `NBlitzScreen` を開く。

#### `character_select` — extended for MP

The same screen drives SP, MP host, and MP client. In MP, an additional `lobby` block appears, and the `unready` option becomes available after the local player has hit `confirm`/`embark`:

```jsonc
{
  "state_type": "menu",
  "menu_screen": "character_select",
  "message": "Select a character.",
  "characters": [ /* same shape as SP */ ],
  "lobby": {                       // present only in MP
    "type": "host",                // "host" | "client" | "singleplayer"
    "game_mode": "standard",       // "standard" | "daily" | "custom"
    "max_players": 4,
    "ascension": 0,
    "max_ascension": 5,            // min across all lobby members' MaxMultiplayerAscension
    "all_ready": false,
    "is_about_to_begin": false,    // mirrors StartRunLobby.IsAboutToBeginGame()
    "is_local_ready": false,
    "local_player_id": "76561198000000000",
    "player_count": 2,
    "seed": "...",                 // optional, present only for daily/custom
    "players": [
      {
        "id": "76561198000000000",
        "slot_id": 0,
        "is_local": true,
        "is_host": true,           // only positively true for self when hosting; otherwise false
        "character": "The Regent",
        "character_id": "REGENT",
        "is_ready": false,
        "platform_name": "Alice"
      }
    ]
  },
  "options": [
    { "name": "REGENT",  "enabled": true },
    { "name": "IRONCLAD","enabled": true },
    /* ... other characters and lockable RANDOM ... */
    { "name": "confirm", "enabled": true },
    { "name": "embark",  "enabled": true },
    { "name": "back",    "enabled": true },
    { "name": "unready", "enabled": false }
  ]
}
```

In SP the `lobby` field is omitted, and `unready` does not appear (the unready button is only enabled after MP ready).

### `unknown`

Run state or room type not recognized.

```jsonc
{
  "state_type": "unknown",
  "room_type": "SomeUnknownRoom"  // May be present
}
```

### `monster` / `elite` / `boss` — Combat

```jsonc
{
  "state_type": "monster",  // or "elite", "boss"
  "battle": {
    "round": 1,
    "turn": "player",       // "player" or "enemy"
    "is_play_phase": true,
    "creature_activity": [
      { "combat_id": 0, "kind": "player", "player_id": "123", "is_attacking": false },
      { "combat_id": 42, "kind": "enemy", "entity_id": "JAW_WORM_0", "is_attacking": false, "is_performing_move": false }
    ],
    "enemies": [
      {
        "entity_id": "JAW_WORM_0",    // Synthesized ID for targeting
        "combat_id": 42,               // Internal combat ID
        "name": "Jaw Worm",
        "alive": true,                 // Always present. false = dead but still in the fight
        "hittable": true,              // Creature.IsHittable; null when unreadable (see below)
        "can_receive_powers": true,    // Creature.CanReceivePowers; null when unreadable (schema 1.11.0)
        "hp_display_is_infinite": false, // HpDisplayExtensions.IsInfinite(Creature.HpDisplay) (schema 1.7.0)
        "slot_name": "front",          // Creature.SlotName; null = no slot (schema 6)
        "hp": 44,
        "max_hp": 44,
        "block": 0,
        "status": [ /* Power Objects */ ],
        "intents": [
          {
            "type": "Attack",          // Attack, Defend, Buff, Debuff, Sleep, etc.
            "label": "11",             // Damage number or short label
            "title": "Attack",         // Hover tip title
            "description": "Deals 11 damage.",  // Hover tip description
            "attack": {                // Attack / DeathBlow only (see below)
              "readable": true,
              "base_damage": "11",     // DamageCalc() before modifiers, decimal as a string
              "hits": 1,               // AttackIntent.Repeats
              "resolved_damage": 11    // GetSingleDamage against the local player
            }
          }
        ]
      },
      {
        // A dead enemy the game keeps in the fight (a Decimillipede segment waiting to
        // reattach). Listed so the revive is visible; it cannot be targeted while dead.
        "entity_id": "DECIMILLIPEDE_SEGMENT_1",
        "combat_id": 44,
        "name": "Decimillipede Segment",
        "alive": false,
        "hittable": false,             // IsDead -> not hittable
        "can_receive_powers": false,   // ReattachPower: its owner is reviving (no IsDead check here)
        "hp": 0,
        "max_hp": 46,
        "block": 0,
        "status": [ /* still carries REATTACH_POWER */ ],
        "revive": {                    // Present only when it is actually coming back
          "in_turns": 2,               // Enemy turns until it heals back up; null if unknown
          "power_id": "REATTACH_POWER",
          "power_name": "Reattach",
          "hp": 25                     // HP it returns with; null when not readable
        },
        "intents": []                  // Becomes a Heal intent on the turn before the revive
      }
    ],
    "enemy_move_context": { /* schema 6: ascension levels, Dread, encounter slots (see below) */ }
  },
  "run": { ... },
  "player": { ... }  // Includes hand, energy, piles, orbs during combat
}
```

**Dead enemies.** `enemies[]` normally holds only living creatures, because the game drops a
killed enemy from the fight. A few powers refuse that — `ReattachPower` on a Decimillipede
segment is the one that matters — and their owner stays in the fight as a corpse. Those
corpses are listed with `alive: false` and `hp: 0`, keeping the `entity_id` they already had,
so a caller that never meets one sees no change. Filter on `alive` (not on `hp > 0`) to get
the targetable enemies; `play_card` and `use_potion` already refuse a dead target.

`revive` is present only when the corpse is actually scheduled to come back: `in_turns` is
read off the monster's move chain (2 the turn it dies, 1 the turn before it stands up, and
its `intents` then show `Heal`), and `hp` is the amount it heals for. A corpse held in the
fight by something that never revives it (`DieForYouPower`, `IllusionPower`) has `alive: false`
and no `revive`, and neither does the last segment of a Decimillipede — with no living peer
left to reattach to, the fight is over rather than about to restart.

#### 戦闘個体の攻撃・行動の進行（schema 2.1.0）

単独・協力プレイの通常戦闘と戦闘中の選択画面に `battle.creature_activity` を返す。戦闘外では省略する。
列は `ICombatState.Creatures`（`CombatState.Creatures` が返す味方と敵）から作る。戦闘 state に残る死亡個体を含め、
同じ個体の参照が重複しても一行にする。空の列は `[]`。

| 項目 | 型と読取元 |
| --- | --- |
| `combat_id` | 整数。戦闘内で割り当てられた `Creature.CombatId`（uint、0 も有効）。欠落時と異なる個体で重複したときは該当行で null と理由 |
| `kind` | `player`（プレイヤー個体）、`enemy`（敵陣営）、`pet`（味方のペット）、`ally`（その他の味方）。`Creature.Player`、`IsEnemy`、`PetOwner` の順に判定 |
| `player_id` | `player` 行のみ。所有者の `Player.NetId` の文字列。ローカル本人はトップレベルの `player.player_id` と照合できる |
| `entity_id` | `enemy` 行のみ。`battle.enemies[].entity_id` と共通の個体 ID。`combat_id` が null の行では null と `unavailable_reasons.entity_id` |
| `owner_player_id` | `pet` 行のみ。`Creature.PetOwner.NetId` の文字列 |
| `is_attacking` | bool。`Creature.IsAttacking` の現在値。`AttackCommand.Execute` が攻撃中に true にし、finally で直前の値に戻す |
| `is_performing_move` | bool。`Creature.Monster` を持つ個体の `MonsterModel.IsPerformingMove` の現在値。`MonsterModel.PerformMove` が行動中に true にする。Monster が無い個体では省略 |

出典は v0.114.0（`sts2-ae309f85`）と v0.115.0（`sts2-370a9fc5`）の上記メンバーと `CombatState.AttachCreature` の個体 ID 割当、
`CreatureCmd.KillWithoutCheckingWinCondition` の死亡時の保留判定。活動値は棚卸しの許可リストに登録した getter の実値で、
攻撃・行動・乱数を実行せずに読む。

列を取得できないときは `battle.creature_activity: null` と `battle.unavailable_reasons.creature_activity`、
個体の項目を取得できないときはその項目だけ null と行の `unavailable_reasons.<項目>` を返す。
`warnings` のパスは列なら `battle.creature_activity`、項目なら `battle.creature_activity.<添字>.<項目>`。

#### 敵に当てられるか（`hittable`、追加。schema 4）

`battle.enemies[]` の**すべての行**（通常の敵・ミニオン・復活待ちの死亡個体・復活後）に `hittable` を出す。
値は `Creature.IsHittable` の bool をそのまま。HP・`alive`・パワー名から作らない。
本体の対象の抽選（`CombatState.HittableEnemies` → `CardCmd.AutoPlay` の `CombatTargets` の抽選。ジャガーノートなどのランダムな対象）と同じ getter である。
`targetable`（手で狙えるか）とは別で、本体の注釈どおり「当てられない」のではない全体攻撃もある。

- getter（v0.114.0 `sts2-ae309f85` の `Creature.IsHittable`）: `IsDead`（`CurrentHp <= 0`）なら false、
  そうでなければ `Hook.ShouldAllowHitting(CombatState, creature)`（戦闘の hook listener の `ShouldAllowHitting` が 1 つでも false なら false）。
  override は敵では `ReattachPower`（ムカデの体節）・`IllusionPower`（パラフライト `PARAFRIGHT`・牙むく眼 `EYE_WITH_TEETH`）・`AdaptablePower`（実験体 `TEST_SUBJECT`）で、
  どれも「その所有者が復活中（private の `isReviving`）なら false」。味方の `DieForYouPower`・`WuppysLoyaltyPower` は対象が生存しているかを返す。
- 読み取りは状態を書き換えない（`IsDead` は HP の比較、各 override は private の内部データか `IsAlive` を読むだけ）。
  `Hook.ShouldAllowHitting` は `Hook.IterateCombatHookListeners` を通るので、`CanPlay` と同じく他の MOD の hook subscriber を通りうる。
  `CombatManager.ShouldSkipCombatEffect` の間は listener が空になり、生存個体は true になる（本体の値のまま）。
- 読めなければ `hittable: null`、敵の行の `unavailable_reasons.hittable` に理由、warning `battle.enemies.<entity_id>.hittable`。
  false と区別する。旧 MOD では欠落し、未観測として扱う。
- Markdown は HP の行に `| Hittable: yes|no`（読めなければ `null (理由)`）。追加だけなので版は上げていない（schema 4 のときの追加）。
- 契約試験は [`tests/EnemyHittableContract`](../tests/EnemyHittableContract/README.md)。

#### パワーを付けられるか（`can_receive_powers`、schema 1.11.0）

`battle.enemies[]` の**すべての行**（生存・戦闘に残る死亡個体、単独・協力プレイで共通）に `can_receive_powers` を出す。
値は本体の `Creature.CanReceivePowers` の bool をそのまま。`hittable`・HP・`alive`・パワー名から作らない（`cat12079801/sts2#1175`）。

- getter（v0.114.0 `sts2-ae309f85` の `Creature.CanReceivePowers`）: `CombatState == null` なら false、
  そうでなければ `Hook.ShouldAllowHitting(CombatState, creature)`。`hittable`（`Creature.IsHittable`）との違いは、先頭の `IsDead` の検査が無く、
  代わりに `CombatState` の有無を見ること。本体の注釈も「死んだ個体は当てられないが、パワーは付けられる」と書く。
  override は `hittable` と同じ（`ReattachPower`・`IllusionPower`・`AdaptablePower` は所有者が復活中なら false、
  `DieForYouPower`・`WuppysLoyaltyPower` は対象が生存しているか）。
- 効果で読む箇所: `PowerCmd.Apply<T>` は `CombatManager.IsEnding` の次にこれを見て、false なら付与しない（null を返す）。
  `PowerCmd.Apply(power, …)` も入口と `power.BeforeApplied` の後の 2 回見る。どのパワーのどの付与元でも同じ。
  例: クイーンの `BurnBrightForMeMove` は `GetTeammatesOf` の各個体（自分を除く）に `PowerCmd.Apply<StrengthPower>` を呼ぶので、
  付くのはこの値が true の個体だけ（拒否された個体があっても、後の自分へのブロックは行う）。
- `CombatState` を持つ生存中の行では `hittable` と同じ値になる（どちらも同じ `Hook.ShouldAllowHitting` を読む）。ただし MOD はこれを前提に値を作らず、両方とも本体の getter を読む。
  違いが出るのは戦闘に残る死亡個体で、`hittable` は常に false、`can_receive_powers` は listener の答え
  （復活中のムカデの体節は false、`DieForYouPower`・`WuppysLoyaltyPower` が戦闘にいれば false、それ以外は true）。
  `hittable` から作れないのはこのためで、listener の答えを engine が写すと「推測」になるので getter の値を出す。
- 読み取りは状態を書き換えない（`Hook.IterateCombatHookListeners` は新しい列を作って返すだけ、各 override は参照の比較と
  private の bool・`IsAlive` を読むだけ。乱数を引かず、hook の効果を走らせない）。費用は `hittable` と同じ（listener の列を 1 回作る）。
  `CombatManager.ShouldSkipCombatEffect` の間は listener が空になり true になる（本体の値のまま）。
- 読めなければ `can_receive_powers: null`、敵の行の `unavailable_reasons.can_receive_powers` に理由、
  warning `battle.enemies.<entity_id>.can_receive_powers`。false と区別する。旧 MOD（schema 1.11.0 より前）では欠落し、未観測として扱う。
- ローカルの `player` に出る条件は[本人の受取可否の契約](#本人にパワーを付けられるかplayercan_receive_powersschema-240)を参照。
- 全ての戦闘の全ての敵の行に付ける。クイーンの戦闘に限らないのは、条件が `PowerCmd.Apply` のすべての付与に掛かり
  （プレイヤーの札・ポーションの対象、敵どうしの付与）、読み取りの費用が `hittable` と同じで、戦闘ごとに有無が変わる契約にすると
  engine が「無いのは対象外か、旧 MOD か」を見分ける必要が出るため。
- Markdown は HP の行の `Hittable` の後に `| Receives powers: yes|no`（読めなければ `null (理由)`）。
- 契約試験は [`tests/EnemyCanReceivePowersContract`](../tests/EnemyCanReceivePowersContract/README.md)。

#### 本人にパワーを付けられるか（`player.can_receive_powers`、schema 2.4.0）

進行中の戦闘で、ローカルの `player` が非溶融のあったか手袋（`TOASTY_MITTENS`）を持つ場合に `player.can_receive_powers` が出る。
通常戦闘 GET と戦闘中の選択画面で共通で、ギャンブルチップとあったか手袋の両方の `hand_select` を含む。
`ToastyMittens.AfterPlayerTurnStart` が筋力を付与するときに `PowerCmd.Apply<StrengthPower>` が確認する、
本人の `Creature.CanReceivePowers` を読む。値は `CombatState` が無ければ false、あれば `Hook.ShouldAllowHitting` の答え。

- getter を読めなければ `can_receive_powers: null` と `player.unavailable_reasons.can_receive_powers`、`player.can_receive_powers` の warning が出る。
- 戦闘外、非溶融の手袋を持たない本人、別プレイヤーの一覧行ではキーを省略する。旧 MOD の欠落も未観測として扱う。
- Markdown は戦闘の本人の HP 行に `| Receives powers: yes`、`no`、または `null (理由)` を出す。
- 契約試験は [`tests/CombatUpgradePreviewContract`](../tests/CombatUpgradePreviewContract/README.md)。

#### HP の無限表示（`hp_display_is_infinite`、schema 1.7.0）

`battle.enemies[]` の**すべての行**（生存・戦闘に残る死亡個体、単独・協力プレイで共通）に `hp_display_is_infinite` を出す。
値は本体の拡張 `HpDisplayExtensions.IsInfinite(Creature.HpDisplay)` の bool をそのまま。HP・最大 HP・パワー名・行動 ID から作らない
（`cat12079801/sts2#1088`）。

- 出典（v0.114.0 `sts2-ae309f85`）: `Creature.HpDisplay` は列挙 `HpDisplay`（`Normal` / `InfiniteWithNumbers` / `InfiniteWithoutNumbers`）の
  public な自動プロパティ。`HpDisplayExtensions.IsInfinite` は `InfiniteWithNumbers` と `InfiniteWithoutNumbers` で true、`Normal` で false。
  2 つの無限の違い（数字を見せるか）は `HpDisplayExtensions.ShowsNumbers` で、読むのは `NHealthBar`（HP バーの見た目）だけなので出さない。
- 書き込み（本体の全件）:
  - `HardenedShellPower.AfterDamageReceived`: その手番に受けた防がれなかったダメージの累計が `Amount` に達したら `InfiniteWithNumbers`。
    `HardenedShellPower.BeforeSideTurnStart`（どちらの陣営の手番の開始でも）で `Normal` に戻す。付けるのは `SkulkingColony.AfterAddedToRoom`（自分自身に。量の引数は 20）
  - `WaterfallGiant.TriggerAboutToBlowState`: 最大 HP と HP を 999999999 にしたうえで `InfiniteWithoutNumbers`。呼ぶのは `SteamEruptionPower.AfterDeath`
    （所有者の死亡で、除去が防がれていないとき）で、死亡の継続にあたる。以後 `Normal` に戻す箇所は無い
- 効果で読む箇所: `HellraiserPower.AfterCardDrawnEarly` が `CombatState.HittableEnemies.All(c => c.HpDisplay.IsInfinite())` のとき、
  private の `infiniteAutoPlaysThisTurn`（ヘル・レイザーの行の `status[].infinite_auto_plays_this_turn`）を数え、それが 9 に達した後に引いたストライクは自動プレイしない（その手番の 10 本目以降）。
  条件が成り立たないドローと、所有者の陣営の手番の終わり（`AfterSideTurnEnd`）で数を 0 に戻す。
  判定は当てられる敵（`hittable: true` の行）だけに掛かるので、engine は `hittable` と組にして読む。
  `hittable: true` の行が 1 つも無いときも条件は成り立つ（`Enumerable.All` は空の集合で true）ので、その手番のドローも数えて上限に掛かる。
  `Creature` の注釈も「表示用だが、HellraiserPower などいくつかの効果がダメージを受けうるかの判定に使う」と書いている。
- 読み取りは状態を書き換えない（自動プロパティの getter と、列挙の値だけを見る静的メソッド。乱数を引かない）。
- 読めなければ `hp_display_is_infinite: null`、敵の行の `unavailable_reasons.hp_display_is_infinite` に理由、
  warning `battle.enemies.<entity_id>.hp_display_is_infinite`。false と区別する。旧 MOD（schema 1.7.0 より前）では欠落し、未観測として扱う。
- プレイヤー（`player`・味方の行）には出さない。本体で `HpDisplay` を書くのは上の 2 か所だけで、どちらも敵自身に掛かる
  （`HardenedShellPower` の所有者は付けた `SkulkingColony` 自身、`WaterfallGiant` は自分の `Creature`）。プレイヤーにこの値を変える
  通常の経路は無く（開発コンソールの `ApplyPowerConsoleCmd` で任意のパワーを付けた場合を除く）、効果で読む `HellraiserPower` も
  `CombatState.HittableEnemies`（敵の側）しか見ない。
- Markdown は HP の数字の直後に ` ∞`（例 `HP: 999999999/999999999 ∞ | Block: 0`）。false なら何も付けない。読めなければ ` ∞: null (理由)`。
- 契約試験は [`tests/EnemyHpDisplayContract`](../tests/EnemyHpDisplayContract/README.md)。

#### 敵の行動状態（追加、schema 4。入力の追加は schema 6）

`battle.enemies[].move_state` は全モンスターに出す。生存敵・戦闘に残る死亡敵、
単独・協力プレイで共通。四値は schema 4 のときの追加、残りの項目は schema 6（[敵の行動の入力](#敵の行動の入力schema-6)）。旧 MOD の欠落は unknown。
意図の type・label・round や MOD 独自の履歴から値を補完しない。

```json
{
  "readable": true,
  "id": "WEB_CANNON_MOVE",
  "follow_up_id": "CURL_AND_GROW_MOVE",
  "last_logged_id": "WEB_CANNON_MOVE",
  "can_transition_away": true
}
```

| 項目 | 読取元・意味 |
| --- | --- |
| `readable` | 四値すべてが取得できたときだけ true。失敗が一つでもあれば false |
| `id` | `MonsterModel.NextMove.Id`。スタン中は `STUNNED` などゲームの実値 |
| `follow_up_id` | `NextMove.FollowUpState?.Id ?? NextMove.FollowUpStateId`。スタン時も実際の復帰先。通常時には次の分岐状態の ID の場合もある |
| `last_logged_id` | `MonsterModel.MoveStateMachine.StateLog` の実際の末尾の `Id`。MOD の観測履歴でも「最後に実行した行動」の再構築でもない |
| `can_transition_away` | `NextMove.CanTransitionAway` の bool。false も必ず出す |

**時機（`id` がいつ次の行動か）:** プレイヤーが入力できる落ち着いた局面では、`id` は次の敵手番で実行する行動。次の行動を抽選する `RollMove` は、プレイヤー側の追加ターンでない手番の始め（`CombatManager.StartTurn` → `Creature.PrepareForNextTurn`）と、プレイヤーの手番中に敵が追加されたとき（`CombatManager.AfterCreatureAdded`）にだけ呼ばれる。同じ手番の中でも `MonsterModel.SetMoveImmediate` が置き換えることがある（スタン・`Queen` の激昂・`ReattachPower`・`IllusionPower` など）。敵が行動してから次のプレイヤー手番が始まるまでは、実行済みの行動の ID が残る。追加ターンでは抽選しない（敵はまだ行動していないので `id` は次の行動のまま）。

**次の行動を持たない行動:** `GasBomb` の `EXPLODE_MOVE`（`GasBomb.GenerateMoveStateMachine`。爆発のあと自分を倒す）のように、ゲームが `FollowUpState` も `FollowUpStateId` も設定しない行動では、`follow_up_id` は null で `readable` は false、warnings に `follow_up_id` の理由が出る（四値の意味は変えていない）。読取の失敗とは schema 6 の `has_follow_up`（終端なら false の実値、読取失敗なら null と理由）で区別する。

参照・ログ末尾がない場合や読取例外では、該当項目だけ `null` とし、
`move_state.unavailable_reasons.<key>` に `ExceptionType: message`、トップレベルの
`warnings` に `battle.enemies.<entity_id>.move_state.<key>` を付ける。成功した項目は保持する。
復帰先の両参照が null の場合も取得不能で、通常行動に置き換えない。
空文字列の follow-up はゲームが初期状態に戻る指定として扱う実値なので、そのまま出す。
`unavailable_reasons` は失敗がなければ省略する。

```json
{
  "readable": false,
  "id": "STUNNED",
  "follow_up_id": "POUNCE_MOVE",
  "last_logged_id": null,
  "can_transition_away": false,
  "unavailable_reasons": {
    "last_logged_id": "InvalidOperationException: MoveStateMachine.StateLog が空です"
  }
}
```

Markdown は敵の HP 行の次に `Move: STUNNED | follow-up: POUNCE_MOVE` のように短く表示する。
取得不能は `unknown` と `unreadable (項目: 理由)` を添える。
これは次行動の事前抽選ではない。公開 getter のみを読み、`RollMove`・`GetNextState`・
`PerformMove`・遷移メソッドを呼ばず、乱数・行動ロック・ゲームのログを変更しない。

根拠（v0.114.0、逆コンパイル `sts2-ae309f85`）:

- `MonsterModel.NextMove/MoveStateMachine` は現在の参照を返す getter。
- `MoveState.Id/FollowUpState/FollowUpStateId` と `CanTransitionAway` は ID・参照・
  `MustPerformOnceBeforeTransitioning` と実行済みフラグを読む。`GetNextState` は上記と同じ
  follow-up 式を使うが、MOD は呼ばない。`MonsterMoveStateMachine.FindNextMoveState` は
  分岐を解決してログを追加するので、これも呼ばない。
- `Creature.StunInternal` は `STUNNED`、復帰先、実行までの遷移ロックを設定する。
  明示復帰先がなければ実際の `StateLog.Last().Id` を使う。
  `MonsterModel.SetMoveImmediate` → `MonsterMoveStateMachine.ForceCurrentState/SetCurrentState`
  はログへ追加しないため、スタンの ID・復帰先・ログ末尾は同一とは限らない。
- `LouseProgenitor.GenerateMoveStateMachine` は `WEB_CANNON_MOVE` → `CURL_AND_GROW_MOVE`
  → `POUNCE_MOVE` → WEB の参照を設定する。`Curled` は今回の公開対象に含めない。

#### 敵の行動の入力（schema 6）

敵の行動表（ソースの `GenerateMoveStateMachine` と各 Move から生成したもの。`cat12079801/sts2#1018`）を、
ゲームの現在の状態から確定的に評価するための入力。既存の項目の意味は変えていない（追加）が、
読み手がこの契約一式を必須として扱えるように `schema_version` を 6 に上げた。
すべてゲームスレッドで読むだけで、`GetNextState`・`RollMove`・`GenerateMoveStateMachine`・乱数を使う getter・
行動の delegate を呼ばず、状態を変えない。各項目は個別に成否を持ち、失敗した項目だけ `null` と
`unavailable_reasons.<key>`・warnings（`battle.enemies.<entity_id>.move_state.<key>` など）にする。
死亡中・復活待ちの敵の行にも同じ契約で出す。

**`move_state` の追加項目**（`readable` は従来どおり四値だけで決まり、追加項目の成否は `inputs_readable` にまとめる）:

```json
{
  "readable": true, "id": "STUNNED", "follow_up_id": "ROLL_OUT_MOVE",
  "last_logged_id": "SLEEP_MOVE", "can_transition_away": false,
  "has_follow_up": true,
  "must_perform_once": true,
  "current_state_id": "STUNNED",
  "current_state_registered": false,
  "initial_state_id": "SLEEP_MOVE",
  "performed_first_move": true,
  "spawned_this_turn": false,
  "state_log": [{"id": "SLEEP_MOVE", "is_move": true}, {"id": "SLEEP_MOVE", "is_move": true}],
  "is_stun": true,
  "stun_handler": "SlumberingBeetle.WakeUpMove",
  "inputs_readable": true
}
```

| 項目 | 読取元・意味 |
| --- | --- |
| `has_follow_up` | `NextMove.FollowUpState?.Id ?? NextMove.FollowUpStateId`（`MoveState.GetNextState` と同じ式）が null でないか。false は「次の行動が無い」終端の実値（`GasBomb.EXPLODE_MOVE`）。空文字列の follow-up（初期地点へ戻る）は true |
| `must_perform_once` | `NextMove.MustPerformOnceBeforeTransitioning`。true の間、`CanTransitionAway` は実行済みフラグを返す（スタン・`CeremonialBeast.STUN_MOVE` など） |
| `current_state_id` | private `MonsterMoveStateMachine._currentState.Id`。状態機械の現在地点で、分岐状態（`ConditionalBranchState` / `RandomBranchState`）のこともある。実行予定の `id`（`NextMove`）とは別に保持する |
| `current_state_registered` | 現在地点が `MonsterMoveStateMachine.States` に登録された状態そのものか（`States.TryGetValue(current_state_id)` で得た参照と `_currentState` が同じ参照）。false は `SetMoveImmediate` → `ForceCurrentState` で入った動的な状態（`STUNNED`、`IllusionPower` の `REVIVE_MOVE` など）か、登録外の分岐状態。同じ ID 文字列だけで登録済みの状態と同一視しないための値 |
| `initial_state_id` | private `MonsterMoveStateMachine._initialState.Id`。`FindNextMoveState` は空文字列の follow-up をここへの遷移として扱う。`Chomper._screamFirst`・`CorpseSlug._starterMoveIdx` などの初期地点の選択はこの値で読める |
| `performed_first_move` | private `MonsterMoveStateMachine._performedFirstMove`。`OnMovePerformed` で true。false の間、現在地点が `MoveState` なら `FindNextMoveState` は遷移しない（最初の行動の保持） |
| `spawned_this_turn` | `MonsterModel.SpawnedThisTurn`。`SetUpForCombat` で true、`OnSideSwitch` で false。`Creature.TakeTurn` は true の敵の行動を飛ばす |
| `state_log` | `MonsterMoveStateMachine.StateLog` の全要素を順序・重複のまま `{id, is_move}`（`MonsterState.Id` / `IsMove`）で。`RandomBranchState` の `UseOnlyOnce` は全ログ、`CannotRepeat` / `CanRepeatXTimes` は末尾の連続、cooldown は `is_move` の要素だけを末尾から数える。空配列 `[]` はログが本当に空（分岐状態から始まり未抽選）という実値で、`last_logged_id` の読取失敗（空）と区別する。要素が一つでも読めなければ全体を `null`（途中までの配列は返さない）。末尾が `last_logged_id` と一致しなければ `null` と理由 |
| `is_stun` | `NextMove` の private `MoveState._onPerform` が `CreatureCmd.Stun` のローカル関数 Wrapper（`CreatureCmd` の入れ子型にある `<Stun>g__Wrapper`）か。`Creature.StunInternal` が `STUNNED` に入れる delegate。false は「スタンではない」実値。v0.114.0 で `MonsterModel.stunnedMoveId`（`STUNNED`）を使うのは `StunInternal` だけなので、`id` が `STUNNED` なのに Wrapper と判定できない（Wrapper の名前・形が変わった版）とき、また Wrapper なのに `id` が `STUNNED` でないときは、false にせず `null` と理由（未観測） |
| `stun_handler` | `is_stun` のとき、Wrapper が捕捉した `stunMove`（宣言型と delegate 型を検査して読む。呼ばない）を許可リストの名前に対応付ける。`CreatureCmd.Stun.no_op`（引数なしの `CreatureCmd.Stun` の `_ => Task.CompletedTask`。宣言型が `CreatureCmd` の入れ子で IL が `call Task.get_CompletedTask; ret` だけであることを確かめる）、`BowlbugRock.DizzyMove`、`SlumberingBeetle.WakeUpMove`、`Tunneler.StillDizzyMove`、`CeremonialBeast.StunnedMove`、`LagavulinMatriarch.WakeUpMove`、`RavenousPower.StunnedMove`、`FlutterPower.StunnedMove`。Wrapper の `creature` がこの個体でない・敵のメソッドの Target がこの個体でない・パワーの処理の所有者（`PowerModel.Owner`）がこの個体でない・許可リストに無い delegate は `null` と理由（未観測）。`is_stun=false` なら理由なしの `null`。同じ復帰先（例: `ROLL_OUT_MOVE`）でも通常のスタンと起床はこの値で区別し、復帰 ID の一致では起床扱いにしない |
| `inputs_readable` | 上の項目がすべて読めたときだけ true |

`stun_handler` の許可リストは、v0.114.0 で `CreatureCmd.Stun(creature, stunMove, nextMoveId)` に処理を渡す呼び出しの全件
（`BowlbugRock.Stun`、`SlumberPower.AfterDamageReceived`、`BurrowedPower.AfterBlockBroken`、`PlowPower.AfterDamageReceived`、
`AsleepPower.AfterDamageReceived`、`RavenousPower.AfterDeath`、`FlutterPower.AfterDamageReceived`）。引数なしの呼び出し
（`Whistle`、`PlowPower` の他の敵、`ImbalancedPower`、`ShriekPower`）は `CreatureCmd.Stun.no_op`。

Markdown の行動の行は、スタン中は `| stun: ` の後に処理の名前、ログは `| log(5): … ` の後に末尾 4 件の ID と件数、
終端の行動は `(none: terminal move)` を足し、追加項目だけの失敗は `| inputs unreadable (項目: 理由)` と表示する。

**敵の行の `slot_name`:** `Creature.SlotName`（auto-property）の文字列。`null` はスロット無しの実値で、読取失敗は `null` と
行の `unavailable_reasons.slot_name`・warning `battle.enemies.<entity_id>.slot_name`。Markdown の HP 行に `| Slot: front`。
`Exoskeleton`・`Myte`・`PhantasmalGardener`・`Wriggler` の初期地点の条件分岐がこの値を読む。

**`battle.enemy_move_context`:**

```json
{
  "game_assembly_sha256": "370a9fc5e3067839…",
  "game_mode": "Standard",
  "is_dread": false,
  "ascension_levels": ["SwarmingElites", "WearyTraveler", "…", "Scarcity"],
  "combat_player_count": 1,
  "has_encounter": true,
  "encounter_id": "NIBBITS_WEAK",
  "encounter_slots": [{"name": "front", "occupant_ids": ["NIBBIT_0"]}, {"name": "back", "occupant_ids": []}],
  "readable": true
}
```

| 項目 | 読取元・意味 |
| --- | --- |
| `game_assembly_sha256` | ロードした本体 DLL 全体の SHA-256（`player.generation_pool.game_assembly_sha256` と同じ値）。行動表の版との照合用 |
| `game_mode` | `CombatState.RunState.GameMode`（`Standard` / `Daily` / `Dread` / `Blitz`）。出典が戦闘の `RunState` なので、`RunManager.IsInProgress` に依らず読む（下の 3 項目と違い、ラン外でも null にしない） |
| `is_dread` | `RunManager.IsDread()`（`AscensionHelper.IsDread` の参照先） |
| `ascension_levels` | `AscensionLevel` の各値（`None` を除く）のうち `RunManager.HasAscension(level)` が true のものを列挙順で。`AscensionHelper.GetValueIfAscension` の参照先そのもの（Blitz の段階の対応 `GetLevelForBlitz` も含まれる）。`run.ascension` の数値から作らない |
| `combat_player_count` | `CombatState.Players.Count`。`KnowledgeDemon.PonderMove`・`WaterfallGiant.SiphonMove` などが掛ける人数 |
| `has_encounter` | `CombatState.Encounter` があるか |
| `encounter_id` | `Encounter.Id.Entry`。遭遇が無ければ理由なしの `null` |
| `encounter_slots` | `Encounter.Slots` の並び（`GetNextSlot` は先頭の空き、`Ovicopter.LayEggsMove`・`TwoTailedRat.CallForBackup` は末尾の空き）と、各スロットの `CombatState.Enemies` 全体（戦闘に残る死亡個体を含み、`battle.enemies` の絞り込みではない）の占有個体の `entity_id`。遭遇が無ければ `[]`。一人でも `SlotName` が読めなければ全体を `null` |
| `readable` | 上の項目がすべて読めたときだけ true |

`RunManager.IsInProgress` が false のとき、ゲームの getter は Ascension・Dread を「無し」として返すので、`is_dread`・
`ascension_levels`・`encounter_slots`（`TheKinBoss.Slots` は `IsDread` を読む）は読まずに `null` と理由にする。
Markdown は `## Enemies` の下に `Enemy move context: mode Standard | dread no | ascension … | encounter … | slots front=NIBBIT_0, back=empty` の 1 行。

**公開しないもの:** まだ表示されていない抽選の結果（乱数器・seed・抽選済みの次の分岐先）は出さない。ランダム分岐は
`state_log` と公開値から分布として扱う。各敵の private の現在値は [敵の戦闘内部状態](#敵の戦闘内部状態追加schema-4) の許可リストに出す。
儀式（`RITUAL_POWER`）の付与ターンの印は status 行の `was_just_applied_by_enemy`（[`power-internal-state.md`](power-internal-state.md)）。

契約試験は [`tests/EnemyMoveStateContract`](../tests/EnemyMoveStateContract/README.md)（`move_state`・スタンの処理）と
[`tests/EnemyCombatStateContract`](../tests/EnemyCombatStateContract/README.md)（`combat_state`・`slot_name`・`enemy_move_context`）。

#### 敵の攻撃の意図（追加、schema 4）

`battle.enemies[].intents[].attack` は、意図が `AttackIntent`（`SingleAttackIntent`・`MultiAttackIntent`・
`DeathBlowIntent`。`type` は `Attack` か `DeathBlow`）のときだけ出す。攻撃以外の意図・旧 MOD では省略（欠落は unknown）。
読むのは `MonsterModel.NextMove.Intents` の現在の意図そのもので、生存敵・戦闘に残る死亡敵、単独・協力プレイで共通。
追加契約なので版は上げていない（schema 4 のときの追加）。`label`・`description`・履歴・パワーから値を補完しない。

```json
{ "readable": true, "base_damage": "20", "hits": 1, "resolved_damage": 36 }
```

| 項目 | 読取元・意味 |
| --- | --- |
| `readable` | 三値すべてが取得できたときだけ true。失敗が一つでもあれば false |
| `base_damage` | `AttackIntent.DamageCalc.Invoke()` の decimal を `ToString(CultureInfo.InvariantCulture)` した 10 進文字列。`Hook.ModifyDamage`（筋力・脆弱・脱力など）を通す前の 1 ヒットの素値。丸めず、scale もそのまま。`DamageCalc` が null・例外なら null |
| `hits` | `AttackIntent.Repeats` の int。`SingleAttackIntent`（`DeathBlowIntent` を含む）は 1、`MultiAttackIntent` は `_repeatCalc?.Invoke() ?? _repeat`（`TestSubject` の `MULTI_CLAW_MOVE` のように現在値で変わる）。0 も実値。負・例外なら null |
| `resolved_damage` | `AttackIntent.GetSingleDamage(PlayerCreatures, creature)` の int。`label` と hover の数値と同じ経路で、ローカルのプレイヤー（`LocalContext.GetMe(creature.CombatState)`）が対象のときの 1 ヒットの解決値。協力プレイでも他のプレイヤーへの値ではない。ローカルのプレイヤーが居ないとき、ゲームは補正前の値を返すので、MOD は同じ判定を先に行って null にする |

`resolved_damage` の計算（v0.114.0）: `GetSingleDamage` は `DamageCalc()` を
`Hook.ModifyDamage(..., target: 自分, dealer: 敵, ValueProp.Move, ModifyDamageHookType.All)` に通し、
`Math.Max(0, (int)num)` で int にする（小数は 0 方向へ切り捨て）。`Hook.ModifyDamageInternal` の順序は
加算（`StrengthPower.ModifyDamageAdditive` など）→ 倍率（`VulnerablePower` / `WeakPower.ModifyDamageMultiplicative` など）
→ 後段の倍率 → 上限。たとえば素 20・敵の筋力 4・自分が脆弱なら (20+4)×1.5=36、筋力 6 なら 39。
敵が脱力なら (20+4)×0.75=18、筋力 6 なら 19.5→19。素 21・筋力 4・脱力でも 18 になるので、`label` から素値は一意に戻らない。

読取は副作用を持たない。`DamageCalc` はモンスターが行動の定義で渡した delegate で、v0.114.0 では
定数を返す closure（`SingleAttackIntent(int)` / `MultiAttackIntent(int, …)`）か、フィールド・パワー量・アセンションを読む getter
（`WaterfallGiant.CurrentPressureGunDamage` / `SteamEruptionDamage`、`TheForgotten.DreadDamage`、`GasBomb.ExplodeDamage`）だけ。
`GetSingleDamage` はゲームの意図の表示（`GetIntentLabel`・`GetHoverTip`・`GetTexture`）が毎回呼ぶのと同じ読取で、
`Hook.ModifyDamage` は各モデルの `ModifyDamage*` を集計するだけ。乱数・行動の抽選・状態の書き込みは行わない。

読めない値は該当項目だけ `null` とし、`attack.unavailable_reasons.<key>` に `ExceptionType: message`、
トップレベルの `warnings` に `battle.enemies.<entity_id>.intents.<意図の位置>.attack.<key>` を出す。取得できた項目は保持する。
`unavailable_reasons` は失敗がなければ省略する。

```json
{
  "readable": false,
  "base_damage": "20",
  "hits": 1,
  "resolved_damage": null,
  "unavailable_reasons": {
    "resolved_damage": "InvalidOperationException: ローカルのプレイヤーがいません（LocalContext.GetMe が null）"
  }
}
```

Markdown は意図の行の `label` の後に `[attack: base 20 | hits 1 | resolved 36]` を足す。
取得不能の項目は `null (理由)` と表示する。

根拠（v0.114.0、逆コンパイル `sts2-ae309f85`）: `AttackIntent.DamageCalc` / `Repeats` / `GetSingleDamage`、
`SingleAttackIntent` / `MultiAttackIntent` / `DeathBlowIntent` のコンストラクタと `Repeats`・`GetIntentLabel`、
`Hook.ModifyDamage` / `ModifyDamageInternal`、`StrengthPower.ModifyDamageAdditive`、
`VulnerablePower` / `WeakPower.ModifyDamageMultiplicative`、`LocalContext.GetMe(ICombatState?)`。

#### 敵の戦闘内部状態（追加、schema 4）

`battle.enemies[].combat_state` は許可リストの敵にだけ出す。滝の巨人（`WaterfallGiant`、schema 4 のときの追加）と、
schema 6 で足した行動の入力の敵（下の表）と、schema 1.1.0 で足した台詞の印の敵（傭兵グレムリン・キンの司祭）。他の敵・旧 MOD では省略する（欠落は unknown）。生存敵・戦闘に残る死亡中の敵、単独・協力プレイで共通。
宣言型 `WaterfallGiant` の private フィールドと、副作用の無い getter を宣言型・型を検査して読むだけで、
move の実行・初期化・乱数・履歴の集計はしない。HP・行動 ID・パワー・Ascension の値から作らない。
すべて非負の int（`is_about_to_blow` だけ bool）で、false・0 も実値。

```json
{
  "is_about_to_blow": false, "steam_eruption_damage": 0,
  "current_pressure_gun_damage": 20, "steam_boost_amount": 3, "pressurize_amount": 15,
  "stomp_damage": 15, "ram_damage": 10, "pressure_up_damage": 13, "siphon_heal": 10
}
```

| 項目 | 読取元・意味 |
| --- | --- |
| `is_about_to_blow` | private bool `WaterfallGiant._isAboutToBlow`。`SteamEruptionPower.AfterDeath`（所有者の死亡、`wasRemovalPrevented` でないとき）が呼ぶ `TriggerAboutToBlowState` で true。最大 HP・HP を 999999999 にして `ABOUT_TO_BLOW_MOVE` へ強制遷移する。false に戻す処理は無い。false も実値 |
| `steam_eruption_damage` | private int `WaterfallGiant._steamEruptionDamage`。`AboutToBlowMove` がそのときの `SteamEruptionPower` の量を写してパワーを外し、`EXPLODE_MOVE` の `DeathBlowIntent` と `ExplodeMove` の攻撃（攻撃後に自身を倒す）に使う。写す前は 0 の実値 |
| `current_pressure_gun_damage` | private int `WaterfallGiant._currentPressureGunDamage`（`CurrentPressureGunDamage` の実体）。`AfterAddedToRoom` が `BasePressureGunDamage`（DeadlyEnemies で 23、無しで 20）を入れ、`PressureGunMove` が攻撃の後に `PressureGunIncrease`（5）を足す。次の `PRESSURE_GUN_MOVE` の攻撃の素値。戦闘の準備中（`AfterAddedToRoom` の前。`is_resolving` の間）は 0 の実値 |
| `steam_boost_amount` | private getter `WaterfallGiant.SteamBoostAmount`（`AscensionHelper.IsDread()` で 4、それ以外 3）。STOMP・RAM・SIPHON・PRESSURE_GUN・PRESSURE_UP の各行動の最後に `SteamEruptionPower` へ足す量 |
| `pressurize_amount` | private getter `WaterfallGiant.PressurizeAmount`（DeadlyEnemies で 20、無しで 15）。`PressurizeMove` が付ける `SteamEruptionPower` の量 |
| `stomp_damage` | private getter `WaterfallGiant.StompDamage`（16 / 15）。`StompMove` の攻撃の素値 |
| `ram_damage` | private getter `WaterfallGiant.RamDamage`（11 / 10）。`RamMove` の攻撃の素値 |
| `pressure_up_damage` | private getter `WaterfallGiant.PressureUpDamage`（14 / 13）。`PressureUpMove` の攻撃の素値 |
| `siphon_heal` | public getter `WaterfallGiant.SiphonHeal`（ToughEnemies で 15、無しで 10）。`SiphonMove` はこれに `CombatState.Players.Count` を掛けて回復する。ここは掛ける前の 1 人分 |

getter は `AscensionHelper.GetValueIfAscension` / `IsDread` を経て `RunManager.HasAscension`（`AscensionManager.HasLevel`、
`List.Contains`）・`RunManager.IsDread`（`RunState.GameMode`）を読むだけで、状態を変えない。
`RunManager.IsInProgress` が false のとき getter は Ascension・Dread を「無し」として返すので、そのときは getter を呼ばず、
getter の 6 項目を `null`（理由付き）にする。括弧内の値は v0.114.0 のソースの分岐で、MOD はこれを使わず getter の現在値を出す。

読取失敗は該当項目だけ `null` とし、`combat_state.unavailable_reasons.<key>` に理由、
トップレベルの `warnings` に `battle.enemies.<entity_id>.combat_state.<key>` を出す。0 / false で補わない。
負の値は該当項目を `null`・理由にする（0 に丸めない）。
Markdown は行動の行の次に `Combat state: is about to blow: no | steam eruption damage: 0 | current pressure gun damage: 20 | …` と表示し、
失敗は `null (理由)` と表示する。

**行動の入力の敵（schema 6、`cat12079801/sts2#1018`）:** 行動の分岐・効果量に効く現在値のうち、ほかの state（HP・status・
`move_state`・`enemy_move_context`）に出ないもの。宣言型・型を検査した private フィールド（Axebot だけ public getter）をそのまま読む。
false・0・負の値も実値（`turns_until_summonable` は行動のたびに減り、負になりうる）。

| 敵 | 項目 | 読取元・使われ方 |
| --- | --- | --- |
| `Aeonglass` | `additional_strength`・`wither_upgrade_count` | `_additionalStrength`（INCREASING_INTENSITY の筋力 = `IncreasingIntensityBaseStrength` + この値。実行のたびに +1）・`_witherUpgradeCount`（実行のたびに +1。`AfterCardGeneratedForCombat` が生成した Wither をこの回数だけ `FakeUpgrade`） |
| `Axebot` | `stock_amount` | getter `StockAmount`（`_stockOverrideAmount ?? 2`）。BOOT_UP の筋力は `BootUpStrGain × (2 − StockAmount)` |
| `BowlbugRock` | `is_off_balance` | `_isOffBalance`。POST_HEADBUTT の条件分岐と、HEADBUTT の攻撃の後のスタン（`DizzyMove` が false に戻す） |
| `Fabricator` | `last_spawned_id`・`last_spawned_readable` | `_lastSpawned`（`MonsterModel?`）の `Id.Entry`。`SpawnBot` は候補から直前と同じモデルを除いて抽選する。読取に成功した null は「まだ召喚なし」（`last_spawned_readable=true`・`last_spawned_id=null`、Markdown は `none`）、読取失敗は `last_spawned_readable=false`・null・理由。同種の別個体や召喚履歴から補わない |
| `FrogKnight` | `has_beetle_charged` | `_hasBeetleCharged`。条件分岐 `HasBeetleCharged \|\| CurrentHp >= MaxHp / 2` |
| `KnowledgeDemon` | `curse_of_knowledge_counter` | `_curseOfKnowledgeCounter`。条件分岐（3 未満なら CURSE_OF_KNOWLEDGE）と、`ChooseCurse` の呪いの組・`DisintegrationDamageValues` の添字 |
| `LivingFog` | `bloat_amount` | `_bloatAmount`。BLOAT が GasBomb を足す回数（空きスロットがある限り） |
| `Nibbit` | `is_alone`・`is_front` | `_isAlone`・`_isFront`。初期編成で入る値で、INIT_MOVE の条件分岐が読む。生存数から遡って決めない |
| `Queen` | `has_amalgam_died` | `_hasAmalgamDied`。条件分岐（`AfterDeath` で TorchHeadAmalgam が死ぬと true） |
| `TestSubject` | `respawns`・`extra_multi_claw_count` | `_respawns`（条件分岐 `Respawns < 2` と RESPAWN の段階）・`_extraMultiClawCount`（MULTI_CLAW の回数 = `BaseMultiClawCount` + この値。実行のたびに +1） |
| `Toadpole` | `is_front` | `_isFront`。初期編成で入る値で、INIT_MOVE の条件分岐が読む |
| `TwoTailedRat` | `turns_until_summonable`・`call_for_backup_count` | `_turnsUntilSummonable`・`_callForBackupCount`。`CanSummon`（前者が正、後者が 3 以上なら召喚不可）が分岐の重みを決める |

表示・効果音・アニメーションだけに使うフィールド（`LouseProgenitor._curled`、`CubexConstruct._isBurrowed` など）と、
初期地点の選択だけに使うフィールド（`move_state.initial_state_id` で読める）は載せない。

#### 敵の台詞の印（schema 1.1.0）

`cat12079801/sts2#1065`。行動の本体の条件分岐が読む台詞の印。分岐の先は台詞（`TalkCmd`。傭兵グレムリンの Blitz 以外の側は演出の待ちも）だけで、
攻撃・盗み・付与の量と行動の遷移は変わらないが、ソースから生成した行動表の条件を未観測のまま残さないために出す。
宣言型・型を検査した private bool フィールドを読むだけで、`AssertMutable` の setter を持つ property は呼ばない。
false も実値（まだ話していない）。行動ログ・`move_state.state_log` から作らない。読取失敗は上と同じく該当項目を `null`・理由・warnings にし、false で補わない。

| 敵 | 項目 | 読取元・使われ方 |
| --- | --- | --- |
| `GremlinMerc` | `has_spoken` | private bool `_hasSpoken`（`HasSpoken` の実体）。`GimmeMove` の最初と最後の条件分岐（`!HasSpoken && GameMode != Blitz` で攻撃の前、`== Blitz` で `Steal` の後）が true にして台詞を出す。初期値 false、戦闘中に false へ戻す処理は無い。`GameMode` は `battle.enemy_move_context.game_mode`、`Steal` の入力は泥棒（`THIEVERY_POWER`）の status 行（`amount`・`stolen_gold`・`target_player_id`）と player の所持金 |
| `KinPriest` | `speech_used` | private bool `_speechUsed`（`SpeechUsed` の実体）。`RitualMove` の条件分岐 `!SpeechUsed` が true にして台詞を出す。筋力の付与は分岐の外。初期値 false、戻す処理は無い |

Markdown は `Combat state: has spoken: no` の形（読取失敗は `null (理由)`）。

#### 戦闘中のポーション報酬の投影条件（schema 3.1.0）

ソロ・マルチの進行中の `monster` / `elite` / `boss` と、同じ戦闘の `battle` が付く
`hand_select` / `card_select` / `bundle_select` / `relic_select` 等に `battle.potion_reward_context` を返す。
`CombatManager.IsInProgress` が真で、現在室と管理中の戦闘が同じ戦闘実体を参照することを確認する。
戦闘の準備中・終了後の境界、報酬、メニュー、戦闘外の選択では省略する。`state_type: "map"` では地図の契約を使う。
地図だけに覆われた選択 overlay は選択画面のままなので、進行中の戦闘なら `battle` と投影条件を持つ。
マルチでは地図に覆われた戦闘本体・手札選択や、ラン内メニューが覆っている戦闘・選択でも従来の `state_type` と `battle` を返す。
この場合は `battle.potion_reward_context` と戦闘用の `player.potion_reward_base_odds` を省略する。
本人の [`player.potion_reward_base_odds`](#ポーション報酬基礎率schema-2180) は標準投影の適用可否と独立して読む。

| キー | JSON 型 | 意味とゲーム側の出典（v0.115.0、`sts2-370a9fc5`） |
|---|---|---|
| `standard_projection` | bool または null | [地図の標準投影](#ポーション報酬の投影条件schema-2230)と同じ条件。マルチ、非標準、カスタム、初回 Ironclad のチュートリアル候補、本人がフック非アクティブの場合は false。本人・セッションを確定できない場合は null。 |
| `room_type` | string または null | `CombatRoom.RoomType` の `Monster` / `Elite` / `Boss`。読み取れない値や想定外の部屋種別は null。 |
| `encounter_gives_rewards` | bool または null | 現在室の `CombatRoom.Encounter.ShouldGiveRewards`。例として `BattlewornDummyEventV1Encounter` の部屋種別は `Monster`、報酬は false。 |
| `is_final_act` | bool または null | `0 <= CurrentActIndex < Acts.Count` のときに `CurrentActIndex == Acts.Count - 1` を判定する。範囲外は理由 `invalid_act_index`。 |
| `standard_roll_on_win` | bool または null | 標準ソロで、勝利時に `RewardsSet.RollForPotionAndAddTo` に入るか。下記の順に判定する。 |
| `forced` | bool または null | 標準投影対象のとき、本人と現在室に対する `Hook.ShouldForcePotionReward` の実値。最終幕 Boss や報酬なしで `standard_roll_on_win: false` の場合でも true になりうる。 |
| `current_position` | `{col: int, row: int}` または null | `RunState.CurrentMapCoord` の 0 始まり座標。座標がなければ null。 |
| `run_instance_id` | string（常に文字列） | 単人 map と戦闘で共通の不透明なラン実体 ID。同一 MOD プロセスの同一 `RunState` で一定。ロードで実体が替わったときや MOD 再起動後は再観測する。 |
| `unavailable_reasons` | object（欠測時） | null になったフィールドのキー別の理由。取得できたフィールドは保持する。 |

1. `standard_projection: false` なら `standard_roll_on_win` と `forced` は null、理由は `standard_projection_disabled`。標準投影が欠測なら両方 null、理由は `standard_projection_unavailable`。
2. 標準投影対象で、遭遇が報酬を出さないか、最終幕の Boss と確定した場合は `standard_roll_on_win: false`。
3. 標準投影対象で、報酬を出す Monster / Elite または途中幕 Boss なら `standard_roll_on_win: true`。
4. 判定に必要な情報が欠ける場合は null。理由は `room_type_unavailable`、`encounter_rewards_unavailable`、Boss の `act_unavailable` のいずれか。Monster / Elite の判定には幕を使わない。基礎率やフックの欠測にかかわらず、確定した経路の有無を返す。

`forced` は実際にフックが偽を返した場合に false。部屋を確定できない場合は `room_type_unavailable`、フックが失敗した場合は `force_hook_unreadable` とともに null を返す。
標準経路内の強制提示では、基礎率が据え置かれる。通常抽選で提示した場合は `c -= 0.1f`、非提示なら `c += 0.1f`。
Elite の比較値は `c + 0.125f`。提示の有無は勝利直後の未操作 `rewards.items` で確認する。基礎率が更新されるのは報酬生成時で、戦闘中の飲用・カード使用・state 再読では変わらない。観測時にゲームの報酬生成や乱数の抽選は走らない。

照合には `(run_instance_id, player.player_id, run.act, col, row)` を使う。例えば第 1 幕で地図の `next_options` の
`{col: 2, row: 3}` を選んだ場合、地図と戦闘のラン実体 ID、本人 ID、幕 `1` を照合し、戦闘の `current_position` が
`{col: 2, row: 3}` であることを確認する。勝利後に同階の地図に戻れば `map.current_position` も同じ座標になる。
`map.potion_reward_context.input_id` は移動で変わる描画用の ID。戦闘内の操作列は `battle.attempt_identity` で照合する。

### `hand_select` — In-Combat Card Selection

Appears when a card effect prompts "Select a card to exhaust/discard/upgrade". **Not** an overlay — happens within the combat hand.

```jsonc
{
  "state_type": "hand_select",
  "hand_select": {
    "mode": "simple_select",     // "simple_select" or "upgrade_select"
    "prompt": "Select a card to Exhaust.",
    "peeking": false,            // schema 10: PeekButton.IsPeeking (null if unreadable)
    "cards": [
      {
        "index": 0,              // schema 10: position in NPlayerHand.ActiveHolders (see below)
        "uid": "STRIKE_R#0",     // schema 10: same uid as the card's player.hand row
        "enabled": true,         // schema 10: false while peeking (the game ignores presses)
        "id": "STRIKE_R",
        "name": "Strike",
        "type": "Attack",
        "cost": "1",
        "star_cost": null,       // Regent star cost as string, null if N/A
        "description": "Deal 6 damage.",
        "is_upgraded": false,
        "keywords": [ /* Keyword Objects */ ],
        "combat_instance": { "source": "pile", "pile": "Hand", "uid": "STRIKE_R#0", "unavailable_reasons": {} } // schema 7
      }
    ],
    "selected_cards": [          // schema 10: always present; [] = none selected, null = unreadable
      { "index": 0, "id": "DEFEND_R", "name": "Defend", "uid": "DEFEND_R#4" }
    ],
    "min_select": 1,             // schema 10: NPlayerHand._prefs.MinSelect (null if unreadable)
    "max_select": 1,             // schema 10: NPlayerHand._prefs.MaxSelect (null if unreadable)
    "can_confirm": false
  },
  "battle": { ... },  // Full battle state included for context
  "run": { ... },
  "player": { ... }
}
```

#### 手札選択の候補と uid（schema 10）

`cards[]` は `NPlayerHand.ActiveHolders`（見えている holder。選択の絞り込みに通らない札は隠れるので含まれない）の順で、
`index` はその **holder の位置**（`combat_select_card` が押す位置と同じ）。`CardModel` の無い holder は行を出さず
（`warnings` に `hand_select.cards[<index>]`）、後ろの行の index を詰めない。`uid` は `NPlayerHand.ActiveHolders[i].CardModel` を
`player.hand[]` と同じ registry（`GetStableCardUid`）に渡した値で、戦闘の state が読めないときは null。
`enabled` は押下が効くか。`NPlayerHand.OnHolderPressed` が押下を無視する条件のどれかに当たれば false: 覗き見中
（`PeekButton.IsPeeking`。このあいだは絞り込みも外れて全札が見える）、オーバーレイが積まれている（`NOverlayStack.Instance.ScreenCount > 0`）、
戦闘が進行中でない（`CombatManager.Instance.IsInProgress` が false）。どれかの値が読めないときも false。
holder の `CardNode` が無い条件は、その holder に行が無いことで表す（`NCardHolder.CardModel` は `CardNode?.Model`）。
`combat_select_card` は同じ条件のとき、`expected_uid` の有無によらず押さずに理由付きの error を返す。`player.hand[]` とは配列の位置・名前で対応付けず、`uid` で対応付ける。

`selected_cards` は `NPlayerHand._selectedCards`（確定でゲームが返すモデルの列。強化モードの preview の札も含む）を選んだ順に
`{index, id, name, uid}` で返す。読めた空は `[]`、読めないときは `null` と `selected_cards_unavailable_reason`・`warnings`。
選択済みの並びは照合に使わず、uid の集合で比べる。`min_select` / `max_select` は `NPlayerHand._prefs`（`CardSelectorPrefs`）で、
ゲームは選択数がこの範囲にあるときだけ確定ボタンを有効にする（`RefreshSelectModeConfirmButton`）。読めないときは null と
`select_range_unavailable_reason`。`can_confirm` は `%SelectModeConfirmButton` が有効かつ表示中で、`combat_confirm_selection` も同じ判定で押す。

出典（v0.114.0、`sts2-ae309f85`）: `NPlayerHand.ActiveHolders` / `_selectedCards` / `_prefs` / `PeekButton` /
`OnHolderPressed`（覗き見中・オーバーレイあり・戦闘外・CardNode なしは押下を無視）/ `UpdateSelectModeCardVisibility`（覗き見中以外は絞り込みで holder を隠す）/
`SelectCardInSimpleMode` / `SelectCardInUpgradeMode` / `RefreshSelectModeConfirmButton`。

### `rewards` — Rewards Screen

Appears after combat ends or when triggered by events (e.g. TheFutureOfPotions, Draft).

```jsonc
{
  "state_type": "rewards",
  "rewards": {
    "items": [
      {
        "index": 0,
        "type": "gold",              // gold, potion, relic, card, special_card, card_removal
        "description": "Obtain 25 gold.",
        "gold_amount": 25            // Only for gold rewards
      },
      {
        "index": 1,
        "type": "potion",
        "description": "Obtain a potion.",
        "potion_id": "SWIFT_POTION", // Only for potion rewards
        "potion_name": "Swift Potion"
      },
      {
        "index": 2,
        "type": "card",
        "description": "Add a card to your deck."
        // Card rewards open the card_reward screen when claimed
      }
    ],
    "can_proceed": true
  },
  "run": { ... },
  "player": { ... }
}
```

#### 満杯のポーション報酬と枠の準備

`rewards.potion_exchange` は、ポーション報酬行があり本人のベルトが満杯の報酬一覧に出る。

```json
{
  "input_id": "…",
  "reason": null,
  "capacity": 2,
  "slots": [
    {"slot": 0, "id": "BLOOD_POTION", "can_discard_now": true, "reason": null},
    {"slot": 1, "id": "FIRE_POTION", "can_discard_now": true, "reason": null}
  ],
  "offers": [
    {"reward_id": "reward:…", "potion_id": "SWIFT_POTION", "would_procure": true, "reason": null}
  ]
}
```

- `slots` は物理スロット順。`can_discard_now` は本人の状態、ポーションの予約とホルダーの状態から判定する。飲用可否と対象は `player.potions[]` を参照する。
- `offers` は表示中のポーション報酬行。`would_procure` は空き枠の検査と独立した `Hook.ShouldProcurePotion` の結果で、SOZU 等で取得が禁止されると `false`。枠の確認は別途必要。
- 報酬の登録を確認できない行は `reward_id: null`、`would_procure: null`、`reason: "unobserved:reward_entry"` を返す。
- 読めない判定は `null` と `reason` を返す。開いている一覧、本人、全スロット、対象候補や取得条件を検証できないときは `input_id: null`。列全体を読めない場合は列も `null`。
- `input_id` は標準ソロ・戦闘外の前面報酬一覧で入力が安定している間有効。同じラン、部屋、本人、一覧、球セッション、選択履歴、進行可否、容量、所持品と提示品の個体、判断材料を照合する。同じ品目 ID の別個体への差し替えでも失効する。

`prepare_reward_potion` を送った後は独立 GET の `rewards.potion_preparation` を見る。該当する操作の
`operation_id`、`mode`、`expected_input_id`（受付元）、`reward_id`、`screen_revision`、`potion_id`、
`slot`、`expected_potion_id`（所持品）、`target`、`reward_session_id` を返す。
`stage` は `pending` / `completed` / `failed`。完了時は一覧が同じで、指定した枠の元の個体が除去され、
他の枠が同じ個体であることを確認する。

| `stage` | `result` | `potion_preparation.input_id` |
|---|---|---|
| `pending` | `null` | `null` |
| `completed` | `opened`（指定枠が空いた） | 同じ報酬を取得するための新しい ID |
| `completed` | `refilled`（指定枠に別の個体が入った） | `null` |
| `failed` | `null` | `null` |

`opened` の準備結果は、`potion_exchange` が消えた後も次の報酬取得か画面交替まで読める。一覧や枠が変わると取得の照合は失効する。
`refilled` では満杯の一覧が安定した時点で、新しい枠と提示品に対応する `potion_exchange.input_id` を返す。
最新の一覧で判断し直し、その ID で次の準備や照合付きの `proceed` を送れる。次の準備を受け付けると結果を上書きする。

`pending` の間は次の準備と照合付きの `proceed` を拒否する。`failed` は診断用の `reason` を返し、
同じ一覧では `potion_exchange.input_id` も `null` のままになる。その一覧から進む場合は
`expected_input_id` を省いた `proceed` を使う。別の報酬を取得して一覧を更新することもできる。
準備処理は報酬の選択履歴を書き換えない。

画面なしのゲーム本体も同じ欄を返し、同じ操作を同じ照合で受け付ける。ホルダー・ボタン・画面の重なりが無いので、
スロットは本人のベルトの実体だけから判定し、ホルダー由来の理由（`holder_unusable`・`holder_disabled`）は出ない。
読めないスロットの理由は `unobserved:slot` になる。一覧が前面かどうかはホストの入力待ちで決まり、前面でなければ `reason: "covered"` を返す。
準備が `pending` の間は `is_resolving: true` で、`resolving_reasons` は実機と同じ `reward_potion_preparation_pending`。

出典（v0.115.0、`sts2-370a9fc5`）は `NPotionHolder.OnRelease / OpenPotionPopup`、
`NPotionPopup._Ready / RefreshButtons / OnDiscardButtonPressed`、`PotionModel.EnqueueManualUse`、
`PotionReward.OnSelect`、`PotionCmd.TryToProcure`、`GameAction.Execute` と両ポーション操作の `ExecuteAction`。
再充填の出典は `PotionModel.OnUseWrapper / RemoveBeforeUse`、`EntropicBrew.OnUse`、`Player.AddPotionInternal`。

#### ボス報酬の退出分岐（`boss_exit`、schema 2.22.0）

標準ソロで、ボス戦の部屋（`CombatRoom` かつ `RoomType.Boss`）に表示されている報酬画面から `rewards.boss_exit` を返す。
ボス以外の部屋と対象外のモードでは省略する。標準ソロで部屋を特定できないときは `unknown` を返す。
`rewards.can_proceed` は引き続きボタンの受付状態を表す。退出分岐は `can_proceed` が false の間も観測できる。

```json
{"boss_exit":{"route":"second_boss_map","next_boss":{"col":3,"row":17}}}
```

| `route` | 観測した退出分岐 |
|---|---|
| `second_boss_map` | 終端報酬で、第2ボスがあり、現在地点が第1ボスの点。 `next_boss` に第2ボスの整数 `col` と `row` を返す。退出先は同じ幕・通算階の地図。第2ボスの選択は地図で行う。 |
| `next_act_map` | 終端報酬で、現在地点がその幕の最終ボスの点で、幕が残る。退出先は次の幕の開始地図。開始地点を選ぶまでは `run.floor` が同じ値を保つ。 |
| `architect` | 終端報酬で、現在地点が最終幕の最終ボスの点。退出先は同じ幕・通算階の `THE_ARCHITECT` イベント。その選択肢が勝利画面へ進める。 |
| `other` | 非終端の報酬、または終端だが現在地点が該当するボスの点と一致しない。 |
| `unknown` | 必須の値を読めない、整合しない、または終端報酬のデバッグ上書きがある。診断用の文字列 `reason` を返す（例 `screen_run_mismatch`、`boss_points_unavailable`、`debug_override`）。 |

`boss_exit` は `route`、二連第1ボスの `next_boss`、不明時の `reason` を上表のとおり持つ。
`NRewardsScreen.ShowScreen` が保持する `_runState` を取得中のランと参照で照合し、同じ画面の `_isTerminal` を読む。
`NRewardsScreen.OnProceedButtonPressed` と同じ順で、第2ボスが存在する場合の第1ボス分岐を優先し、
`RunState.CurrentMapPoint` と `ActMap.BossMapPoint` または `SecondBossMapPoint` の参照を照合する。
幕の範囲は画面のランの `CurrentActIndex` と `Acts.Count` で確かめる。

二連の地図は `RunManager.ProceedFromTerminalRewardsScreenAsync`、`RunManager.Proceed` と
`StandardActMap.GenerateMap` が扱う。幕移動は `ActChangeSynchronizer.SetLocalPlayerReady`、`OnPlayerReady`、
`MoveToNextAct` から `RunManager.EnterNextAct` に進む。 `RunManager.EnterAct` と `SetActInternal` が次幕の地図に入り、
`RunManager.EnterMapPointInternal` で次の地点の履歴を追加する。 `run.floor` は `RunState.TotalFloor` を読む。
最終幕では `RunManager.EnterNextAct` が `RunManager.EnterRoom` でアーキテクトに入る。

### 報酬 ID と選択状態（加算契約、schema 3）

`rewards.items` の既存キーと有効ボタンだけを列挙する挙動は維持する。
各 item に `reward_id` / `selection_state` / `claimable` / `skipped` /
`reward_consumed` / `last_selection` / `last_option_id` を追加する。
`rewards.screen_revision` は現在の一覧と選択状態を表す opaque な文字列。
`rewards.selection_history` は同じセッションで観測した報酬の ID と上記状態を保持し、
取得後に `items` から消えた報酬も `claimed` として確認できる。履歴に報酬の中身は含めない。
`claimable` は現在の有効ボタンの有無であり、ポーション枠など取得条件の保証ではない。

`reward_id` はプロセスごとのランダム epoch と単調番号から生成する。
シード・抽選・メモリアドレスとは無関係で、同じ画面の同じ Reward オブジェクトに対して固定。
他の報酬取得で index が詰まっても残存 ID は変わらない。
報酬画面の終了、マップの開封、別の報酬画面、ランの変更で登録を破棄し、再起動でも別 epoch となる。
一時的なカード三択・デッキ選択・一時停止の表示だけでは親セッションを破棄しない。
[クリスタル球由来の報酬](#crystal_sphere--crystal-sphere-minigame)と[部屋へ戻る報酬](#部屋へ戻る報酬return_room--closed_rewardsschema-3150)は
一時的に地図を開いても、同じオーバーレイがスタックにある間は親セッションを保つ。

| selection_state | 意味 |
|---|---|
| `unopened` | 画面生成から追跡できた未開封の報酬 |
| `opened` | 開封・選択中。操作送信だけで取得済みにはしない |
| `skipped` | Skip の選択結果と親の RewardSkipped 通知を観測。親は未消費で再開封可能 |
| `claimed` | 親の RewardClaimed 通知を観測。カード取得と alternative による完了は last_selection で区別 |
| `unknown` | 観測欠落、中断、選択失敗等。未閲覧／完了へ決め打ちしない |

`skipped` は selection_state が `skipped` のとき true。
`reward_consumed` は `claimed` で true、`skipped` で false、それ以外は null（または欠落）。
`last_selection` は `card` / `skip` / `alternative` / `direct` / `interrupted` / `unknown` 等。
`last_option_id` に `Skip` / `SACRIFICE` / `REROLL` 等の表示中の option ID が入る。
REROLL は同じ親のまま `opened` に戻り、SACRIFICE は親の完了通知が来るまでは完了にしない。
手動の再開封は許可し、再開封すると `opened` になる。GET は Skip 状態を消去せず、報酬を選択／完了しない。

`card_reward.parent_reward_id` は対応する親 ID（親を特定できない直接表示では null／欠落）。
`card_reward.selection_state` も追加する。対応が不明なら `unknown`。
未開封カードの中身、次の報酬、生成候補・抽選結果の先読みは追加しない。
Markdown にも ID・revision・選択状態・親 ID を表示する。新項目のない入力も表示できる。

### 部屋へ戻る報酬（`return_room` / `closed_rewards`、schema 3.15.0）

イベントか休憩所が開いた報酬一覧は、報酬が無くなるか `proceed` を押すと閉じ、地図を開かずに元の部屋へ戻る。
標準ソロでは、一覧が開いている間の `rewards.return_room` に戻り先を、閉じた後の `event.closed_rewards` か
`rest_site.closed_rewards` にその一覧の結果を出す。

```jsonc
// rewards と card_reward
"return_room": {
  "kind": "event",                          // event | rest_site
  "room_id": "4c1f0a…",
  "event_id": "WELLSPRING",                 // 休憩所では null
  "session_id": "reward-session:…"
}
// event と rest_site
"closed_rewards": {
  "room_id": "4c1f0a…",
  "session_id": "reward-session:…",
  "selection_history": [
    { "reward_id": "…", "selection_state": "claimed", "reward_consumed": true,
      "last_selection": "direct", "last_option_id": null }
  ]
}
```

| フィールド | 内容 |
|---|---|
| `room_id` | 現在の訪問の部屋に結び付いた不透明な文字列。同じ訪問の `return_room` と `closed_rewards` で一致し、別の訪問やゲームの再起動で変わる。[`room_input.room_id`](#部屋入力room_inputschema-380) とは別の ID で、値は一致しない。 |
| `session_id` | 報酬一覧 1 回ごとの不透明な文字列。クリスタル球の一覧の目印である `reward_session_id` は付かない。 |
| `selection_history` | 取得した（`claimed`）か見送った（`skipped`）報酬を、上の 5 欄で返す。各欄の意味は [`rewards.selection_history`](#報酬-id-と選択状態加算契約schema-3) と同じで、一覧を閉じた最後の報酬を含む。手を付けずに残した報酬は載らず、該当が無ければ空配列になる。 |

条件を満たさないときはキーごと省略する。

- `return_room` は、一覧が非終端で、開いた時点の部屋がイベントか休憩所のときに出す。戦闘後の終端の一覧、クリスタル球、
  偽商人、店、宝箱、標準ソロ以外のラン、部屋の移動中には出さない。レリックの取得などで別の報酬一覧の上に開いた一覧も、
  閉じると下の一覧へ戻るので対象外。
- `card_reward.return_room` は、カード三択の直下にある一覧の `return_room` と同じ値。親の一覧を特定できなければ省略する。
- `closed_rewards` は、この訪問で最後に開いた一覧が `return_room` を持ち、部屋に居るまま閉じたときに出す。次の一覧が開くと消え、
  その一覧が閉じると新しい結果になる。部屋を出るときに閉じた一覧は残さず、別のランからは読めない。
  上に別の一覧が開いた一覧は、報酬の登録が入れ替わるため、閉じても結果を残さないことがある。

`return_room` は戻り先の観測で、取得や退出の完了を表すものではない。閉じた後の独立した GET で部屋の `closed_rewards` を読み、
`room_id` と `session_id` の一致を確かめる。Markdown には出さない。

出典（ゲーム v0.115.0、`sts2-370a9fc5`）: `RewardsSet.Offer`（戦闘の部屋だけが終端）、`RewardsCmd.OfferCustom`、
`HealRestSiteOption.ExecuteRestSiteHeal`、`NRewardsScreen.UpdateScreenState / OnProceedButtonPressed / BeforeRoomExit`、
`NOverlayStack.Push / Remove`、`RewardsSetSynchronizer.BeforeLeavingRoom`。

### `card_reward` — Card Reward Selection

Pick one card to add to your deck. Appears after claiming a card reward, or directly during events (e.g. Draft modifier at Neow).

```jsonc
{
  "state_type": "card_reward",
  "card_reward": {
    "cards": [
      {
        "index": 0,
        "id": "UPPERCUT",
        "name": "Uppercut",
        "type": "Attack",
        "cost": "2",
        "star_cost": null,
        "description": "Deal 13 damage. Apply 1 Weak. Apply 1 Vulnerable.",
        "rarity": "Uncommon",
        "is_upgraded": false,
        "keywords": [ /* Keyword Objects */ ]
        // 戦闘中に開いた報酬だけ "combat_instance"（schema 7。選択候補の個体）
      }
    ],
    "can_skip": true
  },
  "run": { ... },
  "player": { ... }
}
```

イベントか休憩所の報酬一覧から開いた三択は、その一覧と同じ [`return_room`](#部屋へ戻る報酬return_room--closed_rewardsschema-3150) を持つ。

### `map` — Map Navigation

```jsonc
{
  "state_type": "map",
  "map": {
    "current_position": {
      "col": 3, "row": 2, "type": "Monster"
    },
    "visited": [
      { "col": 3, "row": 0, "type": "Start" },
      { "col": 3, "row": 1, "type": "Monster" },
      { "col": 3, "row": 2, "type": "Monster" }
    ],
    "travel_enabled": true,      // NMapScreen.IsTravelEnabled. false: choose_map_node is refused
    "next_options": [
      {
        "index": 0,
        "col": 2, "row": 3,
        "type": "RestSite",
        "leads_to": [            // 1-level lookahead (children)
          { "col": 1, "row": 4, "type": "Elite" },
          { "col": 3, "row": 4, "type": "Shop" }
        ]
      }
    ],
    "nodes": [                   // Full map DAG
      {
        "col": 3, "row": 0,
        "type": "Start",
        "children": [ [2, 1], [3, 1], [4, 1] ]  // [col, row] pairs
      }
    ],
    "boss": {
      "col": 3,
      "row": 15,
      "id": "ENCOUNTER.VANTOM_BOSS",
      "name": "Vantom"
    },
    "bosses": [
      { "col": 3, "row": 15, "id": "ENCOUNTER.VANTOM_BOSS", "name": "Vantom" }
    ],
    // What this act has ALREADY served. There is no "next encounter" field: the game does
    // not show that before the room is entered. Omitted entirely before the first room.
    "encounters_seen": {
      "act": 1,
      "monster": [
        { "floor": 2, "id": "NIBBITS_WEAK", "name": "Nibbits", "monsters": ["Nibbit", "Nibbit"] }
      ],
      "elite": [
        { "floor": 8, "id": "BYRDONIS_ELITE", "name": "Byrdonis", "monsters": ["Byrdonis"] }
      ],
      "event": [
        { "floor": 1, "id": "NEOW", "name": "Neow" }
      ]
      // "elite_cycle": 1   // only once the act's elite pool has wrapped at least once
    }
  },
  "run": { ... },
  "player": {
    "potion_reward_base_odds": 0.4
    // ... other player fields
  }
}
```

#### ポーション報酬基礎率（schema 2.18.0）

地図（`state_type == "map"`）と、schema 3.1.0 からは現在室の進行中の戦闘とその選択画面で、
ソロ・マルチとも本人の `player.potion_reward_base_odds` に
`Player.PlayerOdds.PotionReward.CurrentValue` の現在値を JSON number で返す。単位は 1 = 100% で、0 も有効な値。
`map.travel_enabled`、部屋・マスの種別、経路によらず、読み取りごとに `AbstractOdds.CurrentValue` の有限な
`float` をそのまま出す。負や 1 を超える有限値もそのまま返す。根拠は v0.115.0（`sts2-370a9fc5`）の `PotionRewardOdds.Roll`。
エリート補正は抽選時の比較値にだけかかり、`WhiteBeastStatue.ShouldForcePotionReward` が強制提示を成立させると、
`Roll` は抽選と基礎率の更新を飛ばす。像を所持する場合も欄には現在の基礎率が入る。

宣言された自動実装プロパティの backing field を読み取る。参照の欠落・型の不一致・非有限値では、基礎率を `null` とし、
`player.unavailable_reasons.potion_reward_base_odds` と応答の `warnings` に理由を返す。他の `player` の項目は保持する。
本人を解決できない場合や本人行の組み立てに失敗した場合は、`player` を省略して該当パスと理由を `warnings` に返す。
対象画面以外とマルチの `players[]` では、このキーと対応する欠測理由を省略する。
`PlayerOdds` 集合、カードレア度の補正、乱数、将来の抽選結果は非公開。

#### ポーション報酬の投影条件（schema 2.23.0）

単人の `state_type == "map"` に `map.potion_reward_context` を返す。以下は標準ソロの途中幕で、強制効果がない場合の例。

```json
{
  "standard_projection": true,
  "is_final_act": false,
  "forced_by_room": {"Monster": false, "Elite": false, "Boss": false},
  "input_id": "map-potion/<opaque>",
  "run_instance_id": "potion-run/<opaque>"
}
```

| キー | JSON 型 | 意味とゲーム側の出典（v0.115.0、`sts2-370a9fc5`） |
|---|---|---|
| `standard_projection` | bool または null | `RunState.GameMode` が `Standard`、非カスタム、1 人の単人セッションで、`LocalContext.GetMe` の本人が `Player.IsActiveForHooks` を満たすときが対象。さらに `RewardsSet.TryGenerateTutorialRewards` の候補となる Ironclad（`UnlockState.NumberOfRuns == 0` かつ `EpochUnlockCount() == 0`）はラン全体を対象外にする。既定報酬の置換の出典は `RewardsSet.WithRewardsFromRoom` と `BlitzRunModel.TryReplaceDefaultRoomRewards`。 |
| `is_final_act` | bool または null | `RunState.CurrentActIndex` が有効範囲内にあり、`Acts.Count - 1` と一致するか。`RewardsSet.WithRewardsFromRoom` は最終幕の Boss を通常報酬生成の対象から外す。第 2 ボスにも同じ条件がかかる。 |
| `forced_by_room` | object、各値は bool または null | `Monster`・`Elite`・`Boss` ごとに本人への `Hook.ShouldForcePotionReward` の判定。`RunState.IterateHookListeners` は溶解したレリックを除外し、`WhiteBeastStatue.ShouldForcePotionReward` は所有者の戦闘部屋で真を返す。表示可否は通常報酬の生成条件を先に適用するので、最終幕 Boss はフックの値によらず表示対象外。 |
| `input_id` | string または null | MOD が同じラン実体の本人・幕・訪問列（末尾が現在地）・公開地図の座標と種別と辺・本人の基礎率・上記の判定を結び付ける。同じプロセスの同じラン実体で観測が同じ間は同じ ID を返す。ID の材料は MOD の起動時刻とラン実体ごとの番号を含むので、保存して再開した後・ゲームを再起動した後は ID が変わる。state を読み直して最新の ID を使う。未訪問の部屋の内訳、次の遭遇、シード、乱数の状態を ID に含めない。 |
| `run_instance_id` | string（常に文字列） | schema 3.1.0 から。ラン実体と MOD の起動ごとに一定の不透明な ID。本人、幕、座標、基礎率、シード、乱数は材料に含まない。戦闘との照合に使う。 |

欠測項目は `null` とし、`map.potion_reward_context.unavailable_reasons` にキー別の理由を返す。部屋別判定の理由のキーは
`forced_by_room.Elite` のような形式。投影対象外では `standard_projection: false` を返し、部屋別判定は `null` と
`standard_projection_disabled` を返す。基礎率の欠測理由は従来どおり `player.unavailable_reasons.potion_reward_base_odds` に入る。
観測を識別できれば基礎率や判定の欠測時も ID を返す。[`draw_map_potion_note`](#draw_map_potion_note) はこの ID の一致を求める。

#### 地図のイベント判定入力（schema 3.29.0）

実機と画面なしの標準単人ランで、トップレベルの `state_type == "map"`、`is_resolving == false`、
`map.travel_enabled == true`、行先ありの地図に `map.event_context` を返す。
戦闘・部屋移動中・マルチプレイ・カスタムラン・本人がフック無効のラン・ネオーの `event.map` では省略する。

| `map.event_context` の欄 | 形とゲーム側の出典（v0.115.0、`sts2-370a9fc5`） |
|---|---|
| `region_id` | `RunState.Act.Id.Entry`。 `OVERGROWTH`、`UNDERDOCKS`、`HIVE`、`GLORY` のいずれか。 |
| `visited_event_ids` | `RunState.VisitedEventIds` の `ModelId.Entry` を重複なし・ordinal 昇順で返す。通常抽選で `ActModel.PullNextEvent` が置換後に記録したラン全体の集合。未遭遇は `[]`。現在層で会ったエンシェントは既存の `map.encounters_seen.event` で確認できる。 |
| `epochs` | `EVENT1_EPOCH`、`EVENT2_EPOCH`、`EVENT3_EPOCH` ごとの真偽。ランの `UnlockState.IsEpochRevealed<T>()`。 |
| `non_fool_pool_count` | 本人の `UnlockState.CharacterCardPools` から `FoolCardPool` を除いた件数（`ColorfulPhilosophers.IsAllowed`）。 |
| `has_event_pet` | `Player.HasEventPet()`。所持レリックの `AddsPet` または恒久札 `ByrdonisEgg` の有無。 |
| `tradable_count` | 所持レリックのうち `RelicModel.IsTradable` が真の件数（`RelicTrader.GetValidRelics`、`RanwidTheElder.GetValidRelics`）。 |
| `deck.removable_count`、`deck.transformable_count` | 本人の恒久デッキで `CardModel.IsRemovable`、`IsTransformable` の各件数。 |
| `deck.removable_basic_count`、`deck.strike_count`、`deck.defend_count` | 除去可能な Basic の件数と、そのうち Strike、Defend のタグがある各件数（`WoodCarvings.IsAllowed`、`Amalgamator.IsValid`）。 |
| `deck.can_spiral`、`deck.can_perfect_fit`、`deck.can_souls_power` | 各付与が可能な恒久札の有無（`EnchantmentModel.CanEnchant`、`Spiral.CanEnchant`、`SoulsPower.CanEnchant`）。 |
| `unavailable_reasons` | 欠測した欄のパスから固定の理由コードへの辞書。全欄が読めたときは `{}`。 |

読めない欄は `null` で、例えば `epochs.EVENT2_EPOCH` や `deck.can_spiral` の欠測理由は `read_failed`。
既出 ID の列挙が途中で失敗した場合は `visited_event_ids` 全体が `null` になる。
本人・ランの参照やセッションを確認できない場合は全項目が未確認になる。その理由は、ゲームモードの値が未知なら `game_mode_unreadable`、
セッションの種類を確かめられなければ `session_unavailable`、進行中のランと一致しなければ `run_mismatch`、本人と一致しなければ
`local_player_mismatch`、この確認の途中で例外が出たら `run_scope_unreadable`。
恒久札の写しを作れないときは、`deck` の各欄が `deck_copy_failed` になる。
恒久デッキの照合失敗は `published_deck_unverified`、所持レリックの照合失敗は `owned_relics_unverified`。
Markdown は地域・ラン全体の既出・3 Epoch の解放状態・欠測理由を表示する。
輝く合唱団のレリックの袋、部屋・イベントの並び、次の抽選、乱数、入室前のエンシェントの相手は非公開。

### `event` — Event / Ancient Encounter

```jsonc
{
  "state_type": "event",
  "event": {
    "event_id": "NEOW",
    "event_name": "Neow",
    "is_ancient": true,
    "in_dialogue": false,        // true = click to advance dialogue first
    "body": "Event description text...",
    "map": { ... },             // schema 3.24.0: only for Neow
    "options": [
      {
        "index": 0,
        "title": "Draft",
        "description": "Choose 10 card rewards to replace your starting deck.",
        "is_locked": false,
        "is_proceed": false,
        "was_chosen": false,
        "will_kill_player": null,           // schema 2.24.0: EventOption.WillKillPlayer for the local player (null = no predicate)
        "relic_name": "Relic Name",         // Only if option has a relic
        "relic_description": "Relic desc.",  // Only if option has a relic
        "keywords": [ /* Keyword Objects */ ]
      }
    ]
  },
  "run": { ... },
  "player": { ... }
}
```

`event.body` はローカルプレイヤーの現在のページの本文。ソロ・マルチとも
`EventRoom.LocalMutableEvent.Description` の `LocString` を `GetFormattedText()` で整形し、リッチテキストのタグを除いて返す（schema 2.9.1）。
部屋の移動中（`RunManager.IsChangingRooms`）、または入室の途中でローカル個体の作成元がこの部屋のテンプレートと一致しない間は、警告を出さずに本文を `null` とする。
本文が未設定、または取得・整形で例外が起きた場合も `null`。例外の詳細は状態の `warnings` に載る。
エンシェントの会話進行は `in_dialogue` で示す。`options[].index` は UI のボタンの列挙順で、終了ページの「続ける」も含む。
イベントが開いた報酬一覧の結果は、一覧が閉じた後に [`event.closed_rewards`](#部屋へ戻る報酬return_room--closed_rewardsschema-3150) に出る。

#### ネオーの地図（schema 3.24.0）

ネオーでは、上部バーの地図ボタンで見られる第 1 層の地図を、地図を開く前から `event.map` に返す。
マップ画面の [`map`](#map--map-navigation) と同じ項目を使い、マルチプレイでは `potion_reward_context` を省略する。
マルチのマップ画面が加える `votes`・`all_voted`・`players` は含まない。
通常の画面で、地図を一度も開いていない時点では `next_options: []`、`travel_enabled: false` になる。
一度開くと `next_options` は地図ノードの状態を反映し、画面なしのホストでは既存の地図の読み方に従う。
画面なしのホストの `travel_enabled` は常に `true` なので、移動できるかの判定に使わない。
`event.map` は部屋にいる間の参照用で、移動操作はマップ画面で行う。

#### 水晶玉の初期二択（schema 3.9.0）

`event.standard_solo` は `ActiveScreenContext.IsCurrent` が `NEventRoom` を現在画面として認識し、`CrystalSphere` の初期ページで本人の表示中の有効な二択を現在のイベントと照合できたときに返す。
選択肢のキーは `CRYSTAL_SPHERE.pages.INITIAL.options.UNCOVER_FUTURE` と `CRYSTAL_SPHERE.pages.INITIAL.options.PAYMENT_PLAN`。
ランが `GameMode.Standard`、非カスタム、修飾子0件、参加者が本人1人、接続種別が `NetGameType.Singleplayer` のすべてを満たす場合は `true`、判定できて条件を外れる場合は `false`。マルチの state でも二択を照合できれば `false` を返す。
読取不能時は項目を省略し、`warnings` に `event.standard_solo` から始まる理由を返す。終了ページや別イベントでは項目自体を省略する。
提示価格、占い回数、負債の獲得は各行の `options[].description` を読む。操作は既存の `choose_event_option` と同じ行の `options[].index` を使う。

#### 部屋入力（`room_input`、schema 3.8.0）

標準ソロでは、DARV の `event.room_input` と休憩所の `rest_site.room_input` で操作できる現物を返す。
既存の画面判定が覆いの下にある部屋を返す場合も付く。

| フィールド | 内容 |
|---|---|
| `room_id` | 現在の訪問の UI ノードに結び付いた不透明な文字列。同じ訪問で読み直したり画面の覆いを開閉したりしても同値。ノードの再生成やゲームの再起動で変わる。現物を照合できない場合は `null`。 |
| `foreground` | 現在の部屋が入力を受ける場合は `true`、覆いがある場合は `false`。部屋の遷移中や読取失敗は `null`。 |
| `reason` | 操作できる場合は `null`。覆いは `capstone`、`inspect`、`modal`、`ftue`、`run_submenu`、`console`、`hotkey_block`、`map`、`overlay`、`other_screen`。遷移は `room_changing`、読取不能は `room_unreadable` または `input_context_unreadable`、前景で操作が出揃っていない場合などは `no_input`。 |
| `option_indices` | 同じ応答の `options[].index` のうち、現在押せるボタンに結び付いた値の配列。休憩所の index は同じ行の `id` も参照できる。DARV の終了操作は `is_proceed: true` の行としてここに載る。 |
| `can_advance_dialogue` | DARV の会話を進める hitbox を今押せる場合に `true`。 |
| `can_proceed` | 休憩所自身の ProceedButton を今押せる場合に `true`。 |

覆い、遷移、読取失敗では `option_indices: []` と両操作フラグの `false` を返す。通常の候補欄は引き続き表示する。
標準ソロの該当操作はクリック直前に同じ現物を再確認し、押せない場合はエラーを返す。
`wait` は部屋の実入力があるときに受付可能と判定する。手動で閉じる覆いの `reason` は部屋入力に出る。

出典（ゲーム v0.115.0、`sts2-370a9fc5`）は
`ActiveScreenContext.GetCurrentScreen`、`NEventRoom.SetOptions`、`NEventOptionButton.EnableButton / OnRelease`、
`NAncientEventLayout.SetDialogueLineAndAnimate`、`RestSiteRoom.Options`、`NRestSiteRoom.GetButtonForOption / ShowProceedButton`、
`NRestSiteButton.AnimateIn / OnRelease`。

#### エンシェントの複数行会話（schema 3.4.0）

`event.dialogue_line_index` は表示中の行を示す 0 始まりの JSON 整数。`NEventRoom.Instance.Layout` が、
現在の部屋の本人用 `LocalMutableEvent` に結び付いた可視の `NAncientEventLayout` の場合に、
`_currentDialogueLine` を読む。複数行で行番号が範囲内にあり、途中では `%DialogueHitbox` が可視・有効、
最終行では非表示・無効の場合に項目を返す。単行、初期化前、`ClearDialogue` 後、通常イベントでは項目を省く。
読み取りに失敗した場合や行と hitbox が食い違う場合は項目を省き、`warnings` に理由を出す。

同じ複数行表示の `options[].input_ready` は真偽値。会話を進められる間は、候補が列挙されていても全件 false。
最終行では現在のレイアウトに属するボタンの入力位置が公開 `index` と一致し、ボタンが可視・有効で
`MouseFilter = Stop`、本人用の現在の選択肢と同一で、非ロック・未選択の祝福だけが true になる。
3 行会話の入力は `(in_dialogue, dialogue_line_index)` が `(true, 0) → (true, 1) → (false, 2)` と進む。
進行は `NAncientEventLayout.OnDialogueHitboxClicked/SetDialogueLineAndAnimate` が行う。
会話を進めた後は独立した GET で現在行と祝福の入力可否を確認する。

#### アーキテクトの選択肢の入力可否（`input_ready`、schema 2.22.0）

標準ソロの `event.event_id == "THE_ARCHITECT"` では、`event.options[]` の各行に真偽値の `input_ready` を出す。

```json
{"index":0,"title":"進む","is_locked":false,"was_chosen":false,"is_proceed":false,"input_ready":true}
```

現在の `EventRoom.LocalMutableEvent` がこの部屋の本人用の個体で、表示中のボタンの `Event` がその個体、
`Option` が同じ位置の現在の選択肢であるときに照合が成立する。
さらに `NEventRoom.Layout` の `NEventLayout.OptionButtons` に属し、ボタンの入力位置が公開 `index` と一致し、
画面上で可視かつ `IsEnabled` で、選択肢が未選択かつ非ロックの行だけが true になる。
部屋の移動中、ボタンや選択肢の不一致、読み取れない行は false になる。
`NEventRoom.SetOptions`、`NEventLayout.AddOptions` と `NEventOptionButton.Create/OnRelease` が対応を決める。
`EventModel.CurrentOptions` を遅延初期化せず、設定済みの `_currentOptions` を読む。

`TheArchitect.GenerateInitialOptions` と `CreateOptionForCurrentLine` が提示を進め、
最後の `CreateProceedOption` は `is_proceed: false` の選択肢を作る。勝利画面はその選択肢から
`TheArchitect.WinRun` と `RunManager.WinRun` に進んだ後に表示される。 `input_ready` は本文・翻訳・`is_proceed` と独立した入力判定である。

#### エンシェントのデッキ対象（`deck_targets`、schema 1.17.0）

`event.options[]` のうち、会話のあとに表示されている未選択のボタンに下表のレリックが付いている場合、
`deck_targets` を出す。ボタンとレリックの対応は `NEventRoom.SetOptions`、`AncientEventModel.RelicOption`、
`EventOption.FromRelic` が作る `NEventOptionButton.Option.Relic` から読む。

```json
{
  "known": true,
  "rows": [
    {"deck_index": 0, "card_id": "STRIKE_IRONCLAD", "enchantment_id": null, "can_enchant": true}
  ],
  "unavailable_reasons": {}
}
```

成功時はローカルプレイヤーの `Player.Deck.Cards` 全件を順に返す。`deck_index` と `card_id` は
同じ応答の `player.deck[].index` と `id` と一致し、同じ ID の札も位置で区別する。
既存の `type`・`rarity`・強化段階は対応する `player.deck[]` の行、HP と最大 HP は `player` から読む。
`enchantment_id` は下表の各レリックの全行にあり、`CardModel.Enchantment.Id.Entry` の文字列か、付加がないときの `null`。
デッキが空なら `known: true, rows: []`。取得・照合に失敗した場合は `known: false, rows: []` とし、
`unavailable_reasons` に失敗位置と項目（例 `rows[2].enchantment_id`、デッキ全体なら `player.deck`）の理由を返す。
Markdown は読み取れたデッキの枚数か取得失敗の項目を選択肢の下に表示する。

| レリック ID | 行の追加項目とゲームの取得フック |
|---|---|
| `BEAUTIFUL_BRACELET` | `can_enchant` は `ModelDb.Enchantment<Swift>().CanEnchant(card)`。 `BeautifulBracelet.AfterObtained` が使う抽選母集団の判定。 |
| `ELECTRIC_SHRYMP` | `can_enchant` は `ModelDb.Enchantment<Imbued>().CanEnchant(card)`。 `ElectricShrymp.AfterObtained` が呼ぶ `CardSelectCmd.FromDeckForEnchantment` の判定で、`Imbued.CanEnchantCardType` は Skill を許す。 |
| `NEOWS_TALISMAN` | `tags` は `CardModel.Tags` の enum 名の配列。 `NeowsTalisman.AfterObtained` が Basic の末尾の Strike と Defend を決め、`CardCmd.Upgrade` が強化可否を判定する。 |
| `LEAFY_POULTICE` | `tags` と `is_transformable`（`CardModel.IsTransformable`）。 `LeafyPoultice.AfterObtained` は最大 HP を減らしてから Basic の先頭の Strike と Defend を決める。 `CardCmd.Transform` が変化可否を検査する。 |
| `ASTROLABE` | `is_transformable`。 `Astrolabe.AfterObtained` が呼ぶ `CardSelectCmd.FromDeckForTransformation` は Quest も除く。 |
| `PANDORAS_BOX` | `is_basic_strike_or_defend` と `is_removable` は `CardModel.IsBasicStrikeOrDefend` と `CardModel.IsRemovable`。 `PandorasBox.AfterObtained` は両方が真の全個体を変化させる。 |
| `PAELS_TOOTH`（3.5.0） | `is_removable` は `CardModel.IsRemovable`。 `PaelsTooth.AfterObtained` が呼ぶ `CardSelectCmd.FromDeckForRemoval` は、同じ位置の `player.deck[].is_upgradable` と両方が真の札を対象にする。 |
| `EMPTY_CAGE`（3.19.0） | `is_removable` は `CardModel.IsRemovable`。ダーヴの本人の祝福で、表示中かつ有効な未選択の行に出す。現在の部屋、本人の未完了イベント、ボタンと現在の選択肢の参照を照合する。 `EmptyCage.AfterObtained` が呼ぶ `CardSelectCmd.FromDeckForRemoval` は、削除可否が真の札を対象にする。 |
| `PRESERVED_FOG`（3.21.0） | `is_removable` は `CardModel.IsRemovable`。ヴァクーの本人の祝福で、空っぽの檻と同じ条件の行に出す。 `PreservedFog.AfterObtained` は `CardSelectCmd.FromDeckForRemoval` で削除可否が真の札から3枚を除き、その後に愚行（`FOLLY`）1枚をデッキへ足す。愚行は行の `keywords` に札として出る。 |
| `PRECISE_SCISSORS`（3.25.0） | `is_removable` は `CardModel.IsRemovable`。ネオーの本人の祝福で、空っぽの檻と同じ条件の行に出す。 `PreciseScissors.AfterObtained` は `CardSelectCmd.FromDeckForRemoval` で削除可否が真の札から1枚を選ばせる。 |
| `PRECARIOUS_SHEARS`（3.25.0） | `is_removable` は `CardModel.IsRemovable`。ネオーの本人の祝福で、精密なハサミと同じ条件の行に出す。 `PrecariousShears.AfterObtained` は `CardSelectCmd.FromDeckForRemoval` で削除可否が真の札から2枚を選ばせる。 |

`EnchantmentModel.CanEnchant` は札の種類・プレイ不可・既存付加を検査する。
`CardModel.IsRemovable` は永劫を検査し、恒久デッキにある除去不能札は `CardModel.IsTransformable` も偽になる。
公開範囲は提示時点のデッキと判定まで。取得後の対象選択・抽選・変化先の生成はゲームの効果処理が行う。

祝福を選べる間は、レリックの種類によらず `player.deck[]` に強化後の表示 `upgrade_preview` も付く
（schema 3.22.0。[選択前のデッキ表示](#選択前のデッキ表示schema-2190)）。
オロバスの指先（`TOUCH_OF_OROBAS`）が置き換えるレリックは、行の `keywords[]` の `relic_id` で分かる。1 つ目が置き換わる初期レリック、
2 つ目が置き換え後のレリック（例 `BURNING_BLOOD`・`BLACK_BLOOD`）。提示のとき `TouchOfOrobas.SetupForPlayer` が `StarterRelic`・`UpgradedRelic` の順に決め、
それぞれの setter がそのレリックのホバーを足す。`AfterObtained` は同じ 2 つの値で `RelicCmd.Replace` を呼ぶ。

#### 通常イベントの付与先（`enchantment_targets`、schema 2.16.0）

単独・マルチの通常イベント9件で、現在のローカルイベントの未選択ページと照合できた初期行に
`event.options[].text_key` を出す。値は `EventOption.TextKey` の全体
（例 `SELF_HELP_BOOK.pages.INITIAL.options.READ_THE_BACK`）。ロック行と `NO_OPTIONS` などの非付与行にもキーを出す。
自己啓発本は適格な札種が一つでもあれば3行が並び、適格札のない札種は `*_LOCKED`。全3種が空なら `NO_OPTIONS` の1行になる
（`SelfHelpBook.GenerateInitialOptions/PlayerHasCardsAvailable`）。
対象は表示中のボタン。非表示、選択済みの行、初期以外のページ、続行、Blitz では省略する。
初期以外のページの非ロック行には、schema 2.24.0 から[通常イベントの選択肢キー](#通常イベントの選択肢キーと致死の印schema-2240)の規則で `text_key` だけが付く。
`choose_event_option` は同じ行の `index` を使う。

下表の有効な付与行には `enchantment_targets` を出す。量は1枚あたり、枚数は選択への要求値。出典は
v0.114.0（`sts2-ae309f85`）。`ModelDb.AllEvents/AllSharedEvents` と `ActModel.GenerateRooms` が対象のイベントプール。

| `event_id` | `.pages.INITIAL.options.` に続くキー | ID | 量 | 枚数 | 出典と条件 |
|---|---|---|---:|---:|---|
| `SELF_HELP_BOOK` | `READ_THE_BACK` | `SHARP` | 2 | 1 | `SelfHelpBook.ReadTheBack/SelectAndEnchant`。Attack。 |
| `SELF_HELP_BOOK` | `READ_PASSAGE` | `NIMBLE` | 2 | 1 | `SelfHelpBook.ReadPassage/SelectAndEnchant`。Skill かつ `Nimble.CanEnchant` の `GainsBlock`。 |
| `SELF_HELP_BOOK` | `READ_ENTIRE_BOOK` | `SWIFT` | 2 | 1 | `SelfHelpBook.ReadEntireBook/SelectAndEnchant`。Power。 |
| `STONE_OF_ALL_TIME` | `PUSH` | `VIGOROUS` | 通常8 | 1 | `StoneOfAllTime.CanonicalVars/Push`。量は本人の `DynamicVars["PushVigorousAmount"].IntValue`。選択前に HP が減る。 |
| `SYMBIOTE` | `APPROACH` | `CORRUPTED` | 1 | 1 | `Symbiote.Approach` と `Corrupted.CanEnchantCardType`。Attack。 |
| `SAPPHIRE_SEED` | `PLANT` | `SOWN` | 1 | 1 | `SapphireSeed.GenerateInitialOptions/Plant`。候補0枚でも有効。 |
| `WOOD_CARVINGS` | `SNAKE` | `SLITHER` | 1 | 1 | `WoodCarvings.Snake` と `Slither.CanEnchant`。X コスト札を除く。 |
| `SPIRALING_WHIRLPOOL` | `OBSERVE` | `SPIRAL` | 1 | 1 | `SpiralingWhirlpool.ObserveTheSpiral` と `Spiral.CanEnchant`。Basic の Strike または Defend タグ。追加述語も同じ。 |
| `WATERLOGGED_SCRIPTORIUM` | `TENTACLE_QUILL` | `STEADY` | 1 | 1 | `WaterloggedScriptorium.TentacleQuill`。選択前に通常55Gを支払う。 |
| `WATERLOGGED_SCRIPTORIUM` | `PRICKLY_SPONGE` | `STEADY` | 1 | 通常2 | `WaterloggedScriptorium.PricklySponge`。枚数は本人の `DynamicVars.Cards.IntValue`。選択前に通常120Gを支払う。 |
| `FIELD_OF_MAN_SIZED_HOLES` | `ENTER_YOUR_HOLE` | `PERFECT_FIT` | 1 | 1 | `FieldOfManSizedHoles.EnterYourHole`。 |
| `GRAVE_OF_THE_FORGOTTEN` | `CONFRONT` | `SOULS_POWER` | 1 | 1 | `GraveOfTheForgotten.Confront` は選択前に `CardPileCmd.AddCurseToDeck<Decay>` を呼ぶ。`SoulsPower.CanEnchant` は `KeywordSources.Local` の Exhaust を要求する。 |

```json
{
  "enchantment_id": "SHARP",
  "enchantment_amount": 2,
  "required_count": 1,
  "known": true,
  "rows": [
    {"deck_index": 0, "card_id": "STRIKE_IRONCLAD"},
    {"deck_index": 1, "card_id": "STRIKE_IRONCLAD"}
  ],
  "unavailable_reasons": {}
}
```

- `enchantment_id` は各コールバックに対応する `ModelDb.Enchantment<T>()` の `Id.Entry`。
  `enchantment_amount` と `required_count` は整数。可変値は `EventModel.DeepCloneFields` が複製する本人の `_dynamicVars` から読む。
  `CardSelectorPrefs(prompt, n)` の要求枚数は適格札が少ない場合も同じ。候補数が要求以下なら
  `CardSelectCmd.FromDeckForEnchantment` がその候補を直ちに返し、ローカル手動選択の画面を省く。
- `EventRoom.LocalMutableEvent` の `CanonicalInstance` と `Owner` を現在の部屋と本人に照合する。
  `NEventRoom.SetOptions`・`NEventLayout.AddOptions`・`NEventOptionButton.Create` が結び付けたボタンのイベントと
  選択肢を確認する。現在のリストには `EventModel.CurrentOptions` の初期化済みの `_currentOptions` を読む。
  移動中や本人・ボタンの照合失敗時は `text_key` を出さず、付与行は取得失敗を返す。
- `AddDeckState` と同じ応答で、本人の `Deck.Cards` を `player.deck_count` と `player.deck` の件数、全位置の `index`・`id` と照合する。
  各実札に `CardSelectCmd.FromDeckForEnchantment` と同じ `EnchantmentModel.CanEnchant` と各行の追加条件を適用する。
  共通判定は Status・Curse・Quest、デッキで Unplayable の札、今回のモデルで重ねられない付与済み札を除く。
- `known: true` ではデッキ順に適格な位置を一度ずつ返し、`unavailable_reasons` は空。強化・同名の別個体はそれぞれの位置を持つ。
  たとえば適格札のない `PLANT` は `enchantment_id: "SOWN", enchantment_amount: 1, required_count: 1, known: true, rows: []`。
  読取や照合に失敗すると `known: false, rows: []` とし、`unavailable_reasons` と `warnings` に失敗箇所を載せる
  （例 `owner`、`player.deck_count`、`player.deck[2].can_enchant`）。取得できなかった ID・数値は `null`。
  たとえば石の量が読めなければ `enchantment_id: "VIGOROUS", enchantment_amount: null, required_count: null, known: false, rows: []` で、
  理由のキーは `enchantment_amount`。Markdown は原語キー、ID、量、要求枚数、候補位置または失敗箇所を表示する。
- 観測は初期化済みの状態を読む。選択・支払い・付与はゲームの操作経路で行われる。選択後に表示された情報は
  [開いている付与画面](#開いている付与画面schema-2160)から読む。

非付与行のうち、`DRINK` の回復要求量は最大 HP の 33% の整数部分（`SpiralingWhirlpool.CalculateVars/Drink`）。
`BLOODY_INK` は最大 HP を6増やし、増えた分を回復する（`WaterloggedScriptorium.BloodyInk` と `CreatureCmd.GainMaxHp`）。

#### 通常イベントのデッキ効果対象（schema 2.19.0）

ソロ・マルチの下表の通常イベントでは、本人の現在のページと参照が一致する表示中の選択肢に
`event.options[].text_key` として完全な `EventOption.TextKey` を返す。ロック行や同時提示の非対象行にもキーを返す。
有効な対象行にだけ `deck_effect_targets` が付く。続行、終了、選択済みページ、非表示、移動中、Blitz ではこの契約を適用しない。
操作は引き続き `choose_event_option` に同じ行の `index` を渡す。

```json
{
  "effect": "upgrade",
  "min_select": 1,
  "max_select": 1,
  "required_count": 1,
  "known": true,
  "rows": [
    {"deck_index": 1, "card_id": "STRIKE_IRONCLAD"},
    {"deck_index": 2, "card_id": "STRIKE_IRONCLAD"}
  ],
  "unavailable_reasons": {}
}
```

- `effect` は `upgrade`、`remove`、`transform`。枚数は `CardSelectorPrefs` への指定値。下限と上限が等しいとき
  `required_count` はその値。全対応行は固定枚数の指定なので、3つの値が一致する。候補が要求数未満でも要求値は保つ。
  選択画面が出るかどうかは `CardSelectCmd.FromDeckForUpgrade/FromDeckGeneric/FromDeckForTransformation` の手動確認条件と候補数による。
- 成功時は `rows` に適格な全個体をデッキ順に返す。各 `deck_index` と `card_id` は同じ応答の
  `player.deck[deck_index].index/id` に対応する。同名・同強化の札も位置で区別する。
  既知の空集合は `known: true, rows: [], unavailable_reasons: {}`。
- 部屋・本人・ボタンの照合に失敗すると確定キーを省略する。対象候補の照合・読み取りに失敗すると
  `known: false, rows: []` とし、`unavailable_reasons` と応答の `warnings` に欄と理由を返す。
  読めた枚数は保持し、枚数が読めなければ3つとも `null`。デッキの枚数・位置・ID・所有者・パイルを全件照合し、重複参照は失敗とする。
- `result_card_id` は表の固定変化先だけに付く。ランダム変化の行は変化元だけを返す。
  `Trial` の対象判決はゲームがデッキに呪いを足してから開く。開いた一覧の位置は追加後のデッキを参照する。
- `pending_additions` は `Trial` の無罪の2行だけに付く。選択の前にデッキへ足される札の配列で、どちらも1件。
  `TRIAL.pages.NONDESCRIPT.options.INNOCENT`（schema 3.17.0）は疑念 `[{"card_id": "DOUBT", "deck_index": 23, "eligible": true}]`、
  `TRIAL.pages.MERCHANT.options.INNOCENT`（schema 3.21.0）は羞恥 `[{"card_id": "SHAME", "deck_index": 23, "eligible": false}]`。
  `deck_index` は足された後の位置（今のデッキの枚数）、`eligible` は行の効果の選択の条件を満たし、一覧に加わるか。
  条件は、強化が `IsUpgradable`、変化が `Type != Quest` かつデッキの中で `IsTransformable`。羞恥は `Shame.MaxUpgradeLevel` が 0 なので加わらない。
  この2行の `rows` は足される前のデッキの対象で、足される札を含まない。`rows` と `eligible` の札の合計が要求枚数以下なら、
  `FromDeckForUpgrade/FromDeckForTransformation` は一覧を開かずに全部を返す。足される札の条件かデッキを読めなければ `known: false, rows: []`、`pending_additions: null` と理由。
  札が入るときのフックの適用前の値。変化の行は、追加時のフックの検査を `random_effect_inputs` の `hook_check`・`hook_effects`・`hooks_clear` に出す（[通常イベントのデッキ追加フック](#通常イベントのデッキ追加フックschema-3280)）。
  強化の行は `random_effect_inputs` を持たず、フックの有無を示さない。
- 現在の部屋と `EventRoom.LocalMutableEvent.CanonicalInstance/Owner` を照合し、`NEventOptionButton.Event/Option` と
  `EventModel._currentOptions[index]` の参照を検査する。枚数の可変値は初期化済みの `EventModel._dynamicVars` を読む。
  イベント処理、セレクタ、変化先の生成、抽選はゲームの操作経路に属する。
  付与は `enchantment_targets`、エンシェントは `deck_targets` の各契約に従う。
- `CardSelectCmd.FromDeckForUpgrade` は `CardModel.IsUpgradable`、`FromDeckForRemoval` は `IsRemovable` と追加フィルタ、
  `FromDeckForTransformation` は `Type != Quest && IsTransformable` を使う。恒久デッキでは `CardModel.IsRemovable/IsTransformable`
  が `Eternal` を除く。`CardModel.IsUpgradable` は上限と現在段階を比較するため、強化済みの多段階札も候補になり得る。

出典は v0.114.0（`sts2-ae309f85`）。完全なキーは各イベントの `<event_id>.pages.<ページ>.options.<キー>`。
各クラスの `GenerateInitialOptions` またはページを作るメソッドと下表のコールバックを参照する。

| `event_id` | ページとキー | 効果と要求数 | ゲーム側の根拠 |
|---|---|---|---|
| `DOORS_OF_LIGHT_AND_DARK` | INITIAL / LIGHT、DARK | 強化1、削除1 | `DoorsOfLightAndDark.Light/Dark` |
| `AROMA_OF_CHAOS` | INITIAL / MAINTAIN_CONTROL、LET_GO | 強化1、変化1 | `AromaOfChaos.MaintainControl/LetGo` |
| `SPIRIT_GRAFTER` | INITIAL / REJECTION | 強化1 | `SpiritGrafter.Rejection` は選択・強化後にダメージ |
| `SAPPHIRE_SEED` | INITIAL / EAT | 強化1 | `SapphireSeed.Eat` は選択前に `CreatureCmd.Heal` |
| `WELLSPRING` | INITIAL / BATHE | 削除1 | `Wellspring.Bathe` は削除後に呪いを追加 |
| `LUMINOUS_CHOIR` | INITIAL / REACH_INTO_THE_FLESH | 削除2 | `LuminousChoir.ReachIntoTheFlesh` は削除後に呪いを追加 |
| `FIELD_OF_MAN_SIZED_HOLES` | INITIAL / RESIST | 削除、`Cards.IntValue` | `FieldOfManSizedHoles.Resist` は削除後に Normality を追加 |
| `ZEN_WEAVER` | INITIAL / EMOTIONAL_AWARENESS、ARACHNID_ACUPUNCTURE | 削除1、削除2 | `ZenWeaver.EmotionalAwareness/ArachnidAcupuncture/RemoveCardsAndProceed` は削除後に支払い |
| `AMALGAMATOR` | INITIAL / COMBINE_STRIKES、COMBINE_DEFENDS | 各削除2 | `Amalgamator.CombineStrikes/CombineDefends/IsValid` は Basic かつ Strike／Defend タグかつ削除可 |
| `WHISPERING_HOLLOW` | INITIAL / HUG | 変化1 | `WhisperingHollow.Hug` |
| `MORPHIC_GROVE` | INITIAL / GROUP | 変化2 | `MorphicGrove.Group` は選択前に `PlayerCmd.LoseGold` |
| `SYMBIOTE` | INITIAL / KILL_WITH_FIRE | 変化、`Cards.IntValue` | `Symbiote.KillWithFire` |
| `WOOD_CARVINGS` | INITIAL / BIRD、TORUS | 各変化1 | `WoodCarvings.Bird/Torus` は `FromDeckGeneric` に `IsTransformable && Rarity == Basic` を渡す。変化先は `PECK`、`TORIC_TOUGHNESS` |
| `ENDLESS_CONVEYOR` | ALL / JELLY_LIVER | 変化1 | `EndlessConveyor.GenerateGrabSomethingOffTheBeltOption/GrabSomethingOffTheBelt/JellyLiver` が表示済みの料理を解決する |
| `TRIAL` | MERCHANT / INNOCENT、NONDESCRIPT / INNOCENT | 強化2、変化2 | `Trial.Accept` が判決ページを提示し、`MerchantInnocent/NondescriptInnocent` が Shame／Doubt を追加してから選択を開く。どちらの行も `pending_additions` を持つ |

#### 選択前のデッキ表示（schema 2.19.0）

上の効果を提示するページと、鍛冶ボタンを表示する休憩所の `player.deck[]` には `tags`（`CardModel.Tags` の enum 値順の名前配列）、
`is_removable` と `is_transformable`（`CardModel.IsRemovable/IsTransformable`）が付く。
通常店で除去枠が在庫ありの場合は、同じ本人のデッキに `tags` と `is_removable` が付く。
料理ボタンがある休憩所でも、鍛冶ボタンの有無によらず同じ2欄が付く（schema 3.28.0、[休憩所の料理](#休憩所の料理schema-3280)）。
鍛冶の有効状態は `rest_site.options[].is_enabled`、価格・在庫は `shop.items[]` の除去枠を参照する。
出典は `SmithRestSiteOption.IsEnabled/OnSelect` と `MerchantCardRemovalEntry.IsStocked/DoCardRemoval`。

イベントの有効な強化行または鍛冶ボタンがあると、強化可能な本人の各札に一段階先の `upgrade_preview` を返す。
表示は実個体を隔離して複製し、`CardModel.UpgradeInternal(silent: true)` と
`CardModel.GetDescriptionForPile` を使う。戦闘外の既存の強化プレビューと同じ `name/cost/star_cost/description/keywords` を持つ。
元の強化段階・本文・コスト・キーワードは親の行にある。通常の星コストなしは `star_cost: null`。
上限に達した札ではプレビューを省略する。強化可能で複製や必須表示の取得に失敗した場合は `upgrade_preview: null` と
行の `unavailable_reasons`（例 `upgrade_preview.description`）、応答の `warnings` を返す。本文は整形に成功した表示を要する。
候補集合の `known` は、プレビューの取得結果とは独立する。

エンシェントの画面では、表示中で有効な未選択の祝福が一つでもあれば、強化可能な本人の各札に同じ `upgrade_preview` を返す（schema 3.22.0）。
祝福の種類は問わず、`tags`・`is_removable`・`is_transformable` は付けない。会話中・部屋の移動中・選択後・Blitz には出さない。
祝福の行か本人のデッキを照合できなければどの札にも付けず、`event.unavailable_reasons`（例 `player.deck[3].owner`）と `warnings` に理由を返す。
使い道は、取得時にデッキの札を強化する祝福（`YummyCookie`・`SandCastle`・`Pomander`・`NeowsTalisman` の `AfterObtained`）を選ぶ前の評価。
Markdown は選択肢のキー・要求数と候補位置または取得失敗、該当するデッキの個体ごとの表示を出す。

##### 札の本文の数値と付与

ゲームは札を描くとき（`NCard.UpdateVisuals`）に `CardModel.UpdateDynamicVarPreview` で付与の増分（鋭利・身軽など）を表示用の値に入れる。
複製（`DynamicVar.Clone`）・強化（`DynamicVar.UpgradeValueBy`）・降格（`CardModel.DowngradeInternal`）は、表示用の値を付与の前に戻す。
MOD は、付与があって戦闘の山に無い札（`CardModel.CombatState` が null）の本文を読む前に同じ更新を行う。
描かれない複製の `upgrade_preview`・`upgrade_after`・`downgrade_preview`・`reupgrade_after` も同じ数値の作り方になる。
例: 鋭利 2 のストライクの行は 8、強化後は 11。更新は表示用の値（`PreviewValue`・`EnchantedValue`）だけを書き、札の効果の計算には使われない。
更新に失敗すると、行は付与の前の数値のまま `warnings` に `card.display_refresh` が付き、強化・降格の表示は `description` の取得失敗になる。
戦闘中の `hand_select` の `upgrade_preview` も付与の増分を含むが、筋力などのパワーは含まない。

#### 通常イベントの無作為効果の入力（schema 2.20.0）

標準モードの対象行に `event.options[].random_effect_inputs` を返す。現在の部屋、本人の可変イベント、表示中の有効なボタンと
`EventModel._currentOptions` の同じ行を照合する。対象行は完全な `EventOption.TextKey` で特定する。
既選択ページ、非表示、ロック、続行、移動中、Blitz、本人や部屋・ボタンの照合ができない場合は欄を省略する。
個体の位置は同じ応答の `player.deck[].index`。デッキの長さ・ID・所有者・パイル・個体の一意性も照合する。

```json
{
  "text_key": "ENDLESS_CONVEYOR.pages.INITIAL.options.OBSERVE_CHEF",
  "random_effect_inputs": {
    "known": true,
    "source": "EndlessConveyor.ObserveChef",
    "upgrade_count": 1,
    "upgrade_deck_indices": [0, 2],
    "unavailable_reasons": {}
  }
}
```

`known` は対象行で返す規則の入力を取得できたかを表す。`source` はゲーム側の出典を記した文字列。
取得に失敗した欄は省略または `null` とし、`known: false` と `unavailable_reasons`（欄のパスから理由への辞書）を返す。
`known: false` の応答に残った候補は参考値。対象0件は全件を照合できた場合の `known: true` と空配列で表す。
消費する乱数・報酬袋の順序・抽選後の ID は公開しない。Markdown は行ごとの取得状況、位置、代価、候補件数と失敗箇所、デッキ行の各段階を表示する。

| 対象・出典（v0.114.0、sts2-ae309f85） | 入力 |
|---|---|
| `EndlessConveyor.ObserveChef/SpicySnappy` | `upgrade_deck_indices` は `CardModel.IsUpgradable` の個体。`upgrade_count: 1`。同じ ID の別個体にも別の位置がある |
| `TabletOfTruth.Decipher/LoseMaxHpAndUpgrade/GetDecipherCost` | `decipher_count` は操作前の 0〜4。初期化済み `DynamicVars["DecipherMaxHpLoss"].BaseValue` を `max_hp_loss` に出す。最後は `upgrade_count: "all"`、それ以前は `1`。致死分岐の `upgrade_deck_indices` は空 |
| `SlipperyBridge.Overcome/GetNewRandomCard`（schema 2.24.0） | 乗り越える行（どのページでもキーは `INITIAL.options.OVERCOME`）に、`SlipperyBridge._randomCardToLose` の公開デッキでの同一参照の位置 `removal_deck_index` と、その行の `id` の `removal_card_id` を出す。行のホバーの `CardHoverTip.Card` が同じ個体で、`DynamicVars["RandomCard"]` の文字列がその札の `Title` と一致し、`CardModel.IsRemovable` が真のときだけ `known: true`。デッキに無い・ホバーかタイトルが別の札・除去不能なら両方 `null` と理由（`removal_deck_index`、`removal_card.hover_tip`、`removal_card.title`、`player.deck[i].is_removable`）。デッキ行に `tags` と `is_removable` が付く。次の札（`SkippedRemovals` と同型の除外、`Rng.NextItem`）は出さない |
| `Reflections.TouchAMirror`、`WelcomeToWongos.Leave` | `downgrade_deck_indices` は `IsUpgraded` の個体。鏡は `downgrade_count: 2` と `upgrade_count: 4`、ウォンゴズは `downgrade_count: 1`。鏡の `upgrade_deck_indices` は降格前の集合。降格した個体の後段の適格性はその個体のプレビューから読む |
| `AromaOfChaos.LetGo`、`MorphicGrove.Group`、`Symbiote.KillWithFire`、`WhisperingHollow.Hug`、`EndlessConveyor.JellyLiver`、`Trial.NondescriptInnocent`（schema 3.17.0） | `transformations[]` は `deck_effect_targets.rows` の各 `deck_index/card_id` に、`CardFactory.GetDefaultTransformationOptions(original, false)` の `candidates` を結ぶ。候補は ID 順で `id/multiplicity` と札表示。元0枚は空。個々の元に対して本体の列挙が例外を返す場合はその `candidates: null` と理由。`Trial.NondescriptInnocent` は今のデッキの元だけを返し、選択の前に足される疑念（`pending_additions`）の候補は含まない |
| `PotionCourier.Ransack`、`Wellspring.Bottle`、`WuppyInTrouble.Ignore`、`TheLegendsWereTrue.SlowlyFindAnExit`、`EndlessConveyor.SuspiciousCondiment` | 本人の `player.potion_generation_pool` から `potion_candidates[]`（`id/rarity/multiplicity`）を作る。 `potion_draw_rule: "uniform"`、`potion_draw_count: 1`。運び屋だけ `Uncommon` |
| `WhisperingHollow.Gold`、`WarHistorianRepy.UnlockChest` | `potion_draw_rule: "independent_reward_rarity_rolls"`、`potion_draw_count: 2`。各 `PotionReward.Populate` は `PotionFactory.CreateRandomPotions` のレア度分岐の後に同レア度から1本。 `potion_rarity_thresholds` は `rare_at_most: 0.1` と `uncommon_at_most: 0.35`（Rare を先に照合し、残りは Common）。歴史家の宝箱のレリックには別途欠測理由を返す |
| `MuseumOfTorture.TakeRelic`、`TrashHeap.Grab/DiveIn`、`DollRoom.ChooseRandom/TakeSomeTime/Examine` | `card_candidates` または `relic_candidates`。博物館は解放済み `CurseCardPool` にマルチ制約と `CanBeGeneratedByModifiers` を適用する。ガラクタは `TrashHeap.Cards/Relics` の固定集合。人形は `DollRoom._dolls` の固定集合で、`draw_count` は順に 1・2・3、後者2行は `choose_from_draw: true` |
| `InfestedAutomaton.Study/TouchCore`、`WaterfallOfObviousSecrets.Negotiate`、`BrainLeech.ShareKnowledge/Rip`、`RoomFullOfCheese.Gorge`、`ColorfulPhilosophers.OfferRewards`、`TheFutureOfPotions.Trade`、`EndlessConveyor.FriedEel` | `card_rewards[]` に各生成の入力を返す。schema 3.26.0 から `hook_check` と組ごとの生成経路・フックの判定、3.27.0 から本人の有効な卵に対応する `candidates[].upgrade_after` を返す |

強化対象の行は既存の `upgrade_preview`（`name/description/cost/star_cost/keywords`）と、
`CardCmd.Upgrade` が行う `CardModel.FinalizeUpgradeInternal` 後のデッキ表示 `upgrade_after` を持つ。
後者に `upgrade_level/max_upgrade_level/is_upgradable` も含める。星コストなしは `star_cost: null`。
降格対象の `downgrade_preview` は隔離コピーで `CardModel.DowngradeInternal(1)` を適用した同じ形の表示。
鏡で降格後に強化可能なら `downgrade_preview.reupgrade_after` にそのコピーを1段強化・確定した表示を返す。
同じ行のプレビューと確定表示は別々に参照できる。手動対象は従来の `deck_effect_targets`・`enchantment_targets` を使う。

`card_rewards[]` は `CardCreationOptions.GetPossibleCards` と `CardFactory.CreateForReward/FilterForRun` の
基礎母集団、`draw_count/choose_count/destination/flags/rarity_odds` を持つ。 `destination` は `deck`（直接追加）、
`grid`（一覧で選択）、`reward`（報酬画面）。札候補には `id/type/rarity/multiplicity` と段階付きの札表示がある。
同一生成の既出 canonical を除き、`uniform` は `Basic/Ancient` を除く。 `regular_encounter_base` は
`CardFactory.RollForRarity` が `CardRarityOdds.RollWithBaseOdds` を使う設定で、Rare と Uncommon の比較境界を
`rarity_thresholds` に出す。ここで扱う行は `PlayerOdds.CardRarity.CurrentValue` を用いる `Roll` の分岐に入らない。
強化抽選が有効な行は `upgrade_thresholds` と、適格な候補の `upgrade_after` を出す。
ポーション交換では現在の行に表示された札種とレア度を使い、`trade_potion_id/trade_card_type/trade_card_rarity` と
生成後の `upgrade_after_generation: true` を返す。 `BrainLeech.Rip` の `reward_batches` は報酬画面の回数。
本人の有効な `MoltenEgg`・`ToxicEgg`・`FrozenEgg` に対応する Attack・Skill・Power の強化可能な候補にも
`upgrade_after` を出す。 `EggRelicHelper.UpgradeValidCards` と各卵の `TryModifyCardBeingAddedToDeck` が対象種別を参照する。
卵はフック検査と同じ所持品一覧から実型と本人を照合する。照合できない対象は `hook_check` で未確認になる。
`upgrade_after` は本人を設定した候補の写しを1段強化・確定したデッキ表示。抽選や生成後強化と条件が重なる札も
原形に対して1つだけ返す。 `upgrade_thresholds` は通常の強化抽選が有効な組だけに出す。

変化と直接追加の候補はフック適用前の札形を返す。追加時の作用は[行ごとの検査欄](#通常イベントのデッキ追加フックschema-3280)で確認できる。

札報酬の基礎候補もフック適用前。各組を行の `index`・`source` と `group_index`（配列の0始まりの位置）で識別する。

| 欄（schema 3.26.0） | 意味 |
|---|---|
| `random_effect_inputs.hook_check` | `version: 1`、`complete`、`issues[]`。検査を完遂した場合は `complete: true`。作用があっても検査は完遂し得る。外部購読は `external_subscriber`、情報取得不能は `inspection_failed` を `issues[].code` に返す。各 issue は対象情報を持ち、全組に適用する |
| `card_rewards[i].creation_source`、`reward_context` | `CardCreationOptions.Source`（現行の対象行は `Other`）と報酬一覧の部屋引数。 `BrainLeech.Rip`、`TheFutureOfPotions.Trade`、`ColorfulPhilosophers.OfferRewards` は `custom_null_room`。 `RewardsCmd.OfferCustom` が使う `RewardsSet.WithCustomRewards` は `Room` を設定しない。直接取得・格子選択は `no_reward_set` |
| `card_rewards[i].hook_effects[]` | `target_kind/model_id/owner_id/position` と、本体の上書き名 `method`、作用 `effect`、判定 `verdict`、根拠 `reason_code`。対象とメソッドを列挙順・検査表順に返す。同じ ID の所持品も個体の位置で区別する |
| `card_rewards[i].hooks_clear` | 検査完遂、`issues` が空、全効果が `inactive` の組だけ真。ひとつでも偽なら、行の `unavailable_reasons["card_rewards.hooks"]` に組番号、判定根拠、検査失敗の要約を返す |

| 追加欄（schema 3.27.0） | 意味 |
|---|---|
| `card_rewards[i].candidates[].upgrade_after` | 本人の有効な卵に対応する強化可能な候補にも公開する。 `name/cost/star_cost/description/keywords/upgrade_level/max_upgrade_level/is_upgradable` を含む。卵の提示時と取得時の2作用は引き続き `unresolved / egg_upgrade` |

`owner_id` はプレイヤー ID の文字列。 `position` は `deck_card` と `enchantment` ではデッキまたは付与元の位置、
`relic` ではレリック一覧の位置、`potion` では空きを含む瓶スロット。 `modifier`、`badge`、`run_model` の位置は
それぞれの一覧内の0始まりで、`dominion` は位置を持たない。ランの対象は `owner_id: null`。
`candidate_card` と `candidate_enchantment` は取得前の候補を ID で示し、デッキ位置は `null`。照合不能な対象は
読めた種別と位置を返し、特定できない ID・所有者を `null`、効果を `unidentified_target` として扱う。

`effect` は `candidates`（母集団・枚数・付与・報酬構成）、`upgrade`、`alternatives`、
`on_acquire`（追加可否・差し替え・取得後）、`on_discard`。 `verdict` は作用なしと確認した `inactive`、
作用すると確認した `applies`、作用の可能性を残す `unresolved`。代表的な出典と根拠を以下に示す。

| 本体の実装 | 観測で使う根拠 |
|---|---|
| `AmethystAubergine/LavaRock/PrayerWheel/WhiteStar/BlackStar/WongosMysteryTicket.TryModifyRewards` | `custom_null_room` では `room_null`、直接取得と格子選択では `not_called` |
| `LastingCandy.TryModifyCardRewardOptions` | `Other` では `source_other` |
| `PrismaticGem/DingyRug.ModifyCardRewardCreationOptions` | プール変更禁止なら `no_pool_modifications`、札報酬フラグが無ければ `not_card_reward`。未知の上書きはフラグがあっても調べる |
| `SpoilsMap/SovereignBlade.AfterCardChangedPiles` | 既存デッキ個体は新規札と異なるため `different_card`。候補自身の追加後通知も本体型で検査する |
| `PaelsWing.TryModifyCardRewardAlternatives`、`Driftwood.TryModifyRewardsLate` | 本人の報酬画面で `sacrifice`、`reroll` |
| `BookOfFiveRings/LuckyFysh.AfterCardChangedPiles`、`MoltenEgg/ToxicEgg/FrozenEgg.TryModifyCardRewardOptionsLate` と `TryModifyCardBeingAddedToDeck` | 取得後の回復・金、提示時と取得時の強化は `unresolved`。カウンタと抽選済みの候補を読まない |

`RunState.IterateHookListeners(null)` と `RunState.Contains` の列挙範囲を調べ、上書きの有無は `AbstractModel` の
シグネチャと仮想スロットを照合する。報酬の生成・効果・購読者の実行は行わない。 `hook_check` が未完遂でも取得済みの
組と候補を返す。生成規則が取得できないときは組を省き、組の母集団のみ取得できないときはその `candidates: null` を返す。
候補の表示を読めない組の `candidates` は `null`。 `unavailable_reasons["card_rewards[i].candidates"]` に組番号・
札 ID・失敗欄を返し、最初の失敗の理由を `unavailable_reasons["card_rewards"]` にも返す。
全組の `hooks_clear` が真でも別の欠測理由があれば行の `known` は偽。先行する報酬選択の後で内容が決まる場合は
`card_rewards.later_batches`。Markdown は組ごとの作用と根拠を表示する。

`RelicFactory.PullNextRelicFromFront` を使う行はレリック候補を未取得とする。
戦闘の結果に依存する `BattlewornDummy.Resume` と `PunchOff.Fight` も、選択前から結果を確定できない理由を返す。
次の皿のような即時効果の後に続く新しいページは、そのページの現在の選択肢から読む。

#### 通常イベントのデッキ追加フック（schema 3.28.0）

`transformations` の6行と、博物館の呪い・ガラクタの山の札の `card_candidates` の行が対象。
各欄は `random_effect_inputs` の直下にある。

| 欄 | 意味 |
|---|---|
| `hook_check` | 整数の `version: 1`、`complete`、`issues[]`。 `complete` は `issues` が空のときだけ真。各 issue は `target_kind/model_id/owner_id/position/code` を持つ。外部のラン購読は `run_subscriber / external_subscriber`、読めない対象は `inspection_failed` |
| `hook_effects[]` | `target_kind/model_id/owner_id/position/method/effect/verdict/reason_code`。対象と上書きメソッドの順で、同じ証拠は1回だけ返す。 `effect` は `on_acquire`、該当がなければ空配列 |
| `hooks_clear` | 検査が完了し、全明細が `inactive` のときだけ真。偽の理由は `transformations.hooks` または `card_candidates.hooks`。 `known` は、候補などの別の欠測を含めて `unavailable_reasons` が空のときだけ真 |

所持品と札の位置はカード報酬の検査と同じ。 `owner_id` はプレイヤー ID の文字列で、既存の札・付与・レリック・瓶は
各一覧で区別する。取得前の `candidate_card`、`candidate_enchantment` と博物館の `relic_offer` の位置は `null`。

`CardCmd.Transform` と `CardPileCmd.Add` が共通で使う `TryModifyCardBeingAddedToDeck`、`AfterCardChangedPiles` と
それぞれの `Late` を検査する。 `CardPileCmd.Add` を使う博物館、ガラクタの山、裁判の先行する疑念の追加では
`ShouldAddToDeck` と `AfterAddToDeckPrevented` も検査する。候補と付与の追加後通知、2枚変化で先に入る札、裁判の疑念と
そこから届く候補を調べる。 `MuseumOfTorture.ViewDisplay/TakeRelic` では表示名とホバーを展示品に照合し、先に入る
`ObsidianVice`、`Thumbscrew`、`TormentousCollar` も調べる。

`SpoilsMap.AfterCardChangedPiles` が別個体ですぐ戻ることを根拠に、型と所有関係を確認した既存デッキの戦利品の地図に
`inactive / different_card` を返す。候補自身の通知は `unresolved / candidate_notification`。
本人の有効なレリックの作用は `unresolved` とし、`BookOfFiveRings` は `heal_on_acquire`、
`LuckyFysh` は `gold_on_acquire`、`BingBong` は `duplicate_on_acquire`、`DarkstonePeriapt` は `curse_max_hp`、
`MoltenEgg/ToxicEgg/FrozenEgg` は `egg_upgrade`、`FresnelLens` は `enchantment`。
未対応の上書きは `unsupported_override`、対象の照合に失敗した上書きは `unidentified_target`。
既知のレリックだけで作用を説明できる場合は従来の理由文を返す。Markdown では検査の完了、対象、作用と根拠を表示する。

#### 通常イベントの選択肢キーと致死の印（schema 2.24.0）

エンシェント（`AncientEventModel`）を除くすべての通常イベントで、本人の現在のページと参照が一致する表示中の行に
`event.options[].text_key`（完全な `EventOption.TextKey`、例 `ABYSSAL_BATHS.pages.IMMERSE.options.LINGER`）を出す。
照合は[デッキ効果対象](#通常イベントのデッキ効果対象schema-2190)と同じで、現在の部屋、`EventRoom.LocalMutableEvent` の作成元と本人、
`NEventOptionButton.Event/Option` と初期化済みの `EventModel._currentOptions[index]` の参照を確かめる。
キーの接頭辞は `<event_id>.pages.`。非表示・無効・選択済みのページ・続行・終了・移動中・Blitz・照合できない行には出さない。
ロック行のキーは、付与とデッキ効果を扱うイベントだけが従来どおり出す。照合の失敗は `warnings`（`event.options[i].text_key.<欄>`）に載る。
登録の無いイベントの行はキーだけを持ち、`deck_effect_targets`・`enchantment_targets`・`random_effect_inputs` は付かない。

全行（エンシェント・続行・Blitz を含む）に `will_kill_player` を出す。`EventOption.WillKillPlayer` を本人の `Player` で評価した真偽値で、
ゲームが選択肢のボタンを赤く点滅させる判定（`NEventOptionButton.WillKillPlayer`）と同じ述語を読む。
述語は `EventOption.ThatDoesDamage(d)`（`CurrentHp <= d`）、`ThatDecreasesMaxHp(v)`（`MaxHp <= v`）、`ThatWillKillPlayerIf` が設定する。
述語の無い行は `null`（安全とも致死とも主張しない）。本人が無い、または述語が例外を投げた行は欄を省き、`warnings` に
`event.options[i].will_kill_player` を載せる。値は述語の結果で、効果の解決（フックによる軽減など）を試算したものではない。
Markdown は真の行の見出しに `(LETHAL)` を付け、キーを `Option key:` の行に出す。

```json
{"index": 0, "title": "長風呂する", "is_locked": false, "is_proceed": false, "was_chosen": false,
 "will_kill_player": false, "text_key": "ABYSSAL_BATHS.pages.IMMERSE.options.LINGER"}
```

出典は v0.114.0（`sts2-ae309f85`）の `EventOption.ThatDoesDamage/ThatDecreasesMaxHp/ThatWillKillPlayerIf` と
`NEventOptionButton.WillKillPlayer`。例えば `AbyssalBaths`・`SlipperyBridge`・`ColossalFlower` の HP を失う行は `ThatDoesDamage`、
`TabletOfTruth` の解読は `MaxHp <= DecipherMaxHpLoss`、`Trial` の `REJECT.options.DOUBLE_DOWN` は常に真の述語を持つ。

#### 通常イベントのレリック取得・交換（schema 3.6.0）

標準ソロの通常イベントで、取得品が確定した登録行に `event.options[].relic_offer` が付く。
表示中で入力可能なボタンについて、現在の部屋、ローカルイベントの作成元と本人、ボタンの実 index、
`EventModel._currentOptions[index]` との参照一致を確認する。ロック・続行・選択済み・終了行は対象外。
行と物理 `index` はそのまま使い、操作は従来の `choose_event_option` に同じ index を渡す。

```json
{
  "known": true,
  "gain": {
    "index": 0,
    "id": "STRAWBERRY",
    "name": "イチゴ",
    "description": "最大HPが7増加する。",
    "rarity": "Common",
    "keywords": [],
    "vars": {"MaxHp": 7}
  },
  "give": {"id": "HAPPY_FLOWER", "owned_index": 2},
  "unavailable_reasons": {}
}
```

- `gain` は宝箱・`relic_select` と同じ候補行。果物など対応5品の `vars.MaxHp` は候補モデルの値で、プレイヤーの実増分は取得後に確認する。
- `give` は交換時だけ、本人の `player.relics` の 0 始まりの位置と ID。交換以外では `null`。金貨・HP・カードなどの代価は行の説明や既存の欄にある。
- `known` は取得品と、交換時に渡す個体の照合結果。型・参照・表示・候補の数値を照合できない場合は `known: false`、
  `gain: null`・`give: null` とし、`unavailable_reasons` と `warnings` に欠測箇所を載せる。
- `unavailable_reasons.effects` が付くときは、表示済み取得品とは別に行全体の評価に残る効果がある。
  `known: true` の行にも付き、呪い・回復・取得時の効果・条件付きバッジなどの説明を返す。
  `will_kill_player` は従来どおりゲームの致死表示の述語から読む。

出典は v0.115.0（`sts2-370a9fc5`）の通常イベントとイベント用ローカライズ。

| 行 | 取得品の根拠 |
|---|---|
| 沈んだ像 `GRAB_SWORD`、巨花の最深部 `POLLINOUS_CORE`、墓 `ACCEPT`、チーズ `SEARCH`、灯台 `CLIMB` | 現在のページと選択肢のキーを固定の取得型に結び、品のホバーを照合する。 |
| ドール・ルームの `TAKE_SOME_TIME` / `EXAMINE` の後段 | 表示された2件 / 3件すべてを照合する。`DollRoom.OptionFromChoice` が作った `relics` テーブルのタイトルを `_dolls[].relic.Title` と比較し、共通の `DOLL_ROOM.pages.TAKE.options.TAKE.description`、埋め込みのレリック名、ホバーを確かめる。タイトルや ID の重複、候補不足はページ全体の欠測になる。実物の `TextKey` はローカライズされた人形名であり、通常行の `text_key` は省略する。初期行の抽選母集団は従来の `random_effect_inputs` にある。 |
| レリック商人 `TOP` / `MIDDLE` / `BOTTOM` | 初期化済みの `_ownedRelics[0..2]` と `_newRelics[0..2]`。旧品は本人の所持列のただ1か所と参照一致し、`IsTradable` が真であることを確かめる。説明の `*RelicOwned` / `*RelicNew` と、追加キーワードを除いた旧品→新品のホバーの順を照合する。遅延生成するプロパティは呼ばない。 |
| キノコ2行、茶3行、迷えるウィスプ `CLAIM`、武将の祠 `TAKE_WINGS`、茶会 `ENJOY_TEA`、レピー `UNLOCK_CAGE` | ソースで確定する取得品。キノコは `RelicOption` が `EventOption.Relic` に保持する表示用個体も照合する。 |
| ワッピーの救出2行、浴場 `THERMAL_BATHS` / `PRIVATE_OASIS`、ウォンゴズ `MYSTERY_BOX` | 型が決まった取得品。ワッピーの説明には表示中のホバーを使い、取得時に設定される個体 HP は行の説明にある。 |
| 博物館 `DISPLAY/TAKE`、ウォンゴズ `FEATURED_ITEM`、浴場 `DRINK_WATERS` | それぞれ表示済みの `_offeredRelic`、`_featuredItem`、`_drinkRelic` を読み、行の名前とホバーを照合する。 |

選択後に抽選される品、後段へ進むだけの行、訓練人形の戦闘後報酬などは各画面の既存契約で扱う。
Markdown では取得 ID と候補の最大 HP、交換時の旧品 ID と所持位置、付随効果または欠測箇所を表示する。

### `rest_site` — Rest Site

標準ソロの操作可否は [`rest_site.room_input`](#部屋入力room_inputschema-380) を参照する。
`rest_site.can_proceed` は従来どおりボタンの有効フラグを返す。
休憩所で開いた報酬一覧の結果は、一覧が閉じた後に [`rest_site.closed_rewards`](#部屋へ戻る報酬return_room--closed_rewardsschema-3150) に出る。

```jsonc
{
  "state_type": "rest_site",
  "rest_site": {
    "options": [
      {
        "index": 0,
        "id": "HEAL",
        "name": "Rest",
        "description": "Heal 30% of max HP.",
        "is_enabled": true,
        "has_button": true   // false = the option exists in the run model but no
                             // button is drawn; choose_rest_option refuses it
      }
    ],
    "can_proceed": false
  },
  "run": { ... },
  "player": { ... }
}
```

### `shop` — Shop

通常の GET は在庫パネルを自動で開く。画面をそのまま観測する場合は `?passive=1` を使う。

通常店の在庫が用意され、キャラクター札または無色札の枠に現物があると、`shop.items[].card` を返す（schema 2.9.0）。
購入資金が足りない在庫札にも出る。値は `MerchantCardEntry.CreationResult.Card` の現在の個体から、報酬・デッキと同じ
`BuildCardInfo` で組み立てる。`is_upgraded` は未強化でも `false` を明示し、`upgrade_level` は `0` を返す。
`is_upgradable` と `max_upgrade_level` も個体の値を返す。星コストのない札では `star_cost` が `null` になる。
既存の平坦な `card_*` と `keywords` は同じ辞書から取り、`index`・`price`・`is_stocked`・`can_afford`・`on_sale` は商品行に載る。
`price` は店の割引を適用した表示価格。売り切れは枠を残し、`is_stocked: false` として `card` と平坦な札の表示欄を省略する。
レリック・ポーション・除去の枠と `fake_merchant` も `card` を省略する。在庫の準備中は `items: []` と `shop.error` を返す。

schema 2.10.0 の通常店では、取引のたびに次の状態を取得して在庫・所持金・デッキを照合できる。

| 欄 | 値と条件 |
|---|---|
| `purchase_in_flight` | 本人の在庫の購入ロック。購入開始から処理終了まで `true` で、除去候補の選択中も保持される。在庫未準備と読取失敗では `null`。 |
| `can_proceed` | 部屋の退出ボタン単体の有効状態。 |
| `proceed_route` | `direct` は部屋が前景で退出ボタンが有効。 `close_inventory_then_proceed` は本人の在庫パネルが開いて前景にあり、そのパネルの `%BackButton` が有効。購入中、別画面が前景、該当ボタンが無効の場合は `unavailable`。読取失敗では `null`。 |
| `sellable_potions[].gold_gain` | 売却可能と判定された悪臭ポーションの現在の売値（整数）。標準は 100G、山高帽では 125G、エクトプラズムでは 0G。読取失敗では `null`。 |

`purchase_in_flight` と `proceed_route` の欠測理由は `shop.unavailable_reasons` に、`gold_gain` の欠測理由は売却行の
`unavailable_reasons` に出し、`warnings` にも記録する。passive GET の `sellable_potions` は現在の画面で売れる品だけを
列挙し、対象がなければ省略する。通常店の `proceed` は同じ画面条件で判定し、パネル経由ではその戻るボタンを一度押してから、
退出ボタンを押せることを再確認する。初回案内が割り込む場合があるため、退出完了は次の状態の `map.travel_enabled` で確認する。

店で Orrery や Cauldron を買って `state_type: "rewards"` が出ると、報酬の処理が終わるまで購入ロックを保持する。
ソロ・マルチプレイともに、オーバーレイの先頭が報酬画面で進むボタンが有効なら、`proceed` はそのボタンを押す。
ゲーム側では `MerchantRelicEntry.OnTryPurchaseInternal` が `RelicCmd.Obtain` を待つ。
`Orrery.AfterObtained` と `Cauldron.AfterObtained` は `RewardsCmd.OfferCustom` を通じて `RewardsSet.Offer` の完了を待ち、
`NRewardsScreen.OnProceedButtonPressed` が `RewardsSetSynchronizer.SkipLocalRewardsSet` を呼んで報酬を閉じる。

Markdown では `Can proceed` に加え、`Proceed route` と `Purchase in flight` を表示し、売却行に `Gold gain` を添える。
取得できなかった欄は `Unknown` と表示する。

出典（v0.114.0、`sts2-ae309f85`）は `MerchantSynchronizer.GetLocalInventory/PurchaseLocalEntry` と
`MerchantInventory.TryBeginPurchase/EndPurchase`、`ActiveScreenContext.IsCurrent`、`NMerchantInventory._Ready/Open/Close`、
`NMerchantRoom.OnActiveScreenUpdated/OnProceedButtonReleased/MerchantFtueCheck`。売値は `FoulPotion.OnUse` と同じ実体の
`DynamicVars.Gold.BaseValue` に `Hook.ModifyGoldGained` を適用し、`PlayerCmd.GainGold` と同じ正値判定と整数化を行う。
この版の修正元は `BowlerHat.ModifyGoldGained` と `Ectoplasm.ModifyGoldGained`。ポーションの遅延初期化は複製側で行い、
照会からは入金や `Hook.AfterModifyingGoldGained` を呼ばない。

#### 通常店の取得時のデッキ観測（schema 3.5.0）

木札（`KIFUDA`）、王家の印（`ROYAL_STAMP`）、パンチダガー（`PUNCH_DAGGER`）の在庫行に
`shop.items[].deck_targets` が付く。購入資金が足りない在庫も対象。各行の `can_enchant` は `MerchantRelicEntry.Model` の型に応じて
`ModelDb.Enchantment<Adroit/RoyallyApproved/Momentum>().CanEnchant(card)` を本人のデッキ全件に適用した結果。
付与済みの札や対象外の札も `false` の行として返す。ドリーの鏡（`DOLLYS_MIRROR`）の取得対象は `player.deck[].type != "Quest"` で判定できる。

```json
{"known":true,"rows":[{"deck_index":0,"card_id":"STRIKE_IRONCLAD","can_enchant":true}],"unavailable_reasons":{}}
```

上の4品のいずれかが在庫にあるか本人が所持しているとき、`shop.pickup_deck` にデッキ全件の実付与を返す。
商品が購入後に棚から消えても、本人が所持していれば読める。値は `CardModel.Enchantment` の `Id.Entry` と整数の `EnchantmentModel.Amount`。
付与なしは `enchantment: null`。付与画面のプレビューは `card_select.enchantment_id` と `card_select.enchantment_amount` で読む。

```json
{"known":true,"rows":[{"deck_index":0,"card_id":"STRIKE_IRONCLAD","enchantment":{"id":"MOMENTUM","amount":5}}],"unavailable_reasons":{}}
```

両方とも `deck_index` と `card_id` を同じ応答の `player.deck[].index` と `id` に照合し、同名の札を位置で区別する。
空デッキは `known: true, rows: []`。読取・照合失敗では `known: false, rows: []` と、失敗位置・項目を含む
`unavailable_reasons` と `warnings` を返す。Markdown は商品ごとに `Deck targets`、店全体に `Pickup deck` を表示し、
各位置の判定または実付与、空デッキ、読取失敗を区別する。

出典（v0.115.0、`sts2-370a9fc5`）は対象レリックの `AfterObtained`、`EnchantmentModel.CanEnchant`、
`CardModel.Enchantment` と `EnchantmentModel.Amount`。通常購入では
`MerchantRelicEntry.OnTryPurchaseInternal` が代金を引いてから `RelicCmd.Obtain` を待ち、
`RelicCmd.Obtain` は所持に加えてから `AfterObtained` を待つ。選択中に支払いと所持への追加が済んでいる場合がある。
確定後は同じ店の `purchase_in_flight: false` と在庫・所持金・所持品・`pickup_deck` を照合する。

```jsonc
{
  "state_type": "shop",
  "shop": {
    "items": [
      // Card entry
      {
        "index": 0,
        "category": "card",
        "price": 75,               // Gold price in the shop
        "is_stocked": true,
        "can_afford": true,
        "on_sale": false,
        "card_id": "INFLAME",
        "card_name": "Inflame",
        "card_type": "Power",
        "card_cost": "1",          // Energy cost as string ("X" for X-cost)
        "card_star_cost": null,    // Regent star cost as string, null if N/A
        "card_rarity": "Uncommon",
        "card_description": "Gain 2 Strength.",
        "keywords": [ /* Keyword Objects */ ],
        "card": {
          "id": "INFLAME",
          "name": "Inflame",
          "type": "Power",
          "cost": "1",
          "star_cost": null,
          "rarity": "Uncommon",
          "description": "Gain 2 Strength.",
          "keywords": [ /* Keyword Objects */ ],
          "is_upgraded": false,
          "is_upgradable": true,
          "upgrade_level": 0,
          "max_upgrade_level": 1
        }
      },
      // Relic entry
      {
        "index": 5,
        "category": "relic",
        "price": 150,
        "is_stocked": true,
        "can_afford": false,
        "relic_id": "VAJRA",
        "relic_name": "Vajra",
        "relic_description": "At the start of each combat, gain 1 Strength.",
        "keywords": [ /* Keyword Objects */ ]
      },
      // Potion entry
      {
        "index": 8,
        "category": "potion",
        "price": 50,
        "is_stocked": true,
        "can_afford": true,
        "potion_id": "FIRE_POTION",
        "potion_name": "Fire Potion",
        "potion_description": "Deal 20 damage to target enemy.",
        "keywords": [ /* Keyword Objects */ ]
      },
      // Card removal entry
      {
        "index": 10,
        "category": "card_removal",
        "price": 75,
        "is_stocked": true,
        "can_afford": true
      }
    ],
    "purchase_in_flight": false,
    "can_proceed": true,
    "proceed_route": "direct",
    "sellable_potions": [
      { "slot": 1, "potion_id": "FOUL_POTION", "potion_name": "Foul Potion", "action": "sell_potion", "gold_gain": 100 }
    ],
    "error": "..."             // Only present if inventory isn't ready; retry in a moment
  },
  "run": { ... },
  "player": { ... }
}
```

### `fake_merchant` — Fake Merchant Event

A relic-only shop disguised as an event. Uses `shop_purchase` and `proceed` actions (same as regular shop). If the player triggers a fight, the merchant disappears.

```jsonc
{
  "state_type": "fake_merchant",
  "fake_merchant": {
    "event_id": "FAKE_MERCHANT",
    "event_name": "Fake Merchant",
    "started_fight": false,         // true after triggering the foul potion fight
    "shop": {
      "room_id": "<opaque room ID>",
      "current_position": { "col": 3, "row": 11 },
      "standard_solo": true,
      "phase": "ready",
      "purchase_in_flight": false,
      "proceed_route": "direct",
      "input_id": "<opaque input ID>",
      "items": [
        {
          "index": 0,
          "category": "relic",
          "price": 52,
          "is_stocked": true,
          "can_afford": true,
          "relic_id": "FAKE_MANGO",
          "relic_name": "...",
          "relic_description": "...",
          "keywords": []
        }
        // The other five slots follow in index order.
      ],
      "can_proceed": true
    }
  },
  "run": { ... },
  "player": { ... }
}
```

偽商人の在庫からレリックを購入できる。schema 3.12.0 の追加欄は `fake_merchant.shop` にある。

| 欄 | 意味 |
|---|---|
| `room_id` | 本人と現室に紐付いた偽商人 UI の訪問 ID。照合できなければ null |
| `current_position` | ランの現在座標 `{col,row}`。欠測時は null |
| `standard_solo` | 標準モード・非カスタム・1 人・Singleplayer の判定 |
| `phase` | `ready`、初期化中の `loading`、取引や操作の処理中の `resolving`、戦闘開始以降の `combat`、遮蔽・欠測・矛盾などの `unavailable`。非 ready の理由は `reason` |
| `purchase_in_flight` | 本人の購入ロック。読めなければ null と `unavailable_reasons.purchase_in_flight` |
| `proceed_route` | 閉じた在庫からの `direct`、前面の在庫を戻るボタンで閉じる `close_inventory_then_proceed`。非 ready は `unavailable` |
| `input_id` | 訪問・座標・本人・幕階・経路・資源と所持レリック・全 6 枠などに紐付く不透明な ID。非 ready は null |

画面なしのゲーム本体も同じ欄を返す。在庫パネルが無いので、`proceed_route` は ready の間は `direct`、それ以外は `unavailable` だけになる。`room_id` は部屋の実体ごとの ID、`standard_solo` は標準モード・非カスタム・1 人の判定になる。

受動 GET（`passive=1`）で観測する。売切時も枠は残り、価格と index を取得できる。従来の `can_proceed` は直接ボタンの可否で、在庫が前面の間は false。戦闘後に `items: []`・`can_proceed: true` が返る経路でもガード用の入力は発行されない。

```json
{ "action": "shop_purchase", "index": 0, "expected_fake_merchant_input": "<ready input_id>" }
```

```json
{ "action": "proceed", "expected_fake_merchant_input": "<ready input_id>" }
```

ガード付き購入は JSON の整数 `index` を要求し、現在の入力で在庫と支払可否を照合する。必要なら在庫を開き、同じ訪問・在庫・資源と対象で開けた場合に購入を 1 回実行する。退出は必要なら同じ在庫パネルを閉じ、改めて直接退出を照合する。空・異型・古い ID、別のガードとの併用、別室はエラーになる。

受理応答には `action` と操作前の `input_id` があり、購入は `index`・`relic_id`・`price` と既存の購入完了フラグも返す。同期成功は `purchase_completed: true, purchase_success: true`。非同期は `purchase_completed: false` で `purchase_success` を省略する。同期で拒否・失敗した場合はエラー。ガード付きの `wait` は受動読み取りを使う。決済や到着の確定には独立した受動 GET を使う。ガードなしの操作も利用できる。

### `treasure` — Treasure Room

通常・passive の GET、Markdown、操作待ちの状態取得は宝箱を観測する。開封には [`open_treasure_chest`](#open_treasure_chest) を使う。
単独・マルチプレイで同じ観測を使う。

```jsonc
{
  "state_type": "treasure",
  "treasure": {
    "room_id": "<opaque room ID>",
    "input_id": "<opaque input ID>",
    "game_mode": "Standard",
    "phase": "offered",
    "chest_visible": true,
    "chest_enabled": false,
    "can_open": false,
    "can_proceed": true,
    "proceed_is_skip": true,
    "candidates_complete": true,
    "empty_chest": false,
    "pick_round": 0,
    "relics": [
      {
        "index": 0,
        "id": "LANTERN",
        "name": "Lantern",
        "description": "Gain 1 Energy on the first turn of each combat.",
        "rarity": "Uncommon",
        "keywords": [ /* Keyword Objects */ ]
      }
    ]
  },
  "run": { ... },
  "player": { ... }
}
```

| `phase` | 観測と次の入力 |
|---|---|
| `loading` | 部屋 UI または入室フックの完了を待つ。 |
| `closed` | 現在の部屋の前面に可視・有効な未開封の箱がある。`can_open=true`。 |
| `resolving` | 開封・表示・授与・回切替の途中、本人の送信済み投票、または holder を全件照合できない状態。 |
| `offered` | 本人が押せる全候補が揃う。`candidates_complete=true` の `relics` を公開し、各行の `index` で選ぶ。 |
| `finished` | 選択 Task が正常完了し、提示が閉じて可視・有効な通常の進行ボタンがある。 |
| `unknown` | 背面、読取失敗、不整合などで入力を確定できない。 |

`can_proceed` はボタンの有効性。`proceed_is_skip=true` なら選択の放棄で、通常退出の条件は `phase=finished`。
`chest_visible` はツリー内での実効可視性で、`chest_enabled` はボタンの有効性。
`empty_chest` は空箱の演出または選択完了時に取得できる実フラグ。
`game_mode` はゲームの列挙名（例 `Standard`・`Blitz`）。`pick_round` は `offered` における 0 始まりの有効な選択回。
未観測の値は `null`。入力を待つ、または確認できない段階には `message` が付き、読取例外は `unavailable_reasons` と `warnings` に出る。

`room_id` は UI 個体に固有。再入室やプロセス再起動で変わる。`input_id` は `closed`・`offered`・`finished` で発行し、
部屋・本人・モード・段階・選択回・候補の index と ID の順序付き列・退出種別が同じ間は安定する。
候補の索引は holder の `Index`。欠落や重複添字で列を詰めず、同じ ID の別の候補も別 index のまま扱う。
最大 HP 型候補の `vars.MaxHp` は [レリック選択と共通](#最大-hp-型の候補値schema-2110)。

**出典（デコンパイル `sts2-ae309f85`）**

入室は `TreasureRoom.EnterInternal`、前面は `NRun.TreasureRoom`・`ActiveScreenContext.IsCurrent`。
開封は `NTreasureRoom._Ready/OnChestButtonReleased/OpenChest` の `%Chest`。
候補の表示・時間条件・授与は `NTreasureRoomRelicCollection.InitializeRelics/AnimIn/PickRelic/AnimateRelicAwards`、
選択列・本人の投票・回更新は `TreasureRoomRelicSynchronizer.BeginRelicPicking/GetPlayerVote/OnPicked` に基づく。
空箱は `NTreasureRoomRelicCollection._isEmptyChest`。通常退出は `RelicPickingFinished`、`NTreasureRoom.OpenChest/OnProceedButtonReleased`、
`NProceedButton.UpdateText` を照合する。実際の所持品への追加は `RelicCmd.Obtain`・`Player.AddRelicInternal` が行う。
標準の退出は地図を開き、Blitz は `RunManager.Proceed/TryAdvanceToNextBlitzNode` に従う。

### `card_select` — Card Selection Overlay

Covers deck transforms, upgrades, enchants, removals, and choose-a-card effects. Appears on top of any room.

For grid screens, `cards` contains **all candidates** after the game's filtering and sorting,
in the full grid's display order (top to bottom, left to right), with the draw-pile tie normalization below. The zero-based `index` addresses
that full list, including cards without a generated holder; no scrolling is required. Scrolling
or hovering does not change indices. Re-read state after candidates change, are reordered, or the
screen changes; an index is not a persistent card identifier. Same-ID instances stay separate.
`cards: []` means no candidates. `cards: null` with a `card_select.cards` warning means the candidate
list could not be read; do not select using a partial or stale list. Schema 4 removes
`selected_outside_grid`: selection marks now cover the full list. A mismatch with `selected_count`
produces a `card_select.selected` warning without rewriting the game's selection.
Combat-pile screens retain their game class name as `screen_type` (e.g. `NCombatPileCardSelectScreen`).

#### 取得時のデッキ選択の位置（schema 3.5.0）

戦闘外の本人の取得フックを `decision_context` の選択者、selector と `opener`（レリックの型・ID・`AfterObtained`）で照合し、
次の候補に `card_select.cards[].deck_index` を返す。値は恒久デッキの元の `CardModel` と参照が一致する位置。
同名の別個体には別の位置が付き、プレビューの表示用コピーは候補位置を持たない。選択操作の引数は画面の `cards[].index`。

| 取得元 | 画面の型 | selector |
|---|---|---|
| 通常店の `DOLLYS_MIRROR` | `NDeckCardSelectScreen` | `FromDeckGeneric` |
| `PAEL` の `PAELS_TOOTH` | `NDeckCardSelectScreen` | `FromDeckForRemoval` または外側が同メソッドの `FromDeckGeneric` |
| `DARV` の `EMPTY_CAGE`（schema 3.19.0） | `NDeckCardSelectScreen` | `FromDeckForRemoval` または `outer_selectors` に同メソッドがある `FromDeckGeneric` |
| `VAKUU` の `PRESERVED_FOG`（schema 3.21.0） | `NDeckCardSelectScreen` | `FromDeckForRemoval` または `outer_selectors` に同メソッドがある `FromDeckGeneric` |
| `NEOW` の `PRECISE_SCISSORS`・`PRECARIOUS_SHEARS`（schema 3.25.0） | `NDeckCardSelectScreen` | `FromDeckForRemoval` または `outer_selectors` に同メソッドがある `FromDeckGeneric` |
| `TEZCATARA` の `YUMMY_COOKIE` | `NDeckUpgradeSelectScreen` | `FromDeckForUpgrade` |
| `NEOW` の `POMANDER`（schema 3.16.0） | `NDeckUpgradeSelectScreen` | `FromDeckForUpgrade` |
| `NEOW` の `NEW_LEAF`（schema 3.16.0） | `NDeckTransformSelectScreen` | `FromDeckForTransformation` |
| `DARV` の `ASTROLABE`（schema 3.16.0） | `NDeckTransformSelectScreen` | `FromDeckForTransformation` |
| `TANX` の `CLAWS`（schema 3.16.0） | `NDeckTransformSelectScreen` | `FromDeckForTransformation` |

schema 3.16.0 の4組と空っぽの檻・瓶詰めの霧・精密なハサミ・危険な大鋏は、`opener.call_stack` に `AncientEventModel.RelicOption`（非同期の続きは `AncientEventModel.<RelicOption`）が
あるときだけ対象になる。ネオーの骨などの報酬一覧（`RelicReward.OnSelect`）と開発コンソール（`RelicConsoleCmd.Process`）から得た
同じレリックの画面には、位置も `pickup_transform` も出さない。Blitz は対象外。

個体を照合できない行は `deck_index: null` と行の `unavailable_reasons.deck_index` を返す。
適用対象の画面で文脈を確認できない場合は、画面側の `unavailable_reasons.deck_index` を使う。
対象の古代で取得フックを示す文脈がない場合は位置を省略する。付与画面では既存の位置と効果 ID・量を使う。

空っぽの檻はダーヴ、瓶詰めの霧はヴァクー、精密なハサミと危険な大鋏はネオーで、本人の未完了イベントと照合する。実機は `NCardGridSelectionScreen._grid` の `NCardGrid._cards`、
画面なしのゲーム本体は `GridCards` の順に候補を読む。ゲームは呪いを先頭に並べるため、`deck_index` の並びは画面順と異なりうる。
候補すべての所有者・パイル・参照が対応した場合に全位置を返す。一覧を読めない場合や、候補の一部でも対応しない場合は
`card_select.unavailable_reasons.deck_index` に理由を出し、位置は全行で無効になる。照合に失敗した行にも理由が付く。

v0.115.0 の `CardSelectCmd` では、鏡・歯・クッキーは適格数がそれぞれ1・5・4枚以下なら自動選択し、
超えるとその枚数を選ぶ画面を開く。クッキーの適格札は `player.deck[].is_upgradable` が真の札。
空っぽの檻は、生存時に削除可能な札が2枚以下なら一覧を開かず全対象を削除し、3枚以上なら2枚を選ぶ一覧を開く。
瓶詰めの霧は、同じく3枚以下なら一覧を開かず全対象を削除し、4枚以上なら3枚を選ぶ一覧を開く。愚行は削除が済んだ後に足されるので、一覧には出ない。
精密なハサミは1枚以下、危険な大鋏は2枚以下なら一覧を開かず全対象を削除し、それより多ければそれぞれ1枚・2枚を選ぶ一覧を開く。
危険な大鋏の16ダメージは削除が済んだ後に本人が受ける（`PrecariousShears.AfterObtained`）。
王家の印とパンチダガーは適格数が1枚以下なら自動選択し、2枚以上で1枚を選ぶ。付与量はそれぞれ1と5。
木札は適格札があると0〜3枚の手動選択を開き、選択した各札に3を付与する。候補がある状態で0枚のまま開いた
プレビューを確定すると、`NDeckEnchantSelectScreen.ConfirmSelection` が画面を閉じず MOD はエラーを返す。

#### エンシェントの祝福で開く変化の選択（schema 3.16.0）

上の表の若葉・アストロラーベ・かぎ爪の画面は `card_select.pickup_transform` を返す。ほかの画面では欄を省く。
実機と画面なしのゲーム本体は、同じ生成処理を使う。

```jsonc
"pickup_transform": {
  "known": true,                          // unavailable_reasons が空のときだけ true
  "source": "Astrolabe.AfterObtained",    // NewLeaf.AfterObtained / Claws.AfterObtained
  "unavailable_reasons": {},              // 常にある。欄の名前 → 理由
  "rows": [
    {
      "deck_index": 3,                    // player.deck[].index
      "card_id": "STRIKE_IRONCLAD",       // 元の札
      "enchantment_id": null,             // 元の札の付与
      "candidates": [
        { "id": "ANGER", "type": "Attack", "rarity": "Common", "multiplicity": 1,
          "name": "怒り", "cost": "0", "star_cost": null, "description": "…", "keywords": [],
          "upgrade_level": 0, "max_upgrade_level": 1, "is_upgradable": true,
          "upgrade_after": { "name": "怒り+", "upgrade_level": 1, "…": "…" } }
      ]
    }
  ],
  "selected_indices": [4, 0]              // card_select.cards[].index
}
```

- `rows` は、本人の恒久デッキのうち `CardSelectCmd.FromDeckForTransformation` の対象（`Type` が `Quest` でなく `CardModel.IsTransformable`）の全個体を、
  デッキの順に並べる。画面の候補と参照で一対一に対応しなければ `rows: null` と理由（`rows`、候補を読めないときは `cards`）を返す。
- `selected_indices` は `NDeckTransformSelectScreen` の選択集合を、`CompleteSelection` がレリックへ渡す列挙の順で並べる。
  クリックした順とは限らない。画面なしの本体では、ホストが渡す順。空の選択は `[]`、読めなければ `null` と理由。
  変化した札がデッキの末尾に並ぶ順は、アストロラーベではこの順（1枚ずつ変化させる）、かぎ爪では `CardCmd.Transform` が
  この順に1枚ずつ外したときのデッキ位置の昇順（`PileIndexSort`）。
- `candidates` は1個体が変わりうる札の集合。1行の取得に失敗すると、その行だけ `candidates: null` になり、`rows[n].candidates`（`n` は `rows` の位置）に理由が付く。
  0件も失敗として扱う。
- 文脈（本人、selector、終わっていないイベント）を確認できなければ `rows` と `selected_indices` は `null` で、理由は `context` に入る。

| レリック | `candidates` | ゲーム側の出典（v0.115.0） |
|---|---|---|
| `NEW_LEAF` | 抽選の候補。ID 順、`multiplicity` は同じ ID の件数。強化なし | `NewLeaf.AfterObtained` → `CardCmd.TransformToRandom` → `CardFactory.GetDefaultTransformationOptions` |
| `ASTROLABE` | 同じ候補。強化できる札は、変化の前に1段強化した表示 `upgrade_after` を持つ | `Astrolabe.AfterObtained` → `CardFactory.CreateRandomCardForTransform` → `CardCmd.Upgrade` → `CardCmd.Transform` |
| `CLAWS` | 固定先の引き裂き（`MAUL`）1件。元の札が強化済みなら1段強化、付与できるなら元の付与と量を引き継ぐ。`enchantment_id` / `enchantment_amount` を持つ | `Claws.CreateMaulFromOriginal(original, forPreview: true)` |

列挙は乱数を使わず、抽選の結果は返さない。画面が候補を順に見せる `NTransformPreview` の表示も結果ではない。
値は、デッキに加わる札を変えるほかのレリック（`ModifyCardBeingAddedToDeck` など）を適用する前のもの。該当するレリックを持つかは `player.relics` で確かめる。

#### レリック取得時のカード選択（schema 2.21.0）

標準モードの戦闘外で、鉛の文鎮・重い石板・巨大な巻物の取得フックに対応する `screen_type: "choose"` は `card_select.pickup_choice` を返す。
取得元と選択者は `decision_context` の `selector: "FromChooseACardScreen"`、`in_combat: false`、`chooser_player_id` と
`opener`（`kind: "relic"`、`method: "AfterObtained"`、下表の型と ID）で確認する。候補とスキップ可否には `cards[]` と `can_skip` を使う。

```json
{ "pickup_choice": { "input_id": "pickup/<opaque id>", "phase": "ready" } }
```

| `phase` | 意味 |
|---|---|
| `opening` | ゲーム時計で画面を開いてから 350 ms 以下。選択とスキップの照合付き操作は `ready` を待つ。 |
| `ready` | 本人の画面が前面にあり、実カードと holder を照合でき、未完了で 350 ms を超えている。スキップには実ボタンの可視・有効も必要。 |
| `closed` | 画面の完了印または選択 Task の完了を検出した。 |
| `unavailable` | 画面が覆われている、候補や選択者が対応しない、押下済みだがまだ完了していない、または受付を確認できない。入力自体を確かめられない場合は `input_id: null`。 |

`input_id` はゲームプロセス、画面個体、保留中の同じ選択呼出しと選択者、取得元、`cards[].index` 順の holder と札個体に結び付く。
初回表示から `ready` への移行や再取得で対応が同じなら同じ ID を返す。同名の画面を開き直すと別の ID になり、候補の実体や位置が変わると以前の ID は使えない。
選択元を特定できない画面では `pickup_choice` を省略する。返す値は提示中の候補に基づき、ゲーム時計の値や抽選の値は公開しない。

| `opener.model_type` | `opener.model_id` | 取得フックがデッキ追加に渡す札 |
|---|---|---|
| `LeadPaperweight` | `LEAD_PAPERWEIGHT` | 選択した札。スキップ時は追加呼出しなし。 |
| `HeftyTablet` | `HEFTY_TABLET` | 選択した札と `INJURY`。スキップ時は `INJURY`。 |
| `MassiveScroll` | `MASSIVE_SCROLL` | 選択した札。スキップ時は追加呼出しなし。`IsAllowedInternal` はプレイヤー 2 人以上を要求する。 |

出典（`sts2-ae309f85`）は上表の `AfterObtained`、`RelicCmd.Obtain`、`CardSelectCmd.FromChooseACardScreen`、
`NChooseACardSelectionScreen.ShowScreen/_Ready/AfterOverlayOpened/SelectHolder/OnSkipButtonReleased/CardsSelected`。
追加時の効果は `CardPileCmd.Add` の処理に従う。操作は[取得時の入力 ID で照合する選択とスキップ](#取得時の入力-id-で照合する選択とスキップ)を参照。

通常店で本人が除去サービスを開いた `screen_type: "select"` の候補には `deck_index` が付く（schema 2.10.0）。
戦闘外の `decision_context` が本人の `FromDeckForRemoval`（転送先が記録された場合は `outer_selectors` に入る）
と `MerchantCardRemovalEntry.DoCardRemoval` を示すとき、候補の実体参照を
`PileType.Deck.GetPile(player).Cards` と照合して、`player.deck[].index` に対応する 0 始まりの位置を返す。
同名・同強化の札も個別に対応する。読めないデッキや一意に対応しない候補には `deck_index: null` と
行の `unavailable_reasons.deck_index` および `warnings` を返す。`select_card` の引数には引き続き候補行の `index` を使う。
プレビュー中は `cards[].selected` から選択済みの行を識別し、`preview_cards` の表示と照合する。
出典（`sts2-ae309f85`）は `MerchantCardRemovalEntry.DoCardRemoval`、`CardSelectCmd.FromDeckForRemoval/FromDeckGeneric`、
`NDeckCardSelectScreen.OnCardClicked/PreviewSelection/ConfirmSelection`。

#### 通常イベントと鍛冶のデッキ位置（schema 2.19.0）

戦闘外の `decision_context` が本人の selector・外側の selector・opener を示し、現在の部屋と実際の画面クラスが対応する場合、
候補行に `deck_index` を返す。イベントの強化と `SmithRestSiteOption.OnSelect` は `FromDeckForUpgrade` の `upgrade`、
削除は `FromDeckForRemoval`（内側が `FromDeckGeneric` の場合も含む）の `select`、
通常の変化は `FromDeckForTransformation` の `transform`、木彫りは `FromDeckGeneric` の `select` が対応する。
出典（`sts2-ae309f85`）は上表のイベントメソッド、`CardSelectCmd` の各 selector、
`NDeckUpgradeSelectScreen/NDeckCardSelectScreen/NDeckTransformSelectScreen` の `ShowScreen`。

`deck_index` は本人の `Player.Deck.Cards` 内で参照が一意に一致する現物の位置。画面の `index` と `selected` はグリッドの候補と
画面の選択集合が出典で、`preview_cards` は表示用。削除候補は `CardSelectCmd.FromDeckForRemoval` が呪いを先に並べる。
一覧の出典が未確定なら `card_select.unavailable_reasons.deck_index`、候補の紐付けが未確定なら
行の `deck_index: null` と `unavailable_reasons.deck_index` を返し、警告にも理由を載せる。
確定後は新しいデッキの位置を読み直す。Markdown は候補の画面位置と対応するデッキ位置を表示する。

#### 休憩所の料理（schema 3.28.0）

Blitz と部屋の移動中を除き、`rest_site.options[]` に `id: "COOK"` かつ `has_button: true` の行があると、本人の
`player.deck[]` に `tags`（`CardModel.Tags` の enum 値順の名前配列）と
`is_removable`（`CardModel.IsRemovable`）が付く。料理の有効状態は `options[].is_enabled` を参照する。
鍛冶ボタンがあれば従来どおり強化プレビュー・変化可否も出る。
デッキ全体を照合できなければ応答の最上位の `unavailable_reasons` に失敗したパスを返し、
個々のタグ・除去可否を読めなければ、その値を `null` にして行の `unavailable_reasons` に理由を返す。

休憩所の `NDeckCardSelectScreen` では、本人の戦闘外の `decision_context` が
`rest_site_option/CookRestSiteOption/OnSelect` と `FromDeckForRemoval` を示すとき、候補の
`cards[].deck_index` に同じ応答の `player.deck[].index` を返す。`FromDeckGeneric` は外側の selector に
`FromDeckForRemoval` がある場合に限る。所有者・パイル・実札の参照を照合するため、同名・同強化の札も区別できる。
候補の照合に一つでも失敗すると全候補の `deck_index` が `null` になり、画面と失敗行の
`unavailable_reasons.deck_index` に理由が付く。開き元や本人を確認できない場合は画面側に理由が付く。
部屋の移動中と Blitz では位置を出さない。操作には画面順の `index` を使う。

出典（`sts2-370a9fc5`）は `CookRestSiteOption.OptionId/IsEnabled/OnSelect`、
`CardSelectCmd.FromDeckForRemoval/FromDeckGeneric`、`CardModel.Tags/IsRemovable`。
`FromDeckForRemoval` は呪いを先に並べるため、候補順とデッキ順は異なりうる。

#### 開いている付与画面（schema 2.16.0）

Blitz を除く `screen_type: "enchant"` に、`card_select.enchantment_id` と `card_select.enchantment_amount` が付く。
イベント以外から開いた付与画面にも同じ契約を適用する。出典（`sts2-ae309f85`）は
`NDeckEnchantSelectScreen.ShowScreen/PreviewSelection` の `_enchantment.Id.Entry` と整数の `_enchantmentAmount`。
一覧とプレビューで同じ画面個体を読む。要求枚数は `CardSelectorPrefs` に由来する `min_select/max_select/required_count` を使う。
`decision_context.chooser_player_id` と `opener` は選択の従来の出典に従う。
`OnCardClicked` が選択を更新し、`ConfirmSelection/CheckIfSelectionComplete` が返した札に各コールバックから `CardCmd.Enchant` が付与する。

`cards[].deck_index` はその時点の本人の `player.deck[].index`。候補の所有者・パイルと、恒久デッキ内に一意にある実札の参照を照合する。
同名札は別位置を持つ。選択済み個体は `cards[].selected` で確認でき、`preview_cards` は表示用の札を載せる。
`select_card` にはグリッドの `cards[].index` を渡す。
未取得の ID・量・位置は `null` となり、値が属する画面・候補行に `unavailable_reasons`、応答に `warnings` が付く。
たとえば候補0の位置が対応しないときは `cards[0].deck_index: null` と理由 `deck_index`、警告 `card_select.cards[0].deck_index`。
読めた欄は保持する。Markdown にも付与 ID・量と候補の位置・欠測箇所を出す。

#### 戦闘中の選択画面の battle（schema 1.4.0）

進行中の戦闘（`CombatManager.IsInProgress` で、現在の `CombatRoom` と同じ戦闘実体）に出る選択画面の state に、戦闘の画面
（`monster` / `elite` / `boss`）と同じ作り方の `battle`（単独は `BuildBattleState`、マルチは `BuildMultiplayerBattleState`）を付ける。
選択画面は `state_type` が `_select` で終わるもの（`hand_select`、grid と choose-a-card の `card_select`、`bundle_select`、
`relic_select`）。画面のクラスでなく `state_type` で決めるので、計略（Stratagem）のシャッフル後の選択・未来視の雫などの
`NCombatPileCardSelectScreen`（`screen_type` はクラス名のまま）も、今後 `_select` の state に入る画面も同じく付く。

- `state_type` は変えない。戦闘中の `player` は 4 つの山・手札・エナジー・status と、条件を満たすときは
  [本人の戦闘個体 ID](#本人の戦闘個体-idschema-1190) を持つ（`battle` の有無によらない）。
- 地図が選択 overlay を覆っていても、進行中の戦闘の選択なら `battle` を付ける。
- `battle` を作れなかったときは warning `battle.selection` を出して `battle` を省き、選択画面の残りの state はそのまま返す。
- `battle` の中身と隠す情報は戦闘の画面と同じ（山札の順は出さない）。手番の初めのドローの途中で開いた画面では
  `is_play_phase` が false のことがある。
- 戦闘の前後（`IsInProgress` が false）・戦闘外の部屋の選択画面、選択画面でない state（`map`・`menu`・`game_over`・
  `card_reward`・`rewards`・未対応の `overlay`）には付けない。
- Markdown は `battle` があると戦闘の表示（敵・手札・山）を出し、トップレベルの player の要約を省く（戦闘の画面と同じ）。

出典（v0.114.0、`sts2-ae309f85`）: `NCombatPileCardSelectScreen : NCardGridSelectionScreen`。
[SelectionBattleContract](../tests/SelectionBattleContract/README.md)

#### 選択を開いた元（`choice_source`、schema 1.5.0）

戦闘中（`CombatManager.IsInProgress`）に `CardSelectCmd` が開く選択画面の state に、その選択を開いた元と、
選択の後に続く処理の手がかりを出す（`cat12079801/sts2#1084`）。付くのは `hand_select`（`FromHand` /
`FromHandForDiscard` / `FromHandForUpgrade`）、choose-a-card の `card_select`（`FromChooseACardScreen`）、grid の
`card_select` のうち `NCombatPileCardSelectScreen`（`FromCombatPile`）と `NSimpleCardSelectScreen`（`FromSimpleGrid` /
`FromSimpleGridForRewards`）。戦闘外の画面・それ以外の画面には付けない。

MOD は `CardSelectCmd` の上の 8 つの入口（`PlayerChoiceContext` を取るもの。`FromCombatPile` は 2 つの多重定義とも）に
読むだけの Harmony の prefix・postfix を当て、呼ばれたときの引数（`context`・`player`・`FromHand` の `source`・
choose / grid の札・`FromCombatPile` の `pile`）を記録し、戻り値の Task が終わったら記録を消す。state を作るときは、
戦闘中 choose は、ローカル chooser・生きた試行・入口・画面の札の個体と順が合う保留中の記録が 1 件のときに使う。
ほかの画面は、ローカル player・同じ戦闘・対応する入口のうち、開いている最も新しい記録を使う。
記録は、別の戦闘で選択が開いたときと、state を作るときに戦闘が終わっている
（またはいまの戦闘と違う）ときに捨てる（選択の途中で保存して終了すると Task が終わらないため）。戦闘外の記録は残す。

```jsonc
"choice_source": {
  "version": 1,
  "known": true,
  "selector": "FromCombatPile",                 // 選択を開いた CardSelectCmd のメソッド（同じ選択の一番内側）
  "outer_selectors": [],                        // 同じ context で外側から転送した入口（例: ["FromHandForDiscard"]）
  "chooser_player_id": "1",
  "hand_source": null,                          // FromHand* の source 引数（例: EntropyPower）の行
  "contexts": [                                 // PlayerChoiceContext の連鎖。0 が CardSelectCmd に渡された context
    { "index": 0, "owner_player_id": "1", "kind": "branching", "source": { "kind": "card", "uid": "POMMEL_STRIKE#4", "pile": "Play", "model_type": "PommelStrike", "model_id": "POMMEL_STRIKE" }, "branched": false },
    { "index": 1, "owner_player_id": "1", "kind": "game_action",
      "action": { "type": "PlayCardAction", "id": 12, "owner_player_id": "1", "state": "GatheringPlayerChoice", "card_uid": "POMMEL_STRIKE#4", "target_combat_id": 3 } }
  ],
  "models": [                                   // 各 context の ModelStack を上から（context 0 から順に）
    { "kind": "power", "model_type": "StratagemPower", "model_id": "STRATAGEM_POWER", "owner_combat_id": 1, "owner_player_id": "1", "context_index": 0 },
    { "kind": "card", "model_type": "PommelStrike", "model_id": "POMMEL_STRIKE", "uid": "POMMEL_STRIKE#4", "pile": "Play", "context_index": 0 },
    { "kind": "card", "model_type": "PommelStrike", "model_id": "POMMEL_STRIKE", "uid": "POMMEL_STRIKE#4", "pile": "Play", "context_index": 1 }
  ],
  "card_play": { "phase": "started", "uid": "POMMEL_STRIKE#4", "is_auto_play": false, "is_dupe": false, "target": { "combat_id": 3, "entity_id": "NIBBIT_0" },
                 "play_index": 0, "play_count": 1, "model_index": 1, "player_id": "1" },
  "hook": { "model_index": 0, "declared": ["AfterShuffle"], "name": "AfterShuffle", "name_unavailable_reason": null, "scope": "combat",
            "remaining_listeners": [ { "order": 3, "model_type": "TheAbacus", "model_id": "THE_ABACUS", "declared_by": "TheAbacus", "kind": "relic", "owner_player_id": "1" } ] }
}
```

- `selector` / `outer_selectors`: 外側の入口が同じ context で内側の入口に転送するとき（`FromHandForDiscard` →
  `FromHand`、`FromCombatPile` の 4 引数 → 5 引数）、`selector` は内側（最も新しい記録）、`outer_selectors` は同じ
  context・同じ player で開いている外側の入口（古い順）。捨てる選択は `selector: "FromHand"`・
  `outer_selectors: ["FromHandForDiscard"]` になる。
- `contexts`: `BranchingPlayerChoiceContext`（`kind: "branching"`。`Source`、別の chooser の context に分岐したかの
  `branched`、次は private の `_originalContext`）、`HookPlayerChoiceContext`（`"hook"`。`Source` と、選択で作った
  `GenericHookGameAction` の `action`）、`GameActionPlayerChoiceContext`（`"game_action"`。`Action`）、
  `BlockingPlayerChoiceContext`（`"blocking"`）、`ThrowingPlayerChoiceContext`（`"throwing"`）。`action` は
  `GameAction` の型名・`Id`・`OwnerId`・`State`、`PlayCardAction` なら `card_uid`（`NetCombatCard.ToCardModelOrNull`）と
  `target_combat_id`（`TargetId`）。手番の初めの処理（`CombatManager.SetupPlayerTurn`）の context は
  `Source` の無い `"hook"`。
- `models`: 各 context の `PlayerChoiceContext.ModelStack`（`Stack` なので上から）を、context 0 から順に並べたもの。
  `Hook` の各通知（`Hook.AfterShuffle`・`AfterPlayerTurnStart` など）は listener を走らせる間 `PushModel` し、
  `CardModel.OnPlayWrapper` は札を積む（本文は札を積んだ `BranchingPlayerChoiceContext` で走る）。よって `models[0]` が
  いま選択を開いた model（計略なら `StratagemPower`、エントロピーなら `EntropyPower`、スプラッシュなら札）。
  行の形は `continuation_context` の listener の行と同じ（`kind` と所有者・uid・パイル。山札の札も uid とパイルだけ）。
- `card_play`: `models` を上から見て最初の、プレイが進行中の札（`History.CardPlaysStarted` にあり、同じ `CardPlay` の
  `CardPlaysFinished` が無い）。形は `combat_history.card_play_events_this_turn` の行と同じに、`models` の中の位置
  `model_index` とプレイした `player_id` を足したもの。`play_index` / `play_count` がその札の何回目の解決か
  （複製などのリプレイ）。無ければ `null`。
- `hook`: `models[0]` について。`declared` は `Hook` が model を積んで走らせる 24 の通知（`AfterShuffle`・
  `AfterPlayerTurnStartEarly` / `AfterPlayerTurnStart` / `AfterPlayerTurnStartLate`・`AfterCardPlayed`・`AfterCardDrawn` など）
  のうち、その型が `AbstractModel` の既定から override しているもの（リフレクションだけ。呼ばない）。`name` は、
  `models[0]` がプレイ進行中の札（本文の `OnPlay`）でも使用中のポーション（`PotionModel.OnUseWrapper` が自分を積む）でも
  オーブ（`OrbCmd` が積む）でもなく、`declared` がちょうど 1 つのときのその通知。それ以外は `null`（どの通知の中かを
  推測しない）で、`name_unavailable_reason` に `card_in_play` / `potion_pushes_itself` / `orb_pushes_itself` /
  `no_declared_hook` / `several_declared_hooks` のどれか（`name` があれば `null`）。`scope` はその通知が回す列（`combat` = `Hook.IterateCombatHookListeners`、
  `combat_all` = `ICombatState.IterateHookListeners()`、`run` = `IRunState.IterateHookListeners(combat)`）。
- `remaining_listeners`: `name` が決まったとき、その通知の列を**いま読み直し**、`models[0]` より後ろで同じ通知を
  override している listener。行は `continuation_context` と同じで、山札の listener は `order: null` と `order_group`
  （山札の順を出さない）。`order` は `models[0]` の次を 0 とする位置。本体はその通知を始めたときに取った列を回すので、
  始めてから `models[0]` までの listener が足した・消した model の分は違いうる（選択そのものはまだ何も動かしていない）。
  `name` が `null`、`models[0]` が山札の listener（後ろの listener の集合が山札の順の一部になる）、列に `models[0]` が
  無い、`ModHelper` に hook の subscriber がいるときは `null`（`name` が `null` 以外の 3 つは `unavailable_reasons` も）。
- 公開の情報だけ: 選択を開いた model は画面で光る・プレイ中の札として見えるもの、listener は場に出ているパワー・
  レリック・ポーション・札で、山札の順は出さない。抽選の結果・乱数・山札の順には触らない。
- `await_chain`（schema 1.9.0）には、本体がその段で実際に回している列を出す。schema 1.14.0 で
  ドロー前の通常段・Late 段を扱う。`models[0]` が走るドロー前の段の `hook.remaining_listeners` にも、
  同じ停止中の列から得た結果を使う。読めなければ `null` と `remaining_listeners_unavailable_reason` を出す。
- 分からないとき（記録が無い、patch を当てられなかった、知らない種類の context・listener）は `known: false` と
  `unavailable_reasons`（文字列の配列）。warning は `choice_source`。
- Markdown は `Choice source: FromHand; models ENTROPY_POWER; hook AfterPlayerTurnStart (2 listeners left)` の 1 行
  （プレイ中の札は `card play SPLASH#15 (1/1)`、未知なら理由）。

出典（v0.114.0、`sts2-ae309f85`）: `CardSelectCmd` の各入口、`PlayerChoiceContext.ModelStack` / `PushModel`、
`BranchingPlayerChoiceContext`、`HookPlayerChoiceContext`、`GameActionPlayerChoiceContext`、`GenericHookGameAction`、
`PlayCardAction`、`Hook.AfterShuffle` / `AfterPlayerTurnStart` ほか、`CardModel.OnPlayWrapper`、`CombatManager.SetupPlayerTurn`、
`CardPileCmd.Shuffle`、`StratagemPower.AfterShuffle`、`EntropyPower.AfterPlayerTurnStart`、`Splash.OnPlay`。
契約試験は [`tests/ChoiceSourceContract`](../tests/ChoiceSourceContract/README.md)。

#### 選択を待つ処理の鎖（`choice_source.await_chain`、schema 1.9.0）

`choice_source` には、開いている選択の後に続く処理を、いま止まっている async の呼出しから読んだ `await_chain` が付く
（`cat12079801/sts2#1115`）。エントロピー（手番の初めの `AfterPlayerTurnStart` の通常の段）と計略（シャッフルの後の
`AfterShuffle`）の選択で、どの段のどの位置で止まっているか、その段の後に残る listener、シャッフルを起こしたドローの残り枚数・
手番の初めのドローか・自動プレイの予約か、手番の初めの後に続く段を、推測なしで決めるための入力。

MOD は `CardSelectCmd` の postfix で、入口が返した Task を記録に残す。state を作るときは、その Task から外へ、それを
`await` している async メソッドを 1 段ずつたどる（.NET 9 の `Task.m_continuationObject` が await している状態機械の box
〔SynchronizationContext を捕まえた await では `AwaitTaskContinuation.m_action` の先〕を指す）。各段では、その状態機械の
awaiter（`TaskAwaiter.m_task`）が内側の Task を指していることを確かめる。読むのはフィールドだけで、何も呼ばず、列挙子も
進めない。

```jsonc
"await_chain": {
  "version": 1,
  "known": true,
  "frames": [                                   // 内側から外へ。0 が選択を await しているメソッド
    { "index": 0, "type": "StratagemPower", "method": "AfterShuffle", "kind": null },
    { "index": 1, "type": "Hook", "method": "AfterShuffle", "kind": "hook",
      "awaiting": "AfterShuffle", "following": [], "player_id": "1", "context_index": 0, "model_index": 0,
      "listener": { "position": 0, "count": 41,
                    "remaining_listeners": [ { "order": 3, "kind": "relic", "model_type": "TheAbacus", "model_id": "THE_ABACUS", "owner_player_id": "1", "declared_by": "TheAbacus" } ] } },
    { "index": 2, "type": "CardPileCmd", "method": "Shuffle", "kind": "shuffle",
      "awaiting": "AfterShuffle", "following": [], "player_id": "1" },
    { "index": 3, "type": "CardPileCmd", "method": "ShuffleIfNecessary", "kind": "shuffle_if_necessary",
      "awaiting": "Shuffle", "following": [], "player_id": "1" },
    { "index": 4, "type": "CardPileCmd", "method": "DrawInternal", "kind": "draw",
      "awaiting": "ShuffleIfNecessary", "following": ["AddToHand", "AfterCardDrawn"], "player_id": "1",
      "from_hand_draw": true, "draws_requested": 5, "draw_index": 3, "remaining_draws": 2 },
    { "index": 5, "type": "CombatManager", "method": "SetupPlayerTurn", "kind": "setup_player_turn",
      "awaiting": "HandDraw", "following": ["AfterPlayerTurnStart"], "player_id": "1" },
    { "index": 6, "type": "CombatManager", "method": "RunAutoPrePlayPhase", "kind": "auto_pre_play_phase",
      "awaiting": "SetupPlayerTurn", "following": ["CheckForEmptyHand", "AfterAutoPrePlayPhaseEntered"], "player_id": "1" }
  ],
  "end": "no async method awaits CombatManager.RunAutoPrePlayPhase (other continuations: …)",
  "shuffle_origin": "draw"
}
```

- `frames`: 選択を待っている async メソッドを内側から外へ（最大 16 段）。どの段にも `index`・`type`（宣言した型の名前）・
  `method`（`<DrawInternal>d__21` なら `DrawInternal`）・`kind`。次の 8 つは `kind` と、止まっている await（`awaiting`）、
  その後にこのメソッドが続けて走らせる段（`following`、順に）と、`player_id`（そのメソッドの player 引数。
  `Hook.AfterShuffle` は `shuffler`）を持つ。`awaiting` / `following` はこの DLL の各 `MoveNext` の IL で
  `<>1__state` と await の対応を確かめた表による（表と内側の段が合わなければ理由を出す）。その他のメソッド（listener の本体、
  札の `OnPlay` など）は `kind: null` で型と名前だけ。`following` は表で後ろにある段を並べたもので、ループの繰り返しは
  含まない。`DrawInternal`・`AutoPlayFromDrawPile` がループで次の 1 枚に戻る分は `remaining_draws` /
  `remaining_reservations` で表す。

  | `kind` | メソッド | `awaiting` の値（`<>1__state` の順） |
  |---|---|---|
  | `hook` | `Hook.AfterPlayerTurnStart` | `AfterPlayerTurnStartEarly` / `AfterPlayerTurnStart` / `AfterPlayerTurnStartLate`（走っている段） |
  | `hook` | `Hook.AfterShuffle` | `AfterShuffle` |
  | `hook` | `Hook.BeforeHandDraw`（schema 1.14.0） | `BeforeHandDraw` / `BeforeHandDrawLate` |
  | `draw` | `CardPileCmd.DrawInternal` | `AfterPreventingDraw` / `ShuffleIfNecessary` / `AddToHand` / `AfterCardDrawn` |
  | `auto_play_from_draw_pile` | `CardPileCmd.AutoPlayFromDrawPile`（6 引数） | `ShuffleIfNecessary` / `AddToPlay` / `AutoPlay` |
  | `shuffle` | `CardPileCmd.Shuffle` | `AddToDrawPile` / `Wait` / `Tween` / `CustomScaledWait` / `AfterShuffle` |
  | `shuffle_if_necessary` | `CardPileCmd.ShuffleIfNecessary` | `ShuffleFtueCheck` / `Shuffle` |
  | `setup_player_turn` | `CombatManager.SetupPlayerTurn` | `AfterEnergyReset` / `BeforeHandDraw` / `AfterModifyingHandDraw` / `HandDraw` / `AfterPlayerTurnStart` |
  | `auto_pre_play_phase` | `CombatManager.RunAutoPrePlayPhase` | `SetupPlayerTurn`（手番の初めの処理の完了待ち）/ `CheckForEmptyHand` / `AfterAutoPrePlayPhaseEntered`（Early・通常・Late の 3 段） |

- `hook`: `context_index` はその呼出しの `choiceContext` が `contexts` の何番目か、`model_index` は走らせている
  listener（`<model>5__N`）が `models` の何番目か（無ければ `null`）。`listener` はその段が始まったときに本体が作った列
  （`CombatState.IterateHookListeners` の `List<AbstractModel>`。いま読み直した列ではない）から:
  `position` = 走っている listener の位置（0 始まり）、`count` = 列の長さ、`remaining_listeners` = その後ろで同じ段を
  override し、いま本体が走らせる（本体が順番に来たときに確かめる `CombatState.Contains` が真の）listener。行の形は
  `choice_source.hook.remaining_listeners` と同じで、`order` は次を 0 とする列の位置。段が始まったときに山札にあった札
  （とその付着物・エンチャント）は `order: null`・`order_group: "draw_pile_at_stage_start"`・`order_group_start`
  （その連続した塊の始まり）で、塊の中は山札の表示順（いまも山札にある札）、続いて uid の順に並べ直す（山札の順を出さない）。
  段の後に足された model はその段では走らないので含まない。後の段（Late など）の列は、その段が始まるときに作られるので
  出さない（変化で入った札も後の段の listener になりうる）。走っている listener 自身が段の初めに山札にあった、段の初めの山札を
  記録できなかった、`ModHelper` に hook の subscriber がいるときは `position`・`count`・`remaining_listeners` が `null` で、
  理由を出す。
- `Hook.BeforeHandDraw`（schema 1.14.0）は、選択を待つ listener フレームのメソッド・実体と、hook が積んだ
  モデル・context、および同じ戦闘・player・context の `CombatManager.SetupPlayerTurn` が hook を待つ位置を照合する。
  `Toolbox.BeforeHandDraw` ではさらにレリックの Owner・ドローする player・chooser の実体が一致することを確かめる。
  `player_id` は hook を実行する対象の player、`model_index` と `context_index` は `choice_source.models` と
  `contexts` の位置を指す。通常段で停止中の `following: ["BeforeHandDrawLate"]` は Late が未開始であることを示す。
  Late は開始時に独自の列を作り、Late で停止中の `following` は空。いずれも `remaining_listeners: []` は
  現在の段に残る有効な listener がいないことを示す。必要なフレーム・列・公開順を確認できないときは
  `remaining_listeners: null` と `await_chain.unavailable_reasons` を返す。発見は `Discovery.OnPlay` の呼出しをたどる。
- 手番の初めの選択（`setup_player_turn` の段がある）: 本体の `CombatManager.StartTurn` は、`SetupPlayerTurn` が選択で止まると
  （`HookPlayerChoiceContext.WaitForPauseOrCompletionWithoutAssigningTask` が止まりで戻る）先へ進み、`Hook.AfterSideTurnStart` と
  `OrbQueue.AfterTurnStart` を回してから `RunAutoPrePlayPhase` を作る。よって `auto_pre_play_phase` の段があれば、
  `AfterSideTurnStart` と `OrbQueue.AfterTurnStart` は済んでいる。その後は `SetupPlayerTurn` の残り、続いて
  `auto_pre_play_phase` の `following` の順に走る。
- `draw`: `from_hand_draw`（手番の初めのドローか）、`draws_requested`（`ceil(count)`）、`draw_index`（いま引いている
  ループの添字）、`remaining_draws`（まだ山札から取っていないドローの数。`ShuffleIfNecessary` の待ちでは今回の 1 枚を含む
  `draws_requested - draw_index`、`AddToHand` / `AfterCardDrawn` の待ちではそれより 1 少ない。`AfterPreventingDraw` の待ちは
  ドローが止められたので 0 で、`draws_requested`・`draw_index` は `null`）。手札が満杯・山札が空になれば本体は残りを
  打ち切る。
- `auto_play_from_draw_pile`: `count`・`position`（`top` / `bottom` / `random`）・`force_exhaust`、`reserve_index`
  （予約のループの添字。`AutoPlay` の待ちでは `null`）、`remaining_reservations`（まだ Play に移していない予約の数。
  `ShuffleIfNecessary` の待ちでは今回の 1 枚を含む）、`reservation_call_id`（`card_resolution_events` の
  `auto_play_reservation` の行の `call_id`。同じ context・所有者・引数で開いている記録がちょうど 1 つのとき）。
  予約した札そのもの・抽選の結果は出さない。
- `shuffle_origin`: 鎖に `shuffle` があるとき、そのシャッフルを起こした呼出し。`draw`（ドローの途中）、
  `auto_play_from_draw_pile`（山札からの自動プレイの予約の途中）、`if_necessary`（それ以外から `ShuffleIfNecessary`。
  `KiChant`・`ForegoneConclusionPower`）、`explicit`（`CardPileCmd.Shuffle` を直接。`Reboot`・`KiChant`・`BottledPotential`）。
  鎖が途中で切れて決められなければ `null`。`shuffle` が無ければ `null`。
- `end`: 鎖が止まった理由（どの async メソッドも await していない〔WhenAny などの別の継続は型の名前〕、複数が await
  している、`completed`、`depth limit 16`）。
- 公開の情報だけ: 段の名前・ループの添字・残りの枚数・引数は、札の本文と画面で見えたドロー・予約から決まる。山札の順・
  予約した札・乱数・抽選の結果には触らない。
- 分からないとき（入口の Task を記録できなかった、知らない状態、表と内側の段の食い違い、予約の記録が合わない、
  Task に await として登録された box が別の Task で止まっている〔`end` に `is not suspended on`〕）は
  `known: false` と `unavailable_reasons`（`frames` は読めた分。全体が読めなければ `null`）。`choice_source` の他の
  項目と `known` には影響しない。warning は `choice_source.await_chain`。
- Markdown は `Choice source:` の行の末尾に `awaited by hook AfterShuffle (1 listeners left) < shuffle <
  shuffle_if_necessary < draw (2 left, hand draw) < setup_player_turn < auto_pre_play_phase`（`kind` のある段だけ。
  無ければ足さない。未知なら理由）。

出典（v0.114.0、`sts2-ae309f85`）: `Toolbox.BeforeHandDraw`、`Discovery.OnPlay`、`Hook.BeforeHandDraw`
（`<BeforeHandDraw>d__39.MoveNext` の状態 0 / 1、`<>7__wrap1`・`<model>5__3`）、
`Hook.AfterPlayerTurnStart` / `AfterShuffle`（`<AfterPlayerTurnStart>d__59` /
`<AfterShuffle>d__76` の `<>7__wrap1`・`<model>5__3`）、`Hook.IterateCombatHookListeners`（`<>7__wrap1`）、
`CombatState.IterateHookListeners`（`<IterateHookListeners>d__74` の `<>7__wrap1` = `List<AbstractModel>.Enumerator`、
`Contains`）、`CardPileCmd.DrawInternal`（`<drawsRequested>5__6`・`<i>5__7`・`fromHandDraw`）・`AutoPlayFromDrawPile`
（`count`・`<i>5__4`・`position`・`forceExhaust`）・`Shuffle`・`ShuffleIfNecessary`、`CombatManager.SetupPlayerTurn` /
`RunAutoPrePlayPhase` / `StartTurn`、`EntropyPower.AfterPlayerTurnStart`、`StratagemPower.AfterShuffle`。段の初めの山札は、
`Hook.AfterPlayerTurnStart` / `AfterShuffle` / `BeforeHandDraw` の間だけ、`<IterateHookListeners>d__74.MoveNext` の最初の呼出しの前に読むだけの
Harmony の prefix で記録する（列を作るのはその呼出し）。契約試験は [`tests/ChoiceSourceContract`](../tests/ChoiceSourceContract/README.md)。

#### 戦闘の試行と choose の識別（schema 1.14.0）

単独・マルチの `battle.attempt_identity` は `{known: true, attempt_id: A}` を公開する。A は MOD の起動セッション
（`CombatRecorder.SessionId`）と `CombatManager.CurrentCombatId.Value` の十進表記を `/` で結んだ文字列。
ログの初行前から取得でき、選択中と解決後の通常 `battle` を結べる。単独の `battle.combat_log.combat_id` は
従来どおり戦闘番号の文字列で、記録前は `null`。生きた試行を確認できない battle にも
`{known: false, attempt_id: null, unavailable_reasons: [...]}` を出す。

戦闘中 choose の `card_select.decision_context.choice_identity` と対応する `battle.combat_log.rows[]` の
`kind: "selection"`・`selector: "FromChooseACardScreen"` に `{known: true, attempt_id: A, selection_id: S}` を出す。
S は A と `CardSelectCmd.FromChooseACardScreen` を呼んだ時点の MOD の連番 `OpenCardSelection.Sequence` を `/` で結んだ文字列。
A と S は等値比較に使う。ローカル chooser・試行・入口・候補数・順・各カードの参照が一致する保留中の記録が 1 件なら、
画面の `choice_source` と `decision_context` が同じ記録を読む。カード行の `index` は画面上の holder の位置。
対応する記録が無い・複数ある・holder を読めない・読取中に記録や試行が閉じた場合、`known: false` と欠けた ID の
`null`、非空の `unavailable_reasons` を出す。`attempt_id` が分かる場合は出す。opener や await の既知性はそれぞれの欄に従う。

確定行の `chooser_player_id` と `opened_at_seq` は呼出し時に記録する。`screen_observed: true` は MOD が画面を
照合したことを示す。その記録で観測した候補と返った実個体を参照で照合し、`offered` と `chosen` に同じ UID を載せる。
対応が不明なカードは `uid: null` と行の `unavailable_reasons` を出す。空の成功は `chosen: []` と `skipped: true`。
0 候補の早期 return・取消・失敗は確定行を作らない。実呼出しの結果を受け取った時点で、元の試行が生きていてログがまだ
その試行を保持していれば追記する。終了後の `ended_combat.combat_log` は保存済みの値を使う。行の順と保持範囲は
`seq`・`first_seq`・`next_seq`・`since_truncated` で確認する。

出典（v0.114.0、`sts2-ae309f85`）は `CombatManager.SetUpCombat` / `CurrentCombatId` / `DebugOnlyGetState` /
`IsCurrentLiveCombat` / `EndCombatInternal` / `CancelCombat`、`CombatTurnState..ctor`、`CardSelectCmd.FromChooseACardScreen`、
`NChooseACardSelectionScreen.ShowScreen` / `CardsSelected`。契約試験は [CombatLogContract](../tests/CombatLogContract/README.md)。

#### 選択の文脈（`decision_context`、schema 1.10.0）

すべての選択画面（`hand_select`、`card_select`〔choose・grid・デッキの画面〕、`bundle_select`、`relic_select`）に、
その画面を開いた入口と、誰が開いたかを出す。戦闘外の画面にも付ける。

```jsonc
"decision_context": {
  "version": 1,
  "known": true,
  "screen": "deck",                      // hand / choose / combat_pile / simple_grid / deck / bundle / relic（他の grid は unknown）
  "in_combat": false,
  "selector": "FromDeckForUpgrade",      // 画面を出した入口（CardSelectCmd / RelicSelectCmd のメソッド）
  "outer_selectors": [],                 // 同じ選択の外側の入口（FromDeckForRemoval → FromDeckGeneric など。同じ名前の多重定義も入る: FromCombatPile の 4 引数の版は 5 引数の版に渡すので ["FromCombatPile"]）
  "chooser_player_id": "1",
  "opener": {
    "kind": "rest_site_option",          // relic / card / potion / power / event / enchantment / affliction / monster / model / rest_site_option / other
    "model_type": "SmithRestSiteOption",
    "model_id": null,                    // モデルの型なら ModelDb.GetEntry(型)（= Id.Entry）
    "method": "OnSelect",
    "call_stack": ["SmithRestSiteOption.OnSelect", "RestSiteRoom.…"]
  },
  "opened_at_combat_log_seq": null,      // 戦闘中なら、開いたときの combat_log.next_seq
  "choice_source": null                  // 戦闘中は画面の choice_source と同じもの（await_chain で段階・ドローの残り）
}
```

- 入口の記録: 戦闘中の 8 つの入口は `choice_source` と同じ prefix（`McpMod.ChoiceSource.cs`）、`PlayerChoiceContext` を取らない
  入口（`FromDeckForUpgrade` / `FromDeckForTransformation` / `FromDeckForEnchantment`〔3 つの多重定義〕/ `FromDeckForRemoval` /
  `FromDeckGeneric` / `FromChooseABundleScreen` / `RelicSelectCmd.FromChooseARelicScreen`）は別の読むだけの prefix・postfix
  （Harmony ID `com.sts2mcp.decisioncontext`。player を context の代わりにする）。state を作るときは、ローカル player・
  同じ戦闘（戦闘外なら戦闘の無い記録）・その画面を出す入口で照合する。戦闘中 choose は `choice_source` と同じ一意に照合した記録を使う。
  レリック選択も[表示中の候補参照を使って一意に照合する](#relic_select--relic-choice-overlay)。その他の画面は条件に合う最新の記録を使う。
- `opener`: 入口が呼ばれたときの呼出し履歴（`System.Diagnostics.StackTrace`）でいちばん近いゲームのフレーム。async メソッドの
  同期の部分は呼んだ側のスタックで走るので、レリックの `AfterObtained`・イベントの選択肢・休憩所の `OnSelect`・札の `OnPlay`・
  パワーの通知がそこにある。コンパイラが作る状態機械・ラムダのフレームは元のメソッドの名前にする。MOD・Harmony・ランタイム・
  選択の命令自身のフレームは飛ばす（Harmony が patch したゲームのメソッドも動的メソッドになるので出ない）。JIT が
  インライン化したフレームはスタックに無いので、そのときは次に近いフレームになる。`call_stack` は内側から最大 6 つ。
  ゲームのフレームが無ければ `kind: null` と理由（`known: false`）。
- 記録の戦闘は進行中の戦闘（`CombatManager.IsInProgress` のときの combat state）。戦闘後の報酬の画面（まだ `CombatRoom` で、
  プレイヤーの creature は終わった戦闘を指したまま）でレリックの取得が開くデッキの選択（Astrolabe・EmptyCage・PaelsTooth など）は
  戦闘外の選択として扱う。
- 記録が無い・合わない（`choice_source` と同じ条件）ときは `known: false` と `unavailable_reasons`。warning は `decision_context`。
- 戦闘中の選択が終わると、`combat_log` に `kind: "selection"` の行（選んだもの・skip）を書く（上の表）。
- Markdown は `Decision context: FromDeckForUpgrade; opener rest_site_option SmithRestSiteOption.OnSelect` の 1 行。

出典は v0.114.0 `sts2-ae309f85` の `CardSelectCmd.FromDeck*` / `FromChooseABundleScreen` / `FromChooseACardScreen` / `FromSimpleGrid*` /
`FromCombatPile` / `FromHand*`、`RelicSelectCmd.FromChooseARelicScreen`、`NDeckCardSelectScreen` / `NDeckUpgradeSelectScreen` /
`NDeckTransformSelectScreen` / `NDeckEnchantSelectScreen`、`ModelDb.GetEntry`。契約試験は [`tests/CombatLogContract`](../tests/CombatLogContract/README.md)。

#### 選択候補の個体（`combat_instance`、schema 7）

戦闘中（`CombatManager.IsInProgress` で combat state が取れる間）の選択画面の候補行（`card_select` の grid・choose、
`hand_select`、戦闘中に開いた `card_reward`）に、その候補がどの個体かを示す `combat_instance` を付ける（`cat12079801/sts2#1019`）。
行の `index` と画面の識別（`screen_type` / `mode`）はそのまま。戦闘外の画面の行には付けず、形も変えない。

```jsonc
"combat_instance": { "source": "pile", "pile": "Draw", "uid": "STRIKE_IRONCLAD#3", "unavailable_reasons": {} }
"combat_instance": { "source": "detached", "pile": null, "values": { /* 下記 */ }, "unavailable_reasons": {} }
```

- 所有者の全パイル（`Player.Piles`）を参照の一致で数え、**戦闘のパイル（Hand / Draw / Discard / Exhaust / Play）のちょうど1つ**に
  あれば `source: "pile"`。`pile` はそのパイル、`uid` はそのパイルの行と同じ uid（手札・パイルと共通の registry）。
  効果の入力はそのパイルの行で読む（`values` は付けない）。
- どの戦闘のパイルにも無ければ `source: "detached"`（3 択の生成候補など）。uid は**発行しない**。デッキなど戦闘外のパイルにある札は
  `pile` にその名前（`"Deck"`）、どこにも無ければ null。`values` に、候補の `CardModel` から直接読んだ効果の入力を出す:
  `id`、[戦闘カードの詳細](#戦闘カードの詳細追加schema-4)の全項目（`type` / `target_type` / `is_upgraded` / `is_upgradable` / `tags` /
  `affliction` / `local_ethereal` / `enchantment` / `dynamic_vars`）、[札の効果の入力](#札の効果の入力schema-7)の全項目
  （単ターンの保留・Sly の期限、リプレイ回数、Mad Science のライダー）、`upgrade_level` / `max_upgrade_level`、
  `local_keyword_ids` / `keyword_ids`、`exhaust_on_next_play`、`energy_cost`（パイルが無いので `with_all_modifiers` は null と
  `detached_preview_context`。[Energy Cost Object](#energy-cost-object追加schema-4)）、`star_cost_state`、`unavailable_reasons`。
  合法な対象・使用可否（`can_play`）・対象別のプレビュー・強化結果は detached の候補では評価しない。
- 戦闘中の choose・grid の行に以前からある行の `uid` は、その個体の registry の uid（パイルに入った後も同じ値）。
  ただし detached の間はどのパイルの行にも無いので、パイルの行への参照として使わない（参照は `source: "pile"` の `combat_instance.uid` だけ）。
  choose の行に以前からある `can_play` / `unplayable_reason` は表示用の既存の値で、detached の候補の評価には使わない。
- 2つ以上のパイルにある札は対応付けず、`source` / `pile` を null にして理由 `ambiguous: in N piles (…)` と warning。
  所有者・パイルが読めなければ同じく null と理由。
- 読むだけ: パイル・札を動かさず、複製・プレイ・フック・乱数を使わない（`Player.Piles` の getter はデッキの配列を一度だけ作って持つ）。
- Markdown は候補の行の下に `  - instance: Draw `STRIKE_IRONCLAD#3`` / `  - instance: detached, values in JSON` /
  `  - instance: unknown (理由)` の1行。

選ばれた候補の取得後の効果は、ready な戦闘 state のパイルの行で（uid で）照合する。
出典（v0.114.0、`sts2-ae309f85`）: `CardModel.Owner` / `Pile`、`Player.Piles`、`PlayerCombatState.AllPiles`、`CardPile.Cards` / `IsCombatPile`、
`AttackPotion.OnUse`（`CardFactory.GetDistinctForCombat` の候補を `CardSelectCmd.FromChooseACardScreen` に渡す）。
[CombatUpgradePreviewContract](../tests/CombatUpgradePreviewContract/README.md)

#### 隠れている選択画面（`screen_visible` / `hidden_by` / `reveal_on_action`、追加、schema 4）

選択画面は overlay stack の一番上にあっても見えていないことがある。`state_type` は `card_select` のまま、
戦闘室で地図が重なっている場合も、grid と choose の両方に次を出す。

| 項目 | 型 | 意味 |
|---|---|---|
| `screen_visible` | bool | 画面（grid 画面は `_grid` も）が表示されているか（`Visible` と `IsVisibleInTree`。choose 画面は覗き見中でないことも含む） |
| `hidden_by` | string \| null | 見えていない理由。`map`・`peek`・`capstone`・`unknown`。見えていれば `null` |
| `reveal_on_action` | bool | `select_card` / `confirm_selection` / `cancel_selection` が、押す前に覆いを外すか |

ゲーム側の仕組み（v0.114.0 のデコンパイル）:

- `NOverlayStack.Push` は、`StackIsCovered`（`NMapScreen.Instance.IsOpen` か `NCapstoneContainer.InUse`）のときに
  積んだ画面の `AfterOverlayHidden` を呼び、画面を `Visible = false` にする。マップの `Opened` シグナルは
  `NOverlayStack.HideOverlays` につながっていて、開いている選択画面も同じく隠れる
- 例外: `NDeckCardSelectScreen`（除去などのデッキ選択）は `AfterOverlayShown` / `AfterOverlayHidden` を override して base を呼ばず、`_closeButton` の有効・無効だけを切り替える。そのためマップの下にあっても `Visible` が落ちず、`screen_visible: true`・`hidden_by: null` になる。`select_card` / `confirm_selection` はマップを閉じずにその下で押し、`cancel_selection` は `_closeButton` が無効なので error になる
- 矢印で閉じる経路は `Close(animateOut: true)` なので、閉じる演出（最長約 0.35 秒）の間は `NMapScreen.Visible` が true のまま残る。この間、部屋の state が `map` を返すことがある（sts2 の MCP_ISSUES に未解決として記録）
- マップの左下の戻る矢印は `NMapScreen._backButton`（`NBackButton`）。押すと `OnBackButtonPressed` → `NMapScreen.Close`
  → `Closed` シグナル → `NOverlayStack.ShowOverlays` → `AfterOverlayShown` で画面が戻る。この矢印は `NMapScreen.Open` で
  `ActFloor > 0` のときだけ有効になる
- 戦闘中は画面の `NPeekButton`（`_peekButton`）の覗き見で grid（choose は札の列）が隠れる。戻すのは `SetPeeking(false)`
- `NCapstoneContainer.Open`（デッキの一覧など）も `HideOverlays` を呼ぶ

`hidden_by` の判定の順は `capstone` → `map` → `peek` → `unknown`。`reveal_on_action` が true になるのは、
`map` でマップの戻る矢印が有効かつ `IsTraveling` でないとき、または `peek` のとき。

`reveal_on_action` が true のとき、選択の 3 つの action は先に覆いを外してから続ける。マップは戻る矢印の
`ForceClick`（人がクリックしたのと同じ `Released` → `OnBackButtonPressed` の経路）、覗き見は `SetPeeking(false)`。
それぞれ 1 回までで、外したものを結果の `revealed`（`["map"]`・`["peek"]`・`["map", "peek"]`）に出す。
外しても見えなければ、もう押さずに error を返す。`select_card` は index と候補一覧を先に確かめ、
誤った index ではマップを閉じない。`confirm_selection` / `cancel_selection` は覆いを外してから押すので、押下が
失敗してもマップは閉じたままになる。`reveal_on_action` が false の隠れた画面では、何も押さずに error を返す。

マップを閉じると、その下の部屋（イベント・ショップなど）が見える。選択を終えたら、ふだんどおりその部屋を
出る（`proceed` など）とマップがまた開く。

この状態は、マップを開いたまま開発コンソールで `relic add`（取得時に選択画面を開くレリック）を送ると起きる
（2026-11-16 の検証用ランで観測）。人がトップバーのマップ（`NTopBarMapButton.OnRelease` → `NMapScreen.Open`）を
開いても、開いている選択画面は隠れる。API だけで操作するふだんのランでこの状態になるかは未確認
（`RelicCmd.Obtain` は `AfterObtained` まで await を挟まず、`CardSelectCmd` → `ShowScreen` が `Push` するので、
部屋で取ったレリックの選択画面はマップを開く前に積まれる。ただし全経路は確かめていない）。

山札由来の `NCombatPileCardSelectScreen` は、grid の比較キー（Rarity・Title・Id）が
等しい極大区間ごとに `CardModel.CompareTo == 0` の同値類に分ける。
各同値類が占める位置へ uid の ordinal 順で配り直し、離れた同値札の引く順も意図して隠す。
行の uid・選択印と `select_card.index` のクリック先は、同じ正規化した候補一覧で対応する。
比較キーの取得・比較に失敗した場合は `cards: null` と `card_select.cards` の warning を返す。

During a live combat with an available combat state, grid selection rows (`cards[]`) also carry
`uid`, using the same per-card-instance registry as the combat hand and piles. This includes
combat-pile selection grids. Markdown displays the uid after the row index, as in the hand.
Outside combat, `uid` is omitted. `preview_cards` do not carry uids. Combat choose-a-card rows are
described below. Selection actions still use `index`.

同じ戦闘中の grid 行には `exhaust_on_next_play` も含む。
意味・例外時の扱い・ゲーム側の出典は [次回プレイ時の廃棄フラグ](#次回プレイ時の廃棄フラグ追加schema-3) を参照。
`energy_cost` も同じ条件で含む。値・修正一覧・読取失敗の契約は
[Energy Cost Object](#energy-cost-object追加schema-4) を参照。

```jsonc
{
  "state_type": "card_select",
  "card_select": {
    "screen_type": "transform",  // transform, upgrade, enchant, select, simple_select, choose
    "prompt": "Choose 2 cards to Transform.",
    "cards": [
      {
        "index": 0,
        "id": "STRIKE_R",
        "name": "Strike",
        "type": "Attack",
        "cost": "1",
        "star_cost": null,       // Regent star cost as string, null if N/A
        "description": "Deal 6 damage.",
        "rarity": "Common",
        "is_upgraded": false,
        "selected": false,       // in the screen's own selection set (grid screens only)
        "keywords": [ /* Keyword Objects */ ]
      }
    ],
    "selected_count": 0,         // how many cards the screen currently holds selected
    "required_count": 2,         // the N of a "choose N" prompt; null when a range is accepted
    "min_select": 2,             // the two ends of that range (equal when required_count is set)
    "max_select": 2,
    "preview_showing": false,    // true when the preview panel is up (step two, see below)
    "can_confirm": false,        // true when confirm button is available
    "can_cancel": true,          // true when close/cancel button is available
    "screen_visible": true,      // false when the screen is hidden (under the map, peeking, ...)
    "hidden_by": null,           // "map" | "peek" | "capstone" | "unknown" | null
    "reveal_on_action": false    // selection actions first undo the cover (map back button / peek)

    // For "choose" type: picking is immediate (no confirm needed).
    // can_skip indicates if a skip button exists.
  },
  "run": { ... },
  "player": { ... }
}
```

#### 戦闘中の choose-a-card（追加、schema 4）

`screen_type: "choose"` の `cards[].index` は `select_card` が押す holder 列
（`FindAllSortedByPosition<NGridCardHolder>`）の位置。`CardModel` の無い holder は行を出さず位置を詰めない
（warning `card_select.cards[<index>]`）。`select_card` はその index を覆いを外す前に拒否する。

`CombatManager.IsInProgress` で combat state が取れる間（3 択ポーションなどの選択画面）は、候補の各行に
手札と同じ読取で次を付ける。候補は `CardFactory.GetDistinctForCombat` → `CombatState.CreateCard` で作られた実個体で、
選ばれると同じ個体が `SetToFreeThisTurn` → `CardPileCmd.AddGeneratedCardToCombat` で手札（満杯なら捨て札）に入る
（`AttackPotion` / `SkillPotion` / `PowerPotion` / `ColorlessPotion.OnUse`）。

| キー | 読み方 |
|---|---|
| `uid` | `GetStableCardUid`（手札・パイルと共通の registry。選択後のパイルでも同じ uid） |
| `type` / `target_type` / `is_upgraded` / `is_upgradable` / `tags` / `affliction` / `local_ethereal`（呪詛の札だけ） / `enchantment` / `dynamic_vars` | `AttachCardDetails`（[戦闘カードの詳細](#戦闘カードの詳細追加schema-4)） |
| `can_play` / `unplayable_reason` | `AttachCardPlayability`（`CardModel.CanPlay(out reason, out _)`）。details の `unavailable_reasons` に理由を足す |
| `exhaust_on_next_play` | `CardModel.ExhaustOnNextPlay` |
| `energy_cost` | `BuildCardEnergyCostState`（[Energy Cost Object](#energy-cost-object追加schema-4)） |
| `star_cost_state` | [Star Cost State Object](#star-cost-state-object追加schema-4) |
| `continuation_listeners` | 候補自身・その affliction・enchantment が下記 4 通知を override していれば `{notification, kind, model_type, model_id, declared_by}`。無ければ `[]`、読めなければ `null` |
| `retain_this_turn` / `single_turn_retain` / `sly_this_turn` / `single_turn_sly` / `base_replay_count` / `extra_replay_this_turn` / `enchanted_replay_count`（Mad Science は `tinker_time_rider`） | `AttachCardDetails`（[札の効果の入力](#札の効果の入力schema-7)、schema 7） |
| `combat_instance` | [選択候補の個体](#選択候補の個体combat_instanceschema-7)（schema 7。生成候補は `detached` と `values`） |

値は**選択前**の候補のもの。`cost` / `energy_cost` を 0 に加工しない（無料化は選択の後）。
候補はまだ戦闘のパイルに無いため `CardModel.CombatState` が null で、`CardEnergyCost.GetWithModifiers` は
global のフック（`Hook.ModifyEnergyCostInCombat`）を適用しない。よって候補の `with_all_modifiers` と `can_play` の
コスト判定は local の修正までの値で、手札に入った後の値と違いうる。手札での値は選択後の state で読む。
これを機械的に読み分けられるよう、choose の候補の `energy_cost` にだけ `global_modifiers_applied`
（`CardModel.CombatState != null`。候補では通常 `false`、読めなければ `null`）を付ける。
`false` の行の `with_all_modifiers` は `with_local_modifiers` と同じ範囲の値で、手札の行の同名キーと同じ意味ではない。

画面には戦闘中のほかの選択画面と同じく `battle` が付き（[戦闘中の選択画面の battle](#戦闘中の選択画面の-battleschema-140)）、
同じ条件で `card_select.continuation_context` に選択後の継続で通知を受ける listener を出す。

この欄は**戦闘中のすべての choose 画面**に付く（3 択ポーションのほか、発見系の札・豊穣・知識の呪いなど敵の手番に出る画面も）。
MOD は画面を開いた親の操作を区別しない。4 通知はポーション（`AttackPotion` などの `OnUse` → `OnUseWrapper`）の継続の定義で、
どの画面の継続かと、どの通知が実際に続くかはクライアントが自分の送った親の操作から決める
（例: 札の効果の choose では `after_potion_used` は起きない）。

```jsonc
"continuation_context": {
  "version": 1,
  "known": true,
  "should_skip_combat_effect": false,   // CombatManager.ShouldSkipCombatEffect（true なら戦闘の通知は誰にも届かない）
  "notifications": {
    "after_card_entered_combat":       { "listener_count": 31, "listeners": [ /* rows */ ] },
    "after_card_generated_for_combat": { "listener_count": 31, "listeners": [] },
    "after_potion_used":               { "listener_count": 44, "listeners": [
      { "order": 13, "model_type": "BeltBuckle", "model_id": "BELT_BUCKLE", "declared_by": "BeltBuckle",
        "kind": "relic", "owner_player_id": "1" } ] },
    "after_hand_emptied":              { "listener_count": 31, "listeners": [] }
  }
}
```

- 4 通知は本体の解決順（`CardPileCmd.AddGeneratedCardsToCombat` / `Add` の `Hook.AfterCardEnteredCombat` →
  `Hook.AfterCardGeneratedForCombat` → `PotionModel.OnUseWrapper` の `Hook.AfterPotionUsed` → `CombatManager.CheckForEmptyHand` の
  `Hook.AfterHandEmptied`）。`after_potion_used` は `IRunState.IterateHookListeners(combat)`（デッキの札・enchantment が先頭）、
  他は `ICombatState.IterateHookListeners()` の列（`Hook.IterateCombatHookListeners` と同じ列）。
- `listener_count` はその列の全件、`listeners` はそのうち該当の hook を `AbstractModel` の既定（何もしない）から
  override している型だけ。`order` は列の中の位置（0 始まり）、`declared_by` は実装を宣言した型。
  判定はリフレクションだけで、hook を呼ばない。同じ ID の複数行も潰さない。
- **山札にある listener 同士の順序は非公開。** 列は各 player の `PlayerCombatState.AllPiles`（手札・山札・捨て札・廃棄札・Play）を
  札ごとに並べるので、山札の札（とその affliction・enchantment）の位置は引く順そのものになる。そのため、
  札（または付属効果の親の札）が山札にある行は `order: null` とし、代わりに `order_group: "draw_pile"`、
  `order_group_start`（その player の山札のまとまりが列の中で始まる位置）、`order_group_owner_player_id` を出す。
  行の並びも山札の表示順（`OrderPileCardsForDisplay`。`Rarity` → `CardModel.CompareTo` → uid）に並べ替え、付属効果は親の札の直後に置く。
  他の player の山札も同じ。山札より前・後ろの行の `order` は公開の件数（山札の枚数と付属効果の数を含む）から決まるのでそのまま出す。
  山札の中の listener が実際にどの順で通知を受けるかは分からないので、利用側は順序に依存しない（可換な）場合だけ扱う。
- 行の識別: `kind` は `power` / `relic` / `potion`（`slot`）/ `orb` / `card`（`uid` と `pile`）/ `affliction` / `enchantment`
  （`parent_uid` と `parent_pile`）/ `monster` / `modifier` / `badge` / `run_model` / `dominion` / `achievement`。
  power と monster は所有者の `combat_id` と、敵なら `entity_id`、プレイヤーなら `player_id`（power は `owner_` 接頭辞）。
  relic / potion / orb は `owner_player_id`。戦闘のパイルに無いデッキの札（run scope）は戦闘 uid を発行せず
  `pile: "Deck"` と `deck_index`（`Player.Deck.Cards` の位置）。
- 未選択の候補はまだどの列にも無い。選ばれた候補が加わる分は各行の `continuation_listeners` で読む。
- 通知の条件に要る内部状態（留め具の `_dexterityApplied` など）は既存の公開値（`relics[].combat_state` など）で読む。
  この欄は listener の列であり、通知の結果を計算しない。
- 公開状態に結べない種類の listener があれば `known: false` と `unavailable_reasons`（文字列の配列）。
  他の MOD が `ModHelper` に hook の subscriber を登録しているときは、その subscriber が足す MOD 製の model を
  公開状態に結べないので、列挙せず `known: false`（`notifications` なし）。delegate を呼ばないことの保証ではない
  （同じ GET の可否判定 `CanPlay` → `Hook.ShouldPlay` などの問い合わせの hook が、列挙の中でその delegate を呼びうる）。
  読取失敗も同じく `known: false` で、warning `card_select.continuation_context`。
- Markdown は `Continuation listeners: after_card_entered_combat=N, …` の 1 行（未知なら理由）。

戦闘外の choose（イベントの報酬など）は従来どおり `BuildCardInfo` の行だけで、`battle` も付けない。
GET では選択・無料化・カードの追加・抽選と、通知の hook（`After…`）の呼び出しをしない。`AttachCardPlayability` の `CanPlay` は
手札・パイルの行と同じ読取で、可否の問い合わせの hook（`Hook.ShouldPlay`）を通る。追加だけなので版は上げていない（schema 4 のときの追加）。旧 MOD の欠落は未観測として扱う。
出典は `sts2-ae309f85` の各ポーションの `OnUse`、`CardFactory.GetDistinctForCombat`、`CombatState.CreateCard` /
`IterateHookListeners`、`RunState.IterateHookListeners`、`Hook.IterateCombatHookListeners` / `AfterCardEnteredCombat` /
`AfterCardGeneratedForCombat` / `AfterPotionUsed` / `AfterHandEmptied`、`CardModel.CombatState` / `CanPlay`、
`CardEnergyCost.GetWithModifiers`、`ModHelper.IterateAllCombatStateSubscribers` / `IterateAllRunStateSubscribers`。
契約試験は [`tests/ChooseCardContract`](../tests/ChooseCardContract/README.md)。

**Deck screens with a preview have two steps.** Cards are picked first; then a preview panel opens — by itself once
`max_select` is reached, or when `confirm_selection` presses the screen's own confirm — and only the
preview's own confirm applies the selection. `selected` comes from the screen's selection set, not from the
grid highlight, so it stays `true` during the preview (the game drops the highlight there but keeps the card).
Simple and combat-pile grid screens instead follow their game preferences: manual confirmation
applies the selection, or selecting enough cards completes immediately without a preview.
Choose-a-card picks immediately. Do not assume every grid screen needs two confirmations.

### `bundle_select` — Card Bundle Selection Overlay

Choose between bundles of cards (e.g. from Scroll Boxes relic).

```jsonc
{
  "state_type": "bundle_select",
  "bundle_select": {
    "screen_type": "bundle",
    "prompt": "Choose a bundle.",
    "screen_visible": true,
    "hidden_by": null,
    "reveal_on_action": false,
    "selectable_indices": [0],
    "selected_bundle_index": null,
    "standard_solo": true,
    "bundles": [
      {
        "index": 0,
        "card_count": 3,
        "cards": [
          {
            "index": 0,
            "id": "UPPERCUT",
            "name": "Uppercut",
            "type": "Attack",
            "cost": "2",
            "star_cost": null,   // Regent star cost as string, null if N/A
            "description": "Deal 13 damage. Apply 1 Weak. Apply 1 Vulnerable.",
            "rarity": "Uncommon",
            "is_upgraded": false,
            "keywords": [ /* Keyword Objects */ ]
          }
        ]
      }
    ],
    "preview_showing": false,
    "preview_cards": [ /* Card Objects — shown when a bundle is selected */ ],
    "can_cancel": false,
    "can_confirm": false
  },
  "run": { ... },
  "player": { ... }
}
```

Schema 3.2.0 の束選択では、以下の状態を公開する。

| 欄 | 型 | 判定 |
|---|---|---|
| `screen_visible` | bool | 生きた `NChooseABundleSelectionScreen` が `NOverlayStack.Peek()` と `ActiveScreenContext.GetCurrentScreen()` の両方に一致し、一覧では `%BundleRow`、プレビューでは `%BundlePreviewContainer` とその `%Cards` がツリー上で見える。地図・capstone・モーダル・カード詳細・ランのサブメニュー等が入力を覆う場合や、覗き見中、表示判定に必要なノードの読取失敗では false。 |
| `hidden_by` | string または null | `map`、`capstone`、`peek`、`unknown` のいずれか。前面では null。 |
| `reveal_on_action` | bool | 常に false。束操作は覆いを閉じずに拒否する。 |
| `selectable_indices` | int[] | 前面の未選択一覧にある、ツリー上で見えて有効な `NCardBundle.Hitbox` の公開 index。覆い、プレビュー、選択状態の読取失敗、完了済みでは空配列。個々の hitbox の可否は `bundles` の内容・並び・index に影響しない。 |
| `selected_bundle_index` | int または null | `_selectedBundle` と候補ノードの参照が一致した位置。未選択・読取不能・参照が候補に無い場合は null。 |
| `preview_showing` | bool | `%BundlePreviewContainer.Visible` の局所フラグ。前面性は `screen_visible` で確認する。 |
| `can_confirm` / `can_cancel` | bool | 前面のプレビューで選択中の束が同定でき、`_completionSource.Task` が未完了で、該当の `%Confirm` / `%Cancel` がツリー上で見えて有効。 |
| `standard_solo` | bool | `RunState.GameMode == GameMode.Standard`、`IsCustomGame == false`、`Players.Count == 1` のすべてを満たす。 |

`decision_context` は開いた入口、元の効果、選んでいる本人を照合するために使う。巻物箱（`SCROLL_BOXES`）は `ScrollBoxes.AfterObtained` から `CardSelectCmd.FromChooseABundleScreen` を呼ぶ。選択はプレビューを開き、取消は選択を取り消して一覧に戻る。確定後は `ScrollBoxes.AfterObtained` が選んだ束の札をデッキに順次追加するので、全札の追加と戻り先は独立した次の GET で確かめる。

### `relic_select` — Relic Choice Overlay

The choice screen opened by `RelicSelectCmd.FromChooseARelicScreen`. A press submits a choice to the game.

```jsonc
{
  "state_type": "relic_select",
  "relic_select": {
    "prompt": "Choose a relic.",
    "relics": [
      {
        "index": 0,
        "id": "PEAR",
        "name": "Pear",
        "description": "Upon pickup, raise your Max HP by 10.",
        "rarity": "Uncommon",
        "keywords": [ /* Keyword Objects */ ],
        "vars": { "MaxHp": 10 }
      }
    ],
    "can_skip": true,
    "candidates_complete": true,
    "decision_context": {
      "version": 1,
      "screen": "relic",
      "selector": "FromChooseARelicScreen",
      "chooser_player_id": "1",
      "in_combat": false,
      "known": true,
      "origin_room": { "room_type": "event", "event_id": "NEOW" },
      "opener": { "kind": "verification_scenario", "case": "A", "method": "setup_relic_select" }
    }
  },
  "run": { ... },
  "player": { ... }
}
```

- `relics[].index` は従来の `select_relic` が押す holder の 0 始まりの添字。非表示または model を欠く holder の行は省き、後続の index に欠番を残す。
  `NChooseARelicSelection._Ready` が `RelicRow` に作る全 holder が表示中・有効で、列の順に `FromChooseARelicScreen` の未完了の候補と
  同じ現物を指すとき、`candidates_complete: true`。照合は selector・ローカル選択者・同じ戦闘（戦闘外では双方なし）も確認する。
  `RelicSelectCmd.FromChooseARelicScreen` は受け取った候補参照を `NChooseARelicSelection.ShowScreen` に渡す。採取ハーネスは可変個体を渡す。
  候補不足・不一致・複数の一致などは `candidates_complete: false` と `candidates_unavailable_reason` を返し、選択もスキップも拒否する。
- `can_skip` は `SkipButton` がツリー上で表示中かつ有効なら true、非表示または無効なら false。
  ボタンがないか読み取れないときは null と `can_skip_unavailable_reason`。スキップ時は押下直前に再確認する。
- `decision_context.origin_room` は選択開始時の `RunState.CurrentRoom`。部屋種別を `room_type` に出し、実際の `EventRoom` なら
  `CanonicalEvent.Id.Entry` を `event_id` に出す。実際の `RestSiteRoom` は `room_type: "rest_site"`。
  `opener` は呼出元を示す別の値。未照合は `known: false` と `unavailable_reasons`、照合済みで部屋が読めないときはさらに `origin_room: null`。
  [採取用の呼出元](dev-console.md#レリック選択の採取ケース)だけは `opener.kind: "verification_scenario"` とケースを出す。
- `NChooseARelicSelection.SelectHolder` / `OnSkipButtonReleased` が結果を返し、`RelicsSelected` が画面を閉じる。`_ExitTree` は未完了の選択を取り消す。
  取得は呼出元による `RelicCmd.Obtain` の処理。操作応答は押下の受付を示す。取得の成否と親画面の次入力は後続の独立した state で照合する。

#### 最大 HP 型の候補値（schema 2.11.0）

`STRAWBERRY`・`PEAR`・`MANGO`・`NUTRITIOUS_OYSTER`・`LOOMING_FRUIT` の提示中の行に `vars.MaxHp` を出す。
出典（`sts2-ae309f85`）は各レリックの `CanonicalVars` / `AfterObtained`。取得した個体の `DynamicVars.MaxHp.BaseValue` が
`CreatureCmd.GainMaxHp` に渡る。宝箱では `RelicGrabBag.Populate` が入れた正規モデルを
`TreasureRoomRelicSynchronizer.BeginRelicPicking` と `NTreasureRoomRelicCollection.InitializeRelics` が提示し、取得時に
`NTreasureRoomRelicCollection.AnimateRelicAwards` が `ToMutable()` で複製する。
MOD は候補の `RelicModel._dynamicVars` が初期化済みならその集合を読む。未初期化の正規モデルでは `RelicModel.CanonicalVars` から
モデルに代入せず一時集合を作り、`description` と `vars.MaxHp` の読み取りに使う。可変個体は初期化済みの集合を使う。
集合が読めない場合は `vars: null` と `unavailable_reasons.vars`、`MaxHpVar` が読めない場合は `vars.MaxHp: null` と
`unavailable_reasons["vars.MaxHp"]`。他の ID では候補の `vars` を省く。[内部状態の棚卸し](state-inventory.md)

### `crystal_sphere` — Crystal Sphere Minigame

```jsonc
{
  "state_type": "crystal_sphere",
  "crystal_sphere": {
    "sphere_id": "…",
    "input_id": "…",
    "standard_solo": true,
    "divinations_left": 3,
    "active_tool": "big",
    "enabled_tools": ["big", "small"],
    "instructions_title": "Crystal Sphere",
    "instructions_description": "Use divination tools to reveal cells...",
    "grid_width": 11,
    "grid_height": 11,
    "cells": [
      { "x": 2, "y": 3, "is_hidden": false, "is_clickable": false, "is_highlighted": false, "is_hovered": false,
        "item_type": "CrystalSphereGold", "is_good": true },
      { "x": 4, "y": 7, "is_hidden": true, "is_clickable": true, "is_highlighted": false, "is_hovered": false }
      // ... remaining cells in y, x order
    ],
    "clickable_cells": [{ "x": 4, "y": 7 } /* ... */],
    "revealed_items": [
      { "item_type": "CrystalSphereGold", "x": 2, "y": 3, "width": 1, "height": 1, "is_good": true }
    ],
    "tool": "big",
    "can_use_big_tool": true,
    "can_use_small_tool": true,
    "divinations_left_text": "3 divinations remaining",
    "can_proceed": false,
    "is_resolving": false,
    "closed_rewards": null
  },
  "is_resolving": false,
  "run": { ... },
  "player": { ... }
}
```

- `sphere_id` は画面インスタンスごとの不透明 ID。ランやゲームプロセスをまたいで前の球の入力を使い回さない。
- `standard_solo`（schema 3.10.0）は前面の球で返す真偽値。初期二択と同じ5条件を満たすときに `true`、判定できて条件を外れるときに `false`。
  マルチの前面の球でも判定できれば `false` を返す。覆いがあるときは省略する。読取不能時も省略し、トップレベルの `warnings` に
  `crystal_sphere.standard_solo` から始まる理由を返す。出典（v0.115.0、`sts2-370a9fc5`）は `IRunState.GameMode/IsCustomGame/Modifiers`、
  `IPlayerCollection.Players`、`LocalContext.GetMe(runState)`、`RunManager.Instance.NetService.Type`。
- `divinations_left` は 0 を含む整数、`active_tool` は実効値の `big` / `small`。不明なら該当欄は null で
  `unavailable_reasons` に理由が付く。`tool` は枠表示の `big` / `small` / `none`、`can_use_big_tool` /
  `can_use_small_tool` はボタン自体の可視性、`divinations_left_text` は翻訳済み表示文字列。
- 操作は戦闘外の前面の球に限る。残数が正で入力を受け付ける間、`enabled_tools` は表示中かつ有効な
  ボタン、`clickable_cells` は霧があり表示中かつ有効な中心座標。`cells[].is_clickable` は同じ集合を示す。
  残数 0 かつ前面の進行ボタンが表示中・有効のとき `can_proceed` が true になる。
  球の解決中は操作候補を出さず、トップレベルの `resolving_reasons` に `crystal_sphere_resolving` が付く。
- `input_id` は同じ球・本人・幕階・実効道具・残数・霧・公開品・操作可否・`standard_solo` に対応する。不明または入力なしなら null。
  `standard_solo` は `true`・`false`・省略を区別する。`expected_crystal_sphere_input` を渡した操作は再観測で ID が一致したときだけ押下する。
  ホバー、ハイライト、表示文言では変わらない。再取得で変化した場合は次の操作を決め直す。
  入力 ID による照合と報酬の帰属は Standard・参加者1人・単人接続の戦闘外に限る。マルチ・他モードの手動操作も共通の前面・押下可否の判定を使う。
- `revealed_items` は開いた根拠セルが 1 枚以上ある品の矩形。部分公開も含む。
  霧のセルには `item_type` / `is_good` を載せない。公開盤面から品の完成を判定する場合は、矩形内の全セルの霧を確認する。

#### クリスタル球の最終盤と報酬

最後の手で報酬が前面に出る場合、報酬画面の直下に同じ球があることを確認すると
`rewards.reward_session_id` と `rewards.crystal_sphere_origin` を返す。由来の盤には
`sphere_id`、`divinations_left`、`active_tool`、`grid_width`、`grid_height`、`cells`、
`revealed_items` があり、セルは座標・霧と開示済み品だけの観測専用。残数の欠測時は理由も付く。`standard_solo` は前面の球に付く。
`card_reward.reward_session_id` は `parent_reward_id` の親を同じ報酬セッションに照合したときだけ付く。
球由来の報酬の取得・カード選択・`proceed` の成功応答も、押下元の `reward_session_id` を持つ。
`proceed` に任意の `expected_reward_session_id` を渡すと、その球由来の一覧の有効な進行ボタンに限定する。

報酬が閉じて球に戻った後は `crystal_sphere.closed_rewards` で照合できる。

```jsonc
{
  "reward_session_id": "reward-session:…",
  "selection_history": [
    { "reward_id": "reward:…", "selection_state": "claimed", "reward_consumed": true,
      "last_selection": "card", "last_option_id": null }
  ]
}
```

`selection_history` は同じセッションで完了通知を観測した行だけ。個別 Skip の観測は `skipped` と
`reward_consumed: false` で、全体スキップの未取得行は一覧に加えない。履歴にない行は不明。
閉じたセッションを追跡できない場合、または報酬画面が開かなかった場合は `closed_rewards: null`。
最後の手は、押下後の独立 GET で前面の球か報酬由来の最終盤を照合する。報酬後は同じ球・同じ報酬セッションと
`can_proceed` を確認する。球からの退出は同じラン・同じ幕階で移動可能な地図（`travel_enabled` と
有効な `next_options`）が出て完了する。

出典（v0.114.0、`sts2-ae309f85`）は `NCrystalSphereScreen.ShowScreen/_Ready/UpdateDivinationsLeft`、
`SetBigDivination/SetSmallDivination/OnMinigameFinished/OnProceedButtonPressed`、
`CrystalSphereMinigame.SetTool/CellClicked/ClearCell/CompleteMinigame`、
`NOverlayStack.Push/Remove/Peek`、`NRewardsScreen.AfterOverlayOpened/AfterOverlayClosed/RewardCollectedFrom/RewardSkippedFrom/OnProceedButtonPressed`、
`CardReward.OnSelect`、`RunManager.Proceed`。[内部状態の棚卸し](state-inventory.md)

### `game_over`

Run has ended.

```jsonc
{
  "state_type": "game_over",
  "game_over": {
    "message": "Run ended.",
    "options": ["main_menu"]
  },
  "run": { ... },
  "player": { ... }
}
```

Use `menu_select` with `main_menu` to return to the main menu. `continue` is not advertised because it is not an actionable game-over option.

### `overlay` — Overlays and Capstones

Prevents soft-locks when an unrecognized overlay is active.

```jsonc
{
  "state_type": "overlay",
  "overlay": {
    "screen_type": "NSomeUnknownScreen",
    "message": "An overlay (NSomeUnknownScreen) is active. It may require manual interaction in-game."
  },
  "run": { ... },
  "player": { ... }
}
```

#### パンドラの箱の変化結果（schema 3.3.0）

`state_type: "overlay"`、`overlay.screen_type: "NSimpleCardsViewScreen"` のうち、
現在の capstone のローカライズキーが `relics / PANDORAS_BOX.infoText` に一致すると
`overlay.pandoras_box` を返す。`run`、`player`、`is_resolving` も同じ観測に含まれる。
適格な元札が0枚の場合、ゲームは一覧を開かない。

| フィールド | 内容 |
|---|---|
| `player_id` | 本人の `player.player_id` と同じ文字列。本人を読めない場合は `null`。 |
| `cards` | 表示順の全件。各行は `BuildCardInfo(card, PileType.Deck)` の表示項目と、同じ観測の `player.deck[].index` を指す整数 `deck_index`。同名・同強化でも別個体を別の行として返す。強化プレビューを表示中でも実際の `upgrade_level` を返す。結果列・グリッド・本人のデッキを全件照合できない場合は `null`。 |
| `input_id` | MOD セッション内の一覧個体に束縛した不透明な文字列。同じ個体を読み直すと同値で、一覧を開き直すと新しい値になる。発行できない場合は `null`。 |
| `can_close` | 結果を照合でき、一覧が最前面で、画面と配下の ConfirmButton が生存・準備済み・可視で、ボタンが有効な間だけ `true`。その状態は `wait` の入力待ちとして扱う。 |
| `reason` | `can_close: true` では `null`。利用不能時は結果の欠測・矛盾・読取失敗、画面の覆い、ボタンの無効などを表す。 |
| `return_room` | schema 3.8.0。標準ソロで一覧の背後の対象室を照合できる場合は、`kind`（`darv` または `rest_site`）と `room_id` を持つオブジェクト。他室や照合不能は `null`。退出後は独立 GET で同じ訪問の [部屋入力](#部屋入力room_inputschema-380) を確認できる。 |

`cards` の照合に失敗した場合の `reason` は `results_missing_or_empty`、`result_grid_mismatch`、
`player_deck_unavailable`、`player_deck_mismatch`、`result_deck_mismatch`、`results_unreadable`。
照合済みでも、画面・ボタンの状態や送信済みの入力に対して `view_inactive`、`view_covered`、
`confirm_unavailable`、`input_unreadable`、`close_already_submitted` があり得る。

同型画面を認定できない場合は `overlay.reason` に `unrecognized_view`、`view_identity_unreadable`、
または `view_inactive` を返す。同型画面がランを覆う間は、`open_pause_menu` を含め、
`close_pandoras_box` 以外の単人ランの操作をすべて拒否する。
札詳細が上にあると `can_close: false` になる。FTUE や既存の上位メニューは従来の入力を優先する。
一覧の退出には [`close_pandoras_box`](#close_pandoras_box) を使う。

出典（ゲーム v0.115.0、`sts2-370a9fc5`）は
`PandorasBox.AfterObtained`、`NSimpleCardsViewScreen.ShowScreen / _Ready / ConnectSignals`、
`NCardsViewScreen._infoText / OnReturnButtonPressed`、`NCardGrid.SortedCards`、
`NCapstoneContainer.CurrentCapstoneScreen / Close`、`ActiveScreenContext.IsCurrent`。

---

## Profiles

Profile endpoints are independent of the singleplayer and multiplayer run endpoints.

### `GET /api/v1/profile`

Returns the active profile's persistent progress summary, including character stats, card stats, encounter stats, discovered content, achievements, epochs, and global totals.

Run statistics follow the game's per-mode split (v0.115.0, `CharacterStats.GetStatsForMode`; the game counts wins and losses per mode in `ProgressSaveManager.UpdateWithRunData`):

- `characters[]` (and `character_stats.characters[]` in the compendium): `total_wins`, `total_losses`, `fastest_win_time`, `best_win_streak` and `current_win_streak` are the standard solo stats (`CharacterStats.StandardStats`). Daily, custom and multiplayer runs are not in them. A profile saved before v0.115.0 carries its earlier all-mode values in the standard stats (`ProgressSaveV26ToV27`). `highest_ascension_won` is `CharacterStats.HighestAscensionWon`. For a profile saved before v0.115.0 the game's migration `ProgressSaveV25ToV26` derives it from `max_ascension` (`max_ascension - 1`, or 10 at 10), so it is not necessarily the highest ascension actually won. `max_ascension` and `preferred_ascension` are unchanged.
- Global `total_wins`, `total_losses` and `number_of_runs` count every mode except daily and custom runs (standard, Blitz and Dread, solo and multiplayer; the game records daily and custom runs in no mode, `ProgressSaveManager.UpdateWithRunData`) (`ProgressState.GetTotalNumberOfWins` / `GetTotalNumberOfLosses` / `GetTotalNumberOfRuns`). Global `fastest_victory` is the smallest standard `FastestWinTime` across characters (`999999999` when none) and `best_win_streak` is the largest standard `BestWinStreak`, as the game's general stats screen (`NGeneralStatsGrid`) shows them.

### `GET /api/v1/compendium`

Returns the active profile's progress grouped by the in-game Compendium cards:

- `current_run`: present while a run is active. Includes a derived `run_id` in `{save_scope}:profile{profile_id}:{start_time}` format, plus `start_time`, `seed`, `save_time`, `run_time`, and run metadata read from `current_run.save`.
- `card_library`: discovered card IDs and card pick/skip/win/loss stats. This endpoint intentionally reports profile-level progress; card rules text remains available through game state when cards are visible in a run.
- `relic_collection`: discovered relic IDs. The profile save exposes discovery, but not a typed per-relic description or obtained-count catalog.
- `potion_lab`: discovered potion IDs. The profile save exposes discovery, but not a typed per-potion rules text or lab metadata catalog.
- `bestiary`: profile encounter/enemy fight stats. The in-game Bestiary card is currently marked future/locked, so this section is stats-only and does not expose a full enemy metadata catalog.
- `character_stats`: per-character and global profile totals (the run statistics follow the per-mode split described under `GET /api/v1/profile`).
- `run_history`: summaries of the active profile's saved `saves/history/*.run` files. If more than 20 files exist, the response includes the 20 most recent entries and the local `history_path`.

The response is built from `SaveManager.Progress`, the active profile's `progress.save` path, and local run-history files under the same active Steam account. It does not scan every Steam account under the save root. Run-history parsing is bounded to the 20 most recent `.run` files in the response so profile pages with many saved runs do not return unbounded payloads.

`current_run.run_id` is derived from save scope, profile id, and run `start_time`. Use it to identify one concrete run attempt. Use `seed` separately when grouping runs by generated content, because multiple attempts can share the same seed.

```jsonc
{
  "profile_id": 1,
  "current_run": {
    "is_in_progress": true,
    "profile_id": 1,
    "save_scope": "modded",
    "run_id": "modded:profile1:1778295706",
    "start_time": 1778295706,
    "seed": "2450ZAR9EF",
    "run_time": 137
  },
  "sections": {
    "card_library": { "status": "exposed", "discovered_ids": ["BASH"], "stats": [] },
    "relic_collection": { "status": "partially_exposed", "discovered_ids": ["BURNING_BLOOD"] },
    "potion_lab": { "status": "partially_exposed", "discovered_ids": [] },
    "bestiary": { "status": "locked_in_ui", "encounter_stats": [], "enemy_stats": [] },
    "character_stats": { "status": "exposed", "characters": [], "global": {} },
    "run_history": {
      "status": "exposed",
      "entry_count": 10,
      "entries": [
        {
          "id": "1774869148",
          "run_id": "modded:profile1:1774869148",
          "players": [{ "id": 1, "character": "CHARACTER.IRONCLAD" }],
          "ascension": 0,
          "win": false,
          "run_time": 6541
        }
      ]
    }
  }
}
```

### `GET /api/v1/wiki`

Searches wiki-style card and relic entries available to the active profile. The endpoint requires a query, filters to the profile's discovered card and relic IDs, fuzzy-ranks the matches, and returns a bounded result set. It does not expose the full game catalog.

Query parameters:

| Parameter | Values | Default | Description |
|---|---|---|---|
| `query` or `q` | text | required | Fuzzy search text, such as `ironclad perfect strike` or `silver spoon`. |
| `item_type` or `type` | `all`, `card`, `relic` | `all` | Restricts the search to one wiki kind. |
| `limit` | integer | `10` | Maximum returned entries. The mod clamps values below 1 and above its internal maximum. |

Card results include both `base` and `upgraded` variants when the card can be upgraded. The upgraded variant is built from a cloned preview, so the catalog model is not mutated.

```http
GET /api/v1/wiki?query=ironclad%20perfect%20strike&item_type=card&limit=3
```

```jsonc
{
  "status": "ok",
  "profile_id": 1,
  "query": "ironclad perfect strike",
  "item_type": "card",
  "limit": 3,
  "scope": "active_profile_discovered_cards_and_relics",
  "selection_policy": "Searches only cards and relics discovered by the active profile, then returns the best fuzzy matches instead of exposing the full catalog.",
  "counts": {
    "discovered_cards": 42,
    "discovered_relics": 18,
    "searched": 42,
    "returned": 1
  },
  "results": [
    {
      "item_type": "card",
      "id": "PERFECTED_STRIKE",
      "name": "Perfected Strike",
      "score": 775.123,
      "rarity": "Common",
      "type": "Attack",
      "is_upgradable": true,
      "base": {
        "variant": "base",
        "cost": "2",
        "description": "Deal ... damage.",
        "is_upgraded": false,
        "keywords": []
      },
      "upgraded": {
        "variant": "upgraded",
        "cost": "2",
        "description": "Deal ... damage.",
        "is_upgraded": true,
        "keywords": []
      }
    }
  ]
}
```

Relic searches use the same profile filter and ranking:

```http
GET /api/v1/wiki?query=silver%20spoon&item_type=relic
```

Relic results include `id`, `name`, `rarity`, `description`, and `keywords`.

### `GET /api/v1/profiles`

Lists the three profile slots and identifies the active slot.

```json
{
  "current_profile_id": 1,
  "profiles": [
    { "id": 1, "is_current": true, "has_data": true },
    { "id": 2, "is_current": false, "has_data": false },
    { "id": 3, "is_current": false, "has_data": true }
  ]
}
```

### `POST /api/v1/profiles`

Switch to a profile slot through the game's profile UI:

```json
{ "action": "switch", "profile_id": 2 }
```

Delete an inactive profile slot:

```json
{ "action": "delete", "profile_id": 2 }
```

| Parameter | Type | Required | Description |
|---|---|---|---|
| `action` | string | Yes | `switch` or `delete` |
| `profile_id` | int | Yes | Profile slot, from 1 to 3 |

Switching is rejected during a run. Deleting the active profile is rejected; switch away first if you need to remove a slot.

---

## POST — Perform Actions

All POST requests use a JSON body with an `"action"` field and action-specific parameters.

### 検証用の開発コンソール（既定は無効）

`POST /api/v1/singleplayer` に
`{"action":"dev_console","command":"card BURNING_PACT Draw","wait":true}` を送る。
MOD DLL と同じ場所の `STS2_MCP.conf` に `"dev_console_enabled": true` を追加して再起動すると有効。
省略・false・文字列の true は無効。検証用のランで使う。MCP ツールの追加はない。
応答は `command`、`success`、`message`、`status` を含み、失敗時は `error` も返す。
`wait: true` は配送・Task 待ち・状態安定待ちで `wait_timeout_ms`（500〜30000 ms、既定10000）の
締め切りを共有する。`wait: false` の配送・Task 待ちは専用の上限10000 ms。
Task の期限切れは HTTP 200 / `status: "error"` / `task_completed: false`、`success` はゲームの値を保持し、
`retry` は付けない。ゲームには配送済みなので再送せず state を読み直す。
503 / `retry: true` の場合も、再送前に state とログを確認する。
マルチプレイには提供しない。許可リスト外は実行しない。
`remove` の実名は `remove_card`。設定・全許可名・拒否条件・出典は
[開発コンソール API](dev-console.md) を参照。

検証用の戦闘外の準備では body に `"scenario_setup_guard": {"version": 1, "expected_screen": "map" | "event" | "rest_site"}` を付けられる
（schema 10、`scenario_capabilities.setup_guard`）。型・版・画面・未知のキーが合わなければ実行せずに拒否する。
受理したらメインスレッドでコマンドを実行する直前に、同じフレームで passive の state を組んで
[`scenario_setup_guard`](#戦闘外の準備の判定scenario_setup_guardschema-10) を判定し、`allowed` が true で `screen` が `expected_screen` と同じときだけ実行する。
GET のあとに画面が動いた・戦闘が始まった・読めないときは `success: false`・`guard_refused: true`・その時点の `scenario_setup_guard` を返し、何も実行しない。
空のコマンドは実行しないが、ガード付きなら判定を通したうえで従来の拒否文（`dev_console requires a non-empty string 'command'.`）を返す
（判定に通らなければガードの拒否）。キーの無い要求は従来どおり。


### Success Response

```jsonc
{ "status": "ok", "message": "Playing 'Strike' targeting Jaw Worm" }
```

### Error Response

Action failures — the action was understood but could not be performed — are returned with
**HTTP 200**:

```jsonc
{ "status": "error", "error": "Card requires a target. Provide 'target' with an entity_id." }
```

Transport failures — invalid JSON, a missing `action` field, an unknown route, a wrong HTTP method,
the wrong run mode for the endpoint, or an unhandled exception — use an **HTTP 4xx/5xx** code but the
same body shape:

```jsonc
// HTTP 400
{ "status": "error", "error": "Missing 'action' field" }
```

So every POST response body carries `status` (`"ok"` or `"error"`), and `error` is present if and
only if `status` is `"error"`. Branching on `status` alone is enough; the HTTP code only distinguishes
*where* the failure happened.

### Unavailable Response (HTTP 503)

```jsonc
{ "error": "timed out after 10000 ms waiting for the game's main thread", "status": "error", "retry": true }
```

Every request — GET included — is executed on the game's main thread, which is pumped once per
rendered frame. A `503` with `"retry": true` means the request **was not executed**: the main thread
did not answer within 10 s, or more than 32 requests are already queued, which only happens when the
game is not processing frames (scene load, hang, minimized or paused app). Nothing was applied to the
run, so the same request may be sent again once the game is responsive. Contrast with `500`, where
the action ran and threw.

### Waiting for the Game to Settle

A POST returns as soon as the action has been dispatched on the main thread. Whether the animation,
card resolution and redraw it started have finished is *not* in the response, so a client that acts
on the reply is reading pre-resolution numbers — enemy HP before a multi-hit landed, a hand that has
not been redrawn. The usual workaround is a GET poll loop on `is_resolving`; `"wait": true` moves
that loop into the server, so one round trip both performs the action and returns the settled state.

```json
{ "action": "play_card", "card_uid": "STRIKE_IRONCLAD#1", "target": "NIBBIT_0", "wait": true }
```

| Parameter | Type | Default | Meaning |
|---|---|---|---|
| `wait` | bool | `false` | Wait for the game to settle before answering. Truthy forms: `true`, `1`, `"1"`, `"true"`, `"yes"`, `"on"`. Also readable from the query string (`?wait=1`, or a bare `?wait`). |
| `wait_timeout_ms` | int | `10000` | Upper bound on the wait, clamped to `500`–`30000`. |
| `include_state` | bool | `true` when `wait` is set | Whether to embed the settled state. |

Response, with the wait's own fields appended after the action's:

```jsonc
{
  "status": "ok",
  "message": "Playing 'Strike' targeting Nibbit",
  "waited_ms": 431,
  "polls": 6,
  "settled": true,
  "changed": true,
  "state": { "state_type": "monster", "...": "..." }
}
```

| Field | Meaning |
|---|---|
| `waited_ms` | Wall-clock duration of the wait. |
| `polls` | Number of state reads performed. |
| `settled` | `true` if the state settled. With `room_input`, an unavailable room input can return `false` even when the state has stopped changing. |
| `changed` | Whether anything observable moved compared with the state read just before the action. `false` means the action was a no-op. |
| `state` | The final state, identical in shape to `GET /api/v1/singleplayer`. Omitted when `include_state` is `false`, and when the wait could not read a state at all. |
| `wait_error` | Present only when the wait itself failed (the main thread stopped answering, or the state could not be built). The action already ran, so this is not a `503`. |
| `ended_combat` | schema 1.8.0。この操作の間に戦闘が終わったときだけ。戦闘が終わった時点のローカル Player の `card_resolution_events`（[戦闘を終えた操作の応答](#戦闘を終えた操作の応答ended_combatschema-180)）。`wait` なしの応答にも、操作の実行の中で終わったなら付く。 |

**The settle rule.** Every ~60 ms the server re-reads the state on the main thread and calls it
settled when `is_resolving` is false and, for `monster` / `elite` / `boss`, `battle.is_play_phase`
is true. It must look settled for **3 consecutive polls** (~180 ms) before the wait returns: a click
only takes effect on the following frame, and between two queued actions the game looks idle for a
single frame — one poll would routinely return a mid-resolution state. This mirrors the
empirically tuned loop every operator client ends up writing.

**The no-change rule.** A cheap fingerprint (state type, menu screen, floor, round, player HP /
block / energy, the uids in hand, each enemy's HP and block, the number of options on screen) is
taken just before the action and compared on every poll. If it has not moved within the first
**3000 ms**, the wait stops and returns `settled: true, changed: false` rather than burning the
whole timeout on an action the game ignored.

標準ソロの DARV と休憩所では、部屋が前景で `room_input` に押せる入力がある場合に待機完了とする。
入力がないまま 3 秒間変化しなかった場合は `settled: false, changed: false` で終了し、
`state` が指定されていれば `room_input.reason` を確認できる。

The wait never runs when the action returned `"status": "error"`, and a state that cannot be built
(it throws while a scene is swapping) counts as "not settled" and is simply polled again.

This is a **singleplayer-only** feature: `POST /api/v1/multiplayer` ignores `wait`,
`wait_timeout_ms` and `include_state`.

---

### `menu_select`

Select an option from the main menu, a menu submenu, profile select, character select, tutorial prompt, blocking popup, timeline screen, or game-over screen.

```json
{ "action": "menu_select", "option": "singleplayer" }
```

```json
{ "action": "menu_select", "option": "main_menu" }
```

| Parameter | Type | Required | Description |
|---|---|---|---|
| `option` | string | Yes | One of the current state's advertised menu options. Matching is case-insensitive. |
| `seed` | string | No | Only supported in menu contexts that expose a real seeded flow. Standard singleplayer character select currently returns an error without starting a run when `seed` is supplied. |

`game_over` advertises only `main_menu`. `continue` is not actionable on that screen and returns an error.
If `timeline` is blocked by pending obtained epochs, `menu_select` returns an error with `manual_action_required: true` and `pending_epoch_ids` instead of opening Timeline.

---

### `play_card`

Play a card from hand during combat.

```json
{ "action": "play_card", "card_index": 0, "target": "JAW_WORM_0" }
```

| Parameter | Type | Required | Description |
|---|---|---|---|
| `card_index` | int | Yes | 0-based index in hand |
| `target` | string | For `AnyEnemy` cards | `entity_id` of the target enemy |

**Errors:** Not in combat, not play phase, card unplayable, invalid index, missing target.

**Warning:** Playing a card removes it from hand — all higher indices shift left. Play from highest index first, or re-query state between plays.

### `use_potion`

Use a potion from the potion belt.

```json
{ "action": "use_potion", "slot": 0, "target": "JAW_WORM_0" }
```

| Parameter | Type | Required | Description |
|---|---|---|---|
| `slot` | int | Yes | Potion slot index |
| `target` | string | For `AnyEnemy` potions | `entity_id` of the target enemy |
| `expected_potion_id` | string | No | Schema 11. The potion id read in that slot (e.g. `FIRE_POTION`); turns on the checks below |

**Errors:** Empty slot, combat-only potion used outside combat, automatic potion, already queued, player dead.

With `expected_potion_id` (`cat12079801/sts2#1012`), on the game thread right before `EnqueueManualUse`:

1. `identity` — the slot still holds a potion with that id.
2. `can_use_now` — the [can-use-now verdict](#ポーションをいま使えるかplayerpotionsschema-11) read again now is `true` (`false` and `null` both refuse).
3. `target` — `target` is one of `valid_target_entity_ids`, as written there (an enemy `entity_id`, `player:<player_id>`; a digits-only
   `combat_id` is refused as a format error, not as a stale target). It may be omitted only for a potion used directly (the list is your own `player:<id>`) and must be omitted when the list is `[]`.
   No enemy is chosen for you and the shop inventory is not closed.
4. `mod_acceptance` — the MOD's own conditions, separate from the game's button: combat-only potions only in the play phase, nothing while
   `PlayerActionsDisabled` in combat.

The creature handed to `EnqueueManualUse` is the one the belt would hand over (direct use: the owner for Self, else null; an enemy by its id;
a player by its NetId; null for `[]`). Any refusal uses nothing and returns
`{"status": "error", "error": "...", "potion_check": {stage, slot, expected_potion_id, actual_potion_id, can_use_now, can_use_now_reason, valid_target_entity_ids}}`;
success adds `potion_check.stage: "passed"`. Without `expected_potion_id` the call behaves as before (auto-picks the only living enemy, closes the
merchant inventory for Foul Potion).

### `discard_potion`

Discard a potion to free up the slot. Use when potion slots are full and you need room for incoming potions (rewards, Cauldron, etc.).

```json
{ "action": "discard_potion", "slot": 0 }
```

| Parameter | Type | Required | Description |
|---|---|---|---|
| `slot` | int | Yes | Potion slot index |

**Errors:** Empty slot, out-of-range slot.

### `prepare_reward_potion`

現在の満杯の報酬一覧で、指定したポーション報酬のために物理スロットを一つ空ける。

```json
{
  "action": "prepare_reward_potion",
  "mode": "use",
  "expected_input_id": "…",
  "reward_id": "reward:…",
  "screen_revision": "…",
  "potion_id": "SWIFT_POTION",
  "slot": 0,
  "expected_potion_id": "BLOOD_POTION",
  "target": "player:1"
}
```

同じ JSON state から、`potion_exchange.input_id`、新着の `reward_id` と `potion_id`、一覧の
`screen_revision`、所持枠の整数 `slot` と `expected_potion_id` を指定する。
クリスタル球由来の一覧では `expected_reward_session_id` も必須。
`mode: use` は、`can_use_now: true` で本人が対象候補のときに `target: "player:<player_id>"` を明示する。
`mode: discard` は `can_discard_now: true` の枠を指定し、`target` を省く。
未開封で `would_procure: true` の報酬だけを受け付ける。同じ入力の再送と同時処理は拒否する。

`status: ok`、`action_stage: submitted`、`operation_id` と `operation_check` はキューへの受付を表す。
独立 GET で同じ操作の `rewards.potion_preparation.stage: completed`、対象と `result` を照合する。
`opened` なら空き枠と取得用の入力 ID を照合する。`refilled` なら最新の `potion_exchange` を読み直す。
`pending`、`failed`、結果欠落、照合ずれの場合は再送や取得に進まない。

### `end_turn`

End the player's combat turn.

```json
{ "action": "end_turn" }
```

**Errors:** Not in combat, not play phase, card mid-play, hand in selection mode.

### `combat_select_card`

Select a card during in-combat hand selection (exhaust, discard, upgrade prompts).

```json
{ "action": "combat_select_card", "card_index": 0, "expected_uid": "STRIKE_R#0" }
```

| Parameter | Type | Required | Description |
|---|---|---|---|
| `card_index` (alias `index`) | int | Yes | `hand_select.cards[].index`: the `NPlayerHand.ActiveHolders` position (schema 10) |
| `expected_uid` | string | No | `hand_select.cards[].uid` (schema 10). When given, the card at that holder must still have this uid; otherwise nothing is pressed and `status: error` |

Refused with a reason and nothing pressed, with or without `expected_uid`: a holder without a card, and every press
`NPlayerHand.OnHolderPressed` would silently ignore — while peeking, with an overlay on the stack
(`NOverlayStack.ScreenCount > 0`), or outside a combat in progress (unreadable values count as blocked). These are the
rows with `enabled: false`.

### `combat_confirm_selection`

Confirm the in-combat hand card selection.

```json
{ "action": "combat_confirm_selection" }
```

**Errors:** No selection active, confirm button not enabled or not shown (select more cards first) — the same check as `hand_select.can_confirm`.

### `claim_reward`

現在の報酬画面で ID を解決して操作を送る。推奨は ID 指定。

```json
{ "action": "claim_reward", "reward_id": "<rewards.items[].reward_id>", "wait": true }
```

| Parameter | Type | Required | Description |
|---|---|---|---|
| `reward_id` | string | ID または index | 現在の画面の有効報酬 ID。推奨 |
| `index` | int | ID または index | 互換の現在一覧の 0 始まり位置。別名 `reward_index` |
| `screen_revision` | string | No | state の値をそのまま送る。古い値は ID 指定でも拒否 |

存在しない／別画面／取得済み／現在無効な ID はエラー。index へのフォールバックはしない。
ID と index を併記して別の報酬を指す場合もエラー。revision + index で古い一覧を検出できる。
**revision なしの旧 index 要求は古いか識別できず、現在位置として実行する。完全な安全保証はない。**
ポーション満杯のエラーは維持する。金・ポーション・レリック等は直接取得を開始し、card は三択を開く。
`special_card` は特定カードの直接取得であり、card の三択とは別の報酬。

準備に続く取得は同じ `reward_id` と、`potion_preparation` が `stage: completed` かつ `result: opened` のときの `input_id` を
`expected_input_id` として送る。その報酬と空き枠、取得フックを再検査し、一致した入力 ID を応答の
`input_id` に返す。準備が成立しない場合はエラーで停止する。

成功応答の `status:ok` と `action_stage:submitted` は操作送信を表し、取得完了の保証ではない。
claim 応答に `reward_id` / `screen_revision`、カード選択／alternative 応答に `parent_reward_id` を追加する。
`wait:true` では UI の解決待ち後に `outcome_observed` / `selection_state` / `reward_consumed` を付ける。
`claimed` または `skipped` を確認できた場合のみ `action_stage:resolved` と
`claimable` / `selection_closed` を出す。タイムアウト・観測欠落・セッション終了時は成功を取得完了へ読み替えず、
`outcome_observed:false` とし、消費状態は不明にする。`settled:true` だけも取得完了を保証しない。
開封された三択・デッキ選択は入力待ちであり、その入力を待つためにサーバの settle 待ちを継続しない。

出典: `NRewardButton.GetReward`、`NRewardsScreen.RewardCollectedFrom / RewardSkippedFrom`、
`CardReward.OnSelect / Populate`、`NCardRewardSelectionScreen.OptionSelected`、
`CardRewardAlternative.Generate`、`SpecialCardReward.OnSelect`。

### `select_card_reward`

Pick a card from the card reward selection screen.

```json
{ "action": "select_card_reward", "card_index": 1 }
```

| Parameter | Type | Required | Description |
|---|---|---|---|
| `card_index` | int | Yes | 0-based card index |

### `skip_card_reward`

表示中の `Skip` option を選ぶ。カード三択を閉じ、親報酬は未消費で残り得る。
SACRIFICE や他の alternative の代用にはしない。
応答の `closes_selection_without_consuming_reward:true` は UI option の動作契約を表す。
実際の完了確認は `wait:true` 後の `outcome_observed:true` / `selection_closed:true` /
`reward_consumed:false` と同じ `parent_reward_id` で行う。待機なしの `submitted` は送信段階。
自動進行側は同じ親 ID の `skipped` を自動再開封対象から外し、他の報酬は個別に処理する。
明示的な再開封は可能。新項目のない旧 state は unknown と扱う。

```json
{ "action": "skip_card_reward" }
```

### `close_pandoras_box`

パンドラの箱の変化結果一覧の確定ボタンを1回押す。`expected_input_id` は
最新の `overlay.pandoras_box.input_id` と完全一致する空でない文字列が必須。

```json
{ "action": "close_pandoras_box", "expected_input_id": "<input_id>" }
```

送信時にメインスレッドで画面個体・結果全件・最前面・ボタンを再検査する。
別個体、覆われた一覧、無効な ID、再送は `status: "error"` で押下しない。
対象個体が container から外れたことを確認すると `{"status":"ok","input_id":"<input_id>"}` を返す。
押下後に退出を確認できなかった場合は `status: "error"` となり、同じ ID で再度押下できない。
退出後に有効になった下層入力は、独立した GET で確認する。

### `proceed`

Leave the current screen and open the map. Works from: rewards, rest site, shop, treasure room.

```json
{ "action": "proceed" }
```

**Note:** Does NOT work for events — use `choose_event_option` with the Proceed option's index instead.

宝箱では `{"action":"proceed","expected_treasure_input":"<finished input_id>"}` で通常退出を指定する。
入力が変わった場合、Skip 表示中、報酬など別の画面が前面にある場合はエラーを返し、押下しない。
手動で Skip を押す場合は `expected_treasure_input` を省く。

偽商人には [`expected_fake_merchant_input`](#fake_merchant--fake-merchant-event) を指定できる。

満杯の報酬から進む場合は `potion_exchange.input_id` を `expected_input_id` に指定できる。
球の報酬は `expected_reward_session_id` も送る。この指定は同じ前面の報酬一覧と進行ボタンに限り、
成功応答に `input_id` を返す。入力不一致は他の画面を押さずにエラーを返す。

### `choose_event_option`

Choose an event option.

```json
{ "action": "choose_event_option", "index": 0 }
```

| Parameter | Type | Required | Description |
|---|---|---|---|
| `index` | int | Yes | 0-based index matching the option's `index` from state (locked options return an error) |

Works for both regular events and Ancients (after dialogue ends).

### `advance_dialogue`

Click the Ancient dialogue hitbox once.

```json
{ "action": "advance_dialogue" }
```

成功時は `status: "ok"` と `message: "Advancing dialogue"` を返す。`in_dialogue: true` の間に使い、
次の GET で会話の次の行または祝福の入力を確認する。hitbox が非表示または無効ならエラーを返す。

### `choose_rest_option`

Choose a rest site option (rest, smith, etc.).

```json
{ "action": "choose_rest_option", "option_id": "SMITH" }
```

| Parameter | Type | Required | Description |
|---|---|---|---|
| `option_id` | string | One of the two | Matches the option's `id` from state, case-insensitively (`HEAL`, `SMITH`, `DIG`, …). Aliases: `id`, `option`. **Preferred** |
| `index` | int | One of the two | 0-based index matching the option's `index` from state. Alias: `option_index` |

The option is resolved in `RestSiteRoom.Options` (the same list the state numbers) and the
button is then looked up from that option, so the on-screen order of the buttons cannot make
this press a different option than the one asked for. Disabled options, unknown ids, and an
`option_id` that disagrees with a supplied `index` all return an error listing every option as
`[index] id (enabled/disabled)`.

Success adds the `option_id` and `index` of what was clicked:

```json
{ "status": "ok", "message": "Selecting rest site option: Smith", "option_id": "SMITH", "index": 1 }
```

### `shop_purchase`

Purchase a shop item.

```json
{ "action": "shop_purchase", "index": 0 }
```

| Parameter | Type | Required | Description |
|---|---|---|---|
| `index` | int | Yes | 0-based index in the flat items list |

**Errors:** Not in shop, item sold out, not enough gold, inventory not ready.

偽商人には [`expected_fake_merchant_input`](#fake_merchant--fake-merchant-event) を指定できる。

As of v0.113 the purchase goes through `MerchantSynchronizer.PurchaseLocalEntry`, including
at the fake merchant. This is a network-synchronized **async** `Task<bool>`, not a synchronous
success flag. A completed false/faulted/cancelled task returns an error. A completed successful
purchase adds `purchase_completed: true` and `purchase_success: true`. These fields describe
the task at dispatch, not after an optional settle wait. While the task is pending,
`status: ok` means the purchase was submitted, with `purchase_completed: false` and no
`purchase_success`. Re-read state for stock/gold changes or a card selection; never assume
the purchase has completed from `status` or `settled` alone. Later failures/cancellation are
logged. The main thread is never blocked waiting for a removal/relic selection.

### `choose_map_node`

Travel to a map node.

```json
{ "action": "choose_map_node", "col": 2, "row": 3 }
{ "action": "choose_map_node", "index": 0 }
```

| Parameter | Type | Required | Description |
|---|---|---|---|
| `col` + `row` | int | One selector | Coordinates of a node in `next_options` (preferred: stable) |
| `index` (alias `node_index`) | int | One selector | 0-based index from `next_options` |

マップが選択を受け付けるときだけ押す。人のクリック（`NMapPoint.OnRelease` → `IsTravelable`）と同じ条件で、次のときは何も押さずに error を返す（単独・協力プレイとも）。

| 状況 | error | ゲームの値 |
|---|---|---|
| マップが開いていない | `Map screen is not open` | `NMapScreen.IsOpen` が false で画面も見えていない |
| 閉じる演出の途中（state は `map`・`map_closing`） | `Map screen is closing. ...` | `IsOpen` が false で画面が見えている（`Close(animateOut: true)` → `AnimClose`） |
| 移動中（state は `map`・`map_traveling`） | `The map is already traveling to a node. ...` | 上の「画面の遷移」の `map_traveling` と同じ条件 |
| 部屋が終わる前に開いたマップ（トップバー） | `Travel is not enabled on this map ...` | `IsTravelEnabled` が false（開発用の `IsDebugTravelEnabled` が立っていれば受け付ける） |

移動が有効かは state の `map.travel_enabled`（`NMapScreen.IsTravelEnabled`）で分かる。markdown は false のときだけ `**Travel:** not enabled` の行を出す。

### `draw_map_route`

単人の `POST /api/v1/singleplayer` で、開いている幕の地図にゲーム標準の線を1本追記する（schema 2.17.0）。
`points` は2点以上の配列。各点の `col` と `row` は JSON の整数（Int32 範囲）で、現在の `map.nodes` の座標を指定する。
開始・通常・ボス・第2ボスのマスを指定できる。隣接、訪問、移動可否を問わず、繰り返しも含めて配列の順序で結ぶ。

```json
{"action":"draw_map_route","points":[{"col":3,"row":0},{"col":0,"row":1},{"col":1,"row":2}]}
```

`{"status":"ok","point_count":3}` の件数は入力点数。線にはキャラクターの標準色を使う。
ボディのキーは `action`・`points` と共通の `wait`・`wait_timeout_ms`・`include_state` を受け付ける。
色や消去モードなどの指定はエラーになる。

閉じた地図、閉じる演出中、移動中や移動操作の処理待ち、手描きや消しゴムの操作中は、描き始める前に拒否する。
トップバーから開いた閲覧用の地図でも利用できる。マスが見つからないなど点に固有のエラーには、0始まりの要素番号と読めた座標を返す。
全点の検証を通ると線を追加する。マスの選択、ペンの切り替え、既存線の消去は発生しない。
描画中にゲーム側で例外が起きた場合はエラーを返し、追加済みの頂点は残る。同じ幕での再表示はゲーム標準の線の扱いに従う。

ゲーム側の出典（`sts2-ae309f85`）は `ActMap.GetPoint`、`NMapScreen.SetMap`・`GetLineEndpoint`・`Close`、
`NMouseHeldMapDrawingInput._Ready`・`_Input`、`NMapDrawings.BeginLineLocal`・`UpdateCurrentLinePositionLocal`・
`StopLineLocal`・`CreateLineForPlayer`。

### `draw_map_potion_note`

単人の `POST /api/v1/singleplayer` で、開いている現在の幕の地図の戦闘マスの横に、ポーション報酬の百分率をゲームの地図のペンで書く（schema 2.25.0）。
`expected_input` に最新の `map.potion_reward_context.input_id`、`col`・`row` にマスの座標、`pct` に 0〜100 の百分率を、いずれも JSON 整数で渡す。

```json
{"action":"draw_map_potion_note","expected_input":"map-potion/<opaque>","col":3,"row":1,"pct":40}
```

```json
{"status":"ok","col":3,"row":1,"pct":40,"side":"right","stroke_count":6,"box":{"x":512.5,"y":1830,"w":76,"h":30}}
```

`box` は描画面の座標の箱で、値は地図ごとに変わる（上の値は形を示す例）。

ボディのキーは上の 4 つと共通の `wait`・`wait_timeout_ms`・`include_state` を受け付け、他はエラーになる。

筆跡は、人が地図のペンで描く線と同じもの（`NMapDrawings.BeginLineLocal(position, DrawingMode.Drawing)` → `UpdateCurrentLinePositionLocal` → `StopLineLocal` を 1 本ずつ）で、
キャラクターの標準色になる。ペンの選択（`SetDrawingModeLocal`）は変えない。MOD 独自の文字・凡例・オーバーレイは使わない。
字は 7 セグメント風で、描画面の座標（`NMapDrawings` のローカル座標。ゲームが内部で半解像度の `SubViewport` に 0.5 倍して置く）で数字 1 文字が幅 16・高さ 30、`%` が幅 20、数字同士および数字と `%` の間隔は 12。
`pct` の十進表記（先頭に 0 を付けない）の各数字と `%` を、次の線分の組で書く（角は TL(0,0)・TR(16,0)・ML(0,15)・MR(16,15)・BL(0,30)・BR(16,30)、1 行の矢印の列が 1 本）。

| 字 | 筆跡 |
|---|---|
| `0` | TL→TR→BR→BL→TL |
| `1` | TR→BR |
| `2` | TL→TR→MR→ML→BL→BR |
| `3` | TL→TR→BR→BL、ML→MR |
| `4` | TL→ML→MR、TR→BR |
| `5` | TR→TL→ML→MR→BR→BL |
| `6` | TR→TL→BL→BR→MR→ML |
| `7` | TL→TR→BR |
| `8` | TL→TR→BR→BL→TL、ML→MR |
| `9` | MR→ML→TL→TR→BR→BL |
| `%` | (0,30)→(20,0)、(0,0)→(7,0)→(7,7)→(0,7)→(0,0)、(13,23)→(20,23)→(20,30)→(13,30)→(13,23) |

箱の幅は `数字の桁数 × (16 + 12) + 20`。`40%` は 6 本で幅 76、`100%` は 6 本で幅 104。`stroke_count` は書いた本数。

位置: マスの中心 C（`NMapScreen.GetLineEndpoint` と同じ `Position + PivotOffset`）とマスの表示幅 w（`Size.X` を描画面の倍率に直した値）から、
箱の左端を右側なら `C.x + w/2 + 8`、左側なら `C.x − w/2 − 8 − 箱の幅`、上端を `C.y − 15` に置く。マスの真横は辺が通りにくい（`NMapScreen.SetMap` の配置）。
左右の選択: 各側の「消す範囲」（下の `erase_map_potion_note` と同じ）と、既存の消しゴムでない線（ペンの半幅ぶん太らせる。消しゴムで消えた線も含む）の交差の本数を数え、少ない側を選ぶ（同数なら右）。
箱が描画面（`(0,0)`〜`NMapDrawings.Size`）からはみ出す側は選ばず、両側ともはみ出すならエラー。`side` と、描画面の座標の `box` を返す。
ペンと消しゴムの太さは、`NMapDrawings._lineDrawScene`・`_lineEraseScene` を `Instantiate` した `Line2D.Width` の 2 倍（描画面の単位）を実行時に読む。読めなければエラー（`Map drawing line width unavailable`）。

拒否（1 本も描かない）: 閉じた地図、閉じる演出中、見えていない地図、キャップストーン画面（デッキ表示・一時停止メニュー、`NCapstoneContainer.InUse`）、
移動中・部屋の切り替え中・移動操作の処理待ち、手描きや消しゴムの操作中（`IsLocalDrawing`）、地図が現在のラン・幕でない（`NMapScreen._runState`・`_map`）、
`input_id` の不一致（`Map potion label input changed or is unavailable`）、投影条件や基礎率が読めない（`standard_projection` が真でない）、
訪問済み・現在の幕に表示ノードのない座標・Monster/Elite/Boss でないマス・最終幕の Boss、
`forced_by_room` がそのマスの種別で真なのに `pct` が 100 でない。強制でない部屋の `pct: 100` は受け付ける。
一時停止メニューなどの共通の拒否（`GetGameplayActionBlockingError`）が先にかかる。トップバーから開いた閲覧用の地図でも書ける。
書いている途中でゲームが例外を投げたら、その本を `StopLineLocal` で閉じてエラーを返す（書けた筆跡は残り、`stroke_count` に本数が入る）。

筆跡はゲームの地図の描画そのものなので、`NMapDrawings.GetSerializableMapDrawings` でセーブされ、再開時に `LoadDrawings` で戻る。
幕が変わると `RunManager.GenerateMap` → `NMapScreen.SetMap(clearDrawings: true)` → `ClearAllLines` で消え、消しゴムの「クリア」ボタン（`OnClearMapDrawingButtonPressed` → `ClearDrawnLinesLocal`）でも消える。
MOD はどこに何を書いたかを覚えない。消すときは応答の `col`・`row`・`pct`・`side` をクライアントが渡す。

### `erase_map_potion_note`

単人の `POST /api/v1/singleplayer` で、`draw_map_potion_note` で書いた数字をゲームの消しゴムで消す（schema 2.25.0）。
`col`・`row`・`pct`・`side`（`right` / `left`）に `draw_map_potion_note` の応答の値を渡す。`expected_input` は取らない（基礎率が変わった後に消すため）。

```json
{"action":"erase_map_potion_note","col":3,"row":1,"pct":40,"side":"right"}
```

```json
{"status":"ok","erased_stroke_count":6,"redrawn_stroke_count":0,"box":{"x":512.5,"y":1830,"w":76,"h":30}}
```

`draw_map_potion_note` と同じ計算で箱 B を求める。座標は現在の幕の表示ノードなら、訪問済みでも種別を問わない。
消しゴムの中心線は B をペンの半幅と 4 だけ広げた矩形を、左上から横向きのジグザグ（行の間隔は消しゴムの幅の 0.75 倍）で下端まで塗る 1 本（`BeginLineLocal(position, DrawingMode.Erasing)`）。
消しゴムが届く範囲はその矩形を消しゴムの半幅だけ広げた矩形になる。
消す前に、消しゴムでない既存の線のうち、消す範囲と交わり、子の順で後にある消しゴムの線が（消しゴムの半幅＋ペンの半幅の距離で）届かない線だけを分ける。後の消しゴムが届く線は、以前の `erase_map_potion_note` や人の消しゴムで消えている（全体か一部）ので、数えも描き直しもしない（消えた数字や人が消した線を戻さない）。以前の消す操作で描き直した写しは、その消しゴムより後にあるので対象に残る。
分けた線のうち、全頂点が B（ペンの半幅と、筆跡の開始点の補正やセーブ時の量子化に備えた余裕 2 を足す）の中にある線は数字の筆跡とみなして `erased_stroke_count` に数える。
それ以外で消す範囲と交わる線（経路の線・人の手描き）は、消しゴムの後に元の子の順で同じ頂点を描き直し、`redrawn_stroke_count` に数える。同じ頂点列の線は 1 回だけ描き直す。
`NMapDrawings` の消しゴムは同じ `SubViewport` の減算ブレンドの `Line2D` で、先に描かれた線だけを薄くするので、描き直した線は欠けない。元の線は消さない（人が同じ線をなぞり直したのと同じ）。
B の中だけに収まる人の小さな線は、数字の筆跡と区別できず一緒に消える。人が一部だけ消していた線は描き直さないので、今回の範囲の中で見えていた部分も消える。数字が無くても成功する（`erased_stroke_count: 0`）。

拒否は `draw_map_potion_note` の画面のガードと同じ（キャップストーン画面・移動中・手描き中・別の幕の地図など）。
消しゴムの途中で例外が出たらエラーを返し、`redrawn_stroke_count: 0` を入れる。描き直しの途中で例外が出たらエラーと、そこまでに描き直した本数を返す（消しゴムは残る）。

ゲーム側の出典（`sts2-ae309f85`）は `NMapDrawings.BeginLineLocal`・`UpdateCurrentLinePositionLocal`・`StopLineLocal`・`BeginLine`・`CreateLineForPlayer`・
`UpdateCurrentLinePosition`・`GetDrawingStateForPlayer`・`_Ready`（`_lineDrawScene`・`_lineEraseScene`・`_eraserMaterial`）・`GetSerializableMapDrawings`・`LoadDrawings`・`ClearAllLines`・`ClearDrawnLinesLocal`、
`NMapScreen.SetMap`・`GetLineEndpoint`・`OnClearMapDrawingButtonPressed`・`OnCapstoneChanged`、`NCapstoneContainer.InUse`、`RunManager.GenerateMap`、`ActMap.GetPoint`。

`set_map_potion_labels`（schema 2.23.0〜2.24.0 の MOD 独自の文字の表示）は撤去した。呼ぶと
`set_map_potion_labels was removed in schema 2.25.0; use draw_map_potion_note / erase_map_potion_note` のエラーを返す。

### `select_card`

Select a card in a card selection overlay.

```json
{ "action": "select_card", "index": 0 }
```

| Parameter | Type | Required | Description |
|---|---|---|---|
| `index` (alias `card_index`) | int | Yes | 0-based index in the latest full `card_select.cards` candidate list; no scrolling required |
| `expected_uid` | string | No | `card_select.cards[].uid` (schema 10; rows have uids only during a combat). When given, the grid candidate (same normalized snapshot the click uses) or choose-a-card holder at `index` must have this uid. A mismatch never presses. The uid is checked before anything is revealed; on a grid hidden under the map or a peek it is checked again after revealing, on the snapshot the click uses, and if that second check fails nothing is pressed but the screen stays revealed and the error carries `revealed`. Out of combat (no uids) it is always refused |
| `expected_selection_id` | string | No | `card_select.decision_context.choice_identity.selection_id` (schema 2.6.0). Requires `expected_uid` and the currently visible combat choose screen. See [選択 ID で照合する選択とスキップ](#選択-id-で照合する選択とスキップ) |
| `expected_pickup_input` | string | No | `card_select.pickup_choice.input_id` (schema 2.21.0). Requires a matching `ready` pickup choice. See [取得時の入力 ID で照合する選択とスキップ](#取得時の入力-id-で照合する選択とスキップ) |

**Behavior varies by screen type:**
- Grid screens: pass the original model at the full candidate index to the concrete game's
  `OnCardClicked(CardModel)` once, whether on screen or off screen. Already selected cards toggle off
  when the game permits it. Deck screens with previews open them at `max_select` or on confirm.
- Simple / combat-pile grids: honor manual confirmation or immediate completion according to the
  screen's preferences. Immediate completion returns success without reading the closed screen.
- Choose-a-card screens (potions, effects): picks the card immediately.

On grid screens the result carries the outcome read back from the screen: `selected` (true when the card is
now in the selection), `selected_count`, `min_select` / `max_select`, and `preview_showing` when the press
opened the preview.

Returns `status: error` when the press would not land: while a preview is open (use `confirm_selection` or
`cancel_selection` — pressing through it corrupts the preview row), and when the screen refuses the press
because its selection is already full. A hidden screen is first revealed when `reveal_on_action` is true
(see [隠れている選択画面](#隠れている選択画面screen_visible--hidden_by--reveal_on_action追加schema-4));
the result then carries `revealed`. A screen that cannot be revealed or stays hidden, an unavailable candidate
list, invalid index, or missing click method also returns error. The index and candidates are checked before
the map is closed. A click exception returns error with its underlying cause;
the game may already have changed state, so re-read state before another action. There is no retry
through holders, scrolling, or direct selection-set mutation.

### `confirm_selection`

Confirm card selection (grid screens only).

```json
{ "action": "confirm_selection" }
```

With a preview open, presses the preview's own confirm, which applies the selection. Otherwise presses the
screen's confirm, which on most of these screens **opens the preview** rather than applying anything — the
message says which of the two happened, so a two-step screen needs two calls. Not needed for choose-a-card
screens.

Returns `status: error` rather than an `ok` that does nothing when fewer than `min_select` or more than
`max_select` cards are selected, when no confirm button is enabled, or when the press was swallowed (the
screen is still open and no preview appeared).

A hidden screen (`reveal_on_action: true`) is revealed first, and the result carries `revealed`; one that cannot
be revealed returns error without pressing anything.

### `cancel_selection`

Cancel or close the card selection overlay.

```json
{ "action": "cancel_selection" }
```

The optional `expected_selection_id` (schema 2.6.0) restricts this action to skipping the matching combat choose
screen with an enabled, visible skip button.
The optional `expected_pickup_input` (schema 2.21.0) restricts it to the matching `ready` pickup choice with an
enabled, visible skip button. See [取得時の入力 ID で照合する選択とスキップ](#取得時の入力-id-で照合する選択とスキップ).

**Behavior:**
- If a preview is showing: cancels back to the selection grid. This also **clears the selection** — the game's
  own cancel empties the set, so the grid comes back with nothing selected.
- For choose-a-card screens: clicks the skip button (if available).
- Otherwise: closes the selection screen (if cancellation is allowed).
- A hidden screen (`reveal_on_action: true`) is revealed first (its skip and preview buttons are disabled or
  invisible while hidden), and the result carries `revealed`; one that cannot be revealed returns error.

#### 選択 ID で照合する選択とスキップ

schema 2.6.0 の認証付き POST（単独・マルチ）では、現在の戦闘 choose の
`card_select.decision_context.choice_identity.selection_id` を `expected_selection_id` に渡せる。

```json
{ "action": "select_card", "index": 0, "expected_uid": "POMMEL_STRIKE#g1", "expected_selection_id": "session/42/7" }
```

```json
{ "action": "cancel_selection", "expected_selection_id": "session/42/7" }
```

実行スレッド上で、最上段の可視 choose、保留中の呼出し、現戦闘の試行と選択 ID の完全一致を確かめる。
選択では `expected_uid` が必須で、現在の候補個体の登録済み UID に照合する。表示直後でゲームが選択を受け付けない間はエラーを返す。
スキップには表示中かつ有効な skip ボタンが必要。同じ呼出しへの ID 付きの押下は一度だけ受け付ける。
古い・別試行・不明な ID、別種の overlay、隠れた画面は、覆いもボタンも操作せずに `status: error` を返す。
`expected_selection_id` を省略した呼出しでは、従来どおり画面の表示回復・選択・キャンセルを行う。
対応版を確認する。以前の版は未知の引数を無視する。

#### 取得時の入力 ID で照合する選択とスキップ

単独・マルチの `select_card` と `cancel_selection` に、直前の `card_select.pickup_choice.input_id` を任意引数として渡せる。
`expected_pickup_input` は空白以外を含む文字列で、`expected_selection_id` と `expected_uid` は併用できない。

```json
{ "action": "select_card", "index": 0, "expected_pickup_input": "pickup/<opaque id>" }
```

```json
{ "action": "cancel_selection", "expected_pickup_input": "pickup/<opaque id>" }
```

ゲームスレッドで GET と同じ観測を行い、現在の `ready` 入力との完全一致、本人の候補 holder または実 skip ボタンを確かめる。
入力が古い、使用済み、照合不能、画面が裏にある場合は、覆いもボタンも操作せず `status: error` を返す。照合付き押下は 1 回だけ受け付ける。
`status: ok` は `NChooseACardSelectionScreen.CardsSelected` が待つ Task が押下で正常完了したことを示す。次の state は独立した GET で取得する。
`confirm_selection` は不要。引数を省略した場合は既存の手動操作、戦闘の選択 ID、鍛冶・その他の選択画面の経路を使う。

### `select_bundle`

Open a bundle preview in the bundle selection screen.

```json
{ "action": "select_bundle", "index": 0 }
```

| Parameter | Type | Required | Description |
|---|---|---|---|
| `index` | int | Yes | 0-based bundle index from `bundle_select.selectable_indices` |

3つの束操作は、ゲームスレッドで最新の前面性と操作可否を再確認してから対象を1回押す。操作できなければ `status: error` を返し、覆いと束には入力しない。再取得した state から次にできる操作を判断する。

### `confirm_bundle_selection`

Confirm the currently previewed bundle when `bundle_select.can_confirm` is true.

```json
{ "action": "confirm_bundle_selection" }
```

### `cancel_bundle_selection`

Cancel the bundle preview when `bundle_select.can_cancel` is true.

```json
{ "action": "cancel_bundle_selection" }
```

### `select_relic`

Press the relic holder at the provided index of a complete relic choice.

```json
{ "action": "select_relic", "index": 0 }
```

| Parameter | Type | Required | Description |
|---|---|---|---|
| `index` | int | Yes | 0-based relic index |

### `skip_relic_selection`

Press the visible, enabled skip button of a complete relic choice.

```json
{ "action": "skip_relic_selection" }
```

### `open_treasure_chest`

現在の宝箱の `can_open=true` で開封する。主スレッドで箱を再確認し、本体のボタンを 1 回押す。
開封が受理されると本体が箱を無効にするので、開封の再要求はエラーになる。

```json
{ "action": "open_treasure_chest", "expected_treasure_input": "<closed input_id>" }
```

### `claim_treasure_relic`

Claim a relic from an opened treasure chest.

```json
{ "action": "claim_treasure_relic", "index": 0, "expected_treasure_input": "<offered input_id>" }
```

| Parameter | Type | Required | Description |
|---|---|---|---|
| `index` | int | Yes | 現在の `treasure.relics[].index` |
| `expected_treasure_input` | string | No | 現在の `treasure.input_id` |

`expected_treasure_input` は宝箱の 3 操作の任意引数。指定すると同じ入力を押下直前に照合する。
成功応答は `status: "ok"`、`action`、押下元の `input_id` を返し、claim には `index` と `relic_id` も付く。
これは押下の受付を示す。取得後の独立 GET で同じ本人の `player.relics` の対象 ID が 1 個増えたことと、
次の選択か通常退出が可能になったことを確認する。標準では退出後、同階の地図で `map.travel_enabled` と `map.next_options` を確認する。

### `crystal_sphere_set_tool`

Switch to a tool in `crystal_sphere.enabled_tools` while divinations remain.

```json
{ "action": "crystal_sphere_set_tool", "tool": "big", "expected_crystal_sphere_input": "…" }
```

| Parameter | Type | Required | Description |
|---|---|---|---|
| `tool` | string | Yes | `"big"` or `"small"` |

### `crystal_sphere_click_cell`

Press a center in `crystal_sphere.clickable_cells` while divinations remain.

```json
{ "action": "crystal_sphere_click_cell", "x": 4, "y": 7, "expected_crystal_sphere_input": "…" }
```

| Parameter | Type | Required | Description |
|---|---|---|---|
| `x` | int | Yes | Cell x-coordinate |
| `y` | int | Yes | Cell y-coordinate |

### `crystal_sphere_proceed`

Leave the Crystal Sphere when `divinations_left` is 0 and `can_proceed` is true.

```json
{ "action": "crystal_sphere_proceed", "expected_crystal_sphere_input": "…" }
```

3 操作で共通の任意引数 `expected_crystal_sphere_input` は直前の `crystal_sphere.input_id`。
指定した ID が押下直前の入力と一致しなければ、エラーを返す。
成功応答は `status: "ok"`、`action`、押下元の `sphere_id`・`input_id`、`message` を返す。
切替は対象の `tool`、クリックは対象の `x`・`y` と押下時の実効 `tool` を返す。
退出のメッセージは `Proceeding from Crystal Sphere`。
成功応答は押下の受付を示す。切替・開示・報酬・退出の成立は独立 GET の観測で確認する。

---

## Multiplayer Additions

### GET — Additional Top-Level Fields

```jsonc
{
  "game_mode": "multiplayer",
  "net_type": "SteamMultiplayer",
  "player_count": 2,
  "local_player_slot": 0,      // Index of local player in players array
  "players": [                  // Summary of all players
    {
      "character": "The Ironclad",
      "hp": 72, "max_hp": 80,
      "gold": 99,
      "is_alive": true,
      "is_local": true
    }
  ]
}
```

### Battle State Additions

```jsonc
{
  "battle": {
    "all_players_ready": false
    // Same shape as singleplayer (round, turn, is_play_phase, enemies).
    // Player state lives in top-level "player" (local) and "players" (all).
  },
  "players": [
    {
      "character": "The Ironclad",
      "hp": 72, "max_hp": 80,
      "gold": 99,
      "is_alive": true,
      "is_local": true,
      "is_ready_to_end_turn": false   // Only present during combat
    },
    {
      "character": "The Necrobinder",
      "hp": 60, "max_hp": 66,
      "gold": 80,
      "is_alive": true,
      "is_local": false,
      "is_ready_to_end_turn": false,
      "pets": [                       // Omitted for local player (pets are under top-level "player")
        {
          "id": "OSTY",
          "name": "Otsy",
          "alive": true,
          "hp": 12, "max_hp": 12,
          "block": 0,
          "status": [ /* Power Objects */ ]
        }
      ]
    }
  ]
}
```

### Map State Additions

```jsonc
{
  "map": {
    "votes": [
      {
        "player": "The Ironclad",
        "is_local": true,
        "voted": true,
        "vote_col": 2, "vote_row": 3
      }
    ],
    "all_voted": false
  }
}
```

### Event State Additions

```jsonc
{
  "event": {
    "is_shared": true,
    "votes": [
      {
        "player": "The Ironclad",
        "is_local": true,
        "voted": true,
        "vote_option": 0
      }
    ],
    "all_voted": false
  }
}
```

### Treasure State Additions

表示中の候補に対する投票。本人の送信直後は予測投票を含む。棄権は `voted=true, vote_relic_index=null`。

```jsonc
{
  "treasure": {
    "is_bidding_phase": true,
    "bids": [
      {
        "player": "The Ironclad",
        "is_local": true,
        "voted": true,
        "vote_relic_index": 0
      }
    ],
    "all_bid": false
  }
}
```

### Multiplayer-Only Actions

**End turn (vote):**
```json
{ "action": "end_turn" }
```
In multiplayer, this is a vote. The turn ends only when all players submit.

**Undo end turn:**
```json
{ "action": "undo_end_turn" }
```
Retract the end-turn vote before all players have committed.

All other actions work identically to singleplayer.
