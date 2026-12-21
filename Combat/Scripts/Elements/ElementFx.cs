using UnityEngine;

/// <summary>
/// 属性まわりのパーティクルを<b>コードで</b>組み立てる小さな工場。
///
/// <para>
/// 鉱石・プレイヤーの体・武器・敵の燃焼/毒で、同じ「柔らかい丸を撒く」系の粒を何十種類も使う。
/// 1 つずつプレハブにすると、色や量を揃えて直すのが大変になる ―― 値はレシピに書き、
/// 素材（マテリアル）だけ <see cref="ElementCatalog"/> から取る。
/// </para>
/// </summary>
public static class ElementFx
{
    public struct Recipe
    {
        public float rate;
        public int burstCount;
        /// <summary>0 より大きいと、この間隔で burstCount 個ずつ出す（rate と併用可）。</summary>
        public float burstInterval;
        public Vector2 life;
        public Vector2 speed;
        public Vector2 size;
        public Color colorA;
        public Color colorB;
        public float gravity;
        /// <summary>ワールド空間で一定に足す速度（火の粉の上昇、霧の沈み込みなど）。</summary>
        public Vector3 drift;
        public bool local;
        public ParticleSystemShapeType shape;
        public float radius;
        public Vector3 box;
        public bool alphaBlend;
        public bool stretch;
        public float stretchScale;
        public float noise;
        public float sizeEnd;
        public int max;
        /// <summary>寿命の何割で出きって何割から消え始めるか（0..1）。</summary>
        public float fadeIn;
        public float fadeOut;
        public bool randomRotation;
    }

    public static Recipe Defaults => new Recipe
    {
        rate = 10f,
        life = new Vector2(0.5f, 1f),
        speed = new Vector2(0f, 0.2f),
        size = new Vector2(0.05f, 0.1f),
        colorA = Color.white,
        colorB = Color.white,
        shape = ParticleSystemShapeType.Sphere,
        radius = 0.1f,
        box = Vector3.one * 0.2f,
        sizeEnd = 1f,
        max = 200,
        fadeIn = 0.1f,
        fadeOut = 0.6f,
    };

    public static ParticleSystem Build(string name, Transform parent, Vector3 localPosition, in Recipe r)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.transform.localRotation = Quaternion.identity;

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.playOnAwake = false;
        main.loop = true;
        main.duration = r.burstInterval > 0.01f ? r.burstInterval : 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(r.life.x, r.life.y);
        main.startSpeed = new ParticleSystem.MinMaxCurve(r.speed.x, r.speed.y);
        main.startSize = new ParticleSystem.MinMaxCurve(r.size.x, r.size.y);
        main.startColor = new ParticleSystem.MinMaxGradient(r.colorA, r.colorB);
        main.gravityModifier = r.gravity;
        main.simulationSpace = r.local ? ParticleSystemSimulationSpace.Local : ParticleSystemSimulationSpace.World;
        // 粒の大きさは親の拡大に引きずられない（武器の FBX は 0.01 倍などがある）。形だけ親に合わせる。
        main.scalingMode = ParticleSystemScalingMode.Shape;
        main.maxParticles = Mathf.Max(8, r.max);
        if (r.randomRotation)
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

