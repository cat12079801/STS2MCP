# card_select 全候補の契約検証（Issue #803）

.NET 9 の実行プロジェクト。ゲーム DLL・Godot 実行環境・外部パッケージを使わず、
本番の `McpMod.CardSelection.cs` / `McpMod.CardSelectionFormatting.cs` を直接リンクする。
強化プレビューの Markdown 行も本番 `McpMod.RewardFormatting.cs` を共有する。
エナジーコストの Markdown 行は本番 `McpMod.CardEnergyCostFormatting.cs` を共有し、
戦闘時だけ全 grid 行へ `energy_cost` を付ける配線を検査する。
コストの取得自体は境界ダブルであり、取得内容は `tests/CardEnergyCostContract` で検証する。

```fish
dotnet run --project tests/CardSelectContract/CardSelectContract.csproj -c Release
```

復元時もネットワークを使わない場合は、`packageSources` を `clear` した一時的な
NuGet.Config を `--property:RestoreConfigFile=/path/to/NuGet.Config` で渡せる。

0 / 1 / 25 / 26 / 35 / 172 候補の全件・連続 index、holder の並び・可視性・古い割当からの独立、
空の画面側 `_cards` と非空の grid 側 `_cards`、ゲームの候補順と同 ID の別個体を検査する。
action は画面外の index 30、具体 override への一回のモデル引き渡し、選択と解除、
選択 HashSet の置き換え、プレビュー・Peek・上限による拒否、即時クローズ、読取失敗、
呼出例外の内部診断と再試行なしを検査する。メソッド解決の欠落・abstract・異なる引数型も検査する。
候補更新後は state/action が新しい一覧を再取得する。強化画面だけのプレビュー付与、
戦闘条件下だけの uid / exhaust フラグ、全行の Markdown・選択印・null 表示も対象。

山札から選ぶ画面では、Rarity・Title・Id が等しい極大区間ごとに CompareTo が0の同値類を作り、
各類が占める位置へ uid 順で配り直す。離れた同値札と複数の同値類の交互の配置も対象とする。
行の uid・選択印と index のクリック先が同じ個体に対応すること、選択と解除、
元の grid の保持、格納順を反転した後の対応、異なる比較値・Title と区間境界、
捨て札・廃棄札の候補順、生成札の `#g` 接尾辞を検査する。
比較や元パイルの取得に失敗した場合の候補一覧の null・warning とクリックの拒否も検査する。

隠れた選択画面（MCP_ISSUES A-12）は本番 `McpMod.CardSelectVisibility.cs` をリンクして検査する。
マップに覆われた画面の `hidden_by: map`・state の 3 項目・Markdown の案内、`select_card` がマップの戻る矢印を
1 回だけ押してから選ぶこと、誤った index・矢印の無効・移動中・capstone・原因不明では何も押さないこと、
隠れたプレビューは戻したあとにプレビューの拒否が効くこと、戻らない矢印を二度押さないこと、覗き見の解除、
マップと覗き見の順の解除、choose 画面の判定と解除を見る。confirm / cancel と state の配線は本番ソースの文字列検査。
マップ・戻る矢印・capstone・覗き見ボタンは境界ダブルで、`Close` → `ShowOverlays` の実際の配線は動かさない。

束選択（Issue #1924）は、本番の共通観測・状態組み立て・3操作・Markdown を同じノード群で実行する。
公開 index、選択中の束の参照、候補とプレビューの全札、クリック回数、取消後の一覧とデッキを照合する。
地図・capstone・カード詳細・モーダル・サブメニュー・peek・非表示の親やボタン・欠けたノード・
完了済みでは該当操作が0クリックになること、覆いから戻れば再度操作できることを検査する。
画面前面性とゲームのクリック先は境界ダブルを使う。巻物箱取得からデッキ追加までの実効果は配備後の実機で照合する。

パンドラの箱（Issue #1925）は、本番の結果一覧の観測・専用 close・共通アクションガード・
`menu_select` のカバー判定・Markdown と待機判定を、同じ画面とボタンの境界ダブルで検証する。
表示順とデッキ順、同名同強化の別個体、holder の範囲外、欠けた結果列、上位画面と操作不能なボタンを扱う。
正常な release は1回で、古い ID と二重送信では0回。覆われたイベントとグリッドへの要求を拒否し、
閉じた後には本番のグリッド選択・確定が通ることを確認する。

