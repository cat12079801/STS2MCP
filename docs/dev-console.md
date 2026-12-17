# 開発コンソール API

`POST /api/v1/singleplayer` の `dev_console` アクションは、検証用の局面作成とプロファイルの年代記解放に使える。
コマンドはランや保存内容に影響しうる。
マルチプレイのエンドポイントでは提供しない。既存のランモード違いの HTTP 409 も適用される。

## 有効にする方法

1. MOD DLL と同じディレクトリの既存の `STS2_MCP.conf`（JSON）を編集する。
2. 既存の `port` や録画設定を残して、`"dev_console_enabled": true` を追加する。
3. ゲームを再起動する。起動時だけ読み込む設定で、API や設定画面からは切り替えない。

```json
{
  "port": 15526,
  "dev_console_enabled": true
}
```

新規生成する設定では `dev_console_enabled: false`。設定・キーがない場合も無効。
JSON の真偽値 `true` だけを受け付け、文字列 `"true"` や数値 `1` は有効化しない。
無効へ戻すときは `false` にして再起動する。ゲーム側のデバッグ設定を強制変更しない。

## リクエストと応答

```json
{"action":"dev_console","command":"card BURNING_PACT Draw","wait":true}
```

```json
{
  "command": "card BURNING_PACT Draw",
  "success": true,
  "message": "Added card 'BURNING_PACT' to 'Draw'",
  "status": "ok"
}
```

上はコマンド結果の部分だけの例。`wait: true` の成功時は通常の `settled`、`changed`、
`waited_ms`、`polls` と、既定で `state` が加わる。`include_state: false` で state を省略できる。
`wait: true` の `wait_timeout_ms`（500〜30000 ms、既定10000）は、事前 state 取得・
メインスレッドへの配送・`CmdResult.task` の完了待ち・状態安定待ちで **1つの締め切りを共有する**。
Task 待ちに使った時間だけ、後続の settle の予算が減る。state 取得の各メインスレッド待ちも
残り時間以内に制限する。応答はこの期限とログ・JSON 処理などの少しの余裕の中で返す。
`waited_ms` はこの一連の処理の経過時間。`wait: false` でも Task は期限付きで待つが、
専用の上限10000 msを使い、`wait_timeout_ms` は使わず、事前 state 取得・settle は行わない。
待つのは HTTP ワーカーで、ゲームのメインスレッドはブロックしない。

Task がある場合は `task_completed` を返す。期限切れは HTTP 200、`status: "error"`、
`task_completed: false` とし、`success` / `message` はゲームの `CmdResult` の値を保つ。
`error` に「ゲームへ配送したが Task が期限内に終わらなかった。再送せず state を読み直す」
ことを明記し、`retry` は付けない。Task をキャンセルせず、応答後にも効果が出る可能性がある。
選択操作を待つ Task でも期限内に応答するため、state を読み直して必要な選択を続けられる。
Task 完了後に settle の期限だけ切れた場合は、従来どおり `settled: false` で判断する。
実機での全コマンドの所要時間は未確認。

`command` は送信文字列をそのまま返す。未指定・文字列以外なら応答は `"command": null`。
ログの行では null の command は省略される。
`success` と `message` はゲームの `CmdResult.success` / `msg` に基づく。
Task の例外・キャンセルは `task_completed: true`、`success: false` にし、例外の型とメッセージを返す。
Task が返らないコマンドの完了範囲はゲームの実装次第であり、成功だけで全副作用の完了は保証しない。
また Task の戻り値は解釈しないため、`success: true` は最終 state の検証を置き換えない。

拒否・ゲームの失敗・Task の例外は既存契約どおり HTTP 200 の `status: "error"` と `error` に加え、
`command`、`success: false`、`message` を返す（上記の Task 期限切れは `success` を保持する）。例:

```json
{
  "command": "unlock",
  "success": false,
  "message": "Console command 'unlock' is not allowed by dev_console.",
  "status": "error",
  "error": "Console command 'unlock' is not allowed by dev_console."
}
```

