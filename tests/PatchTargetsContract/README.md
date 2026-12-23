# patch の当て先の契約試験（ゲームの DLL で解決する）

ゲームがインストールされている環境だけで回る（`sts2.dll` / `0Harmony.dll` / `GodotSharp.dll` を参照する）。ゲームは起動しない。

```fish
env DOTNET_ROOT=/opt/homebrew/opt/dotnet@9/libexec /opt/homebrew/opt/dotnet@9/libexec/dotnet run --project tests/PatchTargetsContract -c Release -p:BuildInParallel=false -p:UseSharedCompilation=false
```

既定の `STS2GameDir` は macOS の Steam の場所。違うなら `-p:STS2GameDir=...` を渡す。

`Initialize` と同じ install のメソッドを同じ順（`TryApplyHarmonyPatches`・`InstallRewardTracking`・`InstallRewardPotionTracking`・`InstallCrystalSphereTracking`・`InstallChoiceSourceTracking`・
`InstallAutoPlayReservationTracking`・`InstallCombatLogTracking`・`InstallDepartureTracking`・`InstallCardDamageInputTracking`・`InstallDecisionContextTracking`、最後に戦闘の記録器の `RecorderPatches.Apply`〔`CombatRecorder.StartIfConfigured` が当てるもの。設定ファイルと記録の置き場に触らないよう直接呼ぶ〕）で本物の `sts2.dll` に対して呼び、次を確かめる。
外では `GD.Print*` が native の Godot に入って落ちるので、試験の中だけ Harmony で標準エラーに回す。

- すべての群が当たったこと（各 `*Error` が null、`CombatLogStore.InstallErrors` が空）
- クリスタル球の `CrystalSphereMinigame.CellClicked` と報酬の `NRewardsScreen.AfterOverlayOpened` に観測用 postfix が当たること
- Harmony の ID ごとの patch の数（combat_log 123、damage_input 3、decision_context 9、choice_source 8）
- 履歴の行の出どころ: `CombatHistory` の公開の記録メソッド 19 件のそれぞれに combat_log の prefix・postfix が当たり、各メソッドが *Entry をちょうど 1 つ作り、
  *Entry の型がすべてどれかで作られること（private の `Add` に頼らない）
- インライン化の危険: patch したメソッドを、IL で呼出し先へ（patch していないゲームのメソッドを通って 3 段まで）たどり、そのメソッドの置き換えが
  作られた後の段階で patch した呼出し先が無いこと（たどるのは直接の呼出し〔call / callvirt / newobj〕だけで、デリゲートにするだけの参照〔ldftn〕は除く。ゲームは .NET 9.0.7 で、その JIT は例外処理〔try / catch / finally〕のあるメソッドをインライン化しないので、そのメソッドとその先はたどらない。virtual・abstract の呼出し先もたどらない。JIT がそれをインライン化するのは devirtualize できたときか、profile を要る guarded devirtualization のときだけで、Harmony の置き換え〔DynamicMethod〕では後者は起きない）。後から patch した小さなメソッドは、先に作られた置き換えにインライン化されていると patch を通らない
  （b692360 の実機確認で、`CardPlayStarted` → `Add` の `play` の started の行がこれで落ちた。旧コードではこの検査で落ちることを確かめた）
- 手番の段階は、`CombatTurnState` を取る private の多重定義だけに当てること（転送するだけの引数なしの版には当てない）

ゲームの版が上がって当て先の名前・引数・多重定義が変わると、ここで落ちる（文字列だけを見る `tools/event_inventory.py --check` では分からない）。

エントロピー醸造の契約も同じ DLL で検査する。本体の factory の候補・閾値、解放済みの空列と多重度、
所有者の切替と照合失敗、枠の条件付き可否と安定した対象 ID、4 通知の順と受け手を確かめる。
候補の繰り返し読み取りではベルト、正規モデルの動的変数、プレイヤーとランの RNG が変化しないことも照合する。
試験用の .NET プロセス内でモデルを組み立てるため、ネイティブの UI とローカライズは未初期化のまま使う。

三択ポーションの契約は、固定 DLL にある7段の override 宣言元の集合と、既存の介入源があるときの物理 slot 別の通知列を検査する。
同じ ID の瓶・別 owner・run/combat scope・pick/skip の欠測を照合する。二重読み取りと山札の並べ替えで、
通知列に山札の順が出ず、ゲームの RNG・履歴・ベルトが変化しないことも確かめる。

何でも屋+ の観測は、実手札・安定入力の条件と戦闘の試行識別子、両スコープの型・ID・件数を検査する。
重複、恒久デッキだけの札と付加、run に含まれる戦闘側のモデル、溶けたレリック、空瓶枠を照合する。
外部購読者と外部パワーの判定はそれぞれのコードを呼ぶ前に止まり、主敵不在では戦闘終了の hook を呼ばない。
片側だけの失敗は両列を未観測にし、既知の空列とは区別する。読み取りと山札の並べ替えを通じて、観測値とゲームの RNG・履歴・カウンタを照合する。

豊穣+ の観測は、実手札と安定入力の条件、何でも屋+ との集計の共用、恒久デッキとモード固有の通知元を検査する。
複数の親 UID で、通常段・Late 段のエナジー補正と星費用を照合する。自動選択器、Replay、生成 override が
通常選択経路の判定に反映され、選択器の呼び出しや override の消費が起きないことを確かめる。
外部購読、未監査の費用補正、UID・手札・試行の照合失敗、X 費用、読取失敗は、理由と null を検査する。

