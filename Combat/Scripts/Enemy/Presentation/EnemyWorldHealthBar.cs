using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 敵頭上の手作り HP バーを <see cref="Health"/> に紐付ける。
/// ランタイムでの HP バー／Canvas の生成は行わない（Inspector 参照または敵の子に置いた UI のみ）。
/// </summary>
[DefaultExecutionOrder(10)]
[RequireComponent(typeof(Health))]
public class EnemyWorldHealthBar : MonoBehaviour
{
    [Header("HP バー（Inspector で割り当て）")]
    [Tooltip("空なら Health.hpSlider を使う。どちらも空なら子の EnemyHPBar / HPSlider を検索する。")]
    [SerializeField] Slider hpSlider;
    [Tooltip("ビルボード・死亡時非表示の対象。空なら Slider の親 Canvas / ルートを使う。")]
    [SerializeField] Transform worldHpBarRoot;
    [Tooltip("空なら worldHpBarRoot から Canvas を取得。")]
    [SerializeField] Canvas worldHpCanvas;

    [Header("未割当時の検索名（生成はしない）")]
    [SerializeField] string hpBarRootObjectName = "EnemyHPBar";
    [SerializeField] string hpSliderObjectName = "HPSlider";

    [Header("挙動")]
    [Tooltip("頭上の HP バーを表示する。OFF にすると HPSlider を隠し、Health への紐付けも行わない"
        + "（BossScreenHealthBar など画面固定バーに任せたい場合）。DownSlider とビルボードは維持される。")]
    [SerializeField] bool showWorldHpBar = true;
    [SerializeField] bool billboardToMainCamera = true;
    [SerializeField] bool hideBarOnDeath = true;
    [SerializeField] Camera overrideCamera;
    [SerializeField] bool assignWorldCameraToCanvas = true;
    [Tooltip("ON: 被弾時の残像帯・フラッシュ・揺れ、表示の出し入れ、撃破時の流しきりを足す（EnemyHpBarFeedback を自動で付ける）。"
        + "値を変えたい敵は、敵ルートに EnemyHpBarFeedback を置いて Inspector で調整する。")]
    [SerializeField] bool enableBarFeedback = true;
    [Tooltip("ON: 白背景＋原色の素のバーを、実行時にインクのトラック＋真鍮の縁＋グラデの帯へ組み直す（EnemyHpBarSkin）。")]
    [SerializeField] bool applyBarSkin = true;
    [Tooltip("ON: 頭上バーを全画面の高さ霧より後に描く（UI レイヤーへ移し、霧なしの重ね描きカメラで描く）。"
        + "OFF: 従来どおり Default レイヤーで霧の下に描く。")]
    [SerializeField] bool renderAboveFog = true;

    Health health;
    Transform canvasTransform;
    GameObject barRoot;
    EnemyHpBarFeedback feedback;

    void Awake()
    {
        health = GetComponent<Health>();
        Camera cam = overrideCamera != null ? overrideCamera : Camera.main;

        if (!TryBindExistingHpBar(cam))
        {
            Debug.LogWarning(
                $"[EnemyWorldHealthBar] {name}: HP バーが未設定です。敵の子に EnemyHPBar を置くか、" +
                "Health.hpSlider / このコンポーネントの Hp Slider に Slider を割り当ててください。",
                this);
        }

    }

