using UnityEngine;

/// <summary>
/// 危険が近いとカメラを少し引く。
///
/// 狙い:
/// ・画面が赤くなるだけでは「危ない」が伝わりにくい。**画角が変わると体が反応する**。
/// ・しかもこの演出は**プレイヤーの得になる**。引けば周りが見えるので、
///   囲まれているか / 逃げ道がどこか が判断できる。
///   「危機感の演出」と「実際に役立つ情報」が同じ操作で両立するのが強い。
///   （怖がらせるだけの演出は、慣れると邪魔になって終わる）
///
/// 脅威の強さは <see cref="PlayerThreatDirectionHud.ThreatLevel01"/> をそのまま使う。
/// 画面中央の方向マーカーと**同じ値**で駆動するので、UI とカメラがズレない。
/// 敵だけでなく <see cref="WorldThreatMarker"/> を付けた石球のような「敵ではない脅威」でも引く。
///
/// プレイヤー（PlayerThreatDirectionHud が付いている GameObject）に付けるだけで動く。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(60)]   // ThirdPersonFollowCamera(75) より前に要求を出す
public class ThreatCameraPullBack : MonoBehaviour
{
    [Header("引き量")]
    [Tooltip("脅威が最大のときに引く距離（m）。大きすぎると別のゲームに見えるので 1〜2m 程度が目安。")]
    [SerializeField, Range(0f, 3f)] float maxExtraDistance = 1.3f;

    [Tooltip("この強さを超えたら引き始める。小さくすると些細な敵でも常時引いてしまう。")]
    [SerializeField, Range(0f, 1f)] float threshold = 0.25f;

    [Tooltip("引き量のカーブ。1 で線形、2 以上だと「本当に近いときだけ大きく引く」。")]
    [SerializeField, Range(1f, 4f)] float curvePower = 2f;

    [Header("脅威の数でも増やす")]
    [Tooltip("囲まれているときは追加で引く。1体あたりの加算量（m）。")]
    [SerializeField, Range(0f, 0.6f)] float extraPerAdditionalThreat = 0.18f;

    [Tooltip("数による加算の上限（m）。")]
    [SerializeField, Range(0f, 1.5f)] float maxCountBonus = 0.6f;

    [Header("参照")]
    [SerializeField] PlayerThreatDirectionHud threatHud;
    [SerializeField] ThirdPersonFollowCamera followCamera;

    float _searchStamp;

    void Awake()
    {
        if (threatHud == null) threatHud = GetComponent<PlayerThreatDirectionHud>();
    }

    void Update()
    {
        if (threatHud == null)
        {
            threatHud = GetComponent<PlayerThreatDirectionHud>();
            if (threatHud == null) return;
        }

        if (followCamera == null)
        {
            // 毎フレーム探しに行かない
            if (Time.unscaledTime - _searchStamp < 0.5f) return;
            _searchStamp = Time.unscaledTime;
            followCamera = FindFirstObjectByType<ThirdPersonFollowCamera>();
            if (followCamera == null) return;
        }

        float level = threatHud.ThreatLevel01;
        if (level <= threshold) return;

        // しきい値から上を 0〜1 に引き直す（しきい値ちょうどで 0 になるので段差が出ない）
        float t = Mathf.InverseLerp(threshold, 1f, level);
        float pull = maxExtraDistance * Mathf.Pow(t, curvePower);

        // 囲まれているほど広く見せる
        int extra = Mathf.Max(0, threatHud.ThreatCount - 1);
        pull += Mathf.Min(maxCountBonus, extra * extraPerAdditionalThreat);

        followCamera.RequestExtraDistance(pull);
    }
}
