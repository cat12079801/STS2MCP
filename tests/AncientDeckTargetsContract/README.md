# エンシェント提示のデッキ対象契約

対象6種の読取処理をゲームの型のスタブで動かし、JSON のキーと値、Markdown の表示を検査する。
同名札の位置、強化済み・永劫・既存付加、読取失敗、空デッキ、連続取得をカバーする。
単独・マルチのイベントビルダーと表示中ボタンの絞り込みはソースで配線を検査する。

本文の試験では、本番の `BuildEventState`、`BuildMultiplayerEventState` と `SafeGetText` を取り込んで実行する。
テンプレートの本文が `null` のまま初期・中間・終了の本文が切り替わること、ボタン順と終了時の続行ボタン、
本文の未設定・ローカル個体の取得例外・整形例外での `null` と警告、取得の復旧をソロとマルチで確認する。

```fish
dotnet run --project tests/AncientDeckTargetsContract -c Release
```
