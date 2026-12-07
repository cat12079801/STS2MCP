# 標準ソロのキャラクター選択の契約試験

```fish
env DOTNET_ROOT=/opt/homebrew/opt/dotnet@9/libexec /opt/homebrew/opt/dotnet@9/libexec/dotnet run --project tests/CharacterSelectContract -c Release
```

本番の `AddCharacterSelectMenuState`、フィールド読み取り、警告収集、JSON 設定を使う。
ゲーム側のロビーと画面にはダブルを使い、ゲームの起動や MOD API への接続は不要。

- 当初から IRONCLAD の場合と、ローカル行が別キャラに変わった場合の再取得を検査する。候補一覧と別プレイヤーの行が IRONCLAD のままでも、ローカル行の値を返す。
- ローカル行なし、キャラクターなし、空 ID、ローカル行と ID の読み取り例外では、通常・整形 JSON ともに明示的な `null` を返す。例外の警告と、復旧後の再取得も確かめる。
- ホスト・クライアント、通信種別が対象外、ロビーや通信サービスが未設定、ソロ判定前に例外が起きた場合はキーを省略する。候補、難度、出発ボタンの出力は各経路で検査する。

ゲーム上での初期選択、選択と難度操作の反映、出発後のランとの一致は新版 DLL の実機採取で確かめる。
