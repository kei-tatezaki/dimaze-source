using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 聖域の寝床（2026-11-09。本人「寝ると回復で状態異常も治る。ベッドを強化すると回復量もあがり、中間くらいで呪いとかが回復する」）。
/// E → 「寝る」。暗転して、体力を戻し、状態異常（燃焼・毒）を治す。拠点に戻るたびに 1 回まで。
///
/// 回復量 = baseHealRatio ＋ 聖域の効果 "rest_heal_ratio"（寝床を直すほど増える）。
/// "rest_cure_curse" が付いたら呪いも治す（呪いはまだゲームに無い。入ったら CurseCured に繋ぐ）。
/// 見た目は同じ物に付いた SanctumPlot（plot_bed）が段階ごとに差し替える。
/// 設計: design/拠点_塔の聖域_直して広げる_設計.md §9
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public sealed class SanctumBed : MonoBehaviour, IWorldInteractable
{
    public const string StatHealRatio = "rest_heal_ratio";
    public const string StatCureCurse = "rest_cure_curse";

    [Tooltip("直していない寝床（藁）での回復の割合")]
    [Range(0f, 1f)] public float baseHealRatio = 0.3f;
    [Tooltip("暗転の長さ（秒）。暗くなる・暗いまま・明ける の合計")]
    public float sleepSeconds = 2.2f;

    /// <summary>呪いを治したとき（呪いの仕組みができたらここで治す）。</summary>
    public static event System.Action<GameObject> CurseCured;

    BoxCollider volume;
    bool usedThisVisit;
    bool sleeping;

    public static float HealRatio(float baseRatio) => Mathf.Clamp01(baseRatio + SanctumEffects.Get(StatHealRatio));

    void Awake()
    {
        volume = GetComponent<BoxCollider>();
        volume.isTrigger = true;
    }

    void OnEnable() => WorldInteractableRegistry.Register(this);
    void OnDisable() => WorldInteractableRegistry.Unregister(this);

    public bool IsAvailable(Transform player) =>
        isActiveAndEnabled && player != null && !sleeping && GameSessionState.CanTradeAtGuild()
        && WorldInteractableVolume.IsInside(volume, player);

    // できる事が 1 つだけの物は、一覧を挟まずに 1 回押して実行する（2026-11-17。触り方をそろえる）。
    // そのかわり名前に「何が起きるか」を書く。
    public string GetDisplayLabel() => usedThisVisit
        ? GameStrings.Get("sanctum.bed.used")
        : string.Format(GameStrings.Get("sanctum.bed.sleep"), Mathf.RoundToInt(HealRatio(baseHealRatio) * 100f));
    public Sprite GetDisplayIcon() => null;
    public float GetDistanceSqr(Transform player) => WorldInteractableVolume.GetDistanceSqr(volume, player);
    public bool TryExecute(Transform player)
    {
        if (!IsAvailable(player)) return false;
        if (usedThisVisit)
        {
            GameLoopObjectiveController.FlashBlockReason(GameStrings.Get("sanctum.bed.blocked"));
            return false;
        }
        usedThisVisit = true;
        StartCoroutine(CoSleep(player));
        return true;
    }

    IEnumerator CoSleep(Transform player)
    {
        sleeping = true;
        var fade = SanctumScreenFade.Create();
        float t3 = sleepSeconds / 3f;
        yield return fade.To(1f, t3);

        Health hp = player.GetComponentInChildren<Health>() ?? player.GetComponentInParent<Health>();
        if (hp != null && !hp.IsDead)
            hp.Heal(hp.maxHealth * HealRatio(baseHealRatio));
        PlayerStatusAilments.ClearAll(player.gameObject);
        if (SanctumEffects.Has(StatCureCurse))
            CurseCured?.Invoke(player.gameObject);

        yield return new WaitForSecondsRealtime(t3);
        yield return fade.To(0f, t3);
        Destroy(fade.gameObject);
        sleeping = false;
    }
}

/// <summary>画面全体を黒くする簡単な幕（寝る演出用）。</summary>
public sealed class SanctumScreenFade : MonoBehaviour
{
    Image image;

    public static SanctumScreenFade Create()
    {
        var go = new GameObject("SanctumScreenFade");
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 5000;
        var img = new GameObject("Black").AddComponent<Image>();
        img.transform.SetParent(go.transform, false);
        img.color = new Color(0f, 0f, 0f, 0f);
        img.raycastTarget = false;
        var rt = img.rectTransform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
        var f = go.AddComponent<SanctumScreenFade>();
        f.image = img;
        return f;
    }

    public IEnumerator To(float alpha, float seconds)
    {
        float from = image.color.a, t = 0f;
        while (t < seconds)
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / Mathf.Max(0.01f, seconds)));
            image.color = new Color(0f, 0f, 0f, Mathf.Lerp(from, alpha, k));
            yield return null;
        }
        image.color = new Color(0f, 0f, 0f, alpha);
    }
}
