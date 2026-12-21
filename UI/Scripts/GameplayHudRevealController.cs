using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ダンジョン入場時などに、準備が整うまで HUD を隠しておき、
/// 整った瞬間に「各要素が画面の外側から内側へ寄りながら、少し縮んで定位置に収まる」フェードインで見せる。
///
/// 設計メモ:
/// - フェードはパネル直下の <see cref="CanvasGroup"/> の alpha で行う。CanvasGroup は乗算なので
///   子要素が自前で alpha を制御していても喧嘩しない（勝手に表示してしまう事故が起きない）。
/// - スライドと縮小は各要素の <see cref="RectTransform"/> を毎フレーム「基準値＋オフセット」で
///   上書きする（加算しない）ので、他スクリプトが同じ値を触っても破綻せず、終了時に基準値へ戻る。
/// - 演出中は必ず <see cref="Time.unscaledDeltaTime"/> を使う。遷移中は WorldSimulationPause で
///   timeScale が 0 になることがあるため。
/// </summary>
[DisallowMultipleComponent]
public sealed class GameplayHudRevealController : MonoBehaviour
{
    public static GameplayHudRevealController Instance { get; private set; }

    [Header("対象パネル（Main Canvas 直下の名前）")]
    [SerializeField]
    string[] hudPanelNames =
    {
        "PlayerPanel",
        "DungeonRunHudPanel",
        "DungeonKeySlot",
        "PlayerItemHotbarHud",
    };

    [Header("演出パラメータ")]
    [Tooltip("左右方向へ逃がす距離（px）。左寄せの要素は左から、右寄せの要素は右から入る。")]
    [SerializeField] float horizontalSlideDistance = 110f;

    [Tooltip("上下方向へ逃がす距離（px）。上寄せの要素は上から、下寄せの要素は下から入る。")]
    [SerializeField] float verticalSlideDistance = 70f;

    [Tooltip("開始時の拡大率。1 より大きいと「カメラが引くのに合わせて UI が縮んで収まる」見え方になる。")]
    [SerializeField] float startScale = 1.10f;

    [Tooltip("1要素あたりのフェードイン時間（秒／unscaled）。")]
    [SerializeField] float duration = 0.45f;

    [Tooltip("要素ごとの発火ずらし（秒）。0 で全部同時に出る（既定）。"
        + " 0 以外にするとバラバラに出てくるので、意図的にカスケードさせたいときだけ使う。")]
    [SerializeField] float stagger = 0f;

    [Tooltip("フェードイン開始前の待ち（秒）。明転と少しずらしたいとき用。")]
    [SerializeField] float revealDelay = 0.05f;

    [Header("準備完了の待機")]
    [Tooltip("準備完了を待つ上限（秒）。超えたら諦めて表示する（隠れっぱなし防止）。")]
    [SerializeField] float readyTimeoutSeconds = 15f;

    [Tooltip("隠したまま放置されたときに強制表示するまでの秒数（保険）。")]
    [SerializeField] float hiddenFailsafeSeconds = 45f;

    [Tooltip("要素を探す深さ。直下が全画面ストレッチのコンテナのときに1段潜る。")]
    [SerializeField] int maxSearchDepth = 2;

    sealed class RevealTarget
    {
        public RectTransform rect;
        public Vector2 basePosition;
        public Vector3 baseScale;
        public Vector2 offset;
    }

    readonly List<CanvasGroup> panelGroups = new List<CanvasGroup>();
    readonly List<RevealTarget> targets = new List<RevealTarget>();

    Coroutine revealRoutine;
    DungeonRunController cachedRunController;
    bool hidden;
    bool wasCinematicPlaying;
    /// <summary>対象の RectTransform を基準値から動かしている最中か。</summary>
    bool transformsDisplaced;
    float hiddenSince;

    /// <summary>Main Canvas 上のインスタンスを返す。無ければ付ける（プレハブを触らなくても動くように）。</summary>
    public static GameplayHudRevealController EnsureExists()
    {
        // 注意: この != は Unity のオーバーロード（破棄済みなら null 扱い）でなければならない。
        // ReferenceEquals / is not null に置き換えると、破棄済みを返して呼び出し側の ?. をすり抜け
        // MissingReferenceException になる。
        if (Instance != null)
            return Instance;

        GameObject canvasRoot = MainCanvasUtility.Find(includeInactive: true);
        if (canvasRoot == null)
            return null;

        GameplayHudRevealController controller = canvasRoot.GetComponent<GameplayHudRevealController>();
        if (controller == null)
            controller = canvasRoot.AddComponent<GameplayHudRevealController>();

        Instance = controller;
        return controller;
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }

        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    void OnDisable()
    {
        // 演出の途中で無効化されても、ずれた位置のまま固まらないように戻す。
        revealRoutine = null;
        if (transformsDisplaced)
            RestoreBaseTransforms();
        SetPanelAlpha(1f);
        SetPanelInteractable(true);
        hidden = false;
    }

