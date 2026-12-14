# 地図と戦闘のポーション報酬の契約試験

`dotnet run --project tests/MapPotionRewardContextContract -c Release` で実行する。
本番の地図・戦闘の公開処理と基礎率 reader をリンクし、ゲームの API を模した合成値で照合する。
地図の入力 ID の失効、両画面で共通のラン実体 ID、現在室の進行中の戦闘だけでの公開、本人とマルチの要約の区別、対象外と欠測、標準抽選と強制フックの独立性を検査する。

型が変わった backing field の分岐は `dotnet run --project tests/MapPotionRewardContextContract -c Release -p:PotionOddsTypeMismatch=true` で検査する。ゲームの `float` を `double` に差し替えた stub を使い、同じ reader が null・欠測理由・警告を返すことを確かめる。
