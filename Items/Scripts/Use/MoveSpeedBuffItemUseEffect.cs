using UnityEngine;

/// <summary>
/// 一定時間、移動速度を上げる。
///
/// <para>
/// 適用は <see cref="PlayerMoveSpeedBuffController"/> が持つ。
/// <c>UnitStats.AddMoveSpeedBonus()</c> は<b>プレイヤーに届かない</b>ので使わない
/// （理由はそのコントローラの説明を参照）。
/// </para>
/// </summary>
[CreateAssetMenu(fileName = "Effect_MoveSpeedBuff", menuName = "Items/Use Effects/Move Speed Buff")]
public sealed class MoveSpeedBuffItemUseEffect : ItemUseEffect
{
    [Tooltip("素の移動速度に掛ける倍率。1.3 で 30% 増し。")]
    [SerializeField, Range(1.01f, 2.5f)] float speedMultiplier = 1.3f;

    [SerializeField, Min(0.5f)] float durationSeconds = 12f;

    [Tooltip("効果中ずっと出しっぱなしにする追従 VFX。足元の風・光など。空でも動く。")]
    [SerializeField] GameObject buffVfxPrefab;
    [SerializeField] Vector3 buffVfxLocalOffset = new(0f, 0.2f, 0f);

    [Header("飲んだ瞬間（2026-10-18）")]
    [Tooltip("飲み干した瞬間に足元に出す VFX（vfx_Speed_Burst）。空なら出さない＝元どおり。")]
    [SerializeField] GameObject drinkVfxPrefab;
    [SerializeField, Min(0f)] float drinkVfxLifetime = 1.5f;
    [Tooltip("体を琥珀色に一瞬光らせる。enabled を切れば光らない。")]
    [SerializeField] HealBodyGlow.Settings drinkBodyGlow = new HealBodyGlow.Settings
    {
        enabled = true, color = new Color(1f, 0.72f, 0.22f, 1f), intensity = 0.55f, fill = 0.1f, seconds = 0.8f, sweepPortion = 0.5f,
    };
    [Tooltip("使ってから光・オーラが出るまでの秒数。飲む音の最後のひと口に合わせる（回復ポーションと同じ 0.55）。速さはすぐ上がる。")]
    [SerializeField, Range(0f, 0.95f)] float drinkFxDelaySeconds = 0.55f;
    [Tooltip("効いた瞬間に鳴らす音。空なら鳴らさない。")]
    [SerializeField] AudioClip drinkSfx;
    [SerializeField, Range(0f, 2f)] float drinkSfxVolume = 0.7f;

    [Header("バフ HUD")]
    [Tooltip("効果中、画面のバフ欄に出すアイコン。空なら HUD には出さない。")]
    [SerializeField] Sprite hudIcon;
    [Tooltip("バフ欄のアイコンに掛ける色。")]
    [SerializeField] Color hudTint = new(0.62f, 0.92f, 1f, 1f);

    public override bool CanExecute(in ItemUseContext context, out string failReason)
    {
        if (ResolveController(context.User) == null)
        {
            failReason = GameStrings.Get("error.cannot_use_item");
            return false;
        }

        // **既にかかっていても飲める。** 上書きではなく「強いほう・遅いほうの期限」を採るので、
        // 飲み足して損をすることは無い。ここで断ると「効果中は使えない」という
        // 説明の要る仕様が増える（設計 §4-16 案内表示を増やさない）。
        failReason = null;
        return true;
    }

    public override bool Execute(in ItemUseContext context, out string failReason)
    {
        PlayerMoveSpeedBuffController controller = ResolveController(context.User);
        if (controller == null)
        {
            failReason = GameStrings.Get("error.cannot_use_item");
            return false;
        }

        controller.Apply(speedMultiplier, durationSeconds);

        // 飲み足しで期限が伸びたぶんも含めて、残り時間は必ずコントローラから読む。
        // durationSeconds をそのまま渡すと、1 本目の残りが長いときに
        // 光と HUD だけ先に消える（速いのに切れて見える）。
        float remaining = Mathf.Max(durationSeconds, controller.RemainingSeconds);

        if (drinkFxDelaySeconds > 0.001f && controller.isActiveAndEnabled)
            controller.StartCoroutine(CoDrinkFx(context.User, remaining));
        else
            PlayDrinkFx(context.User, remaining);
        PlayerBuffStatusRegistry.Set(
            PlayerBuffAuraController.MoveSpeedKey,
            hudIcon,
            hudTint,
            remaining);

        failReason = null;
        return true;
    }

    System.Collections.IEnumerator CoDrinkFx(Transform user, float remaining)
    {
        yield return new WaitForSeconds(drinkFxDelaySeconds);
        if (user == null)
            yield break;
        PlayDrinkFx(user, Mathf.Max(0.5f, remaining - drinkFxDelaySeconds));
    }

    void PlayDrinkFx(Transform user, float remaining)
    {
        if (drinkVfxPrefab != null || drinkBodyGlow.enabled)
            HealPresentation.Play(user, drinkVfxPrefab, HealPresentation.VfxAnchor.Feet, Vector3.zero, drinkVfxLifetime, drinkBodyGlow);
        if (drinkSfx != null && drinkSfxVolume > 0.0001f)
            GameSfx.Play2D(drinkSfx, drinkSfxVolume, 1f + Random.Range(-0.03f, 0.03f));
        ShowAura(user, remaining);
    }

    public override string DescribeForTooltip() =>
        GameStrings.Format(
            "item.effect.move_speed",
            Mathf.RoundToInt((speedMultiplier - 1f) * 100f),
            FormatSeconds(durationSeconds));

    /// <summary>12 を「12」、12.5 を「12.5」に。秒に無意味な小数点以下を出さない。</summary>
    static string FormatSeconds(float seconds) =>
        Mathf.Abs(seconds - Mathf.Round(seconds)) < 0.05f
            ? Mathf.RoundToInt(seconds).ToString()
            : seconds.ToString("0.#");

    static PlayerMoveSpeedBuffController ResolveController(Transform user)
    {
        if (user == null)
            return PlayerMoveSpeedBuffController.ResolveForPlayer();

        var c = user.GetComponentOrNull<PlayerMoveSpeedBuffController>()
                ?? user.GetComponentInChildren<PlayerMoveSpeedBuffController>(true);

        // プレハブに付け忘れていても動くようにする。付いていない＝無音で不発、は避けたい。
        if (c == null && user.GetComponent<SimplePlayerController>() != null)
            c = user.gameObject.AddComponent<PlayerMoveSpeedBuffController>();

        return c != null ? c : PlayerMoveSpeedBuffController.ResolveForPlayer();
    }

    void ShowAura(Transform user, float remainingSeconds)
    {
        if (buffVfxPrefab == null)
            return;

        PlayerBuffAuraController aura = PlayerBuffAuraController.ResolveFor(user);
        if (aura == null)
            return;

        aura.Show(
            PlayerBuffAuraController.MoveSpeedKey,
            buffVfxPrefab,
            buffVfxLocalOffset,
            remainingSeconds);
    }
}
