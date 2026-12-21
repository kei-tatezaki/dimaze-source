using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 死んだら石板（ディムグリフ）の効果は消える。消えたことを、やり直して操作が戻った直後に知らせる。
/// （2026-10-12 自分「石板の効果は死んだら消えるようにしてほしい。ちゃんと石板の効果が消えてしまったって出してね」）
///
/// <para>
/// 死亡の瞬間に <see cref="CaptureOnDeath"/> が、掛かっていた効果（<see cref="LayerRunState"/>）と
/// 未開封の石板（<see cref="DimglyphRun"/>）の枚数を控えてから両方を消す。
/// 表示は死亡画面の上ではなく、再開して操作が戻ってから出す（死亡画面の上では読まれないため）。
/// HARD（ランごと消えてタイトルへ）のときは出さずに捨てる。
/// </para>
///
/// シーンへの配置は不要。Play 開始時に自分で常駐オブジェクトを作る。
/// 帯の見た目はプレハブ（<see cref="DimglyphLossNoticeView"/>、UI/Resources/RuntimeUi/DimglyphLossNoticeView.prefab）。
/// </summary>
[DefaultExecutionOrder(-40)]
public sealed class DimglyphLossNotice : MonoBehaviour
{
    const float DelayAfterControlReturns = 0.6f;
    const float FadeInSeconds = 0.35f;
    const float HoldSeconds = 3.2f;
    const float FadeOutSeconds = 0.8f;

    static readonly Color TitleColor = new Color(0.93f, 0.42f, 0.36f);
    static readonly Color BodyColor = new Color(0.86f, 0.84f, 0.80f);

    static readonly List<string> s_lostEffectNames = new List<string>();
    static readonly List<DimglyphType> s_lostEffectTypes = new List<DimglyphType>();
    static int s_lostHeldCount;
    static bool s_pending;

    /// <summary>まだ知らせていない「消えた石板」があるか。</summary>
    public static bool HasPending => s_pending;

    /// <summary>
    /// 死んだ瞬間に呼ぶ。掛かっている効果と未開封の石板を控えてから消す。
    /// 何も無ければ何もしない（知らせも出さない）。
    /// </summary>
    public static void CaptureOnDeath()
    {
        s_lostEffectNames.Clear();
        s_lostEffectTypes.Clear();
        s_lostHeldCount = DimglyphRun.Count;

        IReadOnlyList<DimglyphEffectId> active = LayerRunState.Active;
        for (int i = 0; i < active.Count; i++)
        {
            DimglyphEffect e = DimglyphEffects.Get(active[i]);
            s_lostEffectNames.Add(e != null ? e.DisplayName : active[i].ToString());
            s_lostEffectTypes.Add(e != null ? e.Type : DimglyphType.Danger);
        }

        bool lostAny = s_lostEffectNames.Count > 0 || s_lostHeldCount > 0;

        if (LayerRunState.HasAny)
        {
            Debug.Log("[Dimglyph] 死亡したので層の修飾を消した: " + LayerRunState.DebugSummary());
            LayerRunState.Clear();
        }

        DimglyphRun.Clear();

        s_pending = lostAny;
    }

    /// <summary>知らせを捨てる（HARD でランが消えたときなど）。</summary>
    public static void Discard()
    {
        s_pending = false;
        s_lostEffectNames.Clear();
        s_lostEffectTypes.Clear();
        s_lostHeldCount = 0;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnPlay() => Discard();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        var go = new GameObject("__DimglyphLossNotice");
        go.hideFlags = HideFlags.HideInHierarchy;
        go.AddComponent<DimglyphLossNotice>();
        DontDestroyOnLoad(go);
    }

    float readySince = -1f;
    GameObject canvasGo;
    Coroutine showing;

    void Update()
    {
        if (!s_pending || showing != null)
        {
            readySince = -1f;
            return;
        }

        // タイトルへ戻った＝HARD でランが消えた。知らせる相手がいないので捨てる。
        if (SceneManager.GetActiveScene().name == TitleSceneIntent.TitleScene)
        {
            Discard();
            return;
        }

        if (!IsReadyToShow())
        {
            readySince = -1f;
            return;
        }

        if (readySince < 0f)
            readySince = Time.unscaledTime;

        if (Time.unscaledTime - readySince < DelayAfterControlReturns)
            return;

        showing = StartCoroutine(CoShow());
    }

