using UnityEngine;

/// <summary>
/// ウィザードの転移の見た目「黒いモヤ」（2026-11-13 夜・本人 17:38「ウィザードが今ゲートを使ってワープするじゃん？
/// それだと魔法使ってるみたいだから、黒いモヤでワープする様にしたい」）。
///
/// <para>
/// 足元から黒い煙が湧き上がって体を包み、消える。転移先でも同じ煙が湧いて、その中から姿が出てくる。
/// 煙は粒（ParticleSystem）で毎回その場で作る（素材のファイルは要らない）。暗い部屋でも見えるように、縁だけ少し紫がかった黒。
/// <see cref="WizardGateBlinkRetreat"/> がゲートの代わりに使う（大きさのアニメはゲートと同じ口で受ける）。
/// </para>
/// </summary>
public sealed class WizardShadowMist : MonoBehaviour
{
    ParticleSystem _smoke, _wisps;
    bool _released;

    static Material s_mat;
    static Texture2D s_tex;

    public static GameObject Spawn(Vector3 groundPos)
    {
        var go = new GameObject("WizardShadowMist");
        go.transform.position = groundPos;
        var m = go.AddComponent<WizardShadowMist>();
        m.Build();
        return go;
    }

    /// <summary>湧くのをやめて、残った煙が消えたら自分を消す。</summary>
    public void Release()
    {
        if (_released) return;
        _released = true;
        if (_smoke != null) _smoke.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        if (_wisps != null) _wisps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        Destroy(gameObject, 1.6f);
    }

    void Build()
    {
        // 体（約 2m）を頭まで包む高さ・濃さ（最初の版は膝までの薄い影にしか見えなかった）
        _smoke = MakeSystem("Smoke", 90f, new Color(0.02f, 0.015f, 0.03f, 0.95f), new Color(0.1f, 0.05f, 0.14f, 0.9f), 1.0f, 1.6f, 1.3f, 2.4f, 0.6f, 2.2f);
        _wisps = MakeSystem("Wisps", 30f, new Color(0.45f, 0.2f, 0.65f, 0.75f), new Color(0.2f, 0.07f, 0.3f, 0.6f), 0.6f, 1.0f, 0.4f, 0.8f, 0.45f, 3.0f);
        // 最初にどっと湧く
        _smoke.Emit(40);
        _wisps.Emit(12);
    }

    ParticleSystem MakeSystem(string name, float rate, Color a, Color b, float lifeMin, float lifeMax, float sizeMin, float sizeMax, float radius, float rise)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 5f; main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.1f, 0.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(a, b);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;   // ゲートと同じく大きさのアニメ（0→1）が効く
        main.maxParticles = 200;
        main.gravityModifier = -0.05f;
        var em = ps.emission; em.rateOverTime = rate;
        var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 12f; sh.radius = radius;
        sh.rotation = new Vector3(-90f, 0f, 0f);   // 上へ
        var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f); vel.y = new ParticleSystem.MinMaxCurve(rise * 0.6f, rise); vel.z = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
        var rot = ps.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-1.2f, 1.2f);
        var sol = ps.sizeOverLifetime; sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.4f), new Keyframe(0.35f, 1f), new Keyframe(1f, 1.35f)));
        var col = ps.colorOverLifetime; col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0.85f, 0.6f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var noise = ps.noise; noise.enabled = true; noise.strength = 0.4f; noise.frequency = 0.8f; noise.scrollSpeed = 0.5f;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.sharedMaterial = Mat();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.sortingFudge = 2f;
        ps.Play();
        return ps;
    }

    static Material Mat()
    {
        if (s_mat != null) return s_mat;
        var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Sprites/Default");
        s_mat = new Material(sh) { name = "WizardShadowMist", hideFlags = HideFlags.DontSave };
        var tex = SoftTex();
        if (s_mat.HasProperty("_BaseMap")) s_mat.SetTexture("_BaseMap", tex);
        if (s_mat.HasProperty("_MainTex")) s_mat.SetTexture("_MainTex", tex);
        // 半透明（アルファ合成）。URP の粒子シェーダーの設定
        if (s_mat.HasProperty("_Surface")) s_mat.SetFloat("_Surface", 1f);
        if (s_mat.HasProperty("_Blend")) s_mat.SetFloat("_Blend", 0f);
        s_mat.SetOverrideTag("RenderType", "Transparent");
        s_mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        s_mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        s_mat.SetInt("_ZWrite", 0);
        s_mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        s_mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        if (s_mat.HasProperty("_BaseColor")) s_mat.SetColor("_BaseColor", Color.white);
        return s_mat;
    }

    /// <summary>ふちがぼやけた煙の玉（少しむらを付ける）。</summary>
    static Texture2D SoftTex()
    {
        if (s_tex != null) return s_tex;
        const int n = 64;
        s_tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "WizardShadowMistTex", hideFlags = HideFlags.DontSave, wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float lump = 0.82f + 0.18f * Mathf.PerlinNoise(x * 0.13f, y * 0.13f);
                float a = Mathf.Clamp01(1f - d / lump);
                a = a * a * (3f - 2f * a);
                px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        s_tex.SetPixels32(px); s_tex.Apply();
        return s_tex;
    }
}
