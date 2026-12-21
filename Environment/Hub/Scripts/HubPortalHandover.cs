using System.Collections;
using UnityEngine;

/// <summary>
/// 到着ポータル → 出撃ポータルの受け渡し。設計 Docs/Hub_ShopScene_Design.md §5-4。
///
/// <para>
/// <b>1.5 秒で「閉じる → 導管が光を渡す → 正面で開く」。</b>
/// 設計の要求は<b>振り返らせないこと</b>。プレイヤーは南を向いて到着するので、
/// 背後で閉じる音を鳴らし、天井の導管を伝って光が正面へ move する。
/// 目線が自然に前を向いたところで、正面のリングが開く。
/// </para>
///
/// <para>
/// 受け渡しが終わったあとは<b>拠点に紫が 1 箇所しかない</b>状態になる。
/// これが道案内そのもの（§4-2 rev.4）なので、演出を飛ばした場合でも
/// 「南は閉／北は開」の最終状態だけは必ず作る。
/// </para>
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(210)]   // ShopSceneArrivalController(200) が Pending を消費したあとに走る
public sealed class HubPortalHandover : MonoBehaviour
{
    public static HubPortalHandover Instance { get; private set; }

    [Header("ポータル")]
    [Tooltip("到着側（南・180°）。くぐって来た側なので閉じる。")]
    [SerializeField] HubPortalState arrivalPortal;

    [Tooltip("出撃側（北・0°）。受け渡しのあとに開く。")]
    [SerializeField] HubPortalState departurePortal;

    [Header("導管")]
    [Tooltip("光が渡っていく途中の導管（天井）。到着側から出撃側の順に並べる。")]
    [SerializeField] Renderer[] ceilingConduits;

    [Tooltip("ceilingConduits のうち、ここから先が『出撃側』。落ち着いた状態で光るのはここだけ。")]
    [SerializeField, Min(0)] int departureSideStartIndex = 2;

    [Header("尺（設計 §5-4）")]
    [SerializeField, Min(0f)] float closeAt = 0.00f;
    [SerializeField, Min(0f)] float transferAt = 0.35f;
    [SerializeField, Min(0.05f)] float transferSeconds = 0.60f;
    [SerializeField, Min(0f)] float openAt = 0.95f;

    [Header("音を吸う（§4-10 規則3）")]
    [Tooltip("この距離から吸われ始める。")]
    [SerializeField, Min(0.5f)] float suckStartDistance = 9f;

    [Tooltip("この距離で完全に吸われる。")]
    [SerializeField, Min(0.1f)] float suckFullDistance = 2.5f;

    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    [ColorUsage(false, true)]
    [SerializeField] Color conduitEmission = new(2.6f, 0.35f, 3.4f, 1f);

    MaterialPropertyBlock _mpb;
    Transform _player;
    bool _running;

