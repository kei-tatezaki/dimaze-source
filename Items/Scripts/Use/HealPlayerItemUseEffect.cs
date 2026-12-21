using UnityEngine;

[CreateAssetMenu(fileName = "Effect_HealPlayer", menuName = "Items/Use Effects/Heal Player")]
public sealed class HealPlayerItemUseEffect : ItemUseEffect
{
    [SerializeField, Min(1f)] float healAmount = 5f;
    [SerializeField] GameObject healVfxPrefab;
    [SerializeField] Vector3 healVfxLocalOffset = new(0f, 0.9f, 0f);
    [SerializeField, Min(0f)] float healVfxLifetime = 3f;
    [Tooltip("VFX を置く高さ。湧き上がる vfx_Heal_Rise_S / L は Feet（足元）。旧 vfx_Heal_03 は Chest。")]
    [SerializeField] HealPresentation.VfxAnchor healVfxAnchor = HealPresentation.VfxAnchor.Chest;
    [Tooltip("体を回復色で一瞬光らせる（DIMAZE/Character のキャラのみ）。回復量が大きいアイテムほど強く・長く。")]
    [SerializeField] HealBodyGlow.Settings bodyGlow = HealBodyGlow.Settings.Small;

    [Header("回復した手応え")]
    [Tooltip("ON: 回復量をダメージ数字と同じ仕組みで頭上に出す。")]
    [SerializeField] bool showHealPopup = true;
    [Tooltip("回復数字の色。ダメージの赤と区別がつく色にする。")]
    [SerializeField] Color healPopupColor = new(1f, 0.45f, 0.42f, 1f); // 2026-10-17 回復は赤
    [Tooltip("回復数字の大きさ。1 でダメージ数字と同じ。")]
    [SerializeField, Range(0.4f, 2f)] float healPopupScale = 0.9f;
    [Tooltip("ON: HP ゲージを回復色に一瞬光らせる。数字を見ていなくてもゲージが動いたと分かる。")]
    [SerializeField] bool flashHpGauge = true;

    [Header("回復の間（飲んでから効くまで）")]
    [Tooltip("使ってから HP が増えるまでの秒数。0 で従来どおり即時。\n\n"
        + "エルデンリングの聖杯瓶と同じく、飲み干した瞬間に光と音で『効いた』を返す。\n"
        + "飲む音の最後のひと口の直後に合わせる（回復ポーション 0.55 秒、細胞 0.65 秒）。\n"
        + "待っている間に倒れたら回復しない。待っている間は次の回復アイテムを使えない。")]
    [SerializeField, Range(0f, 0.95f)] float healDelaySeconds;
    [Tooltip("HP が増えた瞬間に鳴らす音。飲む音（ItemData の useSfx）とは別。空なら鳴らさない。")]
    [SerializeField] AudioClip healSfx;
    [SerializeField, Range(0f, 2f)] float healSfxVolume = 0.8f;

    /// <summary>
    /// 回復待ちの Health と、待ちが明ける時刻。
    /// 待ちの途中でシーンが替わってコルーチンが消えても、時刻で見ているので永久に塞がらない。
    /// </summary>
    static readonly System.Collections.Generic.Dictionary<int, float> s_pendingUntil = new();

    static bool IsHealPending(Health health) =>
        health != null
        && s_pendingUntil.TryGetValue(health.GetInstanceID(), out float until)
        && Time.time < until;

    public override bool CanExecute(in ItemUseContext context, out string failReason)
    {
        if (!TryResolveHealth(context.User, out Health health))
        {
            failReason = GameStrings.Get("error.cannot_use_item");
            return false;
        }

        if (health.IsDead)
        {
            failReason = GameStrings.Get("error.cannot_use_item");
            return false;
        }

        // 前の 1 本がまだ効いていない。ここで通すと、HP が増える前に 2 本目を飲んで無駄にする。
        if (IsHealPending(health))
        {
            failReason = GameStrings.Get("error.cannot_use_item");
            return false;
        }

        health.SyncMaxHealthFromCombatStatsPublic();
        if (health.CurrentHealth >= health.maxHealth)
        {
            failReason = GameStrings.Get("error.hp_already_full");
            return false;
        }

        failReason = null;
        return true;
    }

    public override bool Execute(in ItemUseContext context, out string failReason)
    {
        if (!TryResolveHealth(context.User, out Health health))
        {
            failReason = GameStrings.Get("error.cannot_use_item");
            return false;
        }

        Transform user = context.User;

        // 間を置く。アイテムはこの時点で消費済み（ItemUseService が成功を受けて減らす）。
        if (healDelaySeconds > 0.001f && health.isActiveAndEnabled)
        {
            s_pendingUntil[health.GetInstanceID()] = Time.time + healDelaySeconds + 0.05f;
            health.StartCoroutine(CoDelayedHeal(user, health));
            failReason = null;
            return true;
        }

        ApplyHeal(user, health);
        failReason = null;
        return true;
    }

    System.Collections.IEnumerator CoDelayedHeal(Transform user, Health health)
    {
        // ヒットストップ・スローには従う（体の時間と一緒に進む）。
        yield return new WaitForSeconds(healDelaySeconds);

        if (health != null)
            s_pendingUntil.Remove(health.GetInstanceID());

        // 飲んでいる間に倒れたら効かない（聖杯瓶と同じ）。
        if (health == null || health.IsDead)
            yield break;

        ApplyHeal(user, health);
    }

    void ApplyHeal(Transform user, Health health)
    {
        health.SyncMaxHealthFromCombatStatsPublic();

        // 実際に入った量を出す。上限で切られたのに満額の数字が出ると、
        // 「回復量が足りない」ではなく「表示が嘘」に見える。
        float before = health.CurrentHealth;
        health.Heal(healAmount);
        float healed = Mathf.Max(0f, health.CurrentHealth - before);

        HealPresentation.Play(user, healVfxPrefab, healVfxAnchor, healVfxLocalOffset, healVfxLifetime, bodyGlow);
        ShowHealFeedback(user, healed);

        // 効いた瞬間の音。飲む音とは別に、光と同じ瞬間に鳴らす。
        if (healSfx != null && healSfxVolume > 0.0001f)
            GameSfx.Play2D(healSfx, healSfxVolume, 1f + Random.Range(-0.03f, 0.03f));
    }

    public override string DescribeForTooltip() =>
        GameStrings.Format("item.effect.heal", Mathf.RoundToInt(healAmount));

    void ShowHealFeedback(Transform user, float healed)
    {
        if (healed <= 0.01f)
            return;

        if (flashHpGauge)
            PlayerHpGaugeHud.FlashHealOnPlayer();

        if (!showHealPopup || user == null)
            return;

        DamagePopupSpawner spawner = DamagePopupSpawner.Ensure();
        if (spawner == null)
            return;

        spawner.TrySpawn(healed, ResolveHealPopupWorldPosition(user), healPopupScale, healPopupColor);
    }

    /// <summary>頭上あたり。数字が体に埋まらない高さを取る。</summary>
    static Vector3 ResolveHealPopupWorldPosition(Transform user)
    {
        CharacterController cc = user.GetComponentOrNull<CharacterController>()
            ?? user.GetComponentInChildren<CharacterController>(true);

        float height = cc != null ? cc.height : 1.8f;
        return user.position + Vector3.up * (height + 0.25f);
    }

    static bool TryResolveHealth(Transform user, out Health health)
    {
        health = null;
        if (user == null)
            return false;

        health = user.GetComponentOrNull<Health>() ?? user.GetComponentInChildren<Health>(true);
        return health != null;
    }
}
