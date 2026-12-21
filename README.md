# DIMAZE source

**Steam ページ（体験版を無料配信中）：** https://store.steampowered.com/app/4859690/DIMAZE/

敵の魔法を食べて撃ち返す3Dアクションローグライト『DIMAZE』（Unity 6 / C#）の自作スクリプトです。

- **コードガイド（どこに何があるかを、ゲームの画面の流れに沿って一言の説明つきでたどれる地図）: https://kei-tatezaki.github.io/dimaze-code/**
- 読む入口のおすすめ: スペルイーター本体 [`Combat/Scripts/PlayerDrainHoleSkill.cs`](Combat/Scripts/PlayerDrainHoleSkill.cs)
- Steam: https://store.steampowered.com/app/4859690/

## はじめて読む方へ（10分で全体をつかむ）

### 1. 読む順番（おすすめ5ファイル）

| 順 | ファイル | 何が分かるか |
|---|---|---|
| 1 | [`Combat/Scripts/PlayerDrainHoleSkill.cs`](Combat/Scripts/PlayerDrainHoleSkill.cs) | ゲームの核「スペルイーター（敵の魔法を食べる口）」の本体。大きいので役目ごとに `.Cast` `.Aim` `.Absorb` `.Visual` などの partial に分けてある |
| 2 | [`Skills/Scripts/PlayerSkillAbsorbSteal.cs`](Skills/Scripts/PlayerSkillAbsorbSteal.cs) | 食べた魔法を「自分の技」に変えるところ（260行） |
| 3 | [`Combat/Scripts/Health.cs`](Combat/Scripts/Health.cs) と [`CombatHit.cs`](Combat/Scripts/CombatHit.cs) | プレイヤーと敵で共通の体力と、攻撃を当てる共通の入口 |
| 4 | [`Environment/Dungeon/Scripts/DungeonRunController.cs`](Environment/Dungeon/Scripts/DungeonRunController.cs) | 1回の挑戦（層の生成 → 敵 → 次の層）を進める司令塔 |
| 5 | [`Systems/SceneFlow/SceneFlowCoordinator.cs`](Systems/SceneFlow/SceneFlowCoordinator.cs) | タイトル・拠点・ダンジョンの切り替え。プレイヤーを残したまま場面の中身だけ入れ替える |

### 2. 主な流れ（どのファイルからどのファイルへ）

**ゲームを始める**

`TitleSceneController`（難しさを選ぶ）→ `GameFlowBootIntent`（新しく始めるか続きかを覚える）→ 塔へ飛び込む演出 → `GameSessionState`（セーブを読む）→ `SceneFlowCoordinator`（場面を入れ替える）→ `DungeonRunController` → `ModularDungeonGenerator`（層を組み立てる）

**魔法を食べて撃ち返す（このゲームの中心）**

敵が魔法陣を出す `MagicCircleController` → プレイヤーが口を出す `PlayerDrainHoleSkill.Cast` / 狙う `.AutoAim` → 飲み込む `.Absorb`（成功を `PlayerAbsorbState` で知らせる）→ `PlayerSkillAbsorbSteal` が技に変える → `PlayerSkillRegistry`（技の枠4つに入れる）・`SpellCodex`（図鑑に記録）→ もう一度ボタンで撃ち返す

**ダメージ**

- プレイヤーの攻撃（`SimpleSwordAttack`、`PlayerSwordQiProjectile` など）→ `CombatHit` → 敵の `Health`
- 敵の攻撃（`EnemyRangedProjectile` など）→ `PlayerDamageReceiveGate`（無敵の間かどうかなどを確かめる）→ プレイヤーの `Health`

### 3. フォルダの地図

| フォルダ | ファイル数 | 中身 |
|---|---|---|
| `Combat/` | 347 | スペルイーター、魔法陣、体力、敵の頭脳と攻撃 |
| `Environment/` | 270 | ダンジョンの生成、部屋の仕掛け、拠点 |
| `UI/` | 161 | 画面の表示（HUD、持ち物、図鑑、言葉の辞書） |
| `Systems/` | 132 | 場面の切り替え、セーブ、遊び方の案内、入力 |
| `Characters/` | 93 | 主人公の動き・剣 |
| `Skills/` | 80 | 技のデータ、奪った技の管理、飛び道具 |
| `Items/` | 66 | アイテム、宝箱 |
| `Inventory/` | 39 | 持ち物の箱 |
| `Tests/` | 32 | 自動テスト（166件） |
| ほか | — | `Audio/` `Interaction/` `LayerEvent/` `Scenes/` など |