    void Update()
    {
        // 起き上がり演出（DungeonWakeUpSequence）の最中は、誰がどの順で呼んだかに関係なく必ず隠す。
        // 演出は自前で明転するので、ここを呼び出し側の順序に任せると HUD が乗ってしまう。
        if (DungeonWakeUpSequence.IsPlaying)
        {
            if (!wasCinematicPlaying)
            {
                wasCinematicPlaying = true;
                // 演出中に見えている／出かかっているなら畳む。
                // revealRoutine を見ないと、フェードイン中（hidden はまだ true）を取りこぼす。
                if (!hidden || revealRoutine != null)
                    HideImmediate();
            }

            hiddenSince = Time.unscaledTime;   // 演出の尺で保険タイマーを焚かせない
            return;
        }

        if (wasCinematicPlaying)
        {
            wasCinematicPlaying = false;

            // 演出が明けた。フロー側が既に予約していれば何もしない。
            if (hidden && revealRoutine != null)
                return;

            if (hidden)
            {
                RequestRevealWhenReady();
                return;
            }
        }

        if (!hidden || revealRoutine != null)
            return;

        if (Time.unscaledTime - hiddenSince < hiddenFailsafeSeconds)
            return;

        Debug.LogWarning(
            "[GameplayHudRevealController] HUD が非表示のまま "
            + hiddenFailsafeSeconds.ToString("0.#") + " 秒経過したため強制表示します。"
            + " RequestRevealWhenReady() の呼び出し漏れの可能性があります。",
            this);
        ShowImmediate();
    }

    /// <summary>
    /// HUD を即座に隠す（シーン遷移の暗転後に呼ぶ）。
    ///
    /// ここでは alpha を落とすだけで、位置は一切ずらさない。
    /// 他の UI には初期化時に他所の RectTransform の位置を写して覚えるものがある
    /// （BackpackCapacityRingUI, InteractionListUI など）。隠している長い間ずっと
    /// ずらしておくと、その間に初期化が走った UI がずれた座標を焼き付けてしまう。
    /// ずらすのは実際にスライドさせる 0.5 秒弱だけにする。
    /// </summary>
    public void HideImmediate()
    {
        if (revealRoutine != null)
        {
            StopCoroutine(revealRoutine);
            revealRoutine = null;
        }

        // ずらしている最中に呼ばれたら、採り直す前に必ず基準値へ戻す。
        // 戻さないと「ずらした位置」を新しい基準値として拾ってしまい、HUD が恒久的にズレる。
        if (transformsDisplaced)
            RestoreBaseTransforms();

        CollectTargets();
        if (panelGroups.Count == 0 && targets.Count == 0)
            return;

        SetPanelAlpha(0f);
        SetPanelInteractable(false);

        hidden = true;
        hiddenSince = Time.unscaledTime;
    }

    /// <summary>演出を挟まず即座に元の見た目へ戻す（エラー経路・保険用）。</summary>
    public void ShowImmediate()
    {
        if (revealRoutine != null)
        {
            StopCoroutine(revealRoutine);
            revealRoutine = null;
        }

        if (transformsDisplaced)
            RestoreBaseTransforms();

        SetPanelAlpha(1f);
        SetPanelInteractable(true);
        hidden = false;
    }

    /// <summary>準備完了を待ってフェードインする（呼び出し側は待たない）。</summary>
    public void RequestRevealWhenReady()
    {
        if (!isActiveAndEnabled)
        {
            ShowImmediate();
            return;
        }

        if (revealRoutine != null)
            return;

        revealRoutine = StartCoroutine(CoRevealWhenReady());
    }

