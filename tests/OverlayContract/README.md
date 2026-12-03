# OverlayContract

自動戦闘オーバーレイの入力・表示内容・配置の契約試験。製品コードの `McpMod.OverlayContract.cs` と `McpMod.OverlayLayout.cs` をリンクし、Godot やゲームを使わずに実行する。

```fish
dotnet run --project tests/OverlayContract -c Release
```

JSON の型・本文と文字列の上限・同じ `phase_id` の更新と切り替え・応答期限・各状態の見出し・手順の省略と色分け用の値・`clear` を確かめる。
配置では、1080p 相当の横幅、横に離れたインテントとボタン、揺れの最大幅、背の高い敵、縮尺の下限、行を省略しても現在の手と応答の内容を保つことを確かめる。
