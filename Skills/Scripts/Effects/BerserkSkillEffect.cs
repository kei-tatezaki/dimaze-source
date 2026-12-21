using UnityEngine;

/// <summary>
/// バーサーク: 怯まなくなり、攻撃力・近接攻撃速度・移動速度が上がる代わりに、<b>多く食らう</b>。
///
/// <para>
/// <b>前身の Banjaシールドから何を変えたか。</b>
/// あちらは「被ダメ 50% カット＋怯まない」だった。純粋な上振れなので、
/// 敵が使えば数秒間ただの壁になり、プレイヤーが使えば押さない理由が無いボタンになる。
/// どちらも判断が消える。
/// 守りを攻めに反転させ、代わりに脆くしたのがこれ。
/// ボス戦は「効果が切れるのを待つ」から「殴り合う」に変わり、
/// プレイヤー側にも撃つか否かの判断が生まれる。
/// </para>
///
/// <para>
/// <b>怯み無効の実体はノックバック無効。</b>
/// このプロジェクトのプレイヤーには軽い怯み（ヒットストップ的な硬直）が存在せず、
/// 被弾リアクションはノックバック → ダウンの一本しかない。
/// つまり <c>PlayerKnockbackController.GrantKnockbackImmunity</c> が
/// そのままスーパーアーマーとして機能する。敵側の <c>SuppressStunFor</c> と対になる。
/// </para>
/// </summary>
[CreateAssetMenu(fileName = "SkillEffect_Berserk", menuName = "Combat/Skill Effects/Berserk")]
public class BerserkSkillEffect : PlayerSkillEffect
{
    [Header("継続時間")]
    [SerializeField, Min(0f)] float buffDurationSeconds = 12f;

    [Header("得るもの")]
    [Tooltip("攻撃力への加算。UnitStats.Attack にそのまま乗る。")]
    [SerializeField, Min(0f)] float attackBonus = 8f;

    [Tooltip("近接攻撃の速度倍率。アニメ速度とクールダウンの両方に効く。"
        + " 弓と杖は攻撃ステートを通らないので影響しない（素手は含む）。")]
    [SerializeField, Range(1f, 3f)] float meleeAttackSpeedMultiplier = 1.35f;

    [Tooltip("移動速度の倍率。")]
    [SerializeField, Range(1f, 2f)] float moveSpeedMultiplier = 1.15f;

    [Header("失うもの")]
    [Tooltip("被ダメージ倍率。1.3 なら 30% 多く食らう。"
        + " ここを 1 にすると『怯まないうえに強い』だけの上振れスキルに戻るので、"
        + " 下げるときはクールダウンか継続時間と一緒に見直すこと。")]
    [SerializeField, Range(1f, 3f)] float incomingDamageMultiplier = 1.3f;

    [Header("演出: オーラ VFX（任意）")]
    [SerializeField] GameObject successAuraVfxPrefab;
    [SerializeField] Vector3 successAuraLocalOffset = Vector3.zero;

    [Header("演出: 頭上マーク（任意。未設定なら出さない）")]
    [SerializeField] Texture2D overheadMarkTexture;
    [Tooltip("プレイヤー原点（足元）からの高さ（m）。")]
    [SerializeField] float overheadMarkHeight = 2.1f;
    [Tooltip("画像の縦サイズ（m）。")]
    [SerializeField, Min(0.01f)] float overheadMarkSize = 0.7f;

    public override void Execute(in PlayerSkillEffectContext context)
    {
        Transform caster = context.casterTransform;
        if (caster == null || buffDurationSeconds <= 0f)
            return;

        // 怯み無効。プレイヤーの怯み＝ノックバックなので、これがスーパーアーマー。
        PlayerKnockbackController knockback =
            caster.GetComponentOrNull<PlayerKnockbackController>()
            ?? caster.GetComponentInChildren<PlayerKnockbackController>(true);
        if (knockback != null)
            knockback.GrantKnockbackImmunity(buffDurationSeconds);

        // 攻撃力アップと被ダメージ増。ここが「攻めに振る代わりに脆くなる」の本体。
        BerserkState berserk = BerserkState.ResolveOn(caster.gameObject);
        berserk?.Begin(buffDurationSeconds, incomingDamageMultiplier, attackBonus);

        // 近接攻撃速度。アニメ速度とクールダウンの両方に効く（片方だけだと手数が増えない）。
        PlayerTemporaryAttackSpeedController attackSpeed =
            caster.GetComponentOrNull<PlayerTemporaryAttackSpeedController>()
            ?? caster.gameObject.AddComponent<PlayerTemporaryAttackSpeedController>();
        attackSpeed.Apply(meleeAttackSpeedMultiplier, buffDurationSeconds);

        // 移動速度。UnitStats を経由しない専用コントローラを使う（理由はそちらの doc を参照）。
        PlayerMoveSpeedBuffController moveSpeed =
            caster.GetComponentOrNull<PlayerMoveSpeedBuffController>()
            ?? caster.gameObject.AddComponent<PlayerMoveSpeedBuffController>();
        moveSpeed.Apply(moveSpeedMultiplier, buffDurationSeconds);

        // 効果継続中、メッシュを赤く発光させる。
        PlayerBerserkGlow glow =
            caster.GetComponentOrNull<PlayerBerserkGlow>()
            ?? caster.gameObject.AddComponent<PlayerBerserkGlow>();
        glow.Activate(buffDurationSeconds);

        SpawnSuccessAura(caster);
        SpawnOverheadMark(caster);
    }

    void SpawnOverheadMark(Transform caster)
    {
        if (overheadMarkTexture == null)
            return;

        BuffOverheadBillboard.Spawn(
            caster,
            overheadMarkTexture,
            overheadMarkHeight,
            overheadMarkSize,
            buffDurationSeconds);
    }

    void SpawnSuccessAura(Transform caster)
    {
        if (successAuraVfxPrefab == null)
            return;

        GameObject aura = VfxPrefabUtility.Instantiate(successAuraVfxPrefab, caster);
        if (aura == null)
            return;

        aura.transform.localPosition = successAuraLocalOffset;
        aura.transform.localRotation = Quaternion.identity;
        Object.Destroy(aura, buffDurationSeconds);
    }
}