    /// <summary>やり直して操作が戻った状態か（暗転・演出・死亡中でない）。</summary>
    static bool IsReadyToShow()
    {
        if (!PlayerInputModeState.IsGameplay)
            return false;
        if (PlayerDeathDungeonReturn.IsRestartingAfterDeath)
            return false;
        if (DungeonWakeUpSequence.IsPlaying)
            return false;

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
            return false;

        Health h = player.GetComponentOrNull<Health>() ?? player.GetComponentInChildren<Health>(true);
        return h == null || !h.IsDead;
    }

    IEnumerator CoShow()
    {
        string title = GameStrings.Get("dimglyph.loss.title");
        var body = new System.Text.StringBuilder();
        if (s_lostEffectNames.Count > 0)
            body.Append(string.Join(GameStrings.Get("dimglyph.loss.sep"), s_lostEffectNames));
        if (s_lostHeldCount > 0)
        {
            if (body.Length > 0)
                body.Append('\n');
            body.Append(string.Format(GameStrings.Get("dimglyph.loss.held"), s_lostHeldCount));
        }

        Discard();

        CanvasGroup group = Build(title, body.ToString());
        DimglyphAudioBank bank = DimglyphAudioBank.Load();
        if (bank != null)
            DimglyphAudioBank.Play(bank.lossBreak != null ? bank.lossBreak : bank.revealClose, bank.revealVolume);

        RectTransform panel = (RectTransform)group.transform.GetChild(0);
        Vector2 basePos = panel.anchoredPosition;

        float t = 0f;
        while (t < FadeInSeconds)
        {
            t += Time.unscaledDeltaTime;
            float n = Mathf.Clamp01(t / FadeInSeconds);
            group.alpha = n;
            // 少し震えてから落ち着く（石板が割れる手応え）
            float shake = (1f - n) * 6f * Mathf.Sin(t * 90f);
            panel.anchoredPosition = basePos + new Vector2(shake, (1f - n) * 14f);
            yield return null;
        }
        group.alpha = 1f;
        panel.anchoredPosition = basePos;

        t = 0f;
        while (t < HoldSeconds)
        {
            t += Time.unscaledDeltaTime;
            yield return null;
        }

        t = 0f;
        while (t < FadeOutSeconds)
        {
            t += Time.unscaledDeltaTime;
            group.alpha = 1f - Mathf.Clamp01(t / FadeOutSeconds);
            yield return null;
        }

        if (canvasGo != null)
            Destroy(canvasGo);
        canvasGo = null;
        showing = null;
    }

    /// <summary>帯を出す。見た目はプレハブ UI/Resources/RuntimeUi/DimglyphLossNoticeView.prefab。</summary>
    CanvasGroup Build(string title, string body)
    {
        if (canvasGo != null)
            Destroy(canvasGo);

        DimglyphLossNoticeView view = BakedUiPrefab.Spawn<DimglyphLossNoticeView>(null);
        if (view == null)
        {
            var go = new GameObject(nameof(DimglyphLossNoticeView));
            view = go.AddComponent<DimglyphLossNoticeView>();
            view.BakeLayout();
        }

        canvasGo = view.gameObject;
        canvasGo.name = "DimglyphLossNoticeCanvas";
        DontDestroyOnLoad(canvasGo);

        view.group.alpha = 0f;
        view.title.text = title;
        view.title.color = TitleColor;
        view.body.color = BodyColor;
        view.FitToBody(body);

        // 割れた石板の印。消えた効果の数だけ（最低 1 組、最大 3 組）。
        int marks = Mathf.Min(DimglyphLossNoticeView.MaxMarks, Mathf.Max(1, s_lostEffectTypes.Count));
        for (int i = 0; i < DimglyphLossNoticeView.MaxMarks; i++)
        {
            Color color = i < s_lostEffectTypes.Count ? ColorFor(s_lostEffectTypes[i]) : new Color(0.6f, 0.6f, 0.6f);
            view.SetMark(i, i < marks, color);
        }

        return view.group;
    }

    static Color ColorFor(DimglyphType type)
    {
        switch (type)
        {
            case DimglyphType.Reward: return new Color(0.95f, 0.76f, 0.30f);
            case DimglyphType.Bind: return new Color(0.66f, 0.42f, 0.90f);
            default: return new Color(0.90f, 0.28f, 0.24f);
        }
    }
}