    bool TryBindExistingHpBar(Camera cam)
    {
        // 非表示モードでは health.hpSlider を候補にしない。
        // このとき hpSlider には BossScreenHealthBar が張った「画面固定バー」が入っており、
        // それを掴むと「この敵の子ではない」で早期 return してしまい、頭上バーを隠せなくなる。
        Slider slider = hpSlider != null
            ? hpSlider
            : (showWorldHpBar ? health.hpSlider : null);

        if (slider == null)
            slider = FindOwnedSlider();

        if (slider == null)
            return false;

        if (!IsTransformUnder(transform, slider.transform))
        {
            Debug.LogWarning(
                $"[EnemyWorldHealthBar] {name}: Slider「{slider.name}」はこの敵の子ではありません。",
                this);
            return false;
        }

        if (slider.name == "DownSlider")
        {
            Debug.LogWarning(
                $"[EnemyWorldHealthBar] {name}: DownSlider を HP に使おうとしました。無視します。",
                this);
            return false;
        }

        // Canvas / DownSlider の解決は非表示でも必要なので先に済ませる
        // （Slider を非アクティブにすると親 Canvas を辿れなくなるため順序が重要）。
        ResolveBarRootAndCanvas(slider, cam);
        if (renderAboveFog && barRoot != null)
        {
            WorldUiAboveFogCamera.MoveToLayer(barRoot);
            WorldUiAboveFogCamera.Ensure(cam);
        }
        BindDownGaugeBar();

        if (showWorldHpBar)
        {
            if (applyBarSkin)
                EnemyHpBarSkin.ApplyHp(slider);
            health.BindHpSlider(slider);

            if (enableBarFeedback)
            {
                feedback = GetComponent<EnemyHpBarFeedback>();
                if (feedback == null)
                    feedback = gameObject.AddComponent<EnemyHpBarFeedback>();
                feedback.Bind(health, slider, barRoot);
            }
        }
        else
        {
            // Health には紐付けない。BossScreenHealthBar が Awake(-20) で張った
            // 画面固定バーの紐付けを、こちら(10)が上書きしてしまうのを防ぐ。
            if (slider.gameObject.activeSelf)
                slider.gameObject.SetActive(false);
        }

        return true;
    }

    void BindDownGaugeBar()
    {
        if (barRoot == null)
            return;

        EnemyDownGaugeWorldBar downBar = this.GetComponentOrNull<EnemyDownGaugeWorldBar>()
            ?? GetComponentInChildren<EnemyDownGaugeWorldBar>(true);
        if (downBar == null)
            return;

        Transform downSlider = FindChildRecursive(barRoot.transform, "DownSlider");
        if (downSlider == null)
            return;

        Slider downSliderComponent = downSlider.GetComponent<Slider>();
        if (downSliderComponent == null)
            return;

        downBar.BindSlider(downSliderComponent, downSlider.gameObject);
        if (applyBarSkin)
            EnemyHpBarSkin.ApplyDown(downSliderComponent, downBar);
        // Canvas 配下の二重 DownSlider を1本に畳み、孤児の満タン表示を消す
        downBar.SyncAllDownSlidersUnder(barRoot.transform);
    }

    Slider FindOwnedSlider()
    {
        // Banja 等でルート名が EnemyStateBar に変わっている場合がある
        string[] rootNames =
        {
            hpBarRootObjectName,
            "EnemyHPBar",
            "EnemyStateBar",
        };

        for (int r = 0; r < rootNames.Length; r++)
        {
            string rootName = rootNames[r];
            if (string.IsNullOrEmpty(rootName))
                continue;

            Transform root = FindChildRecursive(transform, rootName);
            if (root == null)
                continue;

            Slider named = FindHpSliderUnder(root);
            if (named != null)
                return named;
        }

        if (!string.IsNullOrEmpty(hpSliderObjectName))
        {
            Transform t = FindChildRecursive(transform, hpSliderObjectName);
            Slider named = AsHpSlider(t);
            if (named != null)
                return named;
        }

        Slider[] sliders = GetComponentsInChildren<Slider>(true);
        Slider fallback = null;
        int hpCandidateCount = 0;
        for (int i = 0; i < sliders.Length; i++)
        {
            Slider s = AsHpSlider(sliders[i] != null ? sliders[i].transform : null);
            if (s == null)
                continue;
            hpCandidateCount++;
            if (fallback == null)
                fallback = s;
        }

        if (hpCandidateCount > 1)
        {
            Debug.LogWarning(
                $"[EnemyWorldHealthBar] {name}: HP 用 Slider 候補が {hpCandidateCount} 個あります。" +
                "Hp Slider に使うものを Inspector で指定してください。",
                this);
        }

        return fallback;
    }

    Slider FindHpSliderUnder(Transform root)
    {
        if (root == null)
            return null;

        if (!string.IsNullOrEmpty(hpSliderObjectName))
        {
            Transform named = FindChildRecursive(root, hpSliderObjectName);
            Slider fromName = AsHpSlider(named);
            if (fromName != null)
                return fromName;
        }

        Slider[] sliders = root.GetComponentsInChildren<Slider>(true);
        for (int i = 0; i < sliders.Length; i++)
        {
            Slider s = AsHpSlider(sliders[i] != null ? sliders[i].transform : null);
            if (s != null)
                return s;
        }

        return null;
    }

