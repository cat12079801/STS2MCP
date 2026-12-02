# OverlayContract

自動戦闘オーバーレイの入力と表示内容の契約試験。製品コードの `McpMod.OverlayContract.cs` をリンクし、Godot やゲームを使わずに実行する。

```fish
dotnet run --project tests/OverlayContract -c Release
```

JSON の型・本文と文字列の上限・同じ `phase_id` の更新と切り替え・応答期限・各状態の見出し・手順の省略と色分け用の値・`clear` を確かめる。