拒否条件: 設定が無効、command が空/非文字列、許可リスト外、コンソールが未生成・未初期化・
シーンツリー外、内部フィールドが読めない、コマンドがゲームの登録済み一覧に存在しない、
登録された実装がゲーム本体のアセンブリ以外、マルチプレイ中、ランモードを確認できない。
無効・空/非文字列・許可リスト外は HTTP スレッドで拒否し、main への配送も事前 state 取得も行わない。
ランモードは main 上で `IsInProgress && !IsSingleplayerOrFakeMultiplayer` を検査し、取得例外でも拒否する。
登録がない場合はデバッグコマンド無効の可能性を明記する。拒否時は `ProcessCommand` を呼ばない。
メインスレッド待ちの失敗は既存契約の HTTP 503 と `retry: true`。
ただし配送開始とタイムアウトの競合でコマンドが実行済みの場合があるため、
**dev_console の 503 では、再送の前に state とログを読み直す**。加算・トグル操作を自動再送しない。
配送後の state 取得失敗は 503 にせず `wait_error` / `settled` で返す。その他の予期しない例外は HTTP 500。
JSON 不正・ルート違いなどアクション到達前のエラーは共通のエラー形式に従う。

送信コマンドと結果は MOD ログの `[STS2 MCP] dev_console` に JSON として記録する。
拒否・Task 失敗・期限切れも記録し、改行は JSON エスケープする。
ゲーム側の `DevConsole.ProcessCommand` は、アカウント範囲の `console_history.log`
（`UserDataPathProvider.GetAccountScopedBasePath`、modded のセーブスコープ外）にも履歴を追記・保存する。
MOD が配送前に拒否した場合は履歴に入らない。ゲームに配送した後の失敗は履歴に入りうる。
Task の例外時は、ゲームの `TaskHelper.LogTaskExceptions` がログを出し、
`SentryService.CaptureException` を呼ぶ（手動コンソールと同じ挙動。キャンセル例外は除く）。
期限切れ後の Task もゲーム側の `TaskHelper.RunSafely` が観測し、MOD 側で追加の観測はしない。

## 攻略用プロファイルの年代記を全解放する

対象のプロファイルを選び、`dev_console_enabled` を有効にした状態で送る。
アクティブなランや再開可能な保存ランがあるとき、ランの有無やプロファイルの進捗を確認できないときは拒否する。
解放済みのカード・レリック・ポーションの候補は、新しく始めるランに反映される。

```json
{"action":"dev_console","command":"unlock epochs"}
```

前後の空白と大小文字を除き、`unlock epochs` と完全に一致する入力を受け付ける。
単語の間は半角スペース1個。ゲームは `Trim()` の後に半角スペースで分割し、空白だけの引数を取り除き、
コマンド名だけを小文字化する。API はこのコマンドに限り小文字の `unlock epochs` をゲームに渡し、応答の `command` に元の入力を返す。

登録されたゲーム本体の `UnlockConsoleCmd` が全エポックを `Revealed` にし、`SaveProgressFile` を呼ぶ。
同じメインスレッドの呼び出しで、実行前後のキャラクター別 `MaxAscension`、`MaxMultiplayerAscension`、`MaxBlitzAscension` を照合する。
応答の `ascension_unchanged: true` は全項目の一致を示す。差分があれば `ascension_unchanged: false` と `success: false` を返す。
`epochs_revealed_before`、`epochs_revealed_after`、`epochs_total` はゲームが定義する年代記のうち、実行前後に解放済みの数と総数を示す。
実行後に未解放の年代記が残る場合や、進捗を確認できない場合も `success: false` を返す。件数はメモリ上の進捗を示す。

## 戦闘外の準備に限る条件（`scenario_setup_guard`、検証用）

検証用の採取（`cat12079801/sts2#1016`・`#1037`）では、body に次を付けて「戦闘外の準備の画面でだけ実行する」条件にできる。
付けない要求は上のとおりで変わらない（通常の手動の console の仕様は既存のまま）。

