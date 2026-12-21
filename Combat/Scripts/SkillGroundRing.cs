using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// スキル発動時に足元へ広がる白い輪。
///
/// もともと <see cref="PlayerDimDecoy"/> の中に private で埋まっていたものを、
/// どのスキルからも呼べるように出した。輪は「今、技が出た」という同じ意味なので、
/// スキルごとに別の絵を作る理由が無い。同じ記号を使い回すほうが読みやすくなる。
///
/// <b>呼び出し側のコルーチンに載せない。</b>
/// 輪は自分専用の GameObject の上で自分を動かし、終わったら自分を消す。
/// 呼び出し元のコンポーネントが無効になったり、キャストが中断されたりしても
/// 輪だけは広がりきる ―― 途中で消えると「出したのに消えた」が読めなくなる。
///
/// シェーダーは DIM DECOY のものをそのまま使う（<c>DIMAZE/Combat/DimDecoyRing</c>）。
/// 1枚の板ポリに UV の放射距離で帯を描くだけなので、メッシュを作り直さずに
/// 半径だけ動かせば広がる。
/// </summary>
public static class SkillGroundRing
{
    /// <summary>輪の見た目と広がり方。スキルごとに変えたいときはこれを渡す。</summary>
    [System.Serializable]
    public struct Settings
    {
        [Tooltip("加算合成なので明度のある色を入れる。暗い色はほぼ見えない。")]
        public Color Color;

        [Tooltip("重ねる輪の数。2 にすると時間差で二重に広がって密度が出る。")]
        public int Count;

        [Tooltip("広がりきる半径（m）。体幅より大きく取ると『置いた』感じになる。")]
        public float MaxRadiusMeters;

        [Tooltip("1枚が広がりきるまでの秒数（実時間）。")]
        public float SecondsUnscaled;

        [Tooltip("2枚目以降を遅らせる秒数（実時間）。")]
        public float DelaySecondsUnscaled;

        [Tooltip("床から浮かせる高さ（m）。0 だと床とチラつく。")]
        public float HeightOffset;

        [Tooltip("ON: 真下へレイを飛ばして実際の床を探す。OFF なら渡された高さをそのまま使う。")]
        public bool SnapToGround;

        [Tooltip("床として拾うレイヤー。")]
        public LayerMask GroundMask;

        [Tooltip("輪の太さ（最大半径に対する比率）。")]
        public float Thickness;

        [Tooltip("輪の縁のぼけ幅（最大半径に対する比率）。")]
        public float Softness;

        [Tooltip("輪の明るさ。明るい床の上ではここを上げないと埋もれる。")]
        public float CoreGain;

        [Tooltip("濃さを保ってから薄れ始める割合。")]
        public float HoldRatio;
    }

    /// <summary>DIM DECOY で使っていた値。スキル側で何も指定しないときの基準。</summary>
    public static Settings Default => new()
    {
        Color = new Color(0.72f, 0.92f, 1f, 1f),
        Count = 2,
        MaxRadiusMeters = 2.4f,
        SecondsUnscaled = 0.7f,
        DelaySecondsUnscaled = 0.12f,
        HeightOffset = 0.08f,
        SnapToGround = true,
        GroundMask = ~0,
        Thickness = 0.10f,
        Softness = 0.12f,
        CoreGain = 2.2f,   // 2026-10-25: 3.5 → 2.2。ブルームで輪が白飛びしていた
        HoldRatio = 0.35f,
    };

    const string ShaderName = "DIMAZE/Combat/DimDecoyRing";

    static Shader s_shader;
    static Mesh s_quad;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int AlphaId = Shader.PropertyToID("_Alpha");
    static readonly int RadiusId = Shader.PropertyToID("_Radius");
    static readonly int ThicknessId = Shader.PropertyToID("_Thickness");
    static readonly int SoftnessId = Shader.PropertyToID("_Softness");
    static readonly int CoreGainId = Shader.PropertyToID("_CoreGain");

    /// <summary>既定の見た目で足元に輪を出す。</summary>
    public static void Play(Component host, Vector3 worldPosition) =>
        Play(host, worldPosition, Default);

    /// <summary>
    /// 足元に輪を出す。
    /// </summary>
    /// <param name="host">生成物を同じシーンへ載せるための基準。呼び出し元のコンポーネント。</param>
    /// <param name="worldPosition">足元あたりのワールド座標。床探しの起点になる。</param>
    public static void Play(Component host, Vector3 worldPosition, Settings settings)
    {
        if (host == null || !EnsureShader() || !EnsureQuad())
            return;

        int count = Mathf.Clamp(settings.Count, 1, 4);
        Vector3 foot = ResolveGroundPoint(host, worldPosition, settings);

        var runnerObject = new GameObject("SkillGroundRing");
        runnerObject.transform.position = foot;
        RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(runnerObject, host);

        var runner = runnerObject.AddComponent<SkillGroundRingRunner>();
        runner.Begin(foot, settings, count);
    }

    /// <summary>
    /// 輪を置く高さ。
    ///
    /// 渡された座標をそのまま使うと、足首やコライダーの中心の高さに輪が浮く。
    /// 実際にレイを落として床を取る。自分自身のコライダーは床と間違えない。
    /// </summary>
    static Vector3 ResolveGroundPoint(Component host, Vector3 origin, Settings settings)
    {
        if (!settings.SnapToGround)
            return origin + Vector3.up * settings.HeightOffset;

        Transform hostRoot = host.transform.root;
        RaycastHit[] hits = Physics.RaycastAll(
            origin + Vector3.up * 1.2f,
            Vector3.down,
            3f,
            settings.GroundMask.value != 0 ? settings.GroundMask.value : ~0,
            QueryTriggerInteraction.Ignore);

        float best = float.NegativeInfinity;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider collider = hits[i].collider;
            if (collider == null)
                continue;
            if (hostRoot != null && collider.transform.root == hostRoot)
                continue;

            // 足元より明らかに上のもの（机の天板など）は床にしない。
            if (hits[i].point.y > origin.y + 0.4f)
                continue;

            if (hits[i].point.y > best)
                best = hits[i].point.y;
        }

