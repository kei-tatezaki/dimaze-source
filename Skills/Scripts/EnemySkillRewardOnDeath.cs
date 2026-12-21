using System;
using UnityEngine;

/// <summary>敵の攻撃 ID と、吸収で奪えるスキルの対応。</summary>
[Serializable]
public struct EnemyStealSkillEntry
{
    [Tooltip("攻撃側の attackId（例: SpinCharge / BodyPress）と一致させる。")]
    public string attackId;

    public PlayerSkillDefinition skill;
}

/// <summary>
/// 吸収で奪えるスキル一覧。攻撃開始時に <see cref="BeginAttack"/> で
/// どの攻撃かを指定し、成功時はその attackId に対応するスキルを返す。
/// 配列に無い攻撃 ID・攻撃中でない場合は奪取なし。
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemySkillRewardOnDeath : MonoBehaviour
{
    [Tooltip("attackId → スキル。5件以上も可。")]
    [SerializeField] EnemyStealSkillEntry[] stealSkills = Array.Empty<EnemyStealSkillEntry>();

    [Tooltip("旧: 単一スキル。stealSkills が空のときだけ使う（スライムキノコ互換）。")]
    [SerializeField] PlayerSkillDefinition skillReward;

    [Header("吸収できる予告（吸引シャード）")]
    [Tooltip("ON: <b>魔力を帯びた攻撃を出している間だけ</b>、破片が渦を巻いて吸い込まれる。\n\n"
        + "渦が飲めるのは魔力だけ、というルールを作った以上、"
        + "どれが魔力なのかが<b>飛んでくる前に</b>読めないと、ただの理不尽になる。"
        + "破片はドレインホールと同じ動き（巻きながら1点へ落ちる）をするので、"
        + "説明せずに『これは渦と同じ性質の物だ』が伝わる。\n\n"
        + "<b>ここで出すのは、ここが実際に判定している場所だから。</b>"
        + "攻撃ごとにチェックを置くと必ずどこかで付け忘れて、"
        + "飲めるのに予告が出ない攻撃ができる ―― そのぶんルールが嘘になる。"
        + "判定と予告を同じ1箇所に置けば、ずれようがない。")]
    [SerializeField] bool showAbsorbableTell = true;

    [Tooltip("吸い込まれる破片（三角の粒）と、その音（0.4 秒ごと）を出すか。OFF でも『飲める物が来ている』の合図（手元の UI）は出る。\n"
        + "2026-10-17: ゴロツキは魔法陣がその役をしているので OFF（本人「三角のパーティクルいらない」「カッカッカッって音」）。")]
    [SerializeField] bool showAbsorbableShards = true;

    [Tooltip("破片が吸い込まれていく先（足元からの高さ・前方）。胸〜顔のあたりに置く。")]
    [SerializeField] Vector3 absorbableTellOffset = new(0f, 1.2f, 0.15f);

    [Tooltip("破片の色。<b>ドレインホールの縁と同じ色にすること。</b>"
        + " 色を変えると、同じ動きをしていても別物として読まれる。")]
    [SerializeField] Color absorbableTellColor = new(0.55f, 0.80f, 1f, 1f);

    [Tooltip("予告中に薄く鳴らす音。空なら無音（破片だけ）。\n\n"
        + "破片1つごとではなく間隔を空けて鳴らす ―― 粒ごとに鳴らすと砂嵐になる。"
        + "<b>詠唱音より下に置くこと。</b>前に出ると『何の技か』より"
        + "『何か吸い込まれている』が目立って、予告として読めなくなる。")]
    [SerializeField] AudioClip absorbableTellClip;

    [SerializeField, Range(0f, 1f)] float absorbableTellVolume = 0.3f;

    [SerializeField, Range(0.1f, 2f)] float absorbableTellInterval = 0.45f;

    string _activeAttackId;
    int _attackSerial;

    /// <summary>
    /// 何回目の攻撃か（BeginAttack のたびに 1 増える）。
    /// 吸収の入口が「同じ詠唱を 2 回吸った」を見分けるのに使う（2026-10-16）。
    /// </summary>
    public int AttackSerial => _attackSerial;

    /// <summary>予告を出している最中か。二重に始めない・止め忘れないための旗。</summary>
    bool _tellActive;

    /// <summary>旧 API 互換。stealSkills が空なら単一 skillReward。</summary>
    public PlayerSkillDefinition SkillReward => skillReward;

    public string ActiveAttackId => _activeAttackId;

    /// <summary>攻撃命令開始時に呼ぶ。この ID が奪取対象になる。</summary>
    public void BeginAttack(string attackId)
    {
        if (string.IsNullOrEmpty(attackId))
            return;

        _activeAttackId = attackId;
        _attackSerial++;

        // 奪える＝魔力を帯びている攻撃だけ予告を出す。
        // 突進のような物理技はここで false になるので、何も出ない（＝飲めない、が伝わる）。
        if (TryResolveStolenSkill(attackId, out PlayerSkillDefinition skill)
            && skill != null && skill.carriesMagic)
        {
            BeginAbsorbableTell();
            RecordSeenIfVisible(skill);
        }
    }

    /// <summary>攻撃終了・中断時に呼ぶ。</summary>
    /// <summary>画面に映っている近くの敵が唱え始めたら、魔法図鑑に「見た」と使う敵を記録する（2026-11-12）。</summary>
    void RecordSeenIfVisible(PlayerSkillDefinition skill)
    {
        if (!SpellEaterMinimalRules.Enabled) return;
        Camera cam = Camera.main;
        if (cam == null) return;
        Vector3 p = transform.position + Vector3.up;
        Vector3 v = cam.WorldToViewportPoint(p);
        if (v.z <= 0f || v.z > 30f || v.x < -0.05f || v.x > 1.05f || v.y < -0.05f || v.y > 1.05f) return;
        var named = GetComponentInParent<CombatDisplayName>();
        if (named == null) named = GetComponentInChildren<CombatDisplayName>(true);
        // キーがあればキーで覚える（表示のときに今の言語で引く。名前で覚えると英語で遊んだ後に日本語へ戻しても英語のまま）
        string n = named != null && named.DisplayNameKey != null && GameStrings.TryGet(named.DisplayNameKey, out _) ? SpellCodex.KeyPrefix + named.DisplayNameKey
                 : named != null ? named.Resolve() : null;
        if (string.IsNullOrEmpty(n)) n = CombatDisplayName.CleanObjectName(gameObject.name) ?? gameObject.name;
        SpellCodex.RecordSeenBy(skill.skillId, n);
    }

    public void EndAttack(string attackId)
    {
        if (string.IsNullOrEmpty(attackId))
            return;

        if (_activeAttackId == attackId)
            _activeAttackId = null;

        EndAbsorbableTell();
    }

    public void ClearActiveAttack()
    {
        _activeAttackId = null;
        EndAbsorbableTell();
    }

    /// <summary>
    /// 攻撃 ID を立てずに予告だけ出す。
    ///
    /// 弾が自分で ID を持ち歩く攻撃（山なりのヘドロなど）は、溜めのあいだ
    /// <see cref="BeginAttack"/> を<b>呼んではいけない</b> ――
    /// 近接の脅威は ID を持たないので敵の ActiveAttackId にフォールバックし、
    /// 「溜め中に噛みつきを吸っただけで魔力技を奪えた」が起きる。
    /// だが予告そのものは溜めの最初から要る。その2つを切り離すための口。
    /// </summary>
    public void BeginAbsorbableTellOnly() => BeginAbsorbableTell();

    /// <summary><see cref="BeginAbsorbableTellOnly"/> の後始末。</summary>
    public void EndAbsorbableTellOnly() => EndAbsorbableTell();

    /// <summary>飛んでいる弾が同じ見た目を引き継ぐための口。</summary>
    public Color AbsorbableTellColor => absorbableTellColor;

    public AudioClip AbsorbableTellClip => absorbableTellClip;

    public float AbsorbableTellVolume => absorbableTellVolume;

    public bool ShowsAbsorbableTell => showAbsorbableTell;

    void BeginAbsorbableTell()
    {
        if (!showAbsorbableTell || _tellActive)
            return;

        _tellActive = true;

        // 溜めている間も「飲める物が来ている」に数える。
        // プレイヤーの手元の UI はこの旗を見て光る。
        AbsorbableThreatSignal.Retain(this);
        if (!showAbsorbableShards)
            return;
        EnemyAbsorbableShardTell.Begin(
            transform,
            absorbableTellOffset,
            absorbableTellColor,
            absorbableTellClip,
            absorbableTellVolume,
            absorbableTellInterval);
    }

    void EndAbsorbableTell()
    {
        if (!_tellActive)
            return;

        _tellActive = false;
        AbsorbableThreatSignal.Release(this);
        EnemyAbsorbableShardTell.End(transform);
    }

    void OnDisable() => EndAbsorbableTell();

    /// <summary>
    /// ランタイムで attackId → スキルの対応を足す（装備した杖が呪文を持ち込むときに使う）。
    /// 既に同じ attackId があれば上書きする。
    /// </summary>
    public void RegisterStealSkill(string attackId, PlayerSkillDefinition skill)
    {
        if (string.IsNullOrEmpty(attackId) || skill == null || !skill.HasValidId)
            return;

        if (stealSkills == null)
            stealSkills = Array.Empty<EnemyStealSkillEntry>();

        for (int i = 0; i < stealSkills.Length; i++)
        {
            if (!string.Equals(stealSkills[i].attackId, attackId, StringComparison.Ordinal))
                continue;

            stealSkills[i].skill = skill;
            return;
        }

        var next = new EnemyStealSkillEntry[stealSkills.Length + 1];
        Array.Copy(stealSkills, next, stealSkills.Length);
        next[next.Length - 1] = new EnemyStealSkillEntry { attackId = attackId, skill = skill };
        stealSkills = next;
    }

    /// <summary>杖を落としたときなど、持ち込んだ呪文の対応を外す。</summary>
    public void UnregisterStealSkill(string attackId)
    {
        if (string.IsNullOrEmpty(attackId) || stealSkills == null || stealSkills.Length == 0)
            return;

        var list = new System.Collections.Generic.List<EnemyStealSkillEntry>(stealSkills);
        list.RemoveAll(e => string.Equals(e.attackId, attackId, StringComparison.Ordinal));
        stealSkills = list.ToArray();
    }

    /// <summary>
    /// 奪取スキルを解決する。
    /// preferredAttackId があれば優先、なければ BeginAttack 中の ID。
    /// stealSkills 登録済みで一致なし／ID 不明 → false（奪取なし）。
    /// stealSkills 空＋ legacy skillReward → 従来どおりその1つ。
    /// </summary>
    public bool TryResolveStolenSkill(string preferredAttackId, out PlayerSkillDefinition skill)
    {
        skill = null;

        if (stealSkills != null && stealSkills.Length > 0)
        {
            string id = !string.IsNullOrEmpty(preferredAttackId)
                ? preferredAttackId
                : _activeAttackId;
            if (string.IsNullOrEmpty(id))
                return false;

            for (int i = 0; i < stealSkills.Length; i++)
            {
                EnemyStealSkillEntry entry = stealSkills[i];
                if (entry.skill == null || !entry.skill.HasValidId)
                    continue;
                if (!string.Equals(entry.attackId, id, StringComparison.Ordinal))
                    continue;

                skill = UnifyRush(entry.skill);
                return true;
            }

            return false;
        }

        if (skillReward != null && skillReward.HasValidId)
        {
            skill = UnifyRush(skillReward);
            return true;
        }

        return false;
    }

    /// <summary>
    /// ゴロツキの突進はどの属性のゴロツキ（無属性・草・炎・氷）から奪っても「無属性突進」（plain_rush）になる（2026-11-15/16 本人）。
    /// 突進の属性は奪った相手ではなく、自分の体に付いている属性（魂・鉱石）で決まる ―― 属性ごとに入れ替えの確認が何度も出ていたのをなくす。
    /// </summary>
    public static bool UnifyRushes = true;
    public const string UnifiedRushSkillId = PlayerSpinChargeSkill.PlainRushSkillId;
    static PlayerSkillDefinition s_unifiedRush;

    static PlayerSkillDefinition UnifyRush(PlayerSkillDefinition skill)
    {
        if (!UnifyRushes || skill == null)
            return skill;
        if (skill.skillId != "wind_rush" && skill.skillId != "fire_rush" && skill.skillId != "water_rush")
            return skill;
        if (s_unifiedRush == null)
            s_unifiedRush = PlayerSkillDefinitionLookup.FindBySkillId(UnifiedRushSkillId);
        return s_unifiedRush != null ? s_unifiedRush : skill;
    }

    /// <summary>
    /// この攻撃は<b>スキルを伴っているか</b>。ドレインホールが飲めるかどうかの判定。
    ///
    /// <b>剣の素振りは飲めない、という切り分け。</b>
    /// 渦は攻撃を消す盾ではなく、相手の<b>技を奪う</b>ための口なので、
    /// 奪う物が無い攻撃 ―― ただの近接の振り ―― は素通りさせる。
    /// ドレインホール以外の吸収（ディムデコイ）は今までどおり何でも受けられる
    /// （あちらは身代わりで凌ぐ技であって、奪う技ではない）。
    ///
    /// <b>ID が空なら必ず false。</b>
    /// 素振りは <see cref="BeginAttack"/> を通らないので <see cref="ActiveAttackId"/> が空のまま。
    /// これが唯一の見分け方になっている。
    /// <see cref="TryResolveStolenSkill"/> は stealSkills が空のとき legacy の
    /// skillReward を<b>無条件で</b>返すので、そちらをそのまま使うと
    /// 素振りでもスキルが取れてしまう。ここでは ID の有無を先に見る。
    /// </summary>
    public static bool AttackCarriesStealableSkill(
        Transform dealer, string preferredAttackId, out PlayerSkillDefinition skill)
    {
        skill = null;

        EnemySkillRewardOnDeath reward = FindOn(dealer);
        if (reward == null)
            return false;

        string id = !string.IsNullOrEmpty(preferredAttackId)
            ? preferredAttackId
            : reward.ActiveAttackId;

        if (string.IsNullOrEmpty(id))
            return false;

        return reward.TryResolveStolenSkill(id, out skill);
    }

    /// <summary>
    /// この攻撃は<b>魔力を帯びているか</b>。ドレインホールが飲めるかどうかの唯一の判定。
    ///
    /// <b>渦は盾ではなく、魔力を啜る口。</b>
    /// 突進・体当たりのように質量と速度でしかない攻撃には飲む物が無いので素通りする。
    /// 何でも飲めると「構えて歩くだけで全ての攻撃が無効」になり、
    /// 口をどこに置くかという判断が消える ―― 脅威ごとに答えを分けるための線がここ。
    ///
    /// <b>スキルの有無を先に見るのは今までどおり。</b>
    /// 素振りは <see cref="BeginAttack"/> を通らないので ID が空のまま来る。
    /// その上で <see cref="PlayerSkillDefinition.carriesMagic"/> を見る、という二段構え。
    /// 「技を伴っている」は<b>魔力の必要条件であって十分条件ではない</b> ――
    /// 突進は立派な技だが魔力ではない。
    ///
    /// <b>奪取もこの判定を通す。</b>飲めない物は奪えない。
    /// 吸収と奪取は同じ瞬間の1つの出来事なので、
    /// 片方だけ通すと「飲めないのに奪える」という説明のつかない穴ができる
    /// （ドレインホール以外の吸収経由で物理技だけ抜けてしまう）。
    /// </summary>
    /// <param name="skill">
    /// 魔力を持つと判定されたときだけ返る。false のときは、飲めなかった理由を
    /// ログで切り分けられるよう <paramref name="refusedSkill"/> のほうに入る。
    /// </param>
    /// <param name="refusedSkill">
    /// 技は伴っていたが魔力が無かった場合の、その技。
    /// null なら「そもそも技を伴っていない（素振り）」。
    /// この2つを混ぜると、吸えないときに attackId の登録漏れを疑うのか
    /// 魔力フラグを疑うのかが分からなくなる。
    /// </param>
    public static bool AttackCarriesAbsorbableMagic(
        Transform dealer,
        string preferredAttackId,
        out PlayerSkillDefinition skill,
        out PlayerSkillDefinition refusedSkill)
    {
        skill = null;
        refusedSkill = null;

        if (!AttackCarriesStealableSkill(dealer, preferredAttackId, out PlayerSkillDefinition resolved)
            || resolved == null)
        {
            return false;
        }

        if (!resolved.carriesMagic)
        {
            refusedSkill = resolved;
            return false;
        }

        skill = resolved;
        return true;
    }

    public static EnemySkillRewardOnDeath FindOn(Transform dealer)
    {
        if (dealer == null)
            return null;

        return dealer.GetComponentOrNull<EnemySkillRewardOnDeath>()
            ?? dealer.GetComponentInParent<EnemySkillRewardOnDeath>(true)
            ?? dealer.GetComponentInChildren<EnemySkillRewardOnDeath>(true);
    }
}
