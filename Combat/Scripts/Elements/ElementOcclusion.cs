using UnityEngine;

/// <summary>
/// エフェクトでキャラが隠れないように、画面の上でプレイヤーに重なる所だけエフェクトを薄くする（2026-10-12）。
/// <para>
/// 参考: 『モンスターハンター：ワールド』のエフェクトエディタは、カメラから見た角度で粒の透明度を 3 つの帯（そのまま／だんだん消える／消す）に分けて、
/// 見せたくない所の粒を消す（CEDEC 2018）。Unreal の「Near Camera Fade」も、カメラの近くの粒を距離で薄くする。
/// ここでは「カメラとプレイヤーの間にあって、画面でプレイヤーの体に重なる所」を薄くする。プレイヤーより奥のエフェクトは、
/// もともとプレイヤーの体に隠れるので触らない。
/// </para>
/// 毎フレーム 1 回だけプレイヤーの画面上の位置（足元〜頭の楕円）を計算して使い回す。
/// </summary>
public static class ElementOcclusion
{
    static int s_frame = -1;
    static bool s_valid;
    static Camera s_cam;
    static Transform s_player;
    static Vector2 s_center;     // 画面上の体の中心（ビューポート）
    static Vector2 s_radius;     // 楕円の半径（ビューポート）
    static float s_depth;        // カメラからプレイヤーまで

    static void Refresh()
    {
        if (s_frame == Time.frameCount)
            return;
        s_frame = Time.frameCount;
        s_valid = false;

        ElementCatalog cat = ElementCatalog.Instance;
        if (cat == null || !cat.fadeAroundPlayer)
            return;
        s_cam = Camera.main;
        if (s_cam == null)
            return;
        if (s_player == null)
        {
            GameObject p = GameObject.FindWithTag("Player");
            if (p == null) return;
            s_player = p.transform;
        }

        Vector3 feet = s_cam.WorldToViewportPoint(s_player.position);
        Vector3 head = s_cam.WorldToViewportPoint(s_player.position + Vector3.up * 1.8f);
        if (feet.z <= 0f || head.z <= 0f)
            return;
        float h = Mathf.Abs(head.y - feet.y);
        s_center = new Vector2((feet.x + head.x) * 0.5f, (feet.y + head.y) * 0.5f);
        // 横は画面の縦横比で直す（ビューポートは横長の画面でも 0〜1）
        float aspect = Mathf.Max(0.1f, s_cam.aspect);
        s_radius = new Vector2(h * 0.42f / aspect, h * 0.62f) * cat.fadeAroundPlayerRadius;
        s_depth = (s_cam.WorldToViewportPoint(s_player.position + Vector3.up * 0.9f)).z;
        s_valid = true;
    }

    /// <summary>
    /// この位置のエフェクトの濃さ（0〜1）。プレイヤーの手前で体に重なる所ほど薄い（最小は <see cref="ElementCatalog.fadeAroundPlayerMinAlpha"/>）。
    /// </summary>
    public static float Fade(Vector3 worldPos)
    {
        Refresh();
        if (!s_valid)
            return 1f;
        Vector3 v = s_cam.WorldToViewportPoint(worldPos);
        if (v.z <= 0f || v.z > s_depth + 0.35f)
            return 1f;   // プレイヤーより奥: もともと体に隠れる
        Vector2 d = new Vector2((v.x - s_center.x) / s_radius.x, (v.y - s_center.y) / s_radius.y);
        float r = d.magnitude;   // 1 = 楕円の縁
        float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.75f, 1.35f, r));
        return Mathf.Lerp(ElementCatalog.Instance.fadeAroundPlayerMinAlpha, 1f, k);
    }
}
