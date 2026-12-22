# ゲーム版の互換契約試験

追加パッケージ不要。fish では次で実行する。

```fish
env DOTNET_ROOT=/opt/homebrew/opt/dotnet@9/libexec /opt/homebrew/opt/dotnet@9/libexec/dotnet run --project tests/V0113CompatContract -c Release
```

本番の `McpMod.CardPreview.cs`・`McpMod.StateStamp.cs`・`McpMod.ShopPurchase.cs` をリンクする。
新版の固定／計算回数、0・1 回、Repeat だけなら回数を出さないこと、複数名の優先順、
解体の弱体あり／なし・悪意の今ターンの HP 喪失あり／なし、親指締め具・強化で増えた
プレビュー回数でも条件不成立なら 1 回に戻すこと、観測済みの 1 ヒットの値と回数の積を検証する。
上限は説明用に出し、ブロックを含むゲームのプレビュー値に再適用しないことも試す。
ゲームの版の有無、singleton／版情報取得の例外時の応答継続と復旧、MOD の版との独立、
購入の成功・拒否・例外・キャンセル・未完了、
未完了 Task の失敗観測を検証する。ソース文字列検査は state/action の配線だけに使う。

ショップの表示試験では `McpMod.StateBuilder.cs` の `BuildShopState` と `BuildCardInfo`、コスト表示の補助メソッドを
試験側に取り込んでコンパイルする。未強化と強化済みの現物を JSON にし、強化フラグと段階、新旧欄の一致、価格と index、
予算外の在庫札、売り切れ・非カード枠での `card` の省略、在庫準備中の応答を検査する。

通常店では `McpMod.ShopState.cs` もリンクし、購入中・在庫未準備・在庫照会失敗、直接とパネル経由の退出、
前景・ボタンの無効化、パネルを閉じた直後の再判定を検査する。本番の `ExecuteProceed` を取り込んで実行し、
購入ロック中に有効な報酬ボタンが優先され、無効な場合はクリックせず購入ロックで停止することを確かめる。
ソロ・マルチプレイの `proceed` はこの関数への配線をソースで検査する。売値は 100G・125G・0G、端数の切り捨て、
未取得と 0G の区別を検査する。連続した passive 読み取りで、ボタン・所持金・ベルト・ポーション実体が変わらないことを確認する。
本番の `FormatShopMarkdown` で退出経路、購入ロック、売値の表示も検査する。
購入ロックの型の異常は同じプロジェクトを `-p:DefineConstants=SHOP_LOCK_WRONG_TYPE` 付きで実行して照合する。

ゲーム/Godot の型はダブルであり、ゲームや MOD API に接続しない。
本体の DynamicVar プレビューは [PatchTargetsContract](../PatchTargetsContract/README.md) で照合する。
ショップの通信同期・商品 ID・UI、ターン遷移、実際の release_info.json 読み込みの統合確認は調整役が実機で行う。
商人 API の調査根拠と実機の確認項目は [v0.113 対応メモ](../../docs/v0.113-compat.md) を参照。

宝箱は `McpMod.Treasure.cs` をリンクし、本番の `ExecuteProceed`・マルチ用状態・Markdown・操作待ちの判定も取り込む。
ソロ・マルチの通常／passive 観測でクリックや未開封候補の読み取りが発生しないこと、
前面と入室完了の条件、明示開封と二重要求の拒否、holder の表示・同一性・入力時間、Blitz の回切替、
投票済みと授与中の拒否、同 ID の別 index、旧入力 ID、空箱、Skip と通常退出を検査する。
Godot のノード・ゲーム側のクリック後の変化は試験用のダブルを使う。
候補の詳細を組み立てる共通コードは [PatchTargetsContract](../PatchTargetsContract/README.md) で実際のレリックモデルを使って検査する。

偽商人では `McpMod.FakeMerchant.cs`、本番の state ビルダー、購入・退出の振り分けを使う。受動読み取り、訪問 ID、在庫 6 枠、
開閉後の再照合、購入の同期・非同期の応答、古いガードの拒否を検査する。購入中・操作中・被覆・戦闘開始や、
通常店・報酬・休憩所への誤配送も検査する。`SHOP_LOCK_WRONG_TYPE` ではロック欄が null と理由になり、操作を拒否することを確かめる。
画面なしの観測（`ObserveHeadlessFakeMerchant`）は、UI のノードが無い状態で実機と同じ欄が揃うこと、段階と理由（本人のラン・イベントの正本・在庫の本人の不一致を含む）、入力 ID が変わる条件を検査する。
