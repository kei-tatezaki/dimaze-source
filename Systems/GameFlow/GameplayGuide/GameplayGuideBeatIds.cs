/// <summary>
/// ゲーム内ガイドのビート ID。
///
/// 発火は原神型（出来事で出す・見逃したら次の機会にまた出す）。
/// エルデンリング型（設置物に自分から近づいて読む）は、見逃しが致命的なので採らない。
///
/// ID はセーブとメモリの既読キーになる。文字列を変えると既読が引き継がれないので、
/// 一度出荷したら変更しないこと。
/// </summary>
public static class GameplayGuideBeatIds
{
    // 移動・視点移動は出さない。WASD とマウス視点は全ゲーム共通の作法で、
    // 一番おいしくない最初の10秒を止めてまで教える価値がないと判断した（2026-08-31）。

    /// <summary>初めてインタラクト対象が射程に入ったとき。E で調べる。</summary>
    public const string Interact = "interact";

    /// <summary>
    /// 初めて敵を「近くで・壁越しでなく・画面内に」捉えたとき。左クリックで斬る。
    /// 判定は <see cref="GameplayGuideAttackWatcher"/>。
    /// </summary>
    public const string Attack = "attack";

    /// <summary>
    /// ドレインホールがスロットに載ったとき。スタート部屋の演出で装備される想定。
    /// 判定は <see cref="GameplayGuideEncounterWatcher"/>（装備されているかだけを見る）。
    /// 演出側から明示的に出したいときは <see cref="GameplayGuideDirector.RequestDrainHoleBeat"/>。
    /// </summary>
    public const string DrainHole = "drain_hole";

    /// <summary>
    /// 鍵を持った敵（<c>DungeonKeyholder</c>）を初めて視界に捉えたとき。
    /// 施錠された扉より先に鍵持ちを見せる方が、頭上のアイコンの意味が繋がる。
    /// 判定は <see cref="GameplayGuideEncounterWatcher"/>。
    /// </summary>
    public const string Keyholder = "keyholder";

    /// <summary>
    /// 杖がバックパックに入ったのに、まだ装備していないとき。
    /// 「拾った＝使える」ではないことに気づかせるのが目的なので、持っているだけでは出し続けない
    /// （自分で装備したら既読にする）。判定は <see cref="GameplayGuideEncounterWatcher"/>。
    /// </summary>
    public const string OpenBackpack = "open_backpack";

    /// <summary>
    /// 廃止（2026-09-09）。持ち替え方はカードで教えるのをやめ、バックパックの下辺に
    /// 常設の使い方（<see cref="BackpackOperationGuideUI"/>）を置いた。
    /// 開いている最中にカードを出すと、閉じる・重なる・順番が入れ替わるの三重苦になる。
    /// 定数だけ残してあるのは、出荷済みセーブにこの ID が記録されている可能性があるため。
    /// </summary>
    public const string WeaponSwap = "weapon_swap";

    /// <summary>
    /// 廃止（2026-09-09）。ロックオンは自分で見つけてもらう方針にしたので、
    /// ガイドとしては出さない（<see cref="All"/> にも入れない）。
    /// 定数だけ残してあるのは、出荷済みセーブにこの ID が記録されている可能性があるため。
    /// 復活させるときは <see cref="All"/> への追加・Director の分岐・Watcher の判定の 3 点を戻す。
    /// </summary>
    public const string LockOn = "lock_on";

    /// <summary>
    /// 初めてスキルを奪った（ホイールに技が載った）とき。V で撃てることを教える（2026-10-20）。
    /// 初見の人が「スキルを使おう」とならなかったので足した。
    /// 判定は <see cref="GameplayGuideEncounterWatcher"/>。カードより先に撃っていたら出さない。
    /// </summary>
    public const string StolenSkill = "stolen_skill";

    /// <summary>
    /// 奪ったスキルを 1 回でも撃ったか。カードではなく、右下の枠と V を光らせ続けるのを止める印。
    /// <see cref="All"/> には入れない（タイトルの n/全体 の数に入れないため）。
    /// </summary>
    public const string StolenSkillFired = "stolen_skill_fired";

    /// <summary>
    /// 初めてアイテム（ポーションなど）が左下のアイテム枠に入ったとき。数字キーで選んで C で使う（2026-10-20）。
    /// バックパックからは使えなくなったので、ここで教える。判定は <see cref="GameplayGuideEncounterWatcher"/>。
    /// </summary>
    public const string UseItem = "use_item";

    /// <summary>
    /// 全ビート。タイトルの進捗表示（n/全体）と「一通り見たか」判定の母数。
    /// ビートを増やしたらここにも足すこと。足し忘れると分母がずれる。
    /// </summary>
    // OpenBackpack（杖を拾ったのに装備していない）は 2026-10-20 に外した。
    // 手が空なら武器は拾った瞬間に装備されるようになり、杖の前提が古くなったため。
    // 代わりに UseItem を出す。定数は出荷済みセーブのために残す。
    // 2026-11-18: 必須だが最小に。カードは drain_hole の 1 枚だけにした。
    // interact / attack / stolen_skill / keyholder / use_item は廃止（定数は出荷済みセーブのために残す）。
    public static readonly string[] All =
    {
        DrainHole,
    };

    public static int TotalCount => All.Length;
}
