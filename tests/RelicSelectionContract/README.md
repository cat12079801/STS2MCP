# レリック選択の契約（#1764）

`dotnet run --project tests/RelicSelectionContract -c Release` で実行する。
ゲームの UI 境界を差し替え、実際の holder 読み取り・候補照合・クリック判定を通す。
途中の model 欠落による index の欠番、候補参照や表示順の不一致、複数一致、選択者や戦闘の不一致、提出済み画面の拒否を検査する。
スキップは表示・有効・欠測を区別し、拒否時は対応するボタンの押下回数が増えないことを確かめる。
実際のゲーム DLL を使う候補モデル・部屋・記録の寿命・採取ビルドの検査は [PatchTargetsContract](../PatchTargetsContract/README.md) にある。