### 4. コードの決まり（テストで確かめているもの）

- 体力を直接減らしてよいファイルを一覧で決め、それ以外で書くと [`Tests/Editor/CodeRulesTests.cs`](Tests/Editor/CodeRulesTests.cs) が見つけて失敗する。プレイヤーの攻撃は `CombatHit` を通す。
- 敵のコードで `transform.root` を使わない（敵は部屋の下に置くので、root が敵1体にならない）。同じテストで確かめる。
- この2つのテストは、古いコードの直し残りがあるため、今も失敗が出ている（直す場所の一覧として使っている）。
- 画面の言葉は `GameStrings` のキーで引き、日本語・英語・ポルトガル語に同時に足す。抜けは [`GameStringsTests`](Tests/Editor/GameStringsTests.cs) で見つける。
- 大きいクラスは役目ごとに partial のファイルへ分ける（例: `PlayerDrainHoleSkill.*.cs` は10ファイル）。

### 5. 長いファイルと、分けるならどこで切るか

3,000行を超えるファイルが4つあります。役目ごとに partial のファイルへ分けるなら、次の所で切ります（まだ分けていません）。

| ファイル | 行数 | 分ける所 |
|---|---|---|
| [`ModularDungeonGenerator.cs`](Environment/Dungeon/Scripts/ModularDungeonGenerator.cs) | 3,680 | 部屋をつなぐ本体／出てくる場所を決める処理（`TryGet…SpawnPosition`）／階段と出入口（`…Socket`） |
| [`SimpleSwordAttack.cs`](Characters/Player/Scripts/SimpleSwordAttack.cs) | 3,538 | 攻撃の始まりとコンボ／武器ごとのアニメの差し替え（`ApplyWeaponAttackClips` など）／当たり判定（`…Hitbox`） |
| [`DungeonBossRoomDirector.cs`](Environment/Dungeon/Scripts/DungeonBossRoomDirector.cs) | 3,040 | 戦いの流れ／ボスの登場の演出（`CoPlayIntro`・落ちてくる・松明など。ファイルの大半） |
| [`DungeonRunController.cs`](Environment/Dungeon/Scripts/DungeonRunController.cs) | 3,019 | 層を作る流れ／層を上がる時に出る場所／確かめ用のキー操作（`HandleDebugLayerKeys` など） |

主人公のプレハブには部品が89個付いています。これも、スペルイーター・剣・移動などのかたまりごとに子のオブジェクトへ分けると、見通しが良くなります。

ファイルごとの一言の説明は [`guide.json`](guide.json) と、上のコードガイドのページで見られます。

## このリポジトリについて

- Unity プロジェクトの `Assets/_Project/RogueAI` 以下にある自作の C# スクリプトのうち、実際にゲームで使っているものだけを、フォルダ構成そのままで置いています（ビルドに入るシーン・プレハブ・データから使われているものと、それらがコードから呼んでいるもの）。
- エディタ拡張とテストは「道具」として一緒に置いています（`Editor/` と `Tests/` のフォルダ）。動画撮影用のデバッグ機能（`Environment/Dungeon/Scripts/VideoShoot/`）も道具に入れています。
- 技術資料（DIMAZE_技術資料_v3.pdf）の1,842本・約55.7万行は試作も含めた全体の数で、このリポジトリは実際に使っている1,324本だけを置いています。
- `guide.json` は、コードガイドのページ用のデータです（機能 → 仕組み → ファイル）。
- 購入素材（アセットストアの素材など）、画像・モデル・シーン・プレハブ・`.meta` は含めていません。そのため、このままではビルドできません。

## AIの使い方

コードは Claude Code に部品ごとに生成させています。仕様と仕組みの設計、組み立て、動作確認、不具合の原因調査は本人（舘﨑）が行っています。

## コードガイド

ゲームの画面の流れ（タイトル → 拠点／ダンジョン → 部屋・敵・主人公…）に沿って、スクリプトを一言の説明つきでたどれる地図です。

https://kei-tatezaki.github.io/dimaze-code/