        float y = best > float.NegativeInfinity ? best : origin.y;
        return new Vector3(origin.x, y + settings.HeightOffset, origin.z);
    }

    static bool EnsureShader()
    {
        if (s_shader != null)
            return true;

        s_shader = Shader.Find(ShaderName);
        if (s_shader != null)
            return true;

        Debug.LogWarning(
            $"[{nameof(SkillGroundRing)}] シェーダー '{ShaderName}' が見つかりません。"
            + " S_DimDecoyRing.shader が Assets 内にあるか確認すること。輪は出ません。");
        return false;
    }

    /// <summary>XZ 平面の 1m 四方の板。全ての輪で共有する（1枚だけ作る）。</summary>
    static bool EnsureQuad()
    {
        if (s_quad != null)
            return true;

        s_quad = new Mesh { name = "SkillGroundRingQuad" };
        s_quad.SetVertices(new List<Vector3>
        {
            new(-0.5f, 0f, -0.5f),
            new( 0.5f, 0f, -0.5f),
            new(-0.5f, 0f,  0.5f),
            new( 0.5f, 0f,  0.5f),
        });
        s_quad.SetUVs(0, new List<Vector2>
        {
            new(0f, 0f), new(1f, 0f), new(0f, 1f), new(1f, 1f),
        });
        s_quad.SetTriangles(new[] { 0, 2, 1, 2, 3, 1 }, 0);
        s_quad.RecalculateNormals();
        s_quad.RecalculateBounds();
        return true;
    }

    /// <summary>輪を自分で動かして、終わったら自分を消す。</summary>
    sealed class SkillGroundRingRunner : MonoBehaviour
    {
        readonly List<Material> materials = new();
        readonly List<GameObject> quads = new();

        public void Begin(Vector3 foot, Settings settings, int count)
        {
            StartCoroutine(CoRun(foot, settings, count));
        }

        IEnumerator CoRun(Vector3 foot, Settings settings, int count)
        {
            float size = Mathf.Max(0.2f, settings.MaxRadiusMeters) * 2f;

            for (int i = 0; i < count; i++)
            {
                var go = new GameObject($"Ring_{i}");
                go.transform.SetParent(transform, false);
                go.transform.position = foot;
                go.transform.rotation = Quaternion.identity;   // クアッドは XZ 平面
                go.transform.localScale = Vector3.one * size;

                go.AddComponent<MeshFilter>().sharedMesh = s_quad;

                var material = new Material(s_shader) { name = "SkillGroundRingMat" };
                material.SetColor(BaseColorId, settings.Color);
                material.SetFloat(AlphaId, 0f);
                material.SetFloat(RadiusId, 0f);
                // 2枚目以降は細くして、太い輪の内側を追いかける線にする。
                material.SetFloat(ThicknessId, i == 0 ? settings.Thickness : settings.Thickness * 0.45f);
                material.SetFloat(SoftnessId, settings.Softness);
                material.SetFloat(CoreGainId, settings.CoreGain);
                materials.Add(material);

                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;

                quads.Add(go);
                StartCoroutine(CoAnimate(material, settings));

                float delay = Mathf.Max(0.01f, settings.DelaySecondsUnscaled);
                float waited = 0f;
                while (waited < delay && i < count - 1)
                {
                    waited += GameplayWorldPause.DeltaTime;
                    yield return null;
                }
            }

            // 一番遅い輪が終わるまで待ってから片付ける。
            float total = Mathf.Max(0.05f, settings.SecondsUnscaled)
                + Mathf.Max(0.01f, settings.DelaySecondsUnscaled) * count + 0.1f;
            float elapsed = 0f;
            while (elapsed < total)
            {
                elapsed += GameplayWorldPause.DeltaTime;
                yield return null;
            }

            Cleanup();
            Destroy(gameObject);
        }

        IEnumerator CoAnimate(Material material, Settings settings)
        {
            float duration = Mathf.Max(0.05f, settings.SecondsUnscaled);
            float elapsed = 0f;

            while (elapsed < duration && material != null)
            {
                elapsed += GameplayWorldPause.DeltaTime;
                float k = Mathf.Clamp01(elapsed / duration);

                // 半径は速く出て緩む、濃さは Hold のあとで落とす
                // ＝「広がりきってから薄れた」形。最初から落とすと、
                // 一番見せたい立ち上がりが既に半分薄い状態で始まってしまう。
                material.SetFloat(RadiusId, 1f - (1f - k) * (1f - k));

                float hold = Mathf.Clamp01(settings.HoldRatio);
                float fade = k <= hold ? 0f : (k - hold) / Mathf.Max(0.001f, 1f - hold);
                material.SetFloat(AlphaId, 1f - Mathf.SmoothStep(0f, 1f, fade));

                yield return null;
            }
        }

        void Cleanup()
        {
            for (int i = 0; i < materials.Count; i++)
                if (materials[i] != null)
                    Destroy(materials[i]);

            for (int i = 0; i < quads.Count; i++)
                if (quads[i] != null)
                    Destroy(quads[i]);

            materials.Clear();
            quads.Clear();
        }

        void OnDestroy() => Cleanup();
    }
}
