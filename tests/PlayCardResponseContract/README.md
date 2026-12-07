# `play_card` の HTTP 応答契約

.NET 9 で実行する。合成試験はゲーム、MOD API、追加パッケージを使わない。

```fish
env DOTNET_ROOT=/opt/homebrew/opt/dotnet@9/libexec /opt/homebrew/opt/dotnet@9/libexec/dotnet run --project tests/PlayCardResponseContract -c Release
```

`McpMod.Actions.cs` の `ExecutePlayCard` と selector・標的の解決、`McpMod.Helpers.cs` の
`Error`・`EnsureStatus`・`SendJson`・`SendError`・`SendUnavailable`、`McpMod.cs` の JSON 設定を
本番ソースから取り込む。応答先のメモリストリームに書いたバイトを読み、拒否の検査を区別する理由、
受付の本文、HTTP コード、`retry`、Content-Type、バイト長を検査する。拒否時の enqueue は 0 回、
受付時は指定の札と標的で 1 回。日本語の札名とエラー理由も同じ値に復元できることを確かめる。

`HandleRequest` → `HandlePostAction` → `DispatchPostAction` は
`ExecuteWithOptionalWait` の結果をそのまま `SendJson` に渡す。wait 有無のどちらでも
`EnsureStatus` が理由を保ち、wait 付きで決着の観測に入るのは `status=ok` の場合だけ。
この結線はソースを監査し、実機の wait 付き POST と解決後の state は下の原本照合で確認する。

ゲーム側の出典はデコンパイル `sts2-ae309f85` の `CardModel.CanPlay`・`IsValidTarget`、
`ActionQueueSynchronizer.RequestEnqueue`、`PlayCardAction.ExecuteAction`、`CardModel.OnPlayWrapper`。
受付後に `ExecuteAction` が手札所属・プレイ可否・標的を再検査し、通過した操作でエナジーを支払う。
`OnPlayWrapper` が開始・完了を履歴に記す。

## 実機原本の照合

プロファイル 2 のソロ・アイアンクラッドで、同じ戦闘・attempt・round の安定した自分の手番を使う。
採取例は A0 の `CUBEX_CONSTRUCT_NORMAL`、round 1。未強化でコスト 1 の `STRIKE_IRONCLAD` が
プレイ可能で、敵が一撃後も生存する局面を選ぶ。出典は `CubexConstructNormal.GenerateMonsters` と
`StrikeIronclad` のコンストラクター・`OnPlay`。

| 順 | 要求 | 照合する値 |
|---|---|---|
| A | 公開パイルに実在する手札外 UID と生存敵の正しい entity ID | HTTP 200、`status=error`、指定 UID と実際の手札 UID 列を含む手札の拒否理由。手札 UID 列・エナジー・プレイ履歴は前後一致。 |
| B | 手札のストライクの UID と敵一覧にない非数値の entity ID | HTTP 200、`status=error`、指定標的を含む標的の拒否理由。前後で A と同じ項目が一致。 |
| C | B と同じ札と A と同じ正しい標的 | HTTP 200、`status=ok` と札に対応する `message`。次の安定入力でエナジーが 1 減り、指定 UID が手札から抜け、同じ UID・標的の手動 started / finished が 1 組増える。 |

各件を既存のプロファイルガードと標準の wait 付き送信で一度ずつ採取する。
`before.json` と `after.json` は別途取得した passive state。実際に送信した `Request.data` を
`request.json`、HTTP コードと同時に取得した本文バイトをそのまま `response.json` に保存する。
3 件の間に他のカード操作やターン終了を挟まない。導入版は state の `mod_commit` で確認する。

採取ディレクトリの直下に `A/`・`B/`・`C/` と `manifest.json` を置く。

| `manifest.json` のキー | 値 |
|---|---|
| `profile` | 数値の `2` |
| `run_id`、`seed`、`encounter` | 採取時に記録した文字列 |
| `floor`、`ascension`、`round` | state と照合する整数 |
| `attempt_id`、`game_version`、`game_commit`、`mod_commit`、`schema` | state と照合する文字列 |
| `cases` | 採取順の配列。それぞれ `id`（`"A"`、`"B"`、`"C"`）、`http_status`（整数）、`sha256`（4 ファイルのファイル名をキー、SHA-256 の 16 進文字列を値とするオブジェクト）を持つ |

照合は SHA-256 を確認してから原本を読み、履歴の順序付き全行と started / finished の集計を比較する。
欠落・取得失敗や attempt・round の違いを検出すると終了コード 1 で失敗する。

```fish
env DOTNET_ROOT=/opt/homebrew/opt/dotnet@9/libexec /opt/homebrew/opt/dotnet@9/libexec/dotnet run --project tests/PlayCardResponseContract -c Release -- /path/to/capture
```