    static Slider AsHpSlider(Transform t)
    {
        if (t == null)
            return null;
        // DownSlider を HP に誤バインドすると、満タン HP がダウンゲージ見た目になる
        if (t.name == "DownSlider")
            return null;
        return t.GetComponent<Slider>();
    }

    void ResolveBarRootAndCanvas(Slider slider, Camera cam)
    {
        if (worldHpBarRoot != null)
            barRoot = worldHpBarRoot.gameObject;
        else if (worldHpCanvas != null)
            barRoot = worldHpCanvas.gameObject;
        else
        {
            Canvas canvas = slider.GetComponentInParent<Canvas>(true);
            if (canvas != null)
            {
                worldHpCanvas = canvas;
                barRoot = canvas.gameObject;
            }
            else
                barRoot = slider.gameObject;
        }

        if (worldHpCanvas == null && barRoot != null)
            worldHpCanvas = barRoot.GetComponentOrNull<Canvas>() ?? barRoot.GetComponentInChildren<Canvas>(true);

        if (worldHpCanvas != null)
        {
            canvasTransform = worldHpCanvas.transform;
            if (assignWorldCameraToCanvas && cam != null)
                worldHpCanvas.worldCamera = cam;
        }
        else
            canvasTransform = slider.transform;
    }

    void Start()
    {
        if (hideBarOnDeath && health != null)
            health.OnDeath.AddListener(OnEnemyDeathHideBar);
    }

    void OnDestroy()
    {
        if (health != null)
            health.OnDeath.RemoveListener(OnEnemyDeathHideBar);
    }

    void LateUpdate()
    {
        Camera cam = overrideCamera != null ? overrideCamera : Camera.main;

        if (assignWorldCameraToCanvas && worldHpCanvas != null && cam != null)
            worldHpCanvas.worldCamera = cam;

        if (renderAboveFog)
            WorldUiAboveFogCamera.Ensure(cam);

        if (!billboardToMainCamera || canvasTransform == null || cam == null)
            return;

        Vector3 toCam = cam.transform.position - canvasTransform.position;
        if (toCam.sqrMagnitude < 1e-6f)
            return;
        // UI の表は -Z 側。+Z をカメラへ向けると裏から見ることになり、バーが左右反転する
        // （HP が右詰めで、左から減っていた）。カメラと同じ向きに揃える。
        canvasTransform.rotation = Quaternion.LookRotation(-toCam, Vector3.up);

        // 近いと画面の横幅の半分を覆う大きさになり、目標の知らせ・敵の体を隠していた（2026-11-16）。
        // 他のゲームと同じく、カメラからの距離で大きさを変えて画面の上ではほぼ同じ大きさに見せる（近い時は小さく、遠い時は少しだけ大きく）
        if (ScaleWithDistance)
        {
            if (!_baseScaleCached) { _baseScale = canvasTransform.localScale; _baseScaleCached = true; }
            float k = Mathf.Clamp(toCam.magnitude / ReferenceDistance, 0.4f, 1.3f);
            canvasTransform.localScale = _baseScale * k;
        }
    }

    /// <summary>ON: 頭上の体力バーをカメラからの距離で大きさを変える（2026-11-16）。OFF で前の大きさのまま。</summary>
    public static bool ScaleWithDistance = true;
    /// <summary>この距離（m）で前と同じ大きさ。</summary>
    public static float ReferenceDistance = 7f;
    Vector3 _baseScale;
    bool _baseScaleCached;

    void OnEnemyDeathHideBar()
    {
        if (barRoot == null)
            return;

        // 即座に消すと、倒した一撃でどれだけ削ったかが見えない。残像帯を流しきってから消す。
        if (feedback != null && feedback.isActiveAndEnabled && feedback.IsBound)
        {
            feedback.PlayDeathSequence(HideBarRootNow);
            return;
        }

        HideBarRootNow();
    }

    void HideBarRootNow()
    {
        if (barRoot != null)
            barRoot.SetActive(false);
    }

    static Transform FindChildRecursive(Transform root, string objectName)
    {
        if (root == null || string.IsNullOrEmpty(objectName))
            return null;
        if (root.name == objectName)
            return root;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindChildRecursive(root.GetChild(i), objectName);
            if (found != null)
                return found;
        }

        return null;
    }

    static bool IsTransformUnder(Transform root, Transform t)
    {
        for (Transform p = t; p != null; p = p.parent)
        {
            if (p == root)
                return true;
        }

        return false;
    }
}
