using UnityEngine;

/// <summary>
/// 魔法を出す位置（魔法陣の位置）を、体から見た決まった場所にそろえる。<b>プレイヤーも敵も同じ位置</b>。
///
/// 杖先や手から出すと、アニメで位置が揺れ、プレイヤーでは照準（画面中央）にかぶる。
/// 体から見て決まった所に魔法陣を出し、溜めも弾もそこから出す ―― どこから来るかが毎回同じで読める。
///
/// 位置は <see cref="MagicCastAnchorSettings"/>（Resources の設定ファイル）で一か所だけ決める。
/// 体の向き（水平の回転）だけに付いていき、体の傾きや拡大縮小は受けない。
/// </summary>
public static class MagicCastAnchor
{
    const string SettingsResourcePath = "MagicCastAnchorSettings";
    const string AnchorName = "MagicCastAnchor";

    /// <summary>設定ファイルが無いときの位置（左肩の上：左 0.45m・高さ 1.85m・前 0.25m）。</summary>
    static readonly Vector3 DefaultLocalOffset = new Vector3(-0.45f, 1.85f, 0.25f);

    static MagicCastAnchorSettings s_settings;
    static bool s_loaded;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_settings = null;
        s_loaded = false;
    }

    /// <summary>体から見た魔法陣の位置（右 +x・上 +y・前 +z、メートル）。</summary>
    public static Vector3 LocalOffset
    {
        get
        {
            if (!s_loaded)
            {
                s_settings = Resources.Load<MagicCastAnchorSettings>(SettingsResourcePath);
                s_loaded = true;
            }

            return s_settings != null ? s_settings.localOffset : DefaultLocalOffset;
        }
    }

    /// <summary>この体の、魔法を出す位置（世界座標）。</summary>
    public static Vector3 Resolve(Transform body)
    {
        if (body == null)
            return Vector3.zero;

        Quaternion yaw = Quaternion.Euler(0f, body.eulerAngles.y, 0f);
        return body.position + yaw * LocalOffset;
    }

    /// <summary>
    /// 体の子に「魔法を出す位置」の目印を用意して返す（既にあればそれ）。
    /// 発射位置を Transform で受け取る作り（敵の CastOrigin など）に渡すため。
    /// 体の拡大縮小を打ち消して、設定のメートル通りの位置に置く。
    /// </summary>
    public static Transform EnsureAnchor(Transform body)
    {
        if (body == null)
            return null;

        Transform anchor = body.Find(AnchorName);
        if (anchor == null)
        {
            anchor = new GameObject(AnchorName).transform;
            anchor.SetParent(body, false);
        }

        Vector3 scale = body.lossyScale;
        Vector3 offset = LocalOffset;
        anchor.localPosition = new Vector3(
            offset.x / Mathf.Max(1e-4f, Mathf.Abs(scale.x)),
            offset.y / Mathf.Max(1e-4f, Mathf.Abs(scale.y)),
            offset.z / Mathf.Max(1e-4f, Mathf.Abs(scale.z)));
        anchor.localRotation = Quaternion.identity;
        return anchor;
    }
}