    void Awake()
    {
        Instance = this;
        _mpb = new MaterialPropertyBlock();
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    void Start()
    {
        // 到着演出をやるのは「ゲートをくぐって来たとき」だけ。
        // セーブ再開やエディタからの直接再生では、最終状態だけを即座に作る（§9 未決 11）。
        bool cameThroughGate = ShopSceneArrivalController.ConsumeHandoverRequest();

        if (cameThroughGate)
            StartCoroutine(CoHandover());
        else
            ApplyRestState();
    }

    /// <summary>南は閉／北は開。演出を飛ばしても、この状態だけは必ず作る。</summary>
    void ApplyRestState()
    {
        if (arrivalPortal != null)
            arrivalPortal.SetOpen(false, instant: true);
        if (departurePortal != null)
            departurePortal.SetOpen(true, instant: true);
        ApplyCeilingRest();
    }

    /// <summary>
    /// 落ち着いた状態の導管。**光るのは出撃側だけ。**
    /// 設計 §4-11「機械の出力は 1 つ分しかない ＝ 光っている導管は常に 1 本」。
    /// 天井が丸ごと光ると、出力が 2 つあるように見えて理由づけが崩れる。
    /// </summary>
    void ApplyCeilingRest()
    {
        if (ceilingConduits == null)
            return;

        for (int i = 0; i < ceilingConduits.Length; i++)
            SetGlow(ceilingConduits[i], i >= departureSideStartIndex ? 1f : 0f);
    }

    IEnumerator CoHandover()
    {
        _running = true;

        // 開始時点：くぐって来た南だけが開いている。
        if (arrivalPortal != null)
            arrivalPortal.SetOpen(true, instant: true);
        if (departurePortal != null)
            departurePortal.SetOpen(false, instant: true);

        // 到着直後は「くぐって来た南側の導管だけ」が光っている。
        for (int i = 0; ceilingConduits != null && i < ceilingConduits.Length; i++)
            SetGlow(ceilingConduits[i], i < departureSideStartIndex ? 1f : 0f);

        float t = 0f;
        bool closed = false, transferred = false, opened = false;

        while (t < openAt + 0.35f)
        {
            t += Time.unscaledDeltaTime;

            // ① 背後で閉じる。異空間ではなく**機械音**（アンカーが外れる金属音）。設計 §4-2。
            if (!closed && t >= closeAt)
            {
                closed = true;
                if (arrivalPortal != null)
                {
                    arrivalPortal.SetOpen(false);
                    HubAudio.PlayPortalAnchorRelease(arrivalPortal.SoundPoint);
                }
            }

            // ② 天井の導管を光が渡る。目線を前へ連れて行くのがこの 0.6 秒の仕事。
            if (!transferred && t >= transferAt)
            {
                transferred = true;
                HubAudio.PlayPortalConduitTransfer(transform.position);
                StartCoroutine(CoTransferLight());
            }

            // ③ 正面が開く。
            if (!opened && t >= openAt)
            {
                opened = true;
                if (departurePortal != null)
                {
                    departurePortal.SetOpen(true);
                    HubAudio.PlayPortalOpen(departurePortal.SoundPoint);
                }
            }

            yield return null;
        }

        ApplyRestState();
        _running = false;
    }

    /// <summary>
    /// 光の塊が到着側から出撃側へ**移動**する。順に灯していくだけだと
    /// 「全部が明るくなった」に見えてしまい、渡したことにならない。
    /// 先端が通り過ぎた到着側は消し、出撃側だけを残す。
    /// </summary>
    IEnumerator CoTransferLight()
    {
        int n = ceilingConduits != null ? ceilingConduits.Length : 0;
        if (n == 0)
            yield break;

        float elapsed = 0f;
        while (elapsed < transferSeconds)
        {
            elapsed += Time.unscaledDeltaTime;
            float head = Mathf.Clamp01(elapsed / transferSeconds) * (n + 1f);

            for (int i = 0; i < n; i++)
            {
                float lead = head - i;
                float k;
                if (lead <= -1f)
                    k = 0f;                                   // まだ届いていない
                else if (lead < 0f)
                    k = 1f + lead;                            // 近づいて明るくなる
                else if (lead < 1f)
                    k = 1f;                                   // 通過中
                else
                    k = i >= departureSideStartIndex          // 通り過ぎたあと
                        ? 1f                                  //   出撃側は点いたまま
                        : Mathf.Clamp01(2f - lead);           //   到着側は消えていく

                SetGlow(ceilingConduits[i], k);
            }

            yield return null;
        }

        ApplyCeilingRest();
    }

    void SetGlow(Renderer r, float amount01)
    {
        if (r == null)
            return;

        r.GetPropertyBlock(_mpb);
        _mpb.SetColor(EmissionColorId, conduitEmission * Mathf.Clamp01(amount01));
        r.SetPropertyBlock(_mpb);
    }

    void Update()
    {
        TickAmbienceSuck();
    }

    /// <summary>
    /// 開いているポータルに近づくほど、部屋の駆動音が吸われる（§4-10 規則3）。
    /// <b>異空間は音を出さない。減ることで存在を示す。</b>
    /// 閉じたポータルは吸わない —— 吸う力＝開いていること、が一対一で対応する。
    /// </summary>
    void TickAmbienceSuck()
    {
        if (_running)
        {
            // 受け渡し中は演出側が主役。吸いを動かすと音が濁る。
            HubAmbienceLoop.SetSuck(0f);
            return;
        }

        if (_player == null)
        {
            GameObject go = GameObject.FindGameObjectWithTag("Player");
            if (go == null)
            {
                HubAmbienceLoop.SetSuck(0f);
                return;
            }

            _player = go.transform;
        }

        float best = 0f;
        best = Mathf.Max(best, SuckFrom(arrivalPortal));
        best = Mathf.Max(best, SuckFrom(departurePortal));
        HubAmbienceLoop.SetSuck(best);
    }

    float SuckFrom(HubPortalState portal)
    {
        if (portal == null || !portal.IsOpen)
            return 0f;

        float d = Vector3.Distance(_player.position, portal.SoundPoint);
        float span = Mathf.Max(0.01f, suckStartDistance - suckFullDistance);
        return Mathf.Clamp01((suckStartDistance - d) / span);
    }

#if UNITY_EDITOR
    public void EditorConfigure(HubPortalState arrival, HubPortalState departure, Renderer[] ceiling)
    {
        arrivalPortal = arrival;
        departurePortal = departure;
        ceilingConduits = ceiling;
    }
#endif
}