    /// <summary>準備完了を待ってフェードインする（コルーチンから yield で待てる版）。</summary>
    public IEnumerator CoRevealWhenReady()
    {
        if (!hidden)
        {
            ShowImmediate();
            yield break;
        }

        cachedRunController = null;
        float waited = 0f;
        while (!IsGameplayReady() && waited < readyTimeoutSeconds)
        {
            // 起き上がり演出は尺が長い。演出中はタイムアウトを進めない。
            // ここで諦めて表示すると、演出の上に HUD が出てしまう。
            if (!DungeonWakeUpSequence.IsPlaying)
                waited += Time.unscaledDeltaTime;

            yield return null;
        }

        if (revealDelay > 0f)
        {
            float delayed = 0f;
            while (delayed < revealDelay)
            {
                delayed += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        // 隠している間にパネルの構成が変わっている可能性があるので、基準値は保ったまま参照だけ拾い直す。
        PruneDestroyedTargets();

        // 隠したのが起動直後だと Canvas のレイアウトがまだ確定しておらず、
        // 基準位置も入ってくる方向も仮の値になっている。ここでは確実に測れるので採り直す。
        RefreshBaselines();

        // ここで初めて位置をずらす。以降このコルーチンが終わるまでの短い間だけ、
        // 対象の RectTransform は基準値から外れる。
        ApplyProgress(0f, ignoreStagger: true);

        float total = duration + Mathf.Max(0f, stagger) * Mathf.Max(0, targets.Count - 1);
        float elapsed = 0f;
        while (elapsed < total)
        {
            elapsed += Time.unscaledDeltaTime;
            ApplyProgress(elapsed, ignoreStagger: false);
            yield return null;
        }

        RestoreBaseTransforms();
        SetPanelAlpha(1f);
        // 透明でも CanvasGroup はレイキャストを止めるので、演出が終わってから戻す。
        SetPanelInteractable(true);
        hidden = false;
        revealRoutine = null;
    }

    /// <summary>ダンジョン生成・プレイヤー配置・ロード画面・起床演出がすべて片付いたか。</summary>
    bool IsGameplayReady()
    {
        if (SceneLoadOverlay.Instance != null && SceneLoadOverlay.Instance.IsVisible)
            return false;

        if (DungeonWakeUpSequence.IsPlaying)
            return false;

        // 注意: SceneFlowCoordinator.IsTransitionActive は見ない。
        // CoTransition の末尾（明転直後）から呼ぶため、その時点ではまだ _busy が true のまま。

        // FindActive() は全オブジェクト走査なので、見つかったら握っておく（毎フレーム走査しない）。
        if (cachedRunController == null)
            cachedRunController = DungeonRunController.FindActive();

        if (cachedRunController != null && !cachedRunController.IsDungeonReady)
            return false;

        return true;
    }

    /// <param name="elapsed">演出開始からの経過秒。0 で完全に隠れた状態。</param>
    void ApplyProgress(float elapsed, bool ignoreStagger)
    {
        float fadeT = duration > 0f ? Mathf.Clamp01(elapsed / duration) : 1f;
        SetPanelAlpha(Ease(fadeT));

        float step = ignoreStagger ? 0f : Mathf.Max(0f, stagger);
        for (int i = 0; i < targets.Count; i++)
        {
            RevealTarget target = targets[i];
            if (target.rect == null)
                continue;

            float local = duration > 0f
                ? Mathf.Clamp01((elapsed - step * i) / duration)
                : 1f;
            float eased = Ease(local);

            target.rect.anchoredPosition = target.basePosition + target.offset * (1f - eased);
            target.rect.localScale = target.baseScale * Mathf.LerpUnclamped(startScale, 1f, eased);
        }

        transformsDisplaced = true;
    }

    void RestoreBaseTransforms()
    {
        for (int i = 0; i < targets.Count; i++)
        {
            RevealTarget target = targets[i];
            if (target.rect == null)
                continue;

            target.rect.anchoredPosition = target.basePosition;
            target.rect.localScale = target.baseScale;
        }

        transformsDisplaced = false;
    }

    void SetPanelAlpha(float alpha)
    {
        for (int i = 0; i < panelGroups.Count; i++)
        {
            if (panelGroups[i] != null)
                panelGroups[i].alpha = alpha;
        }
    }

    void SetPanelInteractable(bool value)
    {
        for (int i = 0; i < panelGroups.Count; i++)
        {
            CanvasGroup group = panelGroups[i];
            if (group == null)
                continue;

            group.blocksRaycasts = value;
            group.interactable = value;
        }
    }

    /// <summary>
    /// スライドを始める直前に、基準値と入ってくる方向を採り直す。
    ///
    /// 隠してから出すまでの間に Canvas のレイアウトが確定したり、他のスクリプトが
    /// 正当に位置を変えていたりする。この時点ではまだ何もずらしていないので、
    /// いま置かれている場所がそのまま「戻すべき位置」になる。
    /// </summary>
    void RefreshBaselines()
    {
        // 通常ここに来る時点でずれていないが、万一ずれていたら位置も拡縮もまとめて戻す。
        // 位置だけ戻すと、膨らんだ localScale を新しい基準値として焼き付けてしまう。
        if (transformsDisplaced)
            RestoreBaseTransforms();

        for (int i = 0; i < targets.Count; i++)
        {
            RevealTarget target = targets[i];
            if (target.rect == null)
                continue;

            target.basePosition = target.rect.anchoredPosition;
            target.baseScale = target.rect.localScale;
            target.offset = ResolveOutwardOffset(target.rect);
        }
    }

    void PruneDestroyedTargets()
    {
        for (int i = targets.Count - 1; i >= 0; i--)
        {
            if (targets[i].rect == null)
                targets.RemoveAt(i);
        }
    }

    void CollectTargets()
    {
        panelGroups.Clear();
        targets.Clear();

        for (int i = 0; i < hudPanelNames.Length; i++)
        {
            string panelName = hudPanelNames[i];
            if (string.IsNullOrEmpty(panelName))
                continue;

            Transform panel = transform.Find(panelName);
            if (panel == null)
                panel = MainCanvasUtility.FindChild(transform, panelName);
            if (panel == null)
                continue;

            CanvasGroup group = panel.GetComponent<CanvasGroup>();
            if (group == null)
                group = panel.gameObject.AddComponent<CanvasGroup>();
            panelGroups.Add(group);

            // パネル自身が画面の端に寄っている（＝ひとかたまりの HUD 部品）なら、
            // それ自体を1つの対象として動かす。DungeonKeySlot のような小さな枠が
            // 中身だけバラバラに動くのを防ぐ。
            RectTransform panelRect = panel as RectTransform;
            if (panelRect != null && ResolveOutwardOffset(panelRect) != Vector2.zero)
            {
                AddTarget(panelRect);
                continue;
            }

            // 全画面ストレッチのコンテナ（PlayerPanel など）は自分では動かせないので中身を見る。
            CollectFrom(panel, 1);
        }
    }

    void AddTarget(RectTransform rect)
    {
        targets.Add(new RevealTarget
        {
            rect = rect,
            basePosition = rect.anchoredPosition,
            baseScale = rect.localScale,
            offset = ResolveOutwardOffset(rect),
        });
    }

    void CollectFrom(Transform parent, int depth)
    {
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            RectTransform rect = child as RectTransform;
            if (rect == null)
                continue;

            Vector2 offset = ResolveOutwardOffset(rect);

            // 全画面ストレッチのコンテナは自分では動かせないので、1段潜って中身を動かす。
            if (offset == Vector2.zero && depth < maxSearchDepth && child.childCount > 0)
            {
                CollectFrom(child, depth + 1);
                continue;
            }

            AddTarget(rect);
        }
    }

    /// <summary>
    /// 「画面のどちら側に置かれているか」を求め、外へ逃がすオフセットを返す。
    /// アンカーだけでは判定できない（左上アンカーのまま右端に置いてあるパネルなど）ので、
    /// レイアウトが確定していれば実際の位置で測り、まだなら アンカー にフォールバックする。
    /// </summary>
    Vector2 ResolveOutwardOffset(RectTransform rect)
    {
        Vector2 center = ResolveNormalizedCenter(rect);
        const float deadZone = 0.12f;

        float x = 0f;
        if (center.x < 0.5f - deadZone) x = -1f;
        else if (center.x > 0.5f + deadZone) x = 1f;

        float y = 0f;
        if (center.y < 0.5f - deadZone) y = -1f;
        else if (center.y > 0.5f + deadZone) y = 1f;

        return new Vector2(x * horizontalSlideDistance, y * verticalSlideDistance);
    }

    /// <summary>親矩形に対する、この要素の中心位置（0〜1）。測れないときはアンカー中心を返す。</summary>
    static Vector2 ResolveNormalizedCenter(RectTransform rect)
    {
        Vector2 anchorCenter = (rect.anchorMin + rect.anchorMax) * 0.5f;

        RectTransform parent = rect.parent as RectTransform;
        if (parent == null)
            return anchorCenter;

        Rect parentRect = parent.rect;
        // レイアウト確定前（Canvas がまだサイズを持っていない）はアンカーで判断するしかない。
        if (parentRect.width < 1f || parentRect.height < 1f)
            return anchorCenter;

        Vector3 worldCenter = rect.TransformPoint(rect.rect.center);
        Vector3 localCenter = parent.InverseTransformPoint(worldCenter);

        return new Vector2(
            Mathf.InverseLerp(parentRect.xMin, parentRect.xMax, localCenter.x),
            Mathf.InverseLerp(parentRect.yMin, parentRect.yMax, localCenter.y));
    }

    /// <summary>smoothstep。プロジェクト内の他フェード（SceneTransitionScreenFade）と同じカーブ。</summary>
    static float Ease(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }
}