部屋入力（schema 3.8.0）は、本番の DARV・休憩所の state 組み立てと4操作を取り込んで検査する。
箱の結果一覧に出た戻り先と同じ訪問を確認し、退出直後のデッキ閲覧で背後への発火が0回、
閲覧を閉じたあと対象のボタンが1回発火することを照合する。会話の途中、開きかけ、読取不能、
異なる部屋・古いボタン、モーダル、ホットキーのブロック、退出中も検査する。
通常イベント・マルチの休憩所・デッキや山札の閲覧・報酬の退出には従来の振り分けを使うことを確かめる。

戦闘中の grid の全行に、その候補の `combat_instance`（`cat12079801/sts2#1019`。中身は CombatUpgradePreviewContract）が付き、
Markdown に `instance:` の 1 行が出ること、戦闘外の行には付かないことも確認する。

通常店の除去では本人・入口・呼出元を確認し、同名同強化の基本札を実体参照でデッキに対応づける。
除去不可札が抜け、呪いが先に並ぶ候補順、プレビュー中の選択行、デッキの欠測と参照の不一致・重複、
鍛冶・他の除去・別の chooser の除外を検査する。画面の送信用 `index` と候補の `deck_index` を別々に照合する。
`Equals` を上書きしたダブルで、値が等しい別個体にも別々のデッキ位置を割り当てることを確かめる。

付与画面は `BuildCardSelectState` も本番ソースから取り込み、画面型が保持する付与 ID・量を JSON と Markdown で検査する。
同じ呼出元・要求枚数の自己啓発本3行、量1・要求2、量8・要求1、同名札のグリッド位置と現デッキ位置、
プレビュー前後、フィールドの欠落・異型・null、本人と候補の照合失敗、別種画面と Blitz をカバーする。

通常イベント・鍛冶の対象一覧は、本人・現在の部屋・selector とその外側・opener・画面型を照合する。
光と闇の扉、通常変化、木彫り、Trial の追加後のデッキを扱う。呪い優先表示と同名別段階、
選択から確認までのグリッド位置とデッキ位置、表示コピー・重複参照・別人・別部屋での欠測を検査する。

ゲームのモデル・ノード・combat registry・カード情報作成・強化プレビュー作成は境界ダブル。
実ゲームのソート、描画、ハイライト、シグナル、効果適用、uid の registry 本体を動かした証拠にはならない。
schema 12、旧 `selected_outside_grid` の削除、state/action からリンク対象への配線は、
巨大な state/action 全体をリンクせず、ビルド出力へコピーした本番ソースへの文字列検査で確認する。
choose は formatter の即時選択案内・見出しを検査し、choose action / bundle / 手札の統合回帰は実機で行う。

実機は調整役が次を確認する（本試験はゲームや MOD API に接続しない）。

1. 35 枚の全札が除去可能なデッキで EMPTY_CAGE を開き、schema 5、35 候補、index 0–34 を確認。
   先頭・中央・末尾へのスクロールと hover 後も候補順・件数・選択印が同じか照合する。
2. 最上部のまま index 30 を選択・解除。再選択して対象までスクロールし、ハイライトを確認。
   別札を加えた 2 枚プレビューで追加 select が拒否され、cancel で解除されることを確認。
   再選択・confirm 後に 35→33 枚となり、指定した 2 個体だけが除去されたか確認する。
3. 強化可能候補を 30 枚以上にして後半の `upgrade_preview` と対象を照合。cancel でデッキ不変、
   confirm で対象だけが強化されることを確認。変化・エンチャント・ドリーの鏡も実効果まで確認する。
4. 戦闘 pile 選択を 30 候補以上にし、ゲームの表示ソート順、画面外選択と本来の効果、
   同名別個体の uid と exhaust フラグ、pile 更新後の state 再取得を確認する。
5. 25 枚以下、simple の手動確認／即時完了、choose、bundle、手札選択、負数／Count index の回帰。
   172 枚は追加の欠落・処理時間・応答サイズ試験とする。
6. A-12: マップ上で開発コンソールの `relic add PUNCH_DAGGER` を送り、`screen_visible: false`・`hidden_by: map`・
   `reveal_on_action: true` を確認。`select_card index 0` が `revealed: ["map"]` で成功し、マップが閉じて選択画面が前に出ること。

各試験でゲーム build、MOD commit（未コミット版は dirty）、schema、言語、画面寸法、
デッキ枚数と実候補数、前後の state/action、確定前後のデッキを記録する。
戦闘 pile のゲーム側 min/max 判定が生成済み holder 数で切り詰められる既存制約は今回の修正範囲外。
sts2 側の利用コードと full selftest も別途調整役で確認する。

`expected_uid`（`cat12079801/sts2#1037`）: 戦闘中の grid で、正規化した候補の index の個体の uid と照合してから押すこと（同名の別個体・並べ替え後・戦闘の state が無い・戦闘外・範囲外は押さずに拒否）。
