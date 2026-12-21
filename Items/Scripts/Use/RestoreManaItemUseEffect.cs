using UnityEngine;

/// <summary>
/// 魔力ポーション（2026-10-18）。魔力を戻す。<b>上限は超えない</b>（ポーションではあふれない・設計 §2.7）。
///
/// 見せ方は回復ポーションと揃える（飲み干した瞬間に光と音）。色は魔力の青。
/// 魔力リングへの「流れ込み」は ManaHud が <see cref="PlayerMana.Reason.Potion"/> を見て出す。
/// </summary>
[CreateAssetMenu(fileName = "Effect_ManaPotion", menuName = "Items/Use Effects/Restore Mana")]
public sealed class RestoreManaItemUseEffect : ItemUseEffect
{
    [SerializeField, Min(1f)] float manaAmount = 40f;

    [Header("見せ方")]
    [Tooltip("足元から湧き上がる青い VFX（vfx_Mana_Rise_L）。空なら出さない。")]
    [SerializeField] GameObject manaVfxPrefab;
    [SerializeField, Min(0f)] float manaVfxLifetime = 2.5f;
    [Tooltip("体を魔力の青で一瞬光らせる。enabled を切れば光らない。")]
    [SerializeField] HealBodyGlow.Settings bodyGlow = new HealBodyGlow.Settings
    {
        enabled = true, color = new Color(0.35f, 0.75f, 1f, 1f), intensity = 0.65f, fill = 0.12f, seconds = 1.1f, sweepPortion = 0.55f,
    };
    [Tooltip("ON: 頭上の魔力リングに「+40」を出し、光の粒を右下のリングへ飛ばす（吸ったときと同じ見せ方）。OFF ならリングの量が増えるだけ。")]
    [SerializeField] bool showRingInflow = true;
    [Tooltip("ON: 戻った量を頭上に数字で出す。魔力リングも「+40」を出すので既定は OFF。")]
    [SerializeField] bool showManaPopup;
    [SerializeField] Color manaPopupColor = new(0.45f, 0.82f, 1f, 1f);

    [Header("飲んでから効くまで")]
    [Tooltip("回復ポーションと同じ 0.55 秒。飲む音の最後のひと口に合わせる。待っている間に倒れたら効かない。")]
    [SerializeField, Range(0f, 0.95f)] float delaySeconds = 0.55f;
    [Tooltip("魔力が戻った瞬間の音。空なら鳴らさない。")]
    [SerializeField] AudioClip manaSfx;
    [SerializeField, Range(0f, 2f)] float manaSfxVolume = 0.8f;

    static float s_pendingUntil;

    static bool IsPending => Time.time < s_pendingUntil;

    public override bool CanExecute(in ItemUseContext context, out string failReason)
    {
        if (context.User == null || IsPending || IsDead(context.User))
        {
            failReason = GameStrings.Get("error.cannot_use_item");
            return false;
        }

        if (PlayerMana.Current >= PlayerMana.Cap - 0.5f)
        {
            failReason = GameStrings.Get("error.mana_already_full");
            return false;
        }

        failReason = null;
        return true;
    }

    public override bool Execute(in ItemUseContext context, out string failReason)
    {
        Transform user = context.User;
        if (user == null)
        {
            failReason = GameStrings.Get("error.cannot_use_item");
            return false;
        }

        Health health = user.GetComponentOrNull<Health>() ?? user.GetComponentInChildren<Health>(true);
        if (delaySeconds > 0.001f && health != null && health.isActiveAndEnabled)
        {
            s_pendingUntil = Time.time + delaySeconds + 0.05f;
            health.StartCoroutine(CoDelayed(user));
        }
        else
        {
            Apply(user);
        }

        failReason = null;
        return true;
    }

    System.Collections.IEnumerator CoDelayed(Transform user)
    {
        yield return new WaitForSeconds(delaySeconds);
        s_pendingUntil = 0f;
        if (user == null || IsDead(user))
            yield break;
        Apply(user);
    }

    void Apply(Transform user)
    {
        // 上限で切る。あふれている時は CanExecute で止めているが、待ちの間に吸って満タンになることはある。
        float room = Mathf.Max(0f, PlayerMana.Cap - PlayerMana.Current);
        float gain = Mathf.Min(manaAmount, room);
        if (gain > 0.01f)
            PlayerMana.Add(gain, showRingInflow ? PlayerMana.Reason.Potion : PlayerMana.Reason.Restore, user.position + Vector3.up * 1.2f);

        HealPresentation.Play(user, manaVfxPrefab, HealPresentation.VfxAnchor.Feet, Vector3.zero, manaVfxLifetime, bodyGlow);

        if (manaSfx != null && manaSfxVolume > 0.0001f)
            GameSfx.Play2D(manaSfx, manaSfxVolume, 1f + Random.Range(-0.03f, 0.03f));

        if (showManaPopup && gain > 0.01f)
        {
            DamagePopupSpawner spawner = DamagePopupSpawner.Ensure();
            if (spawner != null)
                spawner.TrySpawn(gain, user.position + Vector3.up * 2.05f, 0.9f, manaPopupColor);
        }
    }

    public override string DescribeForTooltip() =>
        GameStrings.Format("item.effect.mana", Mathf.RoundToInt(manaAmount));

    static bool IsDead(Transform user)
    {
        Health h = user.GetComponentOrNull<Health>() ?? user.GetComponentInChildren<Health>(true);
        return h != null && h.IsDead;
    }
}