        var emission = ps.emission;
        emission.enabled = true;
        emission.rateOverTime = r.rate;
        if (r.burstInterval > 0.01f && r.burstCount > 0)
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)r.burstCount) });
        else
            emission.SetBursts(new ParticleSystem.Burst[0]);

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = r.shape;
        shape.radius = Mathf.Max(0.001f, r.radius);
        if (r.shape == ParticleSystemShapeType.Box)
            shape.scale = r.box;
        if (r.shape == ParticleSystemShapeType.Circle)
            shape.rotation = new Vector3(90f, 0f, 0f);

        if (r.drift.sqrMagnitude > 1e-6f)
        {
            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(r.drift.x);
            vel.y = new ParticleSystem.MinMaxCurve(r.drift.y);
            vel.z = new ParticleSystem.MinMaxCurve(r.drift.z);
        }

        if (r.noise > 0f)
        {
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = r.noise;
            noise.frequency = 1.4f;
            noise.scrollSpeed = 0.6f;
            noise.quality = ParticleSystemNoiseQuality.Low;
        }

        var col = ps.colorOverLifetime;
        col.enabled = true;
        var grad = new Gradient();
        float fadeIn = Mathf.Clamp(r.fadeIn, 0.001f, 0.9f);
        float fadeOut = Mathf.Clamp(r.fadeOut, fadeIn + 0.01f, 0.999f);
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(1f, fadeIn),
                new GradientAlphaKey(1f, fadeOut),
                new GradientAlphaKey(0f, 1f),
            });
        col.color = grad;

        if (!Mathf.Approximately(r.sizeEnd, 1f))
        {
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, Mathf.Max(0f, r.sizeEnd)));
        }

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        ElementCatalog cat = ElementCatalog.Instance;
        renderer.sharedMaterial = r.alphaBlend ? cat.particleAlpha : cat.particleAdditive;
        renderer.renderMode = r.stretch ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
        if (r.stretch)
        {
            renderer.velocityScale = r.stretchScale > 0f ? r.stretchScale : 0.06f;
            renderer.lengthScale = 1f;
        }
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        ps.Play(true);
        return ps;
    }

    /// <summary>1 回だけ撒いて消える粒（破片・火花など）。</summary>
    public static ParticleSystem Burst(string name, Vector3 worldPosition, Quaternion rotation, in Recipe r, int count, float destroyAfter = 3f)
    {
        var holder = new GameObject(name);
        holder.transform.SetPositionAndRotation(worldPosition, rotation);

        Recipe once = r;
        once.rate = 0f;
        once.burstInterval = 0f;
        ParticleSystem ps = Build(name + "_ps", holder.transform, Vector3.zero, once);
        var main = ps.main;
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        main.loop = false;
        main.duration = 0.1f;
        ps.Play(true);
        ps.Emit(Mathf.Max(1, count));
        Object.Destroy(holder, destroyAfter);
        return ps;
    }

    /// <summary>止めて、粒が消えきってから壊す。オーラを消すときにぶつ切りにしないため。</summary>
    public static void StopAndDestroy(GameObject root, float delay = 2.5f)
    {
        if (root == null)
            return;

        foreach (ParticleSystem ps in root.GetComponentsInChildren<ParticleSystem>(true))
            ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        foreach (ElementBoltFlicker bolt in root.GetComponentsInChildren<ElementBoltFlicker>(true))
            bolt.enabled = false;
        foreach (Light light in root.GetComponentsInChildren<Light>(true))
            light.enabled = false;

        Object.Destroy(root, delay);
    }

    /// <summary>出す・止める（点滅用）。粒は消さずに、新しく出すのだけ止める。</summary>
    public static void SetEmitting(GameObject root, bool emitting)
    {
        if (root == null)
            return;

        foreach (ParticleSystem ps in root.GetComponentsInChildren<ParticleSystem>(true))
        {
            var em = ps.emission;
            em.enabled = emitting;
        }
        foreach (ElementBoltFlicker bolt in root.GetComponentsInChildren<ElementBoltFlicker>(true))
            bolt.Suppressed = !emitting;
    }

    public static Color WithAlpha(Color c, float a) => new Color(c.r, c.g, c.b, a);

    // ── 破片のメッシュ（ゆがんだ八面体） ──────────────────────

    static Mesh s_shardMesh;

    public static Mesh ShardMesh
    {
        get
        {
            if (s_shardMesh != null)
                return s_shardMesh;

            Vector3[] p =
            {
                new Vector3(0f, 1f, 0f), new Vector3(0f, -0.8f, 0f),
                new Vector3(0.45f, 0.1f, 0f), new Vector3(-0.4f, -0.05f, 0.1f),
                new Vector3(0.05f, 0f, 0.38f), new Vector3(-0.05f, 0.08f, -0.42f),
            };
            int[] faces =
            {
                0, 2, 4, 0, 4, 3, 0, 3, 5, 0, 5, 2,
                1, 4, 2, 1, 3, 4, 1, 5, 3, 1, 2, 5,
            };
            var verts = new Vector3[faces.Length];
            var tris = new int[faces.Length];
            for (int i = 0; i < faces.Length; i++)
            {
                verts[i] = p[faces[i]] * 0.5f;
                tris[i] = i;
            }

            s_shardMesh = new Mesh { name = "ElementShard" };
            s_shardMesh.vertices = verts;
            s_shardMesh.triangles = tris;
            s_shardMesh.RecalculateNormals();
            s_shardMesh.RecalculateBounds();
            return s_shardMesh;
        }
    }
}
