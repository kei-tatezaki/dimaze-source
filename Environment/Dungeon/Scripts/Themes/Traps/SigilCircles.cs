using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 設置陣の見た目を、敵の詠唱と同じ魔法陣（<see cref="MagicCircleStyle"/> + <see cref="MagicCircleController"/>）で出すための道具（2026-10-18）。
/// ただの線の輪は使わない。色違い（狙いの白・起動の赤）は元の設定の複製を実行時に作る（元の設定は変わらない）。
/// </summary>
public static class SigilCircles
{
    static readonly Dictionary<(MagicCircleStyle, string), MagicCircleStyle> s_variants = new Dictionary<(MagicCircleStyle, string), MagicCircleStyle>();

    /// <summary>子に魔法陣を 1 つ作る（敵の予兆と同じく、照準の近くでも薄くしない）。</summary>
    public static MagicCircleController Make(Transform parent, string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var c = go.AddComponent<MagicCircleController>();
        c.FadeNearCrosshair = false;
        return c;
    }

    /// <summary>
    /// このフレームも出しておく。<paramref name="radius"/> は実際の半径（m）。
    /// </summary>
    public static void Hold(MagicCircleController c, MagicCircleStyle style, Vector3 pos, Vector3 normal, float radius,
        float brightness, float charge01, bool light = false)
    {
        if (c == null || style == null) return;
        c.Show(style, null, null, charging: true, minVisibleSeconds: 0f);
        c.SetFixedPose(pos, normal);
        c.SetSizeMultiplier(radius / Mathf.Max(0.05f, style.radius), immediate: true);
        c.SetCharge(charge01);
        c.BrightnessScale = brightness;
        c.SuppressLight = !light;
        c.Sustain(0.08f);
    }

    public static void Release(MagicCircleController c, bool fadeNow = true)
    {
        if (c != null) c.EndCharge(fadeNow);
    }

    /// <summary>色違いの設定（key ごとに 1 つだけ作って使い回す）。</summary>
    public static MagicCircleStyle Variant(MagicCircleStyle src, string key, Color hdr, Color tint)
    {
        if (src == null) return null;
        if (s_variants.TryGetValue((src, key), out MagicCircleStyle v) && v != null)
            return v;
        v = Object.Instantiate(src);
        v.name = src.name + "_" + key;
        v.baseColor = hdr;
        v.flashColor = hdr * 1.5f;
        v.lightColor = tint;
        v.prefabTint = tint;
        for (int i = 0; i < v.layers.Count; i++)
        {
            // 層は使い回しの参照なので、複製してから色を変える
            MagicCircleLayer l = v.layers[i];
            v.layers[i] = new MagicCircleLayer
            {
                texture = l.texture, scale = l.scale, spinDegreesPerSecond = l.spinDegreesPerSecond,
                tint = Color.white, alpha = l.alpha,
            };
        }
        s_variants[(src, key)] = v;
        return v;
    }

    static Material s_darkMat;

    /// <summary>
    /// 起動していない陣の「黒い」魔法陣（2026-10-18・ユーザー指示: 起動前は光らせず黒、感知したら光る）。
    /// 加算では黒が見えないので、同じ絵（層の画像）を<b>普通の透過</b>で黒く塗る設定を作る。
    /// </summary>
    public static MagicCircleStyle Dark(MagicCircleStyle src, Color color)
    {
        if (src == null) return null;
        if (s_variants.TryGetValue((src, "dark"), out MagicCircleStyle v) && v != null)
            return v;
        v = Object.Instantiate(src);
        v.name = src.name + "_dark";
        v.circlePrefab = null;          // 演出プレハブ（加算の粒）は使わず、層の画像で描く
        v.material = DarkMaterial(src.material);
        v.baseColor = color;
        v.flashColor = color;
        v.idleBrightness = 1f;
        v.lightPeakIntensity = 0f;
        v.shockwaveTexture = null;
        for (int i = 0; i < v.layers.Count; i++)
        {
            MagicCircleLayer l = v.layers[i];
            v.layers[i] = new MagicCircleLayer
            {
                texture = l.texture, scale = l.scale, spinDegreesPerSecond = l.spinDegreesPerSecond * 0.35f,
                tint = Color.white, alpha = l.alpha * color.a,
            };
        }
        s_variants[(src, "dark")] = v;
        return v;
    }

    static Material DarkMaterial(Material template)
    {
        if (s_darkMat != null) return s_darkMat;
        Material m;
        if (template != null)
            m = new Material(template) { name = "SigilDarkCircle" }; // 元の魔法陣の材質（両面描き等）を引き継いで、混ぜ方だけ普通の透過に
        else
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            m = new Material(sh) { name = "SigilDarkCircle" };
        }
        m.SetFloat("_Cull", 0f); // 両面（上から見ても裏から見ても描く）
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f); // Alpha
        m.SetOverrideTag("RenderType", "Transparent");
        m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetInt("_ZWrite", 0);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.DisableKeyword("_BLENDMODE_ADD");
        m.renderQueue = 3000; // 光る魔法陣（加算 3100）より先に描く ―― 黒の上に光が乗る
        s_darkMat = m;
        return m;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { s_variants.Clear(); s_darkMat = null; }
}
