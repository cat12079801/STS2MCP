# ボス報酬の退出分岐の契約試験

`dotnet run --project tests/BossRewardExitContract -c Release` で実行する。ゲームと Godot の代わりに報酬画面・ラン・地図を制御し、
本番の読み取りと JSON 化を通す。通常幕末・最終幕末・二連ボス・非終端・上書き・欠測・対象外を検査する。
アーキテクトの選択肢は [AncientDeckTargetsContract](../AncientDeckTargetsContract/README.md) が本番のイベントビルダーを通して検査する。