v0.114.0 のプレビューは実際の `DamageVar`・`CalculatedDamageVar` で、対象二体の入力、十進数の JSON 精度、二段の与え手、
ブロックによる全吸収、前段・HP 減少の上限、ブーツと超過ダメージ、複数変数の選択を照合する。
連続読み取りで HP・ブロック・スタック・手札・ログが変わらず、途中例外の対象行を保持し、直後の実打を一回記録することを確かめる。
ワッピーの追加行は設定済みの HP・最大 HP を、強化プレビューは実際の複製と、強化時の例外が起きたときの候補行・wiki の応答を照合する。
戦闘個体の活動は本体の個体で本人・ワッピー・死亡処理を保留中の敵の参照と getter の実値を照合する。

通常イベントの強化表示は、ゲーム DLL の付与済みストライクで、隔離コピーからの確定後表示と強化・確定した別個体のデッキ表示を照合する。
二重読み取りで本人のデッキ・付与・通知、プレイヤーとランの乱数、両レリック袋、HP と金が変化しないことを確かめる。
付与の増分（sts2#2392）は、鋭利・身軽・本能と付与なしの札で、鏡の反射の候補と、行・強化後・降格後・再強化後の本文の数値を照合する。
ゲームが描いた札（表示用の値が更新済み）と描いていない札の両方で同じ数値になり、手札の札の表示用の値は書き換えないことを確かめる。

レリック選択は実際のモデルで最大 HP 型 5 種の候補値と欠測、記録時の部屋、候補の不一致、Task の完了・キャンセルを検査する。
採取ビルドでも `env EXPECT_RELIC_SELECT_VERIFICATION=1` と `-p:RelicSelectVerification=true` を使って回す。セットアップ操作の有無と、開発コンソール無効時の拒否、検証中の opener の照合を確かめる。本体の選択・取得コマンドとの境界で待機を制御し、選択した現物だけを取得に渡すこととスキップ時に取得を呼ばないことも検査する。

エンシェント用は `env EXPECT_ANCIENT_DIALOGUE_VERIFICATION=1` と `-p:AncientDialogueVerification=true` を使う。
配布ビルドと採取ビルドで操作と capability の有無を照合する。採取ビルドでだけ実 DLL の
`NEventRoom.SetupLayout` と `AncientDialogueSet.GetValidDialogues` にパッチが入ること、
開発コンソール無効時に拒否すること、4体の初対面と本人4回訪問時の行数を確認する。

通常イベントの取得・交換は、現行 DLL で `DollRoom._dolls` と `DollChoice.relic`、商人の取引配列、
博物館・浴場・ウォンゴズの提示個体のフィールド名・型を検査する。

部屋入力（schema 3.8.0）は、現行 DLL の `NRestSiteRoom._room / _roomExiting`、
`NRestSiteButton._isUnclickable` と `NHotkeyManager._blockingScreens` が宣言型に存在し、
読み取り側が想定する型であることを検査する。


戦闘の再構築（sts2#2105）は、焦熱の契約の行き先の確定を観測する postfix と、敵が一覧から外れる前後の patch を確認する。
ゲームを起動せず、選択 Task と `CardPlay` を組み立てて支払いと残りの通知、確定後の欄の消失、実際のランダム挿入位置が出ないことを検査する。
本体の `CombatState.RemoveCreature` と `CreatureEscaped` を使い、死亡したまま場に残る個体、退場の持続と次戦でのリセットも確かめる。

満杯のポーション報酬は `RequestEnqueue`、`GameAction.Execute`、飲用・破棄の `ExecuteAction / CancelAction` のパッチと、報酬画面・ホルダーの読取先を実 DLL で検査する。
画面なしの経路（`HeadlessRewardPotionChecks.cs`）は、UI のノードを作らずに本物のラン・報酬・行動の待ち行列で満杯の一覧を組み立てる。
入力 ID の発行と維持、前面でない一覧・止まった待ち行列・球のセッション・違う枠や ID の拒否、破棄と飲用で指定の枠だけが空くこと、
準備した報酬だけを新しい ID で取得できること、別の取得・一覧を閉じる・枠の変化での失効を検査する。
ゲームのログが native の Godot と翻訳を読む 3 か所だけ、試験の中で置き換える。

`player.known_draw_top_uids` は、パッチを当てた本物の `CardPile`・`CardPileCmd`（`Add`・`Draw`）で札を動かして検査する（`KnownDrawTopChecks.cs`）。
見えている山から上に置いた札とその順、ドローの後の残り、シャッフル・無作為の挿入・生成札・天賦・山札の中の移動で消えること、
同じ見た目の札のどちらが抜けても・変わっても同じ値になること、追っていない並べ替え・次の戦闘・先読み中・パッチなしの扱いを確かめる。
恒久札のマッド・サイエンスと罪悪感の値もここで本物のモデルから読む。

行の手番・悪夢の選んだ札・作ったオーブの数（schema 3.18.0）は、本物の `CombatHistory`・`NightmarePower`・`Voltaic` と突き合わせる（`TurnNightmareOrbChecks.cs`）。
手番・敵の側・次の手番・追加の手番ごとに、行から選んだ「この手番」が本体の `CombatHistoryEntry.HappenedThisTurn` と一致し、
`LIGHTNING_ORB` の数が `CalculatedChannels` と一致し、2 つの悪夢がそれぞれの札を持ち、元の札を後から変えても `copy` が変わらないことを確かめる。
翻訳の表が無いので `CardModel.Title` だけを差し替える。
