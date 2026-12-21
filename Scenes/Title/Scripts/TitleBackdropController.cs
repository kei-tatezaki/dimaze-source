using UnityEngine;

/// <summary>
/// タイトル背景レイヤーの束ね役。
///
/// 設計上の要:「4.0 秒の共通クロックを 1 つだけ持つ」こと。
/// レイヤーごとに Update を書いて別々の周期で動かすと、
/// ゲート → 光柱 → 塔 → ロゴ のエネルギーの流れが読めなくなり一気に安っぽくなる。
/// </summary>
[DisallowMultipleComponent]
public class TitleBackdropController : MonoBehaviour
{
    [Header("共通クロック")]
    [Tooltip("明滅の周期(秒)。全レイヤーがこの 1 つを共有する。")]
    [SerializeField] float pulsePeriodSeconds = 4f;

    [Header("収集")]
    [Tooltip("子から自動収集する。false の場合は下の 2 つに手で割り当てる。")]
    [SerializeField] bool autoCollectChildren = true;
    [SerializeField] TitleBackdropLayer[] layers;
    [SerializeField] TitleCloudDrifter[] clouds;

    [Header("Approach 時の減光")]
    [Tooltip("Far グループ(空・雲)の減光。1 で等倍。")]
    [SerializeField, Range(0f, 1f)] float approachDimFar = 0.80f;
    [Tooltip("Mid グループ(ゲート・光柱)の減光。")]
    [SerializeField, Range(0f, 1f)] float approachDimMid = 0.92f;

    float _clock;             // 0..1 を周回する共通位相
    float _approach;          // 0 = Idle, 1 = Approached
    float _energy;            // Dive の追い込み

    /// <summary>0〜1 を周回する共通位相。デバッグ表示用。</summary>
    public float Clock01 => _clock;

    /// <summary>Approach の進行度（0 = 通常、1 = 寄り切り）。3D の塔の背景がカメラを寄せるのに使う。</summary>
    public float Approach01 => _approach;

    /// <summary>Dive の追い込み（0..1）。3D の塔の背景が上昇を速めるのに使う。</summary>
    public float DiveEnergy01 => _energy;

    void Awake()
    {
        if (autoCollectChildren)
        {
            layers = GetComponentsInChildren<TitleBackdropLayer>(true);
            clouds = GetComponentsInChildren<TitleCloudDrifter>(true);
        }

        // 2D の背景レイヤーは 3D の塔（TitleTowerBackdrop）に置き換えたので、無くて正常。
        // このコンポーネントは Approach / Dive の進行度を塔へ渡す役として残している。

        if (pulsePeriodSeconds < 0.05f)
        {
            Debug.LogWarning("[TitleBackdropController] pulsePeriodSeconds が小さすぎます。4 秒に戻します。", this);
            pulsePeriodSeconds = 4f;
        }
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        _clock += dt / pulsePeriodSeconds;
        if (_clock > 1f) _clock -= Mathf.Floor(_clock);

        if (layers != null)
        {
            for (int i = 0; i < layers.Length; i++)
            {
                TitleBackdropLayer l = layers[i];
                if (l == null) continue;
                l.SetGroupDim(DimFor(l.Group));
                l.SetEnergy(_energy);
                l.Tick(_clock, dt);
            }
        }

        if (clouds != null)
        {
            float dim = DimFor(TitleBackdropLayer.DimGroup.Far);
            for (int i = 0; i < clouds.Length; i++)
            {
                if (clouds[i] == null) continue;
                clouds[i].SetGroupDim(dim);
                clouds[i].Tick(_clock, dt);
            }
        }
    }

    float DimFor(TitleBackdropLayer.DimGroup g)
    {
        switch (g)
        {
            case TitleBackdropLayer.DimGroup.Far: return Mathf.Lerp(1f, approachDimFar, _approach);
            case TitleBackdropLayer.DimGroup.Mid: return Mathf.Lerp(1f, approachDimMid, _approach);
            default:                              return 1f;
        }
    }

    /// <summary>
    /// カメラの Idle 揺れ(ボブ + マウス追従)を各レイヤーに配る。
    ///
    /// <see cref="TitleCameraRig"/> の LateUpdate からカメラ位置を確定した直後に呼ばれる。
    /// Update で処理すると 1 フレーム遅れて、固定したいレイヤーが逆に震える。
    /// </summary>
    public void ApplyCameraSway(Vector3 idleSway)
    {
        if (layers == null) return;
        for (int i = 0; i < layers.Length; i++)
        {
            if (layers[i] == null) continue;
            layers[i].ApplyCameraSway(idleSway);
        }
    }

    /// <summary>Approach の進行度。0 = タイトル通常、1 = 寄り切った状態。</summary>
    public void SetApproach01(float t) => _approach = Mathf.Clamp01(t);

    /// <summary>Dive のエネルギー。ゲートの発光と光柱の落下速度が一気に上がる。</summary>
    public void SetDiveEnergy01(float t) => _energy = Mathf.Clamp01(t);
}
