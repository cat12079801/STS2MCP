# 本家との差分（この fork で直した・足したこと）

この fork（`cat12079801/STS2MCP`）が本家 [`Gennadiyev/STS2MCP`](https://github.com/Gennadiyev/STS2MCP) の `main` と何が違うかを、
機能・API・state の項目ごとに現在形でまとめる。変更履歴ではない。経緯は各 PR に、API の正確な契約は
[`raw-simplified.md`](raw-simplified.md) と [`raw-full.md`](raw-full.md) にある。

- **基点**: 本家 `main` の `55e0648`（Fix game API compatibility with STS2 v0.107, #123）。本家はそこから進んでいない（この文書を書いた時点）
- **方針**: 本家には PR も issue コメントも出さない。この fork の内部の記録として持つ（使う側のリポジトリ `cat12079801/sts2` の方針）
- **PR 番号**: `#N` はこの fork の PR（`cat12079801/STS2MCP#N`）。本家の PR は「本家 #N」と書く。
- **更新のしかた**: MOD の PR で差分を足した・変えたら、同じ PR でこの文書の該当する項目を書き換える。
  使う側で見つけた未解決の問題は `cat12079801/sts2` の `MCP_ISSUES.md` にあり、直したらそちらから消してここに書く

## ゲームの版

- **対応するゲームは v0.115.0**（`5b7e59a8`、`sts2.dll` SHA-256 先頭 `370a9fc5`）。schema 3.0.0 が v0.115.0 に合わせた版
  この DLL を参照してビルドする。カードの強化プレビューは `CardModel.UpgradeInternal(silent: true)` で複製を強化し、
  失敗時は該当カードの欄に理由を出す。エントロピー醸造・三択ポーション・何でも屋+ の版検査は照合済みの DLL を使う。
- 商人の在庫取得・購入は `MerchantSynchronizer` を通す。購入は `Task<bool>` の失敗と選択待ちを扱う。
  多段攻撃の回数は `HitCount`、無ければ `CalculatedHits` を読む（#74）。
- **v0.111 のロビー対応は本家 #132 の方式を取り込んでいる**（`LoadRunLobby.IsAboutToBeginGame()`。本家 `main` には未 merge）（#43）

## 自動戦闘の画面表示

- `POST /api/v1/overlay` は自動戦闘の状態・予算秒数・推奨手を受け取り、`GET /api/v1/overlay` は直近の表示内容を返す。入力の型・長さ・範囲が不正なら 400 を返し、表示と計時を保持する。
- 進行中の戦闘の右上で、版・シード・MODDED の実際の表示の直下にパネルを置く。ラベルが表示されていなければ右上の固定位置を使う。パネルは探索中を青、実行中を緑、判断待ちを黄、応答なしを灰で表示する。見出しの秒数は MOD が毎秒更新し、`phase_id` が変わると数え直す。受信が途切れると `stale_after_s` で応答なしになり、手順を薄く出す。
- 横幅は画面幅に比例し、1080p 相当で約 280 px。横に重なる敵のインテントだけを、上下の揺れを含めた固定の範囲で避ける。縮尺は 0.85 を下限とし、狭いときは手順の行を減らし、それでも収まらなければインテントとの重なりを許して表示する。
- 手順は平文で最大 4 件を出し、残りは「…ほか N 手」で示す。パネルは入力を透過し、確認ポップアップやカード選択などの画面を開いている間は隠れる。戦闘外や `clear` で消える。一般設定の `Auto-Combat Overlay` は既定オンで、切り替えを保存する。 [受け口の契約](raw-full.md#自動戦闘オーバーレイ)（`cat12079801/sts2#1583`、`cat12079801/sts2#1597`）

## 画面なしのゲーム本体からの利用（決着シム）

- sts2 の決着シム（`kecchaku/`、AlphaDefect の Sts2Headless）は、この MOD のソースを参照してビルドし、画面なしのゲーム本体の中で state の生成と操作を使う
- 戦闘・ラン・クリスタル球を進める入口は `McpMod.HeadlessCombat.cs`・`McpMod.HeadlessRun.cs`・`McpMod.HeadlessSphere.cs` の C# API にあり、REST・MCP の操作には公開しない。画面なしの経路は UI のノードを必要とせず、HTTP の待ち受けも起動しない。HTTP の待ち受けを起動済みの場合は headless の初期化を拒む。この排他により、実機の REST の振る舞いと schema は変わらない
- 作り直した戦闘を元の戦闘と比べる検査のために、戦闘中に作られた札の uid の番号を、画面なしのときだけ決まった列で振れる（`HeadlessSetCardUidNumbers`）。実機では設定できず、番号は OS の乱数で決まる。連番では山札にある生成札の同順位が引く順に並ぶので、局面の照合だけに使い、手を選ぶ経路では使わない
- headless の state の `is_resolving` は `false`。報酬一覧で満杯のポーション枠の準備が終わっていない間だけ `true` になる。choose の `prompt` は `Choose a card.` に固定される。ランの `shop.proceed_route` は購入中なら `unavailable`、それ以外なら在庫経由の退出を示す `close_inventory_then_proceed`（`ShopProceedViaInventory`）を返す。`room_input` はダーブと休憩所だけに出し、`room_id` はゲームの乱数と独立した GUID を使う
- headless の偽商人の `shop` は、実機と同じ入力の欄（`room_id`・`current_position`・`standard_solo`・`phase`・`purchase_in_flight`・`proceed_route`・`input_id`）を出す。在庫 6 枠の検査と入力 ID の組み立ては実機と共有する。UI（イベントのノード・前面の画面・入力の覆い・対象選択・ボタン）は無いので検査しない。待ち行列・部屋の移動中・ランの進行中・本人の戦闘個体は、ホストが落ち着くまで進めてから読むので見ない。退出経路は ready の間は `direct` で、`standard_solo` は通信の種別を見ない
- headless の報酬一覧は、満杯のポーション枠の観測（`rewards.potion_exchange`・`rewards.potion_preparation`）と、枠を空ける準備（`HeadlessPrepareRewardPotion`）・取得と退出の照合（`HeadlessCheckPreparedPotionClaim`・`HeadlessCheckRewardPotionProceed`）を、実機と同じ処理で行う。前面の一覧はホストが `HeadlessRunView.RewardInput` で渡し、渡さない間は準備を受け付けない。準備が終わっていない間（`HeadlessRewardPotionPending`）は、ホストが他の操作を止める
- 札の本文の数値は、実機では札を描くとき（`NCard.UpdateVisuals`）に更新される。headless では描かないので、同じ更新を `HeadlessRefreshCardPreview` で行う。MOD が headless だけで呼ぶのは、戦闘中の手札と、札 1 枚の付与のプレビューの付与後の行（実機の `NEnchantPreview`）。戦闘の山に無い付与済みの札と、描かれない複製は、実機でも headless でも本文を読む前に同じ更新をする（[札の本文の数値と付与](raw-full.md#札の本文の数値と付与)）。付与の演出（`NCardEnchantVfx`）と、付与した札を見せる表示（`CardCmd.Preview`。万古の石・節くれ立った槌）が行うデッキの札の更新は、ホストがこの関数を呼んで行う
- headless の選択画面の名前（`screen_type`・`mode`）は実機と同じ。選ぶ枚数が決まっている（`min_select` と `max_select` が同じ）戦闘中の grid は、実機では上限まで選ぶと自動で閉じるが、headless では閉じず `can_confirm: true` になって確定を 1 手待つ
- headless の戦闘中のカード選択 grid は、山札を含む場合にレア度、`CardModel.CompareTo`、uid の順で並べ、山札の内部順は出さない。それ以外はホストが渡した候補順を使う。実機の戦闘パイル選択画面は山札を `RarityAscending` → `AlphabetAscending`、その他を `Ascending` で並べるため、同じ候補でも `index` は異なり得る。決着シムは同じ関数で headless の `index` を写し、実機への送信には uid を使う

## HTTP・応答の共通

- **版の情報**: state の応答（`state_type` を持つもの。`menu`、マルチの `error`、`wait: true` の POST が返す `state` を含む）と `GET /` が `mod_version`（`GET /` は `version`）/ `mod_commit`（同 `commit`）/ `schema` / `schema_version` を返す。state の読み取りに失敗した 500、503 の `retry: true`、POST のアクションの結果とエラー、profile・図鑑・wiki のエンドポイントは返さない。`mod_commit` は焼いた木の git の版で、汚れた木なら `-dirty` が付く（#47）。
  state はゲームの `release_info.json` から `game_version` / `game_commit` も返す（#74）
- **シナリオ用のパイルの品目 ID**（`cat12079801/sts2#1407`）。単独プレイの GET で `passive=1&scenario_card_ids=1` を指定すると、
  空パイル・準備画面も含めて受理の印 `scenario_card_ids: 1` を返す。`scenario_setup_guard=1` と併用できる。
  戦闘の山札・捨て札・廃棄札・プレイ中のパイルの各行に、その時点の実個体の `CardModel.Id.Entry` を `id` として出す。
  読取失敗時は `id: null` と同じ行の `unavailable_reasons.id` を返す。指定なし・値が `1` 以外・非 passive の読み取りでは印と4パイルの `id` を省略する。
  UID とパイルの表示順は既存の方式を使う。項目の形式と取得条件は完全版に記載している。[シナリオ用のパイルの品目 ID](raw-full.md#シナリオ用のパイルの品目-id)
- **`schema`**: state・アクションの契約の版を semver の文字列で返す。現在は `"3.29.0"`（`1.0.0` が整数の `schema_version` 12 の契約そのもので、`1.1.0` は敵の台詞の印の `combat_state`、`1.2.0` は棚卸しから生成した `internal_state`、`1.3.0` は全パワーの付与元・対象の `combat_id`、`1.4.0` は戦闘中の選択画面すべての `battle`、`1.5.0` は無色 4 札（金の斧・エントロピー・スプラッシュ・計略）の入力、`1.6.0` は戦闘全体の札の解決の通し列 `card_resolution_events`、`1.7.0` は敵の HP の無限表示 `hp_display_is_infinite`、`1.8.0` は札の解決の通し列への山札からの自動プレイの予約の行と、戦闘を終えた POST の応答の `ended_combat`、`1.9.0` は選択を待つ処理の鎖 `choice_source.await_chain`、`1.10.0` は出来事の棚卸しの public-missing（戦闘の出来事の通し列 `battle.combat_log`・全選択画面の `decision_context`・`player.potion_generation_pool`・手札の `energy_cost.x_value_if_played`）、`1.11.0` は敵のパワーを付けられるか `can_receive_powers`、`1.12.0` は戦闘の札の `internal_state.deck_version_id` と 4 パイルの行の `rarity`、`1.13.0` は醸造の候補・通知・使用履歴と歯のあるランの修飾子、`1.14.0` は試行と choose の識別子・初手ドロー前の待機段と残りの listener、`1.15.0` は多段攻撃用の戦闘履歴・戦闘の実カード個体の星 X・矢の枠と刺突、`1.16.0` は戦闘中のワッピーの個体行、`1.17.0` は提示中のエンシェント6候補の `deck_targets`、`1.18.0` は無色ポーションの母集団と三択ポーションの飲用前通知、`1.19.0` は複数の味方がいる戦闘での本人の戦闘個体 ID、`1.20.0` は何でも屋+ の使用前の通知元を足す）。`2.0.0` では対象別ダメージの意味と矢の枠の形が変わる。`2.1.0` は `battle.creature_activity` を足す。`2.2.0` は手札の対象別 `damage_input` を足す。`2.3.0` は戦闘の5パイルに連続する強化結果を足す。`2.4.0` は戦闘中のあったか手袋所持者のパワー受取可否を足し、手袋の選択を連続強化の対象に加える。`2.5.0` は豊穣+ の使用前の観測を足す。`2.6.0` は発見の使用前の観測と選択 ID の操作引数を足す。`2.6.1` は非溶解のワッピーのレリックが重複したときの診断を改善する。`2.7.0` は自動戦闘オーバーレイの受け口を足す。`2.7.1` は自動戦闘オーバーレイの表示を調整する。`2.8.0` はシナリオ用のパイルの品目 ID を足す。`2.9.0` は通常店の在庫札に `shop.items[].card` を足す。`2.9.1` は現在のページの本文を `event.body` に返す。`2.10.0` は通常店の購入ロック・退出経路・悪臭ポーションの売値と、店の除去候補のデッキ位置を足す。`2.10.1` は店で開く報酬画面の `proceed` と通常店の Markdown 表示を修正する。`2.11.0` はレリック選択の候補照合と開始時の部屋を加え、選択と宝箱の最大 HP 型候補に値を出す。`2.12.0` は宝箱の明示開封と入力照合を加える。`2.13.0` はクリスタル球の入力照合と報酬への帰属を加える。`2.14.0` はらせんの渦巻き・水浸しの写字室の初期選択肢に原語キーと付与候補を加える。`2.15.0` は標準ソロのキャラクター選択画面に選択済み ID を加える。`2.16.0` は通常イベント9件の付与候補と、開いている付与画面の ID・量・デッキ位置を加える。`2.17.0` は単人のマップの経路描画を加える。`2.18.0` は map の本人にポーション報酬基礎率を出す。`2.19.0` は通常イベントのデッキ効果対象、選択前のデッキ表示と選択一覧のデッキ位置を加える。`2.20.0` は通常イベントの無作為効果の入力と、確定時の札表示を加える。`2.21.0` はレリック取得時のカード選択に受付状態と入力 ID を加える。`2.22.0` はボス報酬の退出分岐とアーキテクトの選択肢の入力可否を加える。`2.23.0` は単人地図のポーション報酬の投影条件と数値表示の置換操作を加える。`2.24.0` は全通常イベントの選択肢キーと致死の印、滑りやすい橋の失う札の位置を加える。`2.25.0` は地図のペンと消しゴムでポーション報酬の数字を書く・消す操作を加え、`2.23.0` の数値表示の置換操作（MOD 独自の表示）を撤去する。`3.0.0` はゲーム v0.115.0 に合わせ、旋律の照会を `has_*_melody` に置き換え、プロファイル・図鑑の勝敗と連勝を標準ソロの統計にする。`3.1.0` は戦闘中の本人のポーション報酬基礎率、現在室の投影条件、地図と戦闘の共通ラン実体 ID を加える。`3.2.0` は束選択の可視性、選択可能な index、選択中の束の index、標準ソロの判定を加える。`3.3.0` はパンドラの箱の変化結果と退出、`3.4.0` はエンシェントの複数行会話の現在行と祝福の入力可否を加える。`3.5.0` は取得時のデッキ対象・通常店の実付与・選択候補のデッキ位置を加える。`3.6.0` は通常イベントの取得候補と交換で手放す品の所持位置を加える。`3.7.0` はレリックのホバーに `relic_id` を加える。`3.8.0` は DARV と休憩所の部屋入力とパンドラの箱の戻り先を加える。`3.9.0` は水晶玉の初期二択に標準ソロの判定を加える。`3.10.0` は前面の水晶玉にも判定を加え、入力 ID に含める。`3.11.0` は戦闘中の局面の再構築に必要な公開欄4つを加える。`3.12.0` は偽商人の入力観測と購入・退出の照合を加える。`3.13.0` は満杯のポーション報酬で枠を空ける操作と照合を加える。`3.14.0` は自分で山札の上に置いた札、プレイの複製の印、恒久札のマッド・サイエンスと罪悪感の値を加える。`3.15.0` はイベントか休憩所から開いた報酬一覧の戻り先と、閉じた一覧の結果を加える。`3.15.1` は画面なしの偽商人に実機と同じ入力の欄を出す。`3.15.2` は画面なしの報酬一覧で満杯のポーション枠の観測と操作を使えるようにする。`3.16.0` はネオー・ダーヴ・タンクスの祝福のレリックで開く選択画面にデッキ位置と、変化の公開結果 `card_select.pickup_transform` を加える。`3.16.1` は画面なしの札 1 枚の付与のプレビューで、付与後の行に増えた数値を出す。`3.17.0` は裁判の `NONDESCRIPT` 判決の無罪の行に、今のデッキの変化元と候補、選択の前に足される疑念 `deck_effect_targets.pending_additions` を加える。`3.18.0` は `card_resolution_events` の各行に記録した手番、悪夢の行に選んだ札 `selected_card`、`combat_history` に作ったオーブの種類ごとの数を加える。`3.18.1` は付与済みの札の本文と強化・降格の表示に、付与の増分を含む数値を出す。`3.19.0` はダーヴの空っぽの檻の提示時の削除可否と、祝福から開く削除一覧のデッキ位置を加える。`3.20.0` は戦闘の格子選択のログに、提示と結果の登録済み UID または欠測理由を加える。`3.21.0` は裁判の `MERCHANT` 判決の無罪の行に、今のデッキの強化できる札と、選択の前に足される羞恥の `pending_additions` を加え、ヴァクーの瓶詰めの霧の提示時の削除可否と、祝福から開く削除一覧のデッキ位置を加える。`3.22.0` は `combat_log` の既定の窓を今の手番の頭まで広げて `turn_first_seq` を、プレイの行に `energy_value` を、野性の行に数えた 0 コストのアタックの数を、エンシェントの祝福を選ぶ画面のデッキに `upgrade_preview` を加える。`3.23.0` は `player.pets` にオスティ・ワッピー以外のペットの行と、オスティの行の `combat_id` を加える。`3.24.0` はネオーの画面に、上部バーから見られる第 1 層の地図を `event.map` として返す。マルチプレイでは `event.map.potion_reward_context` を省略する。`3.25.0` はネオーの精密なハサミ・危険な大鋏の祝福に札ごとの削除可否を、祝福から開く削除一覧にデッキ位置を加える。`3.26.0` は通常イベントのカード報酬に組ごとの生成経路とフックの判定を加える。`3.27.0` は本人の有効な卵の対象になるイベントのカード候補に強化後表示を加える。`3.28.0` は休憩所の料理の除去一覧にデッキ位置を、オーブの行にグラスとダークの内部値を、イベントの変化・札の直接追加にデッキ追加フックの検査を加える。`3.29.0` は標準単人の地図にイベント判定入力 `map.event_context` を加える。Markdown は先頭の行に `mod … · schema 3.29.0 (schema_version 12)` と出す。
  - MAJOR: 後方互換の無い変更（既存の項目の意味・型・形を変える、項目・アクション・列挙の値・`state_type` を消す・名前を変える、構造を変える）。クライアントは MAJOR が同じことだけを求める
  - MINOR: 後方互換の追加（項目・アクション・任意の引数・`state_type`、既存の列挙の項目〔`resolving_reasons`・`upgrade_preview.status`・`can_use_now_reason` など〕の新しい値を足す）。クライアントは足された機能を版で比べず、項目の有無と既存の `unavailable_reasons` / `warnings` の慣習で検出する。知らない値は未観測として安全側で止め、既知の値に読み替えない
  - PATCH: 契約を変えない直し（文書の意味のとおりでなかった値を正す、文書・表示の直し）
  - 版を独自に持つ部分契約（`generation_pool.filter_version`・`scenario_capabilities` の各値・Recorder の `sts2-mod-record/N`）は、その版で判定する。それらの版が変わる更新でも、`schema` は変更の中身で通常どおり動かす（項目の追加は MINOR、意味の変更は MAJOR）
  - 規則の正本は [`raw-full.md`](raw-full.md#common-top-level-fields)
- **`schema_version`（非推奨）**: 整数の版。既存のクライアントと録画メタデータ用に 12 で固定する。
  以下は整数の版の履歴（既存の項目・アクションの意味を変えたり消したりしたときに上げた。6〜12 は追加だけでも、読み手が一式を必須として扱えるように上げた）。
  2 = 死亡中の敵を `enemies[]` に残す（#55）、3 = `map.next_encounters` の撤去（#57）、4 = `card_select` の候補と index を全候補にした（#73）、
  5 = 戦闘の全行の `upgrade_preview` を常時の status 付きにした（`cat12079801/sts2#1003`）、
  6 = 敵の行動の入力契約（追加だけだが、読み手が一式を必須として扱えるように上げた。`cat12079801/sts2#1018`）、
  7 = 札の効果の入力契約（同じく追加だけ。`cat12079801/sts2#1019`）、
  8 = 弱化（Dampen）の入力契約（同じく追加だけ。`cat12079801/sts2#1031`）、
  9 = 破壊（Rend）の入力契約（同じく追加だけ。`cat12079801/sts2#1034`）、
  10 = 検証用の採取の契約（`cat12079801/sts2#1037`。`hand_select.cards[].index` を holder の位置にし、`selected_cards` を常に返すよう意味を変えた）、
  11 = ポーションの使用可否の契約（追加だけだが、読み手が所持行すべてに必須として扱えるように上げた。`cat12079801/sts2#1012`）、
  12 = パワー・レリックの量の入力契約（全 status 行の `dynamic_vars`、パワーの private Data の項目、レリックの `run_state` と手番の数。`cat12079801/sts2#1020`。レリックの `vars` は読めないとき省略から null と理由に変えた）
- **POST の応答は必ず `status` を持つ**（転送の失敗も含む）（#50）
- **メインスレッド待ちの上限**: メインスレッドが 10 秒応答しないか、待ちの列が 32 件を超えたら、アクションを実行せず 503 と `retry: true` を返す。クライアントが諦めた要求は捨てる（#51）
- **`wait: true`**: POST がゲームの落ち着くまで応答を保留し、落ち着いた state ごと返す（`settled` / `changed` / `waited_ms` / `polls` / `state`。`wait_timeout_ms` で上限）（#52）
- **`ended_combat`**: 単独の POST の間に戦闘が終わったら、戦闘が終わった時点（勝利は `CombatHistory.Clear` の前、敗北は `CombatManager.ProcessPendingLoss` の前）のローカル Player の `card_resolution_events` を、その応答の `ended_combat`（`outcome`・`card_resolution_events`・`unavailable_reasons`）で返す。終戦後の state には `combat_history` が無いため。信じてよいのは `wait: true` で落ち着いた応答のものだけ（`wait` なし・待ちの上限では次の POST にずれて付くことがある）。敗北の取得は別の patch で、入らなくても列は出る（schema 1.8.0、`cat12079801/sts2#1113`）
- **`is_resolving` / `resolving_reasons`**: アクションの解決中かを state で示す。呼び出し側の入力を待っている画面では false（#39・#41）。
  手番の初めのドローと手番開始時のフックの間も、戦闘の画面では `player_turn_starting` で解決中と返す（ゲームはこの間 `PlayerActionsDisabled` を戻し、action の列の外でドローする）（#87）
  戦闘の部屋に入ってから戦闘が始まるまでと、戦闘が終わってから報酬画面などが出るまでの `battle` の無い state も、`combat_starting` / `combat_ending` で解決中と返し、
  `message` を局面に合わせる（開始中は `Combat is starting...`。本家は開始中も `Combat ended. Waiting for rewards...` と返す）（#88）
  マップの移動中（`map_traveling`）・閉じる演出の間（`map_closing`）の `map` と、ラン中の部屋の切り替え（`room_changing`）・読み込み中（`run_loading`）の `unknown` も
  解決中と返し、`wait: true` もそこで落ち着いたとみなさない（本家はどれも `is_resolving: false` で返し、`choose_map_node` / `continue` の `wait: true` が途中で返る）（#89）
- **`warnings`**: state の一部を組めなかったとき、その箇所と例外を一覧で返す（黙って欠かさない）（#54）
- **JSON は既定でコンパクト**。`?pretty=1` で字下げ（#45）
- **`GET /api/v1/singleplayer?passive=1`**: 読むだけで UI に触らない（ショップの在庫を開き直す・偽商人や宝箱のボタンを押す、をしない）（#59）。
  `shop.sellable_potions` も在庫を閉じずにそのときの答えを返す（在庫を開いている間は悪臭ポーションに商人の的が無いので出ない。`sell_potion` は従来どおり自分で閉じる）（`cat12079801/sts2#1012`）
- **戦闘外の準備の判定（検証用）**: `?passive=1&scenario_setup_guard=1` の GET に `scenario_setup_guard`
  （`version`・`screen`・`room`〔`RunState.CurrentRoom` の実型名〕・`combat_starting` / `combat_in_progress`〔`CombatManager.IsStarting` / `IsInProgress`〕・
  `run_over`〔`RunState.IsGameOver`〕・`allowed`・`reason`）を足す。許すのは MapRoom の `map`・Neow の EventRoom の `event`・RestSiteRoom の `rest_site` で、
  ラン継続中・戦闘の外・解決中でないときだけ。読めない値は null で許さない。[判定と出典](raw-full.md#戦闘外の準備の判定scenario_setup_guardschema-10)（schema 10、`cat12079801/sts2#1037`）
- **`scenario_capabilities`**: すべての state と `GET /` に、この build が実装する検証用の契約の版を返す（`setup_guard: 1`・`selection_uid: 1`・
  `potion_availability: 1`。0 は未実装）。古い build は未知の引数を無視するので、クライアントはこれで機能を確かめてから条件付きの要求を送る（schema 10、`cat12079801/sts2#1037`。
  `potion_availability` は schema 11、`cat12079801/sts2#1012`）
- **ブラウザからの要求を拒否する**: `Origin` や `Sec-Fetch-*`・`Referer` がある要求は処理前に 403。`Host` は `127.0.0.1:<port>` / `localhost:<port>` だけ。POST は JSON の `Content-Type` が必須（#69）
- **開発コンソール API（既定は無効）**。`STS2_MCP.conf` の `dev_console_enabled: true` で、許可リスト内のコマンドを `dev_console` アクションで送れる。`unlock epochs` は進行中または再開可能なランがないプロファイルですべての年代記を解放し、実行前後の最大アセンションの一致と解放数を返す。[開発コンソール API の仕様](dev-console.md)
  body に `scenario_setup_guard: {version: 1, expected_screen}` を付けると、実行の直前にメインスレッドで上の判定をやり直し、許されないか画面が動いていれば実行しない。
  未知の版・画面・キーは拒否する（schema 10、`cat12079801/sts2#1037`）

## パラメータと識別子

- **`entity_id` は戦闘中に固定**（初見順に割り当て、撃破しても振り直さない）。数値の `combat_id` も出し、`target` にはどちらでも渡せる（#1）
- **カードの `uid`**（例 `STRIKE_IRONCLAD#…`）: 手札・山札・捨て札・廃棄札の全部で戦闘中不変。`play_card card_uid <uid>` で撃てる（#38）。
  uid の番号は乱数で振り、山札の引く順を漏らさない（#79）
- **index 系のパラメータ名の別名**: カード系は `card_index` / `index` の両方を受ける。文字列の数値も受ける。エラー文に受理する名前を書く（#25）
- **ポーションのスロット**: `use_potion` / `discard_potion` は `slot` / `potion_index` / `index` を受ける。`slot` はポーション欄の固定番号。空スロットのエラーは欄の中身を返す（#26）
- **対象の要るポーション・カード**: `target` を省くと、敵が 1 体なら自動で選び、複数ならエラー（黙って消費しない）（#27）
- **ポーションをいま使えるか**: `player.potions[]` の所持行すべてに `can_use_now`・`valid_target_entity_ids`・`can_use_now_reason` を出す。
  ゲームのベルトの使用ボタン（`NPotionPopup.CanEnableUseButton` と holder・所有者・部屋のロック）と対象の選び方（`NTargetManager`・`PotionModel.IsValidTarget`）を
  読むだけで判定し、popup・選択・enqueue・在庫の開閉は起こさない。読めないときは `null`・`null`・`unobserved:<段>` で、使用不可と区別する。
  `use_potion` に `expected_potion_id` を渡すと、使う直前に slot の個体・判定・`target` を照合し、違えば何も使わずに `potion_check` 付きのエラーを返す
  （敵の自動補完・在庫を閉じる操作をしない）。[契約と出典](raw-full.md#ポーションをいま使えるかplayerpotionsschema-11)（schema 11、`cat12079801/sts2#1012`）
- **マップ**: `choose_map_node` は `col` / `row` を受ける。到達できない座標はエラーで、到達できるノードを列挙する（#29）

## メニュー・ランの制御

- **年代記の開封**: `timeline_reveal_epochs` で未開封の断章を 1 段階ずつ開封し、解放画面を確かめてメインメニューへ戻る。`done: true` まで繰り返す。開封は `NEpochSlot.RevealEpoch` を通る（#21）。
  メインメニューの state の `message` が未開封の本数を示す
- **アセンション**: `menu_select` に `ascension` を渡せる。`character_select` の state に `ascension` / `max_ascension` / `ascension_selectable`（#30）
- **標準ソロの選択済みキャラクター**（schema 2.15.0、`cat12079801/sts2#1787`） — `character_select` の
  `selected_character_id` は、出発時に使う `NCharacterSelectScreen.Lobby.LocalPlayer.character.Id.Entry` を返す。
  ソロと確認できて値を取得できないときは `null`、ソロを確認できない場合や対象外の画面ではキーを省略する。
  [契約と出典](raw-full.md#標準ソロで選択済みのキャラクターschema-2150)
- **一時停止メニュー**: `open_pause_menu`（別名 `pause`）で開き、`menu_screen: "pause"` として選択肢（`resume` / `settings` / `compendium` / `give_up` / `save_and_quit` など、見えているボタンだけ）を返す。
  開いている間は、ゲーム操作のアクションをエラーにする（#53）
- **設定画面**: `menu_screen: "settings"` と `in_run` を返し、`menu_select option back` で必ず出られる（設定値そのものは変えられない）（#48）
- **確認ポップアップ**: タイトルと本文を state と markdown に出す（#67）

## 戦闘

- **発見の使用前の観測**（schema 2.6.0） — 基本・強化の発見の実個体が手札にある安定入力で、
  `player.discovery_observation_context` に戦闘・ランの通知元の集計と、親 UID ごとの非 X 費用・通常選択経路を出す。
  生成 override と selector の有無、個体ごとの mock の有無を調べ、判明した迂回条件は `normal_selection_path: false`。
  実手札に対象がない場合と選択中などの非安定入力では省略する。所属・試行の不一致、外部購読、
  未監査の費用補正、読取失敗では `known=false` と理由を返し、`combat` / `run` / `parents` は null。
  [入力契約と出典](raw-full.md#発見の使用前の観測schema-260)（`cat12079801/sts2#1559`）
- **豊穣+ の使用前の観測**（schema 2.5.0） — 強化済みの豊穣が実手札にある安定した戦闘入力で
  `player.abundance_observation_context` を出す。戦闘・ランの通知元の集計、親 UID ごとの非 X のエナジー・星費用、
  ローカルの通常選択経路を返す。手札に対象個体がない場合と選択中などの非安定入力では省略する。
  外部購読、本人・試行・手札の不一致、未監査の費用補正、読取失敗では `known=false` と理由を返し、
  通知元・費用・選択経路をすべて null にする。
  [入力契約と出典](raw-full.md#豊穣-の使用前の観測schema-250)（`cat12079801/sts2#1553`）
- **何でも屋+ の使用前の通知元**（schema 1.20.0） — 何でも屋+ が実際の手札にある安定した戦闘入力で
  `player.jack_observation_context` を出す。combat と run ごとにゲームの通知元の型・ID・件数を集計する。
  run は恒久デッキの札と付加、戦闘側の個体を含む。列を取得できないときは両方を null にして理由を返す。
  [入力契約と出典](raw-full.md#何でも屋-の使用前の通知元schema-1200)（`cat12079801/sts2#1466`）
- **ローカルプレイヤーの戦闘個体 ID**（schema 1.19.0） — 現在の `CombatState.Allies` が 2 体以上なら、選択画面を含む戦闘中の
  `player.internal_state.combat_id` に、戦闘・所有者・味方陣営への所属を照合した `Player.Creature.CombatId` を出す。
  味方が 1 体以下と確認できたときと戦闘外は省略し、読取や照合に失敗したときは null・キー別の理由・パス付き warnings を出す。
  除去回数と各項目の欠測理由は同じ `internal_state` に入る。[入力契約と出典](raw-full.md#本人の戦闘個体-idschema-1190)
- **三択ポーションの飲用前入力**（schema 1.18.0） — 無色瓶所持中の戦闘に `player.colorless_potion_generation_pool` を出す。
  `ColorlessPotion.OnUse` の解放・ラン・戦闘フィルター済みの全型を含む。安定した戦闘入力で三択瓶に既存の介入源がある場合は
  `player.choice_potion_context` に、使用する現物だけを除いた後の既存 listener を slot と段ごとに出す。
  未対応の介入は段と ID、読取失敗は理由を返す。ゲームの通知・生成・抽選を実行せず、山札内の順と将来の出目は秘匿する。
  [無色ポーションの母集団](raw-full.md#無色ポーションの母集団schema-1180)・[飲用前の通知と出典](raw-full.md#三択ポーションの飲用前通知schema-1180)（`cat12079801/sts2#1353`）
- **`vs_targets`**: 手札の敵対象カードに、現在の対象ごとに本体が試算した 1 ヒットのダメージ、適用時のヒット数とその積、対象向けの本文を出す。
  ダメージはブロック吸収分・補正後の HP 減少・超過分の合計。[v0.114.0 の戦闘の契約](#v01140-の戦闘の契約)（#37・#42）
- **戦闘の `upgrade_preview`（手札と全パイル）**: すべての行に、その札そのものを1段強化した結果を `status`（`ready` / `not_upgradable` / `unavailable`）付きで出す。
  `ready` は隔離した複製に `UpgradeInternal` → `FinalizeUpgradeInternal` を当てた絶対値（数値変数の BaseValue・型・対象・キーワード〔local と実効〕・`energy_cost`・`star_cost_state`・付与）。
  複製は現物の購読を外した浅いコピーから作り、UID・パイル・履歴・乱数に触れない。行には `upgrade_level` / `max_upgrade_level` / `local_keyword_ids` / `keyword_ids` / `retain_this_turn` / `single_turn_retain` も出す。
  `?perf=1` で構築時間と複製数を返す。[入力契約と出典](raw-full.md#戦闘の強化結果upgrade_previewschema-5)（`cat12079801/sts2#1003`）
- **札の詳細（手札と全パイル共通）**:
  - `type` / `target_type`、`affliction`、`enchantment`（`{id, amount, status}`。モメンタムは `extra_damage` も）、`dynamic_vars`（現在の `BaseValue`）（#77・#83）
  - 呪詛（`HEXED`）の札だけ `local_ethereal`: 札自身のエセリアル（`GetKeywordsWithSources(KeywordSources.Local)`）。呪術が Global に足すエセリアルを含まないので、呪術が外れた後も残るかが分かる。読取失敗は null・理由・warnings（`cat12079801/sts2#990`）
  - `is_upgraded` / `is_upgradable`、`tags`、パイルにも `can_play` / `unplayable_reason`（#82）
  - パイルの行にも手札と同じ `rarity`（`CardModel.Rarity` の enum 名。札の表の帯に出る公開の値）。読取失敗は null・理由・warnings。山札の行の並びは変えない（schema 1.12.0、`cat12079801/sts2#1133`）
  - 札の効果の入力: `retain_this_turn` / `single_turn_retain` / `sly_this_turn` / `single_turn_sly`（単ターンの保留・Sly の期限。private のフラグ）、
    `base_replay_count` / `extra_replay_this_turn` / `enchanted_replay_count`（`GetEnchantedReplayCount`。Glam の `Disabled` は回数に反映済み）、
    Mad Science の行だけ `tinker_time_rider`、`enchantment` に付与自身の `dynamic_vars`（Glam / Spiral の `Times`）。全行・`ready` に必ずあり、
    false・0 は実値、読取失敗は null・理由・warnings（`ready` は `unavailable`）。読むだけで、付与の数値変数が未作成なら作らずに失敗とする。
    [入力契約と出典](raw-full.md#札の効果の入力schema-7)（schema 7、`cat12079801/sts2#1019`）
  - `energy_cost`: コストの修正（local / global、種別・期限）と、素のコスト・X の捕捉値（#75・#80）
  - `exhaust_on_next_play`（#72）
  - `star_cost_state`: スターコストの基底・canonical・X か・現在値と、一時コストの列（`TemporaryCardCost` の値・ターン終了/プレイで消えるか）を順に。履歴から作らない。[入力契約と出典](raw-full.md#star-cost-state-object追加schema-4)（#95、`cat12079801/sts2#958`）
  - 山札の表示順はゲームの並べ方（`Rarity` → `CardModel.CompareTo`）で、同順位は uid の順。引く順を漏らさない（#79）
- **戦闘中の `card_select`**: 戦闘のパイルから選ぶ行に、戦闘中の `uid` を出す（#70）
- **戦闘中の手札選択（`hand_select`）**: `cards[].index` は `NPlayerHand.ActiveHolders` の位置（`combat_select_card` が押す位置）で、札の無い holder は
  行を出さず後ろを詰めない。行に `uid`（`player.hand[]` と同じ）と `enabled`（覗き見中・オーバーレイあり・戦闘外など、ゲームが押下を無視するときは false）、画面に `min_select` / `max_select`（`_prefs`）と `peeking` を出す。
  `selected_cards` は手札の `_selectedCards`（強化モードの preview の札も含む）を `{index, id, name, uid}` で常に返し、空は `[]`、読めなければ null と理由。
  `can_confirm` と `combat_confirm_selection` は表示中の有効な確定ボタンで判定する。[契約と出典](raw-full.md#手札選択の候補と-uidschema-10)（schema 10、`cat12079801/sts2#1037`）
- **uid で照合する選択**: `combat_select_card` と `select_card`（grid・choose-a-card）に `expected_uid` を渡すと、その index の現在の個体の uid と照合し、
  違えば（同名の別個体・並べ替え後・uid の無い戦闘外を含む）押さずに error を返す。照合は覆いを外す前に行い、grid は覆いを外した後に
  クリックに使う候補でもう一度行う。2 回目で違えば押さないが、画面は表に戻ったままで、error に `revealed` が付く。
  `combat_select_card` は札の無い holder と、ゲームが押下を無視する状態（覗き見中・オーバーレイあり・戦闘外。読めないときも）を、
  `expected_uid` の有無によらず押さずに理由付きで拒否する（schema 10、`cat12079801/sts2#1037`）
- **選択 ID で照合する選択とスキップ**（schema 2.6.0） — `select_card` と `cancel_selection` に
  `expected_selection_id` を渡すと、実行スレッド上で現在の可視 choose と試行・選択 ID を照合する。
  選択には `expected_uid`、スキップには有効で可視のボタンが必要。同じ選択への ID 付き押下は一度まで。
  欠測、古い ID、別試行、隠れた画面、別種の overlay は UI を操作せずエラーになる。
  ID 省略時は従来の操作契約を使う。 [操作契約](raw-full.md#選択-id-で照合する選択とスキップ)
- **戦闘中の選択候補の個体（`combat_instance`）**: 戦闘中の `card_select`（grid・choose）・`hand_select`・`card_reward` の候補行に、
  戦闘のパイルのちょうど1つにある札は `{source: "pile", pile, uid}`（パイルの行と同じ uid）、パイルに無い候補（3 択の生成札など）は
  `{source: "detached", pile, values}`（uid を発行せず、型・段階・数値・付与・キーワード・単ターンの期限・リプレイ・コストを候補から直接読む。
  可否・対象は評価しない）を付ける。2 つのパイルにある札は対応付けず理由付きの null。`index` と画面の識別は変えない。戦闘外の画面は従来どおり。
  [入力契約と出典](raw-full.md#選択候補の個体combat_instanceschema-7)（schema 7、`cat12079801/sts2#1019`）
- **戦闘中の選択画面の `battle`**（schema 1.4.0）: 戦闘中（`CombatRoom` で `CombatManager.IsInProgress`）に出る選択画面の state（`state_type` が `_select` で終わるもの。`hand_select`、grid と choose-a-card の `card_select`、`bundle_select`、`relic_select`）すべてに、戦闘の画面と同じ作り方の `battle` を付ける（単独・マルチとも）。画面のクラスでなく `state_type` で決めるので、計略・未来視の雫の山からの選択（`NCombatPileCardSelectScreen`）も、今後の選択画面も付く。`state_type`・隠す情報は変えず、戦闘の外の選択画面と選択画面でない state には付けない。[入力契約と出典](raw-full.md#戦闘中の選択画面の-battleschema-140)（`cat12079801/sts2` の MCP_ISSUES D-15）
- **選択を開いた元（`choice_source`）**（schema 1.5.0）: 戦闘中に `CardSelectCmd` が開く選択画面（`hand_select`、choose-a-card と `NCombatPileCardSelectScreen` / `NSimpleCardSelectScreen` の `card_select`）に、選択を開いた入口（転送した外側の入口も）・`PlayerChoiceContext` の連鎖と各 context の model stack（上が選択を開いた model。計略の `StratagemPower`・エントロピーの `EntropyPower`・スプラッシュの札）・進行中のカードのプレイ（uid・何回目の解決か）・上の model が走らせている通知とその列で後ろに残る listener（山札の順は出さない）を付ける。`CardSelectCmd` の 8 つの入口に読むだけの Harmony の patch を当てて引数を記録し、選択の Task が終わったら消す（終わった戦闘の記録も捨てる）。分からないときは `known: false` と理由。[入力契約と出典](raw-full.md#選択を開いた元choice_sourceschema-150)（`cat12079801/sts2#1084`）
- **選択を待つ処理の鎖（`choice_source.await_chain`）**（schema 1.9.0）: `choice_source` に、開いている選択を待っている async の呼出しを内側から外へ並べた鎖を付ける。`CardSelectCmd` の入口が返した Task から、それを `await` している状態機械を 1 段ずつたどり（.NET の Task の継続と各状態機械の awaiter を読むだけ）、`Hook.AfterPlayerTurnStart` / `AfterShuffle` / `BeforeHandDraw` の走っている段と後の段、その段が始まったときに本体が作った列での位置と後ろでいま走る listener（山札にあった札の順は出さない）、`CardPileCmd.Shuffle` とそれを起こしたドロー（残りの枚数・手番の初めのドローか）または山札からの自動プレイの予約（`card_resolution_events` の `call_id`）、`CombatManager.SetupPlayerTurn` / `RunAutoPrePlayPhase` の残りの段を出す（エントロピー・計略の続き）。段の初めの山札の札は、その 3 つの Hook の間だけ `CombatState.IterateHookListeners` の列を作る前に読むだけの Harmony の prefix で記録する。分からないときは `known: false` と理由。[入力契約と出典](raw-full.md#選択を待つ処理の鎖choice_sourceawait_chainschema-190)（`cat12079801/sts2#1115`）
- **戦闘の出来事の通し列（`battle.combat_log`）**（schema 1.10.0）: 戦闘中の `battle` に、その戦闘で起きたことを起きた順に並べた列を付ける。通知（`Hook` の After/Before 53 件。巡ごとに上書きしている listener と引数）、履歴の全種（ドロー・プレイ・生成・被ダメージ〔差し替え前の対象〕・攻撃・ブロック・パワー・エナジーの消費・ポーション・敵の行動・廃棄・捨て札・苦悩）、山の移動（行き先・位置の種類・cloned_by）、シャッフル、札の変化・戦闘からの除外、敵の追加・撃破・逃走、HP・最大 HP・ブロックの命令、エナジーの増減、ポーションの取得・破棄、パワーの付与・増減・消滅、`Modify*` の結果と修正したモデル、光った効果、手番の段階 12 件、選択の結果。行は確定したら変えず `seq` で並べ、1 戦闘 2000 行を保持して state は既定で最後の 100 行（`?combat_log_since=<seq>` でその seq から）。今の本人側の手番がそれより長ければ、手番の頭 `turn_first_seq` まで広げる（schema 3.22.0、`cat12079801/sts2#2538`）。山札の中の移動・山札からの選択の候補・置いた位置の添字は出さず、シャッフルの間の行は新しい山札の順に並ぶので件数だけ（`hidden_rows`）にする。読むだけの Harmony の patch（ID `com.sts2mcp.combatlog`。呼出しを飛ばさない・引数を変えない・乱数に触らない）で記録し、patch の群が当たらない・行を作れないときは `known: false` と理由。戦闘を終えた POST の `ended_combat` にも付ける。[入力契約と出典](raw-full.md#戦闘の出来事の通し列battlecombat_logschema-1100)（台帳は `docs/event-inventory.md`）
- **選択の文脈（`decision_context`）**（schema 1.10.0）: すべての選択画面（`hand_select`・`card_select`〔choose・grid・戦闘外のデッキの画面〕・`bundle_select`・`relic_select`）に、画面を出した入口（`CardSelectCmd` / `RelicSelectCmd` のメソッドと外側の入口）・開いた元（呼出し履歴でいちばん近いゲームのフレーム: レリック・イベント・休憩所の選択肢・札・パワーなど）・開いた時点の `combat_log` の seq・戦闘中は `choice_source` を付ける。戦闘外のデッキ・束・レリックの入口には別の読むだけの patch（ID `com.sts2mcp.decisioncontext`）を当てる。[入力契約と出典](raw-full.md#選択の文脈decision_contextschema-1100)
- **束選択の可視性と操作可否（schema 3.2.0、`cat12079801/sts2#1924`）**。前面性と遮蔽物を `screen_visible` / `hidden_by`、押せる束を `selectable_indices`、選択中の束を `selected_bundle_index` に返す。`standard_solo` は実ランのモード・カスタム有無・人数から判定する。確定・取消を含む3操作は state と同じ判定で、現在押せるノードを1回押す。束操作の `reveal_on_action` は常に false。巻物箱は確定後の独立した GET で全札の追加と戻り先を照合する。[入力契約と出典](raw-full.md#bundle_select--card-bundle-selection-overlay)
- **パンドラの箱の変化結果と退出（schema 3.3.0、`cat12079801/sts2#1925`）**。現在の一覧を型とローカライズキーで認定し、表示全件を実カードの参照で本人の恒久デッキへ対応づける。最前面でのみ同じ画面個体の ID を付けた `close_pandoras_box` が確定ボタンを1回押せる。同型画面が覆う間は背後への操作を拒否する。[状態と操作の契約](raw-full.md#パンドラの箱の変化結果schema-330)
- **エンシェントの複数行会話（schema 3.4.0、`cat12079801/sts2#1926`）**。表示中の行を `event.dialogue_line_index` に返す。途中は `advance_dialogue` が hitbox を1回押し、最終行は `event.options[].input_ready` で受付可能な祝福を示す。[状態と操作の契約](raw-full.md#エンシェントの複数行会話schema-340) · [検証ビルドの入室準備](dev-console.md#エンシェントの複数行会話の採取準備)
- **戦闘の格子選択の UID**（schema 3.20.0）: `battle.combat_log` の `FromSimpleGrid` の確定行は、提示・結果の各札を候補の参照で照合し、画面と同じ登録済み `uid` を出す。候補外や未登録は `uid: null` と行の `unavailable_reasons` を返す。[入力契約と出典](raw-full.md#戦闘の格子選択の-uidschema-3200)（`cat12079801/sts2#2477`）
- **戦闘の試行と choose の呼出し**（schema 1.14.0）: 単独・マルチの `battle.attempt_identity` は MOD の起動セッションと `CombatManager.CurrentCombatId` の組で、ログの初行前にも試行を識別する。戦闘中 choose の `decision_context.choice_identity` と確定した `combat_log.rows[]` の `selection` 行は、同じ `CardSelectCmd.FromChooseACardScreen` の記録を共有する。画面で照合した提示個体の UID を確定行で再利用する。試行を終えたあとの通知は追記から外す。[入力契約と出典](raw-full.md#戦闘の試行と-choose-の識別schema-1140)（`cat12079801/sts2#1203`）
- **初手ドロー前の待機段**（schema 1.14.0）: `choice_source.await_chain` は `CombatManager.SetupPlayerTurn` が待つ `Hook.BeforeHandDraw` の通常段・Late 段を区別する。その段が実際に回す列の現在位置と、後ろで有効な listener を出す。通常段で待つ間は `following` に Late の名前が入り、Late の列は開始時に作られる。関連フレームや列を照合できなければ理由付きで未観測。[入力契約と出典](raw-full.md#選択を待つ処理の鎖choice_sourceawait_chainschema-190)（`cat12079801/sts2#1204`）
- **ポーションの生成候補（`player.potion_generation_pool`）・X の値（`energy_cost.x_value_if_played`）**（schema 1.10.0）: `player` に、ランダムなポーションの候補（`PotionFactory.GetPotionOptions` をそのまま呼ぶ。レアリティと戦闘中に生成できるか）を付ける。手札の X の札の `energy_cost` に、いま撃ったときに効果が読む X（現在のエナジーに `Hook.ModifyXValue` をかけた値。ケミカルX 込み）を付ける。[ポーションの生成候補](raw-full.md#ポーションの生成候補playerpotion_generation_poolschema-1100)・[Energy Cost Object](raw-full.md#energy-cost-object追加schema-4)
- **戦闘中の choose-a-card（3 択ポーションなど）**: 候補の実個体に手札と同じ `uid`・`energy_cost`・`star_cost_state`・札の詳細と `can_play`・`exhaust_on_next_play` を付け、画面に `battle` を付ける（上の「戦闘中の選択画面の `battle`」）。
  選択後の継続（生成時・使用後・空手札の通知）に参加する listener を `card_select.continuation_context` に、候補自身の override を `cards[].continuation_listeners` に出す（通知の hook は呼ばない）。山札にある listener は引く順を漏らさないよう `order: null` と山札のまとまりの開始位置で出し、表示順に並べる。候補の `energy_cost` には `global_modifiers_applied`（パイルに入る前は false）を付ける。
  GET で選択・無料化・生成・抽選をしない。`index` は `select_card` と同じ holder の位置で、札の無い holder は選ばない。版は上げていない（schema 4 のときの追加）。[入力契約と出典](raw-full.md#戦闘中の-choose-a-card追加schema-4)（#95、`cat12079801/sts2#958`）
- **死亡中の敵**: 復活を待つ敵（再結合など）を `alive: false` で `enemies[]` に残し、`revive: {in_turns, hp, power_id, power_name}` を付ける（#55）
- **敵に当てられるか**: `battle.enemies[].hittable` に `Creature.IsHittable`（死亡なら false、それ以外は `Hook.ShouldAllowHitting`。復活中の体節・幻影・実験体は false）の bool をそのまま出す。生死で絞らず全ての敵の行に付け、HP・alive・パワー名から作らない。読めなければ null・理由・warnings。Markdown の HP 行に `Hittable`。版は上げていない（schema 4 のときの追加）。[入力契約と出典](raw-full.md#敵に当てられるかhittable追加schema-4)（#95、`cat12079801/sts2#941`）
- **敵にパワーを付けられるか**（schema 1.11.0）: `battle.enemies[].can_receive_powers` に本体の `Creature.CanReceivePowers`（`CombatState` が無ければ false、それ以外は `Hook.ShouldAllowHitting`。`hittable` と違い死亡では false にしない）の bool をそのまま出す。`PowerCmd.Apply` が付与の前に見る条件で、クイーンの「燃え上がれ」の筋力が付く味方を決める。生死で絞らず全ての戦闘の全ての敵の行に付け、`hittable`・HP・alive・パワー名から作らない。読めなければ null・理由・warnings。Markdown の HP 行に `| Receives powers: yes/no`。[契約・出典](raw-full.md#パワーを付けられるかcan_receive_powersschema-1110)（`cat12079801/sts2#1175`）
- **敵の HP の無限表示**（schema 1.7.0）: `battle.enemies[].hp_display_is_infinite` に、本体の `HpDisplayExtensions.IsInfinite(Creature.HpDisplay)` の bool をそのまま出す（硬い殻 `HardenedShellPower` の上限到達から次の陣営の手番の開始まで、滝の巨人の `TriggerAboutToBlowState` 以後の死亡の継続で true）。ヘル・レイザー（`HellraiserPower.AfterCardDrawnEarly`）が、当てられる敵がすべて無限表示のときに自動プレイの回数を 9 で止める判定の入力。生死で絞らず全ての敵の行に付け、HP・最大 HP・パワー名から作らない。読めなければ null・理由・warnings。プレイヤーの行には出さない（本体でプレイヤーの `HpDisplay` を変える通常の経路が無い）。Markdown は HP の数字の後に ` ∞`。[入力契約と出典](raw-full.md#hp-の無限表示hp_display_is_infiniteschema-170)（`cat12079801/sts2#1088`）
- **敵の行動状態**: 全モンスターの `battle.enemies[].move_state` に現在の行動 ID・follow-up ID・ゲームの行動ログ末尾 ID・遷移可否を公開する。スタン時も実際の復帰先とロックを保持。四値の取得成功時だけ `readable=true`、失敗項目は null・項目別理由・個体別 warnings とし、履歴から推測しない。分岐の事前抽選やゲームの状態変更はせず、Markdown に ID と follow-up を表示する。単独・協力プレイと死亡中の敵で共通、版は上げていない（schema 4 のときの追加）。[入力契約と出典](raw-full.md#敵の行動状態追加schema-4)（#91、`cat12079801/sts2#910`）
- **敵の戦闘内部状態**: 滝の巨人の `battle.enemies[].combat_state` に `is_about_to_blow`（private `_isAboutToBlow`）・`steam_eruption_damage`（private `_steamEruptionDamage`）・`current_pressure_gun_damage`（private `_currentPressureGunDamage`）と、getter の現在値 `steam_boost_amount`（`SteamBoostAmount`。Dread 込み）・`pressurize_amount`・`stomp_damage`・`ram_damage`・`pressure_up_damage`・`siphon_heal`（人数を掛ける前）を公開する。false・0 も実値で、HP・行動 ID・Ascension から作らない。ラン外（getter が Ascension を無視する）・負の値は null。読取失敗は null・項目別理由・warnings。Markdown に `Combat state:` 行を表示。他の敵には出さない。版は上げていない（schema 4 のときの追加）。[入力契約と出典](raw-full.md#敵の戦闘内部状態追加schema-4)（#92・#94、`cat12079801/sts2#954`・`cat12079801/sts2#968`）
- **敵の行動の入力**（schema 6）: ソースから生成した敵の行動表を現在の状態から評価するための入力を、読むだけで公開する。
  `move_state` に `has_follow_up`（終端の行動は false の実値）・`must_perform_once`・状態機械の現在地点と初期地点（`current_state_id` / `current_state_registered` / `initial_state_id`）・
  `performed_first_move`・`spawned_this_turn`・行動ログの全要素 `state_log`（`[{id, is_move}]`、空は `[]`、途中までの配列は返さない）・
  `is_stun` / `stun_handler`（`CreatureCmd.Stun` の Wrapper が包んだ処理を、宣言型・delegate 型を検査して `CreatureCmd.Stun.no_op`・`SlumberingBeetle.WakeUpMove` などの許可リストに対応付ける。未対応は null と理由）・`inputs_readable`。
  敵の行に `slot_name`、`battle.enemy_move_context` に Ascension の段階（`RunManager.HasAscension`）・`is_dread`・`game_mode`・人数・遭遇のスロットと占有個体・本体 DLL の SHA-256。
  `combat_state` を行動の分岐・効果量に効く private の現在値の敵（`Nibbit`・`Toadpole` の前列、`Fabricator` の直前の召喚、`TwoTailedRat` の召喚の待ち・回数、`TestSubject` の復活回数など 12 種）に広げ、
  儀式の status 行に `was_just_applied_by_enemy`。`GetNextState`・`RollMove`・乱数・delegate は呼ばない。項目ごとに成否（null・理由・warnings）を持つ。
  [入力契約と出典](raw-full.md#敵の行動の入力schema-6)（`cat12079801/sts2#1018`）
- **敵の台詞の印**（schema 1.1.0）: 行動の本体の条件分岐が読む台詞の印を `combat_state` に出す。傭兵グレムリン（`GremlinMerc`）の `has_spoken`（private `_hasSpoken`。`GimmeMove` が初回に true にして台詞を出す）と、キンの司祭（`KinPriest`）の `speech_used`（private `_speechUsed`。`RitualMove` が初回に true にして台詞を出す）。どちらも分岐の先は台詞と待ちだけで、攻撃・盗み・筋力の量と行動の遷移は変わらない。false も実値で、行動ログから作らない。読取失敗は null・理由・warnings。[入力契約と出典](raw-full.md#敵の台詞の印schema-110)（`cat12079801/sts2#1065`）
- **レリック選択と宝箱の候補値**（schema 2.11.0、`cat12079801/sts2#1764`） — 表示中の holder を選択コマンドの候補個体と照合し、
  元の添字、候補の完全性、選択開始時の部屋を返す。選択とスキップの直前にも照合する。最大 HP 型 5 種は選択と宝箱で同じ `vars.MaxHp` を返す。
  宝箱などの候補が未初期化の正規モデルなら、`CanonicalVars` からキャッシュへ書き込まずに説明文と候補値を組み立てる。
  [入力契約と出典](raw-full.md#relic_select--relic-choice-overlay)・[検証用 A/B の操作](dev-console.md#レリック選択の採取ケース)
- **宝箱の明示開封と段階**（schema 2.12.0、`cat12079801/sts2#1765`） — 通常 GET で自動開封していたクライアントは、
  `can_open=true` で `open_treasure_chest` を送る。単独・マルチとも、GET は読み取り専用。
  候補は表示中の holder と選択列の実個体を全件照合し、ゲームの添字を使う。本人の投票送信後は次入力を待つ。
  `expected_treasure_input` を使うと開封・取得・通常退出の押下を現在の入力に限定し、Skip 経路への誤送信を防ぐ。
  受付後は独立 GET の所持レリックと次入力を確認する。[入力契約と出典](raw-full.md#treasure--treasure-room)
- **クリスタル球の実効入力と報酬の帰属**（schema 2.13.0、`cat12079801/sts2#1767`） — 戦闘外で、
  `sphere_id`、数値の `divinations_left`、実際の `active_tool` と押せる `enabled_tools` を返す。
  通常ソロの `expected_crystal_sphere_input` で切替・中心セルのクリック・退出を押下直前に照合する。
  セル解決中と、残数 0 から進行ボタンが有効になるまで次の入力を待つ。
  直上の報酬には公開済み最終盤とセッション ID を添え、球に戻った後も同じセッションで観測した消費・個別スキップを照合できる。
  [入力契約と出典](raw-full.md#crystal_sphere--crystal-sphere-minigame)
- **通常イベント9件の付与候補と付与画面**（schema 2.16.0、`cat12079801/sts2#1791`） — 表示中の初期ボタンを
  ローカルイベントと照合し、ロック行を含む `options[].text_key` を返す。選べる付与行の `enchantment_targets` に
  付与 ID・1枚あたりの量・要求枚数を出し、本人の公開デッキの全位置を照合してゲームの述語を満たす札をデッキ順で返す。
  付与画面は実際に保持する付与 ID・量と、本人の現デッキに対応する候補位置を出す。Blitz を除く。
  0件と取得失敗を区別し、Markdown でもキー・量・要求枚数・候補位置・欠測箇所を表示する。
  [通常イベントの契約と出典](raw-full.md#通常イベントの付与先enchantment_targetsschema-2160)
  [付与画面の契約と出典](raw-full.md#開いている付与画面schema-2160)
- **棚卸しから生成した内部状態**（schema 1.2.0・1.3.0・1.12.0・1.13.0）: ゲームのモデルの内部状態を棚卸し（[`state-inventory.md`](state-inventory.md)。`tools/state_inventory.py` がデコンパイルと MOD のソースから候補と被覆を出し、人の判断を `state-inventory-classification.json` に持つ）、人間に見える（public）と分類して `section` を付けた 40 項目を、分類表から生成した許可リスト `McpMod.StateAllowlist.Generated.cs` で読んで、カード・パワー・レリック・player・battle・run の行の `internal_state` に出す。項目ごとに分類の根拠の備考を生成物に持ち、`--check-allowlist`（契約試験 `StateAllowlistContract` も回す）が分類表との一致を、棚卸しの実行が今の版の宣言（型の完全名・C# の型・種別）との一致を、`--check-docs` が棚卸しの文書の再生成との一致を確かめる。宣言フィールド（自動実装プロパティは backing field）だけを読み、参照はカードの uid（山に無いカードには振らない）・`combat_id`・モデルの id にする。読取失敗は null・理由・warnings。山の順・これから出るレリックや報酬の抽選結果・エンシェントの提示の前の中身は載せない。全パワーの行には付与元・対象の `applier_combat_id`・`target_combat_id`（`PowerModel._applier`・`_target`。派生によらず出す。schema 1.3.0）が付く。戦闘の札の行には、戦闘の開始時にデッキから写した札かを表す `deck_version_id`（`CardModel._deckVersion`。`Player.PopulateCombatState` が入れた元の札のモデル id、戦闘中に作られた札は null。泥棒バッタの窃盗の候補。schema 1.12.0、`cat12079801/sts2#1133`）が付く。棚卸しは、基底クラスのメンバーを MOD が派生の分岐（`case`・`is`・その分岐からしか呼ばれない補助）の中だけで読んでいると `partial` と報告し、許可リストで全派生に出すか分類表の `partial_reason` で解消するまで終了コード 4 で終わる。別の型の同名のプロパティの読み取り（受け手の変数の宣言の型が無関係なもの）は被覆に数えない。[入力契約と出典](raw-full.md#棚卸しから生成した内部状態internal_stateschema-120)
- **敵の攻撃の意図**: `battle.enemies[].intents[]` の Attack / DeathBlow（`AttackIntent`）に `attack: {readable, base_damage, hits, resolved_damage}` を公開する。`base_damage` は現在の `AttackIntent.DamageCalc()` の補正前の decimal（invariant culture の文字列）、`hits` は `Repeats`、`resolved_damage` はローカルのプレイヤーが対象のときの `GetSingleDamage`（筋力・脆弱・脱力など込み）。ラベル・本文から逆算しない。ローカルのプレイヤーが居ないときの補正前の値を解決値として出さない。三値の取得成功時だけ `readable=true`、失敗項目は null・項目別理由・個体と意図の位置を識別する warnings。Markdown の意図の行に `[attack: base … | hits … | resolved …]` を表示。単独・協力プレイと死亡中の敵で共通、版は上げていない（schema 4 のときの追加）。[入力契約と出典](raw-full.md#敵の攻撃の意図追加schema-4)（#93、`cat12079801/sts2#956`）
- **パワー（`status[]`）**:
  - `amount` は実効のスタック数（`PowerModel.Amount`）。UI の表示値と違うときだけ `display_amount`（#23）
  - 説明の解決に失敗しても、パワーを捨てずに id・名前・スタック数を返す。UI に出ないが残っているものは `hidden_in_ui`（#24）
  - 観測できる内部状態を許可リストで出す（持続のスキップ・ブロックの基底値・包囲の向き・盗んだ量・拘束の鎖の使用済み・まるくなるが追跡中の札の uid・泥棒が盗んだゴールドと泥棒・強奪の対象 player など）。泥棒・強奪の対象別の項目は `hidden_in_ui` の行にも付ける。活力の `vigor_attack`（private `VigorPower.Data` の攻撃との結合の有無・結合先の攻撃者が所有者か・開始時の量。未結合と読取失敗を区別）を player・敵、`hidden_in_ui`・最小行の活力に付ける。呪術の付与元（`applier_combat_id`、読取の成否を `applier_readable`。付与元なしと読取失敗を区別）を可視性によらず付ける（`cat12079801/sts2#990`。値は全パワーの `internal_state.applier_combat_id` の写しで、付与元を読むのは許可リストの 1 回だけ）。儀式の `was_just_applied_by_enemy`（`cat12079801/sts2#1018`、schema 6）も可視性によらず付ける。爆弾の `damage`（`SetDamage` の威力）、インフェルノ・深紅の衣の `self_damage`、威風堂々（Panache）の `cards_left` / `already_applied`（`cat12079801/sts2#1019`、schema 7）も可視性によらず付ける。マギナイトの弱化（`DAMPEN_POWER`）の private `DampenPower.Data` を、付与した敵の `caster_combat_ids`（`enemies[].combat_id`、昇順）と、弱化で下げた札の `downgraded_cards`（戦闘の uid registry の uid と元の強化段階。registry に無い札は uid を新たに振らず、行ごとに `uid_known=false` と理由）として可視性によらず付ける（`cat12079801/sts2#1031`、schema 8）。破壊（`Rend`）の入力として、すべての行に `PowerModel.TypeForCurrentAmount` の `type_for_current_amount`（負の筋力・敏捷・集中は既存の `type` が `Buff` のまま `Debuff`）と、`ITemporaryPower` を実装するかの `is_temporary_power` を可視性によらず付ける（`cat12079801/sts2#1034`、schema 9）。すべての行に、パワー自身の `DynamicVars` を `{変数名: BaseValue}` にした `dynamic_vars` を可視性によらず付ける（private `PowerModel._dynamicVars` をそのまま読み、getter で作らない。`StringVar` は除く。集合が読めなければ null と理由、変数ごとの失敗はその名前だけ null と理由。`cat12079801/sts2#1020`、schema 12）。量・記録が private Data・フィールドにあるパワー（血の沸騰・カラミティ・絞殺の札ごとの記録、ヘル・レイザーの自動プレイ、オートメーションの残り枚数、闇の抱擁のエセリアルの数、巨大化の結合、硬い殻の受けたダメージ、適応・再結合・幻影の復活待ちと幻影の戻る行動、ネメシスの霊体の予定、怠惰・軟化の枚数、希望の道標の受け渡し中、盗むの盗んだ札）にも型ごとの項目を可視性によらず付ける（札は既存の uid registry を引くだけで、無い札は `uid_known=false`。同じく schema 12）。schema 4 の項目は版を上げずに足した。schema 6・7・8・9・12 の項目は版を上げて足したので、版で必須にしてよい。詳細は [`power-internal-state.md`](power-internal-state.md)（#78・#81・#86・#92・#96、`cat12079801/sts2#980`）
  - 悪夢（`NIGHTMARE_POWER`）の行に、選んだ手札の札の uid と、パワーが持つ複製の中身を `selected_card` で出す。次の手番に手札へ入るのは複製の内容で、元の札をその後に変えても変わらない（schema 3.18.0、`cat12079801/sts2#2379`）
- **戦闘の履歴の要約**（`player.combat_history`）: 開始・完了・廃棄・被ダメ・ブロック獲得の件数、前の手番の uid、この手番の束縛の付与（#76・#81）、金の斧の倍率と同じ戦闘全体・全員の完了したカードの数 `card_plays_finished_this_combat`（schema 1.5.0、`cat12079801/sts2#1084`）。
  この手番の開始・完了の明細 `card_play_events_this_turn`（履歴順。各件に uid・自動プレイの印・複製の印（schema 3.14.0）・実際の対象の `combat_id` / `entity_id`・`play_index` / `play_count`・数えられるコスト `energy_value`（schema 3.22.0、`cat12079801/sts2#2540`。自動プレイは払わなくても札のコスト））。荒廃などの自動プレイの照合用。読めなければ配列ごと null（#95、`cat12079801/sts2#937`）
  戦闘全体の札の解決の通し列 `card_resolution_events`（schema 1.6.0）: 所有者のドロー（uid・`from_hand_draw`）・プレイの開始と完了（`card_play_events_this_turn` の要素と同じ形）・生成（`card_id`・uid・`creator`〔`owner` / `other_player` / 敵などプレイヤー以外は null〕）を、本体の `CombatHistory.Entries` の順のまま、前の手番の終わり・敵の手番・次の手番の初めをまたいで 1 本で出す。行は記録されたら変わらないので、後の snapshot の列は前の snapshot の列で始まる。同じ札の再ドローも行ごとに残す。山札の順・まだ引いていない札は出さない。1 行でも読めなければ配列ごと null。Markdown は種類ごとの件数だけ（`cat12079801/sts2#1088`）
  この列に、山札からの自動プレイ（`CardPileCmd.AutoPlayFromDrawPile`。カスケード・荒廃・騒乱など）の予約を出す（schema 1.8.0）: 呼出しごとの `auto_play_reservation`（`call_id`・親の呼出しの `parent_call_id`・親のモデル `parent`・親プレイの開始行の添字 `parent_play_started_index`・`requested_count`・`position`・`force_exhaust`）、Play に移して画面に表で出した札ごとの `auto_play_reserved`（確保の順の `reserve_index` と uid）、`CardCmd.AutoPlay` に渡した札ごとの `auto_play_dispatch`。子のプレイの開始・完了の行には `reservation: { call_id, reserve_index }` が付く。プレイ不可で開始の行の無い札・終戦で Play に残った札も、確保と消化の行で区別できる。まだ移していない山札の札・乱数は出さない。読取専用の Harmony の patch で記録し、patch が入らない・記録に失敗した戦闘では配列ごと null（`cat12079801/sts2#1113`）
  この列の全行に、記録した時点の `turn_number`（所有者）・`round`・`side` を出す（schema 3.18.0）。死の行進・反復の「この手番に引いた枚数」を、本体の `CombatHistoryEntry.HappenedThisTurn` と同じ条件で数え直せる。この戦闘で所有者が作ったオーブの種類ごとの数は `orbs_channeled_this_combat`（電圧上昇の `CalculatedChannels` の元。無ければ `{}`）（`cat12079801/sts2#2379`）
- **ワッピー**（schema 1.16.0、`cat12079801/sts2#841`）は所有者の `pets[]` に戦闘中の生存・死亡個体を出す。
  `combat_id` は既存の戦闘ログの受け手と対応し、`power_ids` は表示で落ちるパワーも含む。所持時は空配列・HP 0 の行・読取失敗の null を区別する。
  戦闘中に同じ所有者の非溶解のワッピーのレリックが2個以上あれば `pets: null` になり、
  所有者行の `unavailable_reasons.pets` と `warnings` に重複と非溶解の個数を出す（schema 2.6.1、`cat12079801/sts2#1396`）。
  協力プレイでは所有者ごとに数える。戦闘外はレリック行から保存 HP を読める。[公開契約と出典](raw-full.md#戦闘中のワッピーschema-1160)
- **ワッピー以外のペット**（schema 3.23.0、`cat12079801/sts2#2580`）も、所有者の `pets[]` に 1 体 1 行で出す。
  オスティ・ワッピーの後に、残り（パエルの肉兵・ビャードのヒナ・ビャーダインなど）を `PlayerCombatState.Pets` の順で並べ、
  行の欄はワッピーと同じ。オスティの行にも `combat_id` を付ける。[公開契約と出典](raw-full.md#戦闘中のペットschema-3230)
- **親指締め具の多段攻撃の入力**（schema 1.15.0、`cat12079801/sts2#1296`）を、戦闘中のローカル所有者の通常・選択入力に出す。
  - `player.combat_history` に当手番のエナジー消費・最新の未完了 play の uid 別支払い・正の星獲得・オスティの攻撃・旋律 3 種、当戦闘のエセリアル完了件数を出す。[集計契約と出典](raw-full.md#多段攻撃用の戦闘履歴schema-1150)
  - 手札と 4 パイルの星 X 札に保存額・保存 X、手札には手動支払見込み・その補正後 X も出す。[星 X の契約と出典](raw-full.md#戦闘カード個体の星-xschema-1150)
  - `player.arrow_state` に矢枠の順・使用可否、対象別の刺突順と回収カウンタを出す。項目ごとの読取失敗を空や 0 と区別する。[矢の契約と出典](raw-full.md#矢の枠と刺突schema-200)
- **エントロピー醸造**（schema 1.13.0、`cat12079801/sts2#991`）がベルトにある戦闘では、`PotionFactory.GetPotionOptions` の候補を所有者・DLL・レアリティの累積閾値付きで出す。同一 ID の多重度を保持し、所持行と同じ公開変数と、全物理枠での条件付き可否・対象を添える。本体の列挙順で BeforePotionUsed・ShouldProcurePotion・AfterPotionProcured・AfterPotionUsed の override を識別する。本人の使用済みポーションは `PotionUsedEntry` の順で読み、醸造が補充されなかった直後にも履歴を保持する。[入力と出典](raw-full.md#エントロピー醸造playerentropic_brew_poolschema-1130)
- **生成の候補**:
  - `player.generation_pool`: オロビックの酸液の抽選前の候補。本体の `CardModel.IsAllowedInRun`（`CardFactory.FilterForRun`。人数と Blitz）→ `FilterForCombat` を通した一覧で、`filter_version: 2`（#63・#95、`cat12079801/sts2#940`）
  - `player.colorless_generation_pool`: 何でも屋の抽選前の候補（無色の解放済み pool から自身を除き、`IsAllowedInRun` → `FilterForCombat`）。戦闘中だけ（#95、`cat12079801/sts2#940`）
  - `player.other_character_attack_generation_pool`: スプラッシュの抽選前の候補（`UnlockState.CharacterCardPools` から〔2 つ以上なら〕自キャラの pool を除いた解放済みの Attack を `IsAllowedInRun` → `FilterForCombat`）。戦闘中だけ。抽選・強化・結果は出さない（schema 1.5.0、`cat12079801/sts2#1084`）
  - `player.transformation_options`: エントロピーの変化の候補。戦闘のパイルの札ごとに本体の `CardFactory.GetDefaultTransformationOptions(original, isInCombat)` を呼んだ結果の ID（同じ ID・同じ候補はまとめ、uid は序数順）。エントロピーの戦闘だけ。抽選の結果は出さない（schema 1.5.0、`cat12079801/sts2#1084`）
  - `player.unlocked_pools`: 何でも屋・ジャックポット・錬金術と同じ関数で取った、解放済みのカード・無色カード・ポーションの ID（戦闘中だけ）（#71）
- **`end_turn` と `discard_potion` は本体の UI と同じ GameAction を積む**（`EndPlayerTurnAction` / `DiscardPotionGameAction`）。本体の戦闘リプレイに残る（#61）

## v0.115.0 での変更

- 対象別のダメージプレビューは、ゲームのカードの試算（`DamageVar` / `CalculatedDamageVar.UpdateCardPreview`）と同じく `CreatureCmd.GetDamageResultsPreview` に `DamagePreviewTiming.Immediate` を渡す。timing を読むのは `HardenedShellPower.ModifyHpLostBeforeOstyLate`（`Poison` のときだけ）なので、値は v0.114.0 と同じ。例外として、範囲攻撃の印 `ValueProp.IsAoe`（0x40）がある変数は対象別の試算をしない（使うのは Fool の `Timber` だけ。`damage_input.props` に 0x40 が立ちうる）
- 札の `keywords`（`CardModel.HoverTips` から作る）: v0.115.0 の `HoverTips` は、本文に `:energyIcons(` を含む札に、エネルギーのホバーを一律で足す（`ExtraHoverTips` の後ろ）。札ごとの `ExtraHoverTips => EnergyHoverTip`（旧版で 52 枚）は削られた。このため、エネルギーの印がある札の `keywords` に「エネルギー」の行が増えたり、ほかのホバーとの順が変わったりしうる
- `CreatureCmd.Damage` は 1 ヒットごとに `GetDamageResults` を 2 回（`Hook.BeforeDamageReceived` の前と後）呼ぶ。`battle.combat_log` の `kind=modify`（`ModifyHpLost`）の行は 1 ヒットに 2 組出ることがあり（1 組は段〔BeforeWuppy・BeforeOsty・AfterOsty〕ごとの行）、後の組が適用された値。前の組を見分ける欄は無い
- 旋律は `player.combat_history.has_wah_melody` / `has_cho_melody` / `has_ki_melody`（`MelodyCmd.HasWahMelody` / `HasChoMelody` / `HasKiMelody`）。当手番に開始した札のうち、最後の `MelodiesLostEntry` より後のものを調べる。`MelodiesLostEntry` は `battle.combat_log` に汎用の `history` 行で出る
- 休憩所でワッピー（共有イベント `WuppyInTrouble` で入手）の `RESTORE` を HP 0 から選ぶと、ゲームが復活の演出 `NWuppyReviveVfx` を overlay に積む。MOD はその間も `rest_site`（マップが開いていれば `map`）を返し、`resolving_reasons` に `rest_site_vfx` を付ける。演出は約 3 秒で自分から消える。[解決中の判定](raw-full.md#解決中の判定is_resolving--resolving_reasons)
- `GET /api/v1/profile`・`GET /api/v1/compendium` のキャラクター別の勝敗・最速・連勝と全体の `fastest_victory` / `best_win_streak` は標準ソロの統計（`CharacterStats.StandardStats`）。全体の `total_wins` / `total_losses` / `number_of_runs` は、デイリー・カスタムを除く全モード（標準・ブリッツ・ドレッドと、それぞれのマルチ）の合計。キャラクター別に `highest_ascension_won` を出す（v0.115.0 より前のプロファイルでは、ゲームの移行 `ProgressSaveV25ToV26` が `max_ascension` から作った値で、実際に勝った最高のアセンションとは限らない）。[公開契約](raw-full.md#get-apiv1profile)

## v0.114.0 の戦闘の契約

- schema 2.1.0 の `battle.creature_activity` は、通常戦闘と戦闘中の選択で、本人・敵・ペットを含む `ICombatState.Creatures` の活動を返す。
  死亡処理を保留中の個体も含め、`combat_id` と種別ごとの参照、攻撃中の印、Monster を持つ個体の行動中の印を出す。
  取得失敗は該当する列・項目の null と理由で返す。[公開契約と出典](raw-full.md#戦闘個体の攻撃行動の進行schema-210)（`cat12079801/sts2#1491`）
- `vs_targets[].damage` は、現在の対象への 1 ヒットで本体が試算したブロック吸収分・補正後の HP 減少・超過分の合計。
  `total_damage` は同じ試算値とヒット数の積。`damage_cap` は説明用の欄。[ダメージプレビューの契約](raw-full.md#対象別のダメージプレビューschema-200)
- `player.hand[].vs_targets[].damage_input`（schema 2.2.0）は、表示に使う変数の対象別の素値とブロック直前の量を十進数で返す。
  `DamageVar.UpdateCardPreview` と `CalculatedDamageVar.UpdateCardPreview` 内の呼出しから、両段の与え手の戦闘個体 ID、
  共通の `ValueProp` と項目別の欠測理由を出す。[公開契約と出典](raw-full.md#ブロック前のダメージ入力schema-220)（`cat12079801/sts2#1483`）
- `player.can_receive_powers`（schema 2.4.0）は、戦闘中に非溶融のあったか手袋を持つローカルプレイヤーの `Creature.CanReceivePowers`。
  通常戦闘 GET、ギャンブルチップと手袋の手札選択で共通。条件外ではキーを省略し、getter の読取失敗は null と
  `player.unavailable_reasons.can_receive_powers`、warning で示す。Markdown は本人の HP 行に `Receives powers: yes`、`no`、`null (理由)` を出す。
  [公開契約](raw-full.md#本人にパワーを付けられるかplayercan_receive_powersschema-240)（`cat12079801/sts2#1529`）
- `upgrade_preview_followups` は、初手番の本人のギャンブルチップ選択（schema 2.3.0）と、あったか手袋の直接 `FromHand`（schema 2.4.0）に出る。
  選択元を待つ通常段の実フレームの後ろに本人のふいご・骨茶が計2行以上残り、強化余地も2段以上ある場合に、戦闘の5パイルの
  該当 UID 行へ2段目以降を足す。初段は `upgrade_preview` で読む。
  条件外では配列を省略する。該当する選択の停止中のフレームや残りの列が読めなければ `hand_select.unavailable_reasons.upgrade_preview_followups` を返す。
  初段の欠測は既存欄で示し、途中の欠測は配列末尾の `unavailable` と理由で示す。
  [公開契約](raw-full.md#連続する強化結果upgrade_preview_followupsschema-230)（`cat12079801/sts2#1528`、`cat12079801/sts2#1529`）
- 盤石は `player.combat_history.card_plays_with_block_gains_this_turn` を使う。従来の `block_gains_this_turn` は履歴 entry の件数を返す。
- 矢の枠は `Retrieved` / `Away` を返す。ゲームから消えた枠の `destroy_after_impaled` 欄を削除する。
- ワッピーの戦闘参加直前の HP・最大 HP は `battle.combat_log` の `creature` / `added` 行で読む。
  ダメージの試算中に呼ばれる HP 補正はログから除外する。

## レリック

- **パエルの歯のあるランの修飾子**（schema 1.13.0、`cat12079801/sts2#1214`）を `RunState.Modifiers` から `run.internal_state.modifier_ids` に出す。保管札 `stored_cards` と修飾子の列は、空を `[]`、読取失敗を `null`・理由・警告で表す。[入力と出典](raw-full.md#パエルの歯のあるランの修飾子runinternal_statemodifier_idsschema-1130)

- `used_up`（`RelicModel.IsUsedUp`）と `melted`（#62）
- `vars`: 所有レリックの `DynamicVars` の名前 → 現在の値（戦闘中・戦闘外）（#66）。private `RelicModel._dynamicVars` を読み（getter で作らない）、読めなければ null と `unavailable_reasons.vars`、1 変数の失敗はその名前だけ null と理由（`cat12079801/sts2#1020`、schema 12）
- `run_state`: 戦闘をまたいで残る保存カウンタ（ヌンチャク・音叉・`IronClub` の数、`HappyFlower`・`Pendulum`・`PollinousCore` の手番数、`Girya`・`LastingCandy`・`BookOfFiveRings`・`VenerableTeaSet`・`PumpkinCandle`・`SwordOfStone`・`WingedBoots`・`SilverCrucible`・`FishingRod`・`ToyBox`・`WongosMysteryTicket`・`PaelsWing`・`LavaRock`）を戦闘中・戦闘外とも出す。詳細は [`relic-combat-state.md`](relic-combat-state.md#保存カウンタrun_stateschema-12)（`cat12079801/sts2#1020`、schema 12）
- `HappyFlower` / `FakeHappyFlower` は `BeforeSideTurnStart` で手番数を進め、`AfterPlayerTurnStartEarly` で予約分のエナジーを付与する。予約の実値は `internal_state.grant_energy_this_turn` に出す。
- `combat_state`: 戦闘中の内部状態（使用フラグ・カウンタ。苦無・手裏剣・扇子・鎖鎌・レターオープナー・懐中時計の手番の数とオリハルコンの予約を含む）をクラス別の許可リストで出す。詳細は [`relic-combat-state.md`](relic-combat-state.md)（#65・#78）
- **パエルの眼の手動プレイ判定**は `player.combat_history.any_manual_cards_played_this_turn`（bool）に出す。v0.114.0 の `PaelsEye.AnyCardsPlayedThisTurn` と同じ Actor・手番・非 AutoPlay の完了履歴条件を読み、false も保持する。取得失敗は null・理由・warnings。`WhisperingEarring` 所持時の初手番の例外は所持レリック・`turn_number` と合わせて評価する。版は上げていない（schema 4 のときの追加）（#90、`cat12079801/sts2#911`）

## 報酬

- **ボス報酬の退出分岐**（schema 2.22.0、`cat12079801/sts2#1794`）は、標準ソロのボス部屋で `rewards.boss_exit.route` を出す。
  `NRewardsScreen.ShowScreen` の対象ランと終端フラグを照合し、`OnProceedButtonPressed` と同じ順で
  `second_boss_map`、`next_act_map`、`architect` を判定する。二連の第1ボスは `next_boss: {"col":整数,"row":整数}` を伴う。
  非終端などは `other`、必須値の欠測・矛盾や終端のデバッグ上書きは `unknown` と `reason` を返す。
  ボス以外と確定した部屋や対象外のモードでは省略する。
  [契約と出典](raw-full.md#ボス報酬の退出分岐boss_exitschema-2220)
- **部屋へ戻る報酬**（schema 3.15.0、`cat12079801/sts2#2136`）は、標準ソロでイベントか休憩所が開いた非終端の一覧とそのカード三択に
  戻り先 `return_room` を出し、閉じた後の `event.closed_rewards` / `rest_site.closed_rewards` に最後の報酬まで含む結果を残す。
  一覧は開いた時点の部屋に結び付け、部屋を出るときに閉じた一覧や別のランの結果は出さない。画面なしのゲーム本体でも同じ欄を出す。
  [契約と出典](raw-full.md#部屋へ戻る報酬return_room--closed_rewardsschema-3150)
- **`reward_id` / `parent_reward_id` と `screen_revision`**: 報酬に安定した ID を付け、古い一覧での取得を拒否する。カード報酬のスキップ状態（`skipped`）を出す（#64）
- **ポーション欄が満杯なら `claim_reward` はエラー**（成功を返して何もしない、をしない）（#28）
- **カード報酬の別の選択肢**: `card_reward.alternatives`（`option_id` / `title` / `enabled`）を出し、`select_card_reward_alternative option_id <ID>`（パエルの翼の `SACRIFICE` など）で選べる。`skip_card_reward` は id で `Skip` を選ぶ（#40）

## 戦闘外の画面

- **デッキ**: 戦闘外の全画面で `player.deck`、全画面で `deck_count`（#49）
- ソロ・マルチの `event.body` はローカル可変個体 `EventRoom.LocalMutableEvent` の現在の本文から読み、取得できない場合は `null` を返す（schema 2.9.1、`cat12079801/sts2#1697`）。[イベントの契約](raw-full.md#event--event--ancient-encounter)
- **アーキテクトの選択肢の入力可否**（schema 2.22.0、`cat12079801/sts2#1794`）は、標準ソロの `THE_ARCHITECT` の各選択肢で
  `input_ready` を返す。`NEventRoom.SetOptions` と `NEventOptionButton.Create/OnRelease` の対応を読み、
  本人の現在の選択肢に結び付いた現レイアウトのボタンが可視かつ有効で、未選択かつ非ロックのとき true になる。
  `TheArchitect.CreateProceedOption` が作る最後の候補も同じ判定を使う。
  [契約と出典](raw-full.md#アーキテクトの選択肢の入力可否input_readyschema-2220)
- **エンシェントのデッキ対象**（schema 1.17.0）: 表示中の対象6候補の `event.options[].deck_targets` に、
  `player.deck` と同じ順で札ごとの判定と既存のエンチャント ID を出す。ゲームの `CanEnchant` や `CardModel` の判定を読み、
  空のデッキと取得失敗を区別する。Markdown に読取枚数または失敗箇所を表示する。
  [契約と出典](raw-full.md#エンシェントのデッキ対象deck_targetsschema-1170)（`cat12079801/sts2#1348`）
- **取得時のデッキ観測**（schema 3.5.0、`cat12079801/sts2#1927`）。表示中のパエルの歯に `deck_targets` を追加し、
  通常店では木札・王家の印・パンチダガーの在庫行に全札の付与可否を返す。3品とドリーの鏡のいずれかが提示中か本人所持なら
  `shop.pickup_deck` に実付与の ID・量を返す。本人の鏡・歯・クッキーの取得時選択にも元札のデッキ位置を付ける。
  [店の観測](raw-full.md#通常店の取得時のデッキ観測schema-350) · [選択位置](raw-full.md#取得時のデッキ選択の位置schema-350)
- **ダーヴの空っぽの檻**（schema 3.19.0、`cat12079801/sts2#2425`）。本人に提示中の未使用の祝福に `deck_targets` を出し、
  恒久デッキ全体の位置・ID・付与 ID・`is_removable` を返す。祝福から開く削除一覧には、全候補を本人のデッキに参照で照合できたときに
  `deck_index` を付ける。実機と画面なしのゲーム本体で同じ契約を使い、取得や照合に失敗したときは `unavailable_reasons` に理由を返す。
  [提示の契約](raw-full.md#エンシェントのデッキ対象deck_targetsschema-1170)、
  [一覧の契約](raw-full.md#取得時のデッキ選択の位置schema-350)。
- **ヴァクーの瓶詰めの霧**（schema 3.21.0、`cat12079801/sts2#2532`）。空っぽの檻と同じ契約で、提示中の祝福に `is_removable` を持つ `deck_targets` を、
  祝福から開く3枚の削除一覧に `deck_index` を出す。削除の後に足される愚行は、祝福の行の `keywords` に出る。
- **ネオーの精密なハサミと危険な大鋏**（schema 3.25.0、`cat12079801/sts2#2783`）。空っぽの檻と同じ契約で、提示中の祝福に `is_removable` を持つ `deck_targets` を、
  祝福から開く削除一覧に `deck_index` を出す。
- **エンシェントの祝福を選ぶ画面の強化後の表示**（schema 3.22.0、`cat12079801/sts2#2545`）。祝福を選べる間、強化できる `player.deck[]` の行に、
  鍛冶の休憩所と同じ `upgrade_preview` を付ける。照合できなければ付けず、`event.unavailable_reasons` に理由を返す。
  [契約と出典](raw-full.md#選択前のデッキ表示schema-2190)
- **通常イベントのレリック取得・交換**（schema 3.6.0、`cat12079801/sts2#1858`）は、標準ソロで入力可能な登録行に
  `relic_offer` を出す。人形は後段の全ボタン、商人は表示中の新旧ペアと本人の所持位置を照合する。
  固定品と展示済みの個体も同じ宝箱形式で返し、照合できない取引は両側を欠測にする。
  [契約と出典](raw-full.md#通常イベントのレリック取得交換schema-360)
- **レリックのホバーのモデル ID**（schema 3.7.0、`cat12079801/sts2#1889`）。イベントの選択行・デッキ行・報酬などの
  `keywords[]` で、レリックモデルを指す `HoverTip` に `relic_id` を足す。巨大な花の「中心へ」では旧ホバー ID に加え、
  `relic_offer.gain.id` と同じ `POLLINOUS_CORE` が得られる。公開ホバーのモデル識別子を使うため、内部状態の棚卸し・許可リストへの追加は不要。
  [ホバーの契約](raw-full.md#keyword-object)
- **DARV と休憩所の部屋入力**（schema 3.8.0、`cat12079801/sts2#1925`）。標準ソロで訪問 ID、部屋の前景と覆いの理由、
  押せる選択行・会話・退出ボタンを公開する。パンドラの箱の一覧には背後の部屋の `return_room` が付く。
  対象室の操作はクリック直前に同じ可否を確認する。[部屋入力の契約](raw-full.md#部屋入力room_inputschema-380)
- **水晶玉の初期二択の標準ソロ判定**（schema 3.9.0、`cat12079801/sts2#1949`）は、画面コンテキストがイベント室を指し、本人の表示中の二択を照合できたときに `event.standard_solo` を返す。マルチで照合できたときは `false`。
  標準・非カスタム・修飾子なしで、本人1人の単人接続が条件。読取不能時は項目を省略して `warnings` に理由を返す。
  提示価格は既存の選択肢の説明に載る。[水晶玉の初期二択](raw-full.md#水晶玉の初期二択schema-390)
- **前面の水晶玉の標準ソロ判定**（schema 3.10.0、`cat12079801/sts2#1948`）。`crystal_sphere.standard_solo` は初期二択と同じラン条件で判定する。読取不能時は項目を省略し、`warnings` に理由を返す。

- **偽商人の入力観測と購入・退出**（schema 3.12.0、`sts2#2128`）。`fake_merchant.shop` に訪問 ID、現在地、標準ソロ判定、段階、購入ロック、退出経路、入力 ID を返す。`shop_purchase` と `proceed` に `expected_fake_merchant_input` を渡すと、ゲームスレッドで現在の入力と照合する。在庫を開閉した場合は、購入や退出の前に再照合する。[state と操作の契約](raw-full.md#fake_merchant--fake-merchant-event)。
- **満杯のポーション報酬**（schema 3.13.0、`sts2#2135`）。`rewards.potion_exchange` に全枠の破棄可否、各ポーション報酬の取得フック判定、入力 ID を返す。`prepare_reward_potion` は本人への飲用か指定枠の破棄をキューに送り、ゲーム側の実行直前にも一覧と個体を照合する。`rewards.potion_preparation` で操作の完了と結果（枠が空いた `opened`、同じ枠に新しい瓶が入った `refilled`）を観測でき、`opened` なら取得用の入力 ID、`refilled` なら `potion_exchange` の新しい入力 ID で次に進む。`claim_reward` と `proceed` は `expected_input_id` を受け付ける。[state と操作の契約](raw-full.md#満杯のポーション報酬と枠の準備)。
- **戦闘中の局面の再構築**（schema 3.11.0、`sts2#2105`）。恒久デッキと戦闘 UID の対応、盗まれた札の恒久版と戦闘版、焦熱の契約の選択後に使う支払いと行き先・通知段階、退場した敵の識別子を公開する。決着シムの攻略ランでは手を返せなかった36局面中33局面で、恒久デッキの札の情報が不足していた。[state 契約](raw-full.md#戦闘中の局面の再構築)。
- **自分で山札の一番上に置いた札**（`player.known_draw_top_uids`、schema 3.14.0、`sts2#2105`）。ヘッドバットなどで山札の上に置き、今もそこにあると人間に分かる札を、次に引く順で出す。シャッフル・無作為の挿入・天賦などで順が分からなくなれば消し、同じ見た目の札を見分ける手がかりも出さない。同じ版で、カードのプレイの行に複製の印 `is_dupe`、恒久札の行にマッド・サイエンスの `tinker_time_rider` と罪悪感の残り戦闘数を加えた。[入る札と消える場面](raw-full.md#戦闘中の局面の再構築)。
  球の入力 ID は `true`・`false`・省略を区別し、道具切替・セル押下・進行の直前に再照合する。報酬の `crystal_sphere_origin` は公開済みの最終盤を返す。[水晶玉の契約](raw-full.md#crystal_sphere--crystal-sphere-minigame)
- **通常イベントの強化・削除・変化**（schema 2.19.0、`cat12079801/sts2#1847`）は、照合したボタンの
  `EventOption.TextKey` と、有効な対象行の `deck_effect_targets`（効果・要求枚数・同じ応答のデッキ位置と ID・取得結果）を返す。
  `CardSelectCmd.FromDeckForUpgrade/FromDeckForRemoval/FromDeckForTransformation` と各イベントの追加条件を使う。
  `Trial.MerchantInnocent`（schema 3.21.0、`cat12079801/sts2#2531`）は今のデッキの強化できる札を `rows` に、選択の前に足される羞恥の
  ID・足された後の位置・一覧に入らないことを `pending_additions` に返す。
  `Trial.NondescriptInnocent`（schema 3.17.0、`cat12079801/sts2#2335`）は今のデッキの変化元を `rows` に、選択の前に足される疑念の
  ID・足された後の位置・一覧に入るかを `pending_additions` に返し、`random_effect_inputs.transformations` に変化元ごとの候補を出す。
  既知ゼロは `known: true, rows: []`、欠測は `known: false, rows: []` と理由・警告で区別する。
  [JSON 契約とゲーム側の出典](raw-full.md#通常イベントのデッキ効果対象schema-2190)
- **通常イベントの無作為効果**（schema 2.20.0、`cat12079801/sts2#1852`）は、本人の有効な行に
  `random_effect_inputs` を出す。`EndlessConveyor.ObserveChef/SpicySnappy`、`TabletOfTruth.LoseMaxHpAndUpgrade`、
  `Reflections.TouchAMirror`、`WelcomeToWongos.Leave` の候補をデッキ位置で結ぶ。降格後の再強化と
  `CardModel.FinalizeUpgradeInternal` 後の表示も返す。`CardFactory.GetDefaultTransformationOptions` の戦闘外候補は元個体ごとに多重度を返す。
  ポーション・固定品・カード報酬の候補を公開する。人形の候補は `DollRoom._dolls` の固定集合から読む。
  [JSON 契約とゲーム側の出典](raw-full.md#通常イベントの無作為効果の入力schema-2200)
  滑りやすい橋の乗り越える行（schema 2.24.0、`cat12079801/sts2#1879`）は、`SlipperyBridge._randomCardToLose` の
  デッキ位置と ID を、行のホバーの札・タイトルの変数・除去可否と照合して出し、デッキ行に `tags/is_removable` を付ける。
  次に表示される札の除外集合（`_skippedRemovals`）と抽選は出さない。
- **通常イベントのカード報酬フック**（schema 3.26.0、`cat12079801/sts2#2946`）は、行ごとに `hook_check`、
  組ごとに `group_index`・`creation_source`・`reward_context`・`hook_effects`・`hooks_clear` を返す。
  `RewardsCmd.OfferCustom` の空の部屋引数や `CardCreationOptions.Source` を、本体の各上書きの条件と照合する。
  検査が完了して全組で作用なしと確認できた行は、別の欠測理由がなければ `known: true`。
  schema 3.27.0（`cat12079801/sts2#2948`）では、本人の有効な溶融した卵・毒の卵・凍った卵に対応する
  強化可能な候補にも `upgrade_after` を返す。卵の提示時・取得時の作用は引き続き `unresolved`。
  [公開欄と判定の根拠](raw-full.md#通常イベントの無作為効果の入力schema-2200)
- **グラス・ダークのオーブ内部値**（schema 3.28.0、`cat12079801/sts2#2766`）は、戦闘中の本人の `player.orbs[]` に、
  グラスの補正前の残り `internal_state.passive_value` とダークの累積解放値 `internal_state.evoke_value` を個体ごとに加える。
  [JSON 契約とゲーム側の出典](raw-full.md#orb-object)
- **通常イベントのデッキ追加フック**（schema 3.28.0、`cat12079801/sts2#3032`）は、変化・博物館の呪い・ガラクタの山の札に
  `random_effect_inputs.hook_check`、`hook_effects`、`hooks_clear` を返す。既存デッキの戦利品の地図は
  `SpoilsMap.AfterCardChangedPiles` が別個体ですぐ戻るため `inactive`。候補自身の通知、作用を持つレリック、
  未確認の対象や外部購読があれば行に理由を返す。
  [公開欄と判定の根拠](raw-full.md#通常イベントのデッキ追加フックschema-3280)
- **通常イベントの選択肢キーと致死の印**（schema 2.24.0、`cat12079801/sts2#1879`）は、エンシェントを除く全通常イベントで、
  本人の現在のページと照合できた行に `text_key` を出す（初期以外のページ・登録の無いイベントを含む。ロック行は付与・デッキ効果の対象イベントだけ）。
  全行に `will_kill_player` を出す。ゲームがボタンを赤く点滅させる `EventOption.WillKillPlayer` を本人で評価した値で、述語の無い行は `null`、
  評価の失敗は欄を省いて警告にする。Markdown は真の行に `(LETHAL)` を付ける。
  [JSON 契約とゲーム側の出典](raw-full.md#通常イベントの選択肢キーと致死の印schema-2240)
- **レリック取得時のカード選択**（schema 2.21.0、`cat12079801/sts2#1805`）は、`LeadPaperweight`・`HeftyTablet`・`MassiveScroll` の
  `AfterObtained` が標準モードの戦闘外で開く `FromChooseACardScreen` に `card_select.pickup_choice` を出す。本人・画面個体・候補の位置と実体から `input_id` を作り、
  `NChooseACardSelectionScreen.SelectHolder` の 350 ms の条件と `CardsSelected` の Task を `phase` に反映する。
  `select_card` と `cancel_selection` の `expected_pickup_input` は、実行直前に同じ `ready` 入力と実際の操作先を照合し、同じ入力への再送を拒否する。
  [JSON 契約とゲーム側の出典](raw-full.md#レリック取得時のカード選択schema-2210)
- **エンシェントの祝福で開く変化の選択**（schema 3.16.0、`cat12079801/sts2#2245`）は、`Pomander`・`NewLeaf`・`Astrolabe`・`Claws` の
  `AfterObtained` が開く候補に `deck_index` を付け、変化の3種では `card_select.pickup_transform` に、対象の全デッキ札が変わりうる札と、
  ゲームへ渡る順の選択を出す。候補は `CardFactory.GetDefaultTransformationOptions` の集合と `Claws.CreateMaulFromOriginal` の見本で、
  抽選とその結果は出さない。報酬一覧や開発コンソールから得た同じレリックの画面には出さない。
  [JSON 契約とゲーム側の出典](raw-full.md#エンシェントの祝福で開く変化の選択schema-3160)
- **選択前のデッキ表示**（schema 2.19.0）は、対象イベントと鍛冶で `tags/is_removable/is_transformable`、
  通常店の除去提示中は `tags/is_removable` を本人のデッキ行に出す。強化を提示する局面は強化可能な札に
  `CardModel.UpgradeInternal(silent: true)` で一段進めた表示を `upgrade_preview` に出し、取得失敗は `null` と欄別の理由を返す。
  開いたイベントの一覧と鍛冶では、出典と実体参照が一致した候補に `deck_index` が付く。操作には画面の `index` を使う。
  [デッキ表示](raw-full.md#選択前のデッキ表示schema-2190)、[一覧との照合](raw-full.md#通常イベントと鍛冶のデッキ位置schema-2190)
- **休憩所の料理**（schema 3.28.0、`cat12079801/sts2#2294`）は、料理ボタンがある休憩所の本人のデッキに
  `tags` と `is_removable` を出す。`CookRestSiteOption.OnSelect` が開く除去一覧では候補を実札の参照で照合し、
  全行を照合できた場合に `cards[].deck_index` を出す。操作には画面の `index` を使う。
  [JSON 契約とゲーム側の出典](raw-full.md#休憩所の料理schema-3280)
- **`upgrade_preview`**: 強化画面・強化モードの `hand_select`・`card_reward` のカードに強化後の本文・コスト（#44）。`status` は持たない（戦闘の行の契約とは別）。現物の札から作る複製も、戦闘と同じく購読を外して作る。本文は付与の増分（鋭利・身軽など）を含む（`cat12079801/sts2#2392`）
- **デッキからのカード選択（`card_select`）**:
  - 候補と `select_card` の index は画面の全候補（`NCardGrid._cards`）から作る。画面外の札も選べる（#73）
  - `cards[].selected` / `selected_count` / `required_count` / `min_select` / `max_select` と `screen_type` を出す。`select_card` はトグル。
    `confirm_selection` は枚数の不一致・空の選択をエラーにする。エンチャント画面のプレビュー板も扱う（#56）
  - マップ（または戦闘中の覗き見）に隠れた選択画面は、`select_card` / `confirm_selection` / `cancel_selection` が、人の操作と同じ経路（マップの戻る矢印・覗き見の解除）で 1 回だけ表に戻してから続け、外したものを `revealed` で返す。矢印が無効・移動中・capstone・原因不明なら何も押さずに error。state に `screen_visible` / `hidden_by` / `reveal_on_action`（#84）
- **休憩所**: `choose_rest_option` は `option_id`（`HEAL` / `SMITH` / `DIG` …）を受け、id で選択肢を決めてからボタンを引く（並び順に依存しない）。`options[].has_button` を出す（#46）
- **ショップ**: `sell_potion slot N` で悪臭ポーションなどを商人に売れる。売れるものは `shop.sellable_potions`（#20）
  - 通常店でキャラクター札・無色札の在庫がある枠には `shop.items[].card` が出る（schema 2.9.0、`cat12079801/sts2#1647`）。
    欄は現物を共通の `BuildCardInfo` で読んだもので、未強化でも `is_upgraded: false` と `upgrade_level: 0` を返す。
    `card_*` と `keywords` も同じ辞書の値を使う。在庫切れは枠と `is_stocked: false` を残して `card` を省略し、非カード枠や偽商人でも省略する。
    在庫準備中は `items: []` と `shop.error` を返す。[ショップの契約](raw-full.md#shop--shop)
  - 通常店は同期処理の購入ロックを `shop.purchase_in_flight` に出す。 `shop.proceed_route` は部屋から直接進めるか、
    本人の在庫パネルを閉じて進めるかを示す。 `proceed` は同じ条件を使い、パネルを閉じた後に部屋の退出ボタンを再確認する。
    売却できる悪臭ポーション行の `gold_gain` は実体と現在の金額修正から計算する。読取失敗は `null` と理由を返す。
    購入で開いた報酬画面では、ソロ・マルチプレイともに `proceed` が有効な報酬ボタンを優先する。
    Markdown には `Proceed route`、`Purchase in flight`、売却行の `Gold gain` を表示する。
    [ショップの契約と出典](raw-full.md#shop--shop)
  - 本人の通常店の除去候補には、同じ実体の `player.deck[].index` を示す `deck_index` が付く。
    選択操作は候補行の `index` を使う（schema 2.10.0、`cat12079801/sts2#1763`）。[カード選択の契約と出典](raw-full.md#card_select--card-selection-overlay)
- **マップ**:
  - `map.encounters_seen`: この層でもう戦った通常戦・エリート・イベント（`elite_cycle` 付き）。次の遭遇（隠し情報）は出さない（#34 で足した `next_encounters` を #57 で撤去した）
  - レリックが付けた印: ノードの `marked_by` / `quests` / `can_be_modified`、`map.marked_nodes`（#33）
  - markdown に `## Map Graph`（行ごとの隣接リスト）（#35）と `**Boss:**` / `**Boss candidates:**`（#22）
  - `choose_map_node` は、人のクリックと同じく選択を受け付けるマップでだけ押す。閉じる演出中・移動中・部屋が終わる前に開いた（`IsTravelEnabled` が false の）マップでは何も押さずに error。
    `map.travel_enabled` で移動が有効かを返す（本家は閉じかけのマップや、トップバーで開いたマップからも移動できる）（#89）
  - **ポーション報酬基礎率**（schema 2.18.0、`cat12079801/sts2#1835`）は、ソロ・マルチともに地図の本人の `player.potion_reward_base_odds` に出る。schema 3.1.0 からは進行中の戦闘と、その `battle` が付く選択画面でも読む（`cat12079801/sts2#1921`）。
    `PotionRewardOdds.Roll` が補正前に参照する `Player.PlayerOdds.PotionReward.CurrentValue` の有限な `float` を JSON number（1 = 100%）で返す。像の所持や移動可否によらず実値を読む。
    読み取れない場合は `null` と `player.unavailable_reasons.potion_reward_base_odds` に理由を返し、`warnings` にも記録する。対象画面以外と `players[]` の要約ではキーを省く。
    [JSON 契約とゲーム側の出典](raw-full.md#ポーション報酬基礎率schema-2180)
  - **戦闘中の投影条件**（schema 3.1.0、`cat12079801/sts2#1921`）は `battle.potion_reward_context` に出す。現在室の部屋種別と遭遇の報酬有無、標準投影と最終幕の判定、勝利時の標準経路、本人への現在室の強制フックを読む。投影対象外や欠測では標準経路が null、標準対象で抽選経路が無いと確定すれば false。欠測は項目別に理由を返す。
    単人 map と戦闘は `run_instance_id`（不透明な文字列）、本人 ID、幕、座標で照合する。例えば `next_options` の `(2, 3)` へ移動したら、戦闘の `current_position` がその座標と一致することを確かめる。
    マルチでは地図に覆われた戦闘本体・手札選択や、ラン内メニューが覆っている戦闘・選択でも従来の画面種別と `battle` を返し、追加した戦闘時のポーション報酬項目は省く。地図だけに覆われた選択 overlay は `*_select` のままで、進行中の戦闘ならポーション報酬項目も返す。
    導入は fork の契約試験とレビュー、merge SHA の DLL 配備、実機原本の採取、sts2 側の参照・fixture 更新の順。
    [フィールド表と照合例](raw-full.md#戦闘中のポーション報酬の投影条件schema-310)
  - **本人の `player` を組み立てられない場合**（schema 3.1.0、`cat12079801/sts2#1921`）。ソロ・マルチとも `player` を省いて残りの state を返す。本人を解決できない場合は `local_player_unavailable` の warning を返す。パスは `player`、基礎率の対象画面では `player.potion_reward_base_odds`。本人行の組み立てが例外になった場合は応答全体を失敗させず、`player` パスに例外の warning を返す。基礎率の対象画面では `player.potion_reward_base_odds` パスに `player_state_unavailable` も返す。
  - **マップの経路描画**（schema 2.17.0、`cat12079801/sts2#1834`）の `draw_map_route` は、単人の `POST /api/v1/singleplayer` で現在の幕のマスの中心を指定順に結ぶ。
    `points` に `map.nodes` の `col`・`row` を JSON 整数で2点以上渡す。閲覧用の地図でも使える。
    キャラクターの標準色で1本追記し、既存の線とペンの選択を保つ。マスの選択や移動は発生しない。
    閉画面・閉じる演出中・移動中や処理待ち・手描き中・不正な座標では、1本も足さず理由を返す。
    色と消去モードの指定はエラーになる。[操作契約とゲーム側の出典](raw-full.md#draw_map_route)

    要求と成功応答の例

    ```json
    {"action":"draw_map_route","points":[{"col":3,"row":0},{"col":0,"row":1},{"col":1,"row":2}]}
    ```

    ```json
    {"status":"ok","point_count":3}
    ```

    末尾の座標が現在の幕にない場合の応答例

    ```json
    {"status":"error","error":"points[2] (99,99): no live map node at this coordinate in the current act"}
    ```

  - **地図のイベント判定入力**（schema 3.29.0、`cat12079801/sts2#3118`）。実機・画面なしとも、標準単人の移動可能な安定地図に
    `map.event_context` を返す。地域・ラン全体の既出 ID の昇順集合・対象 Epoch・本人のペットと所持レリック・恒久デッキの条件を出す。
    欠測は欄ごとの `null` と固定の理由コード。イベントや部屋の順、次の抽選・乱数、輝く合唱団の袋は非公開。
    [JSON 契約とゲーム側の出典](raw-full.md#地図のイベント判定入力schema-3290)
  - **ポーション報酬の投影条件**（schema 2.23.0、`cat12079801/sts2#1837`）。単人の `map.potion_reward_context` に
    `standard_projection`、`is_final_act`、`forced_by_room`（`Monster`・`Elite`・`Boss`）、`input_id` を返す。
    `RewardsSet.WithRewardsFromRoom`・`TryGenerateTutorialRewards` の生成条件を反映し、部屋別の値は本人への
    `Hook.ShouldForcePotionReward` を読む。欠測は該当する値の `null` と `unavailable_reasons` で分かる。
    [JSON 契約とゲーム側の出典](raw-full.md#ポーション報酬の投影条件schema-2230)
  - **地図のペンで書くポーション報酬の数字**（schema 2.25.0、`cat12079801/sts2#1876`）。単人の `draw_map_potion_note` は、
    戦闘マスの横に `pct`（0〜100）と `%` を、ゲームの地図のペン（`NMapDrawings.BeginLineLocal` の `DrawingMode.Drawing`）で
    7 セグメント風の筆跡として書く。人が地図のペンで書けるのと同じ線で、MOD 独自の文字・凡例・オーバーレイは出さない。
    `erase_map_potion_note` は、書いた数字を同じ大きさの範囲ごとゲームの消しゴム（`DrawingMode.Erasing`）1 本で消し、
    その範囲を横切っていた数字以外の線（経路の線・人の手描き）を消しゴムの後に描き直す。後の消しゴムが既に届いている線（以前に消した数字・人が消した線）は描き直さない。
    筆跡はゲームの地図の描画なので、ゲームがセーブ・再開・幕の切り替え・消しゴムの「クリア」をそのまま扱う。
    `draw_map_potion_note` は最新の `input_id` を求め、訪問済み・Unknown・非戦闘・最終幕 Boss を拒否し、
    `forced_by_room` が真の部屋の種別では `pct: 100` だけを受け付ける。
    数字同士と数字・`%` の間隔は描画面の座標で 12（数字の幅は 16、`cat12079801/sts2#2108`）。
    この間隔を含む箱で左右の位置（応答の `side`）、他の線との交差、消去範囲と筆跡の照合を計算する。
    描画面に収まり、消去範囲との交差が少ない側を選ぶ（同数なら右）。
    閉画面・閉じる演出中・キャップストーン画面・移動中や処理待ち・手描き中・別の幕の地図では、1 本も描かず理由を返す。
    2.23.0 の `set_map_potion_labels`（MOD 所有の文字の表示）は撤去し、呼ぶと固定のエラーを返す。
    state の項目は変えず、消したのは MOD 独自の表示の操作だけなので MINOR とした。操作の撤去は規則上は MAJOR に当たるが、人間の承認のうえで MINOR とする例外（2026-12-09 に人間が承認）。
    [操作契約とゲーム側の出典](raw-full.md#draw_map_potion_note)

## 索引・用語

- **キーワードの説明**: 説明が空なら `CanonicalModel` の本文に落ち、それも無ければ `description_missing` を立てて用語集に必ず載せる（#31）
- **`search_wiki` の `scope=all`**: 未発見のカード・レリックも引ける（既定は発見済みだけ）。結果に `discovered`（#32）

## markdown

- `message` を持つ画面で、その 1 行だけ出して残りを捨てることをしない（宝箱画面が空になっていた）。敵は `combat_id` で重複を除く（#36）
- 上に挙げた項目（ボス・マップのグラフ・`→ Upgraded:` 行・死亡中の敵・札の詳細の子行など）は markdown にも出る

## 戦闘の記録器

- 本体の戦闘リプレイ（`CombatReplay`）を写し、API 要求との対応・選択の親子・ターンの文脈・公開観測を足して、`record_dir`（既定 `~/.local/state/sts2/records`）に `public.jsonl` / `hidden.jsonl` で残す。
  本体の処理は変えない（読むだけの patch）。`STS2_MCP.conf` の `record`（既定 `true`）、実行時の `set_recording`、`GET /api/v1/record` / `GET /api/v1/record/inspect`。
  詳細は [`recording.md`](recording.md)、検査は `tools/record_check.py`（#61）

## MCP サーバー（`mcp/server.py`）

- 足したツール: `open_pause_menu`・`timeline_reveal_epochs`・`sell_potion`・`rewards_card_alternative`
- 足した引数: `menu_select` の `ascension`、`search_wiki` の `scope`、`combat_play_card` の `card_uid`、`rest_choose_option` の `option_id`、
  `combat_play_card` / `combat_end_turn` / `use_potion` / `proceed_to_map` の `wait`、`combat_select_card` / `deck_select_card` の `expected_uid`

## 試験

- [BossRewardExitContract](../tests/BossRewardExitContract/README.md) は報酬の退出分岐と欠測時の JSON を確認する。
  [AncientDeckTargetsContract](../tests/AncientDeckTargetsContract/README.md) は本番のイベントビルダーでアーキテクトのボタンと選択肢の照合を確認する。

- [`MapDrawingContract`](../tests/MapDrawingContract/README.md) は `draw_map_route` の座標変換と標準描画の呼出し順、
  `draw_map_potion_note`・`erase_map_potion_note` の字形・位置・左右の選択・消しゴムと描き直しの呼出し順・ガードを検査する。
  [`MapPotionRewardContextContract`](../tests/MapPotionRewardContextContract/README.md) は公開する判定・欠測理由・入力 ID を検査する。ゲームの起動は不要。
- [`MapEventContextContract`](../tests/MapEventContextContract/README.md) は地図のイベント判定入力の公開範囲、項目別の欠測、持ち物と恒久札の集計を検査する。

- [`PlayCardResponseContract`](../tests/PlayCardResponseContract/README.md) は `play_card` の拒否理由と受付結果を本番コードが書き出す HTTP 本文で検証する。採取ディレクトリを渡すと、ハッシュで照合した原本から UID 拒否・標的拒否・正しい受付の前後 state とプレイ履歴を検証する（`cat12079801/sts2#1758`）。

- `tests/*Contract/` に、ゲームの DLL を使わない契約試験を置いている（札の詳細・コスト・戦闘の強化結果・uid・カード選択・戦闘中の choose-a-card・敵に当てられるか・戦闘の履歴・戦闘の出来事の通し列と選択の文脈・開発コンソール・HTTP の要求の検査・パワーとレリックの内部状態・報酬・生成の候補・v0.113 対応・画面の遷移の解決中・検証用の採取の契約・ポーションの使用可否・ワッピーの戦闘中の状態）
- `tests/PatchTargetsContract/` はゲーム本体の `sts2.dll` と `0Harmony.dll` を参照する。MOD の install のメソッドを本物の `sts2.dll` に対して呼び、すべての Harmony の patch の当て先が解決して当たること（群ごとの失敗が無いこと・ID ごとの patch の数・履歴の *Entry がすべて patch した記録メソッドから出ること・先に作られた置き換えに後から patch したメソッドがインライン化されうる呼出しが無いこと）を確かめる。ゲームは起動しない
