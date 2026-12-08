# 地図のポーション報酬の投影条件の契約試験

`dotnet run --project tests/MapPotionRewardContextContract -c Release` で実行する。
本番の公開 reader と基礎率 reader をリンクし、ゲームを起動せずに投影可否・幕の判定・部屋別フック・欠測の JSON を確かめる。
入力 ID は同じ観測で安定し、ラン、本人、幕、訪問列、公開地図の種別と辺、基礎率、強制判定の変更に反応することを確かめる。
ゲームの API を模した合成値を使う。