```json
{"action":"dev_console","command":"card STRIKE_IRONCLAD Deck",
 "scenario_setup_guard":{"version":1,"expected_screen":"map"}}
```

- この条件を扱えるかは state（と `GET /`）の `scenario_capabilities.setup_guard`（`1`）で確かめてから送る。古い build は未知のキーを無視して
  条件なしで実行するので、版の番号や項目の有無から推定しない。
- HTTP の側で、`scenario_setup_guard` が `{version, expected_screen}` だけを持つ object で、`version` が `1`、`expected_screen` が
  `map` / `event` / `rest_site` のどれかであることを確かめる。違えば配送せず `success: false`・`guard_refused: true` で拒否する
  （設定が無効なら従来の無効の拒否が先）。
- 受理したら、コマンドを `ProcessCommand` に渡す**直前に、同じメインスレッドの呼び出しの中で** passive の state を組み、
  [`scenario_setup_guard`](raw-full.md#戦闘外の準備の判定scenario_setup_guardschema-10) を判定する。`allowed` が true で `screen` が
  `expected_screen` と同じときだけ実行する。クライアントの GET と POST のあいだに画面が動いた（別の準備画面・戦闘・選択・`game_over`）、
  戦闘が始まった、値が読めないときは実行せず、`success: false`・`guard_refused: true`・その時点の `scenario_setup_guard` を返す。
  判定は state の読取だけで、何も押さず、乱数・hook を使わない（shop の在庫を開くなどの非 passive の読取の副作用も起こさない）。
- 空のコマンドは実行しない。ガード付きの空のコマンドはメインスレッドで判定を通し、通れば従来の拒否文
  `dev_console requires a non-empty string 'command'.` をそのまま返す（準備の前の設定確認に使う）。通らなければガードの拒否を返す。
  許可リスト外のコマンドは判定を読まずに従来どおり拒否する。

## レリック選択の採取ケース

`dotnet build` に `-p:RelicSelectVerification=true` を付けた検証 DLL だけが `setup_relic_select` を受け付ける。
`scenario_capabilities.relic_select_setup: 1` が検証 DLL の印。プロファイル2・ソロ・開発コンソール有効の検証ランで使う。
セットアップ時はケースと親画面を対応させ、メインスレッドの `scenario_setup_guard` と実際に押せる親入力を調べる。

| ケース | 開始条件 | 提示順と採取する操作 |
|---|---|---|
| A | ネオーとの会話を終え、未選択の選択肢が有効。イチゴ・洋ナシが未所持 | `STRAWBERRY`、`PEAR`。標準値なら index 1 の洋ナシを選ぶ |
| B | 同じ階の休憩所に有効な入力がある。宝飾の仮面が未所持でデッキに Power がない | `CIRCLET`、`JEWELED_MASK`。`can_skip: true` を確認してスキップする |

採取するケースだけを実行する。セットアップは画面を開く処理を開始し、選択の答えを待つ前に応答を返す。
以下の各 POST の前後で `bin/sts2-api state-passive` を使い、観測を別に保存する。
親画面では `bin/sts2-api state-passive scenario-setup` でガードも保存できる。

```fish
# A
env STS2_NOWAIT=1 bin/sts2-api act setup_relic_select case A
# 提示と送信直前の state を保存してから実行
env STS2_NOWAIT=1 bin/sts2-api act select_relic index 1

# B
env STS2_NOWAIT=1 bin/sts2-api act setup_relic_select case B
# 提示と送信直前の state を保存してから実行
env STS2_NOWAIT=1 bin/sts2-api act skip_relic_selection
```

ケース実行中の `decision_context.opener` は `kind: "verification_scenario"` と `case` を持つ。
`RelicSelectCmd.FromChooseARelicScreen` が返した現物を `RelicCmd.Obtain` に渡す。スキップ時は元の親入力に戻る。
取得した個数・HP・親入力の復帰は別の GET で確認する。状態と選択 action は配布版と共通。

## 許可リストと実名

局面作成、`dump` / `log` による診断、年代記の全解放に使える。
以下は参照ゲームソースの `MegaCrit.Sts2.Core.DevConsole.ConsoleCommands` 配下で照合した実名。

| 許可する名前 | 出典クラス・プロパティ |
|---|---|
| `card` | `CardConsoleCmd.CmdName` |
| `draw` | `DrawConsoleCmd.CmdName` |
| `energy` | `EnergyConsoleCmd.CmdName` |
| `block` | `BlockConsoleCmd.CmdName` |
| `relic` | `RelicConsoleCmd.CmdName` |
| `potion` | `PotionConsoleCmd.CmdName` |
| `power` | `ApplyPowerConsoleCmd.CmdName` |
| `damage` | `DamageConsoleCmd.CmdName` |
| `heal` | `HealConsoleCmd.CmdName` |
| `kill` | `KillConsoleCmd.CmdName` |
| `fight` | `FightConsoleCmd.CmdName` |
| `gold` | `GoldConsoleCmd.CmdName` |
| `upgrade` | `UpgradeCardConsoleCmd.CmdName` |
| `enchant` | `EnchantConsoleCmd.CmdName` |
| `afflict` | `AfflictConsoleCmd.CmdName` |
| `remove_card` | `RemoveCardConsoleCmd.CmdName` |
| `stars` | `StarsConsoleCmd.CmdName` |
| `godmode` | `GodModeConsoleCmd.CmdName` |
| `room` | `RoomConsoleCmd.CmdName` |
| `event` | `EventConsoleCmd.CmdName` |
| `act` | `ActConsoleCmd.CmdName` |
| `travel` | `TravelConsoleCmd.CmdName` |
| `win` | `WinConsoleCmd.CmdName` |
| `die` | `DieConsoleCmd.CmdName` |
| `dump` | `DumpConsoleCmd.CmdName` |
| `log` | `LogConsoleCmd.CmdName` |
| `unlock epochs` | `UnlockConsoleCmd.CmdName` の `epochs`（ID なし、ラン外のみ） |

設計上の `remove` は存在せず、`RemoveCardConsoleCmd.CmdName` は **`remove_card`**。
`remove` の別名は作らず拒否する。`ApplyPowerConsoleCmd` は `power`、
`UpgradeCardConsoleCmd` は `upgrade`。その他の指定許可名はすべて確認済み。

許可以外はすべて拒否する。設計にある拒否名は各 `*ConsoleCmd.CmdName` で確認した。
`help` はゲームの特別処理、`clear` / `exit` はコンソール UI 側の処理だが、本 API ではいずれも拒否する。

| 拒否する名前 | 理由 |
|---|---|
| `unlock`、`unlock all`、`unlock ascensions`、`unlock cards`、`unlock epochs ID` など | プロファイルの進捗変更は上記の `unlock epochs` だけを許可する。`unlock all` と `unlock ascensions` は最大アセンションを書き換える |
| `cloud` / `leaderboard` / `achievement` / `sentry` / `getlogs` | 外部サービスとの連携・データ送信を行うため |
| `multiplayer` | マルチプレイの操作は本 API の局面作成の範囲外のため |
| `instant` / `trailer` / `art` / `bestiary` / `open` | 画面・設定・表示モード等を操作するため |
| `ancient` | 局面作成には許可済みの `event` で代替できるため |
| `help` / `clear` / `exit` / 未知の名前 | 局面作成・指定の診断用途に含まれないため |

他 MOD の新規名に加え、許可名と同名で上書きした実装も拒否する。
登録実装の `GetType().Assembly == typeof(DevConsole).Assembly` を main 上で確認する。
`log` は設計で明示された例外で、ログレベルの変更を許可する。

`godmode` と `travel` は、送るたびに有効・無効が切り替わる **トグル**。
応答の `message` で切り替え結果を確認する。`GodModeConsoleCmd._godModeActive` はコンソールの
インスタンスとともにゲーム終了まで残るため、別のランでの送信が無効化として働く場合もある。
無効化では Strength / Buffer / Regen の Power を除去し、本来持っていた筋力も消えうる。

名前の判定は `DevConsole.ProcessCommand(string)` と同じ `Trim().Split(' ')[0].ToLowerInvariant()`。`unlock epochs` は上記の全文一致も確認する。
コマンド名の大小文字は区別しない。ASCII スペースだけで分割し、内部のタブや改行を別コマンドの
区切りと解釈しない。局面作成と診断のコマンドは元の文字列をゲームへ渡す。
複数コマンドの実行やシェルとしての解釈は行わない。

## エンシェントの複数行会話の採取準備

`-p:AncientDialogueVerification=true` を指定した検証ビルドは、`GET /` と state に
`scenario_capabilities.ancient_dialogue_setup: 1` を返す。このビルドでだけ次の操作を受け付ける。

```json
{"action":"setup_ancient_dialogue","event_id":"DARV"}
```

対象は profile 2、`dev_console_enabled: true`、modifier なしの標準ソロのアイアンクラッド本人。
`scenario_setup_guard.allowed: true` の安定した画面から呼ぶ。対象は NEOW（第1幕）、DARV（第2幕）、
TANX・VAKUU（第3幕）。成功応答は入室の開始を示し、要求した訪問数を `requested_char_visits: 4` と
`requested_total_visits: 4` で返す。
同じ入室の本人用 `NEventRoom.SetupLayout` から、該当モデルの `AncientDialogueSet.GetValidDialogues` が
呼ばれると、一度だけこの引数を渡す。ゲームが実際の会話、選択肢とレイアウトを生成する。

準備入室では地図の履歴への追加を省くため、`run.floor` は入室前の値のままになる。
祝福を選ぶと、その選択は直前の地点の履歴に記録される。

Issue #1926 の採取は日本語、A7 で行う。公開進捗で指定の訪問条件を満たす検証ランでは通常入室を使う。
準備操作を使った場合は、対象、state の幕・階、検証ビルドの印、応答に記載された要求訪問数を採取 README に記録する。
指定の訪問数で複数行会話が始まったかは、独立した GET の安定入力で `event.dialogue_line_index: 0` を確認する。
`advance_dialogue` で 0→1、1→2 と進めた直後の次入力、
祝福を選ぶ前の拒否とその次入力を採る。準備した訪問で確認できるのは会話 UI とクリックの動作であり、
自然ランでの訪問番号の到達は別に記録する。[状態と操作の契約](raw-full.md#エンシェントの複数行会話schema-340)

## コンソールの生存期間とゲーム側の条件（ソース根拠）

- `NGame.GameStartup` が `NDevConsole.Create` の返すノードを追加する。
  `NDevConsole.Create` は `TestMode.IsOn` で null を返すため、常に存在するとは限らない。
- `NDevConsole._Ready` は `HideConsole()` の後で private `_devConsole` を構築する。
  `HideConsole` は表示・入力を切り替えるだけで、このインスタンスを破棄しない。
  したがってコンソールを開くキー入力や入力欄のフォーカスは不要。
- 同 `_Ready` の登録条件は
  `OS.HasFeature("editor") || TestMode.IsOn || ModManager.IsRunningModded() || SaveManager.Instance.SettingsSave.FullConsole`。
  `DevConsole(bool shouldAllowDebugCommands)` は `DebugOnly` のコマンドを、この条件が true の場合だけ登録する。
  `AbstractConsoleCmd.DebugOnly` は既定 true、許可対象の `LogConsoleCmd` は false。
- MOD は `NDevConsole.Instance` の生存・準備状態を確認し、その `_devConsole` と
  `DevConsole._commands` を非公開フィールドの reflection で読む。
  登録が確認できないときは拒否し、別インスタンスの作成や登録条件の迂回はしない。
- `DevConsole.ProcessCommand` は一部のマルチプレイコマンドをネットワークへ enqueue し、
  Task を返さない。その enqueue を実行完了と扱わないため、本 API はシングルプレイ側だけで提供する。

実機の動作確認は別途必要。ここでの根拠はゲームソースと MOD の実装であり、ライブ確認済みという意味ではない。
