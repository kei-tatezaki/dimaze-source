using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// マジャークの炎の髪の見た目（2026-10-17 v5）。本人 17:04「頭の炎が炎じゃなくてひょうたんに見える」→ 17:22「A と C で」。
    /// <para>
    /// 前の版は髪の塊のメッシュ（Cube.005）に炎の連番を貼っているだけで、輪郭がメッシュの形のまま見えていた。
    /// ここでは 2 つを重ねる。
    /// 1) 殻（DIMAZE/FlameHair）: 同じメッシュを、ノイズと高さとフレネルで削り、頂点を上へ「舌」ごとに伸ばす。根元の芯になる。
    /// 2) 舌（DIMAZE/FlameTongue）: 頭から雫型の炎を上へ出し続けるパーティクル。
    ///    大きい舌（少数・中央・長く）と小さい舌（多め・周り・短く）の 2 層で、同じ形が並ぶ「柵」に見えないようにする（A）。
    ///    ワールド空間で出すので、体が動くと炎が後ろへたなびく。寿命とともに下から削れて消える。
    /// 色は芯を白っぽいピンクの熱い色にして、縁へ向かって紫 → 深い紫（C）。
    /// </para>
    /// 外す（enabled = false）と元のマテリアルに戻り、舌も消える。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MajakFlameHairFx : MonoBehaviour
    {
        [Tooltip("炎の髪のメッシュ（Majak では Cube.005）。空なら名前で探す。")]
        public SkinnedMeshRenderer hair;
        public string hairRendererName = "Cube.005";

        public enum Style { Tongues, Card }
        [Tooltip("Card: 立ち絵の形を描いた 1 枚の炎（17:32「火はひとつにまとまっている」）。Tongues: 殻＋たくさんの舌（17:22 の版）。")]
        public Style style = Style.Card;

        [Header("カード（立ち絵の形の 1 つの炎）")]
        public Material cardMaterial;
        [Tooltip("炎の高さ（髪のメッシュの高さに対する比）。")]
        public float cardHeight = 1.25f;
        [Tooltip("幅 ÷ 高さ（テクスチャは 1:2）。")]
        public float cardAspect = 0.5f;
        [Tooltip("炎の根元を、髪の骨からどれだけ上に置くか（炎の高さに対する比）。")]
        public float cardBaseLift = -0.05f;
        [Tooltip("カメラから見て、頭の後ろへどれだけ下げるか（炎の高さに対する比）。顔に掛からないように。")]
        public float cardBack = 0.12f;
        [Tooltip("炎の向きを頭の傾きにどれだけ合わせるか（0 = いつも真上、1 = 頭と一緒に傾く）。")]
        [Range(0f, 1f)] public float followHeadTilt = 0.35f;
        [Tooltip("奥にもう 1 枚、少し大きく暗い炎を重ねて厚みを出す。")]
        public bool cardBackLayer = true;
        [Header("火の粉の切れ端（立ち絵の上に浮いている小さな炎）")]
        public bool wisps = true;
        public Material wispMaterial;
        [Min(0f)] public float wispRate = 4f;

        [Header("殻（メッシュを削る炎）")]
        public bool useShell = true;
        public Material shellMaterial;

        [Header("舌（パーティクル）")]
        public bool useTongues = true;
        public Material tongueMaterial;
        [Tooltip("舌を出す球の中心の骨。")]
        public string baseBoneName = "hair";
        [Tooltip("髪のメッシュの高さに対して、どこから出すか。")]
        public float emitHeight = 0.35f;

        [Header("大きい舌（中央・少数・長い）")]
        [Min(0f)] public float bigRate = 9f;
        public Vector2 bigLifetime = new Vector2(0.6f, 0.95f);
        public Vector2 bigSize = new Vector2(1.2f, 1.9f);
        [Min(0.5f)] public float bigAspect = 2.4f;
        public float bigRadius = 0.22f;
        public Vector2 bigRise = new Vector2(0.5f, 0.9f);

        [Header("小さい舌（周り・多め・短い）")]
        [Min(0f)] public float smallRate = 24f;
        public Vector2 smallLifetime = new Vector2(0.3f, 0.55f);
        public Vector2 smallSize = new Vector2(0.45f, 0.85f);
        [Min(0.5f)] public float smallAspect = 1.9f;
        public float smallRadius = 0.5f;
        public Vector2 smallRise = new Vector2(0.7f, 1.3f);

        [Header("咆哮で燃え上がる")]
        [Tooltip("Flare(1) のとき、舌の数と大きさをどれだけ増やすか。")]
        public float flareRateBoost = 1.6f;
        public float flareSizeBoost = 0.55f;

        Material originalMaterial, shellInstance;
        readonly List<ParticleSystem> systems = new List<ParticleSystem>();
        readonly List<float> baseRates = new List<float>();
        float flareUntil, flareAmount, flareSeconds = 1f;

        void Awake() => Resolve();

        void Resolve()
        {
            if (hair == null)
            {
                foreach (var r in GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (r.name == hairRendererName) { hair = r; break; }
            }
        }

        void OnEnable()
        {
            Resolve();
            if (hair == null) return;
            if (originalMaterial == null) originalMaterial = hair.sharedMaterial;
            if (style == Style.Card)
            {
                hair.forceRenderingOff = true; // 髪の塊のメッシュは描かない（Renderer の enabled は演出が使うので触らない）
                BuildCards();
                return;
            }
            if (useShell && shellMaterial != null)
            {
                if (shellInstance == null) { shellInstance = new Material(shellMaterial); shellInstance.name = shellMaterial.name + " (runtime)"; }
                hair.sharedMaterial = shellInstance;
            }
            if (useTongues && tongueMaterial != null) BuildTongues();
        }

        void OnDisable()
        {
            if (hair != null) hair.forceRenderingOff = false;
            foreach (var c in cards) { if (c.go != null) Destroy(c.go); if (c.mat != null) Destroy(c.mat); }
            if (wispSystem != null) { Destroy(wispSystem.gameObject); wispSystem = null; }
            cards.Clear();
            if (hair != null && originalMaterial != null) hair.sharedMaterial = originalMaterial;
            foreach (var ps in systems) if (ps != null) Destroy(ps.gameObject);
            systems.Clear(); baseRates.Clear();
        }

        void OnDestroy()
        {
            if (shellInstance != null) Destroy(shellInstance);
        }

        /// <summary>咆哮などで一時的に炎を強める（amount 1 で最大）。</summary>
        public void Flare(float amount, float seconds)
        {
            flareAmount = Mathf.Max(flareAmount, amount);
            flareSeconds = Mathf.Max(0.1f, seconds);
            flareUntil = Time.time + seconds;
        }

        void Update()
        {
            float k = 0f;
            if (Time.time < flareUntil)
            {
                float left = flareUntil - Time.time;
                // 一気に燃え上がり、最後の 40% でゆっくり戻る
                k = flareAmount * Mathf.Clamp01(left / (flareSeconds * 0.4f));
            }
            else flareAmount = 0f;
            if (shellInstance != null) shellInstance.SetFloat("_Flare", k);
            currentFlare = k;
            if (systems.Count == 0) return;
            // 髪が隠れている間（ゲートの面の奥など）は舌も出さない
            bool show = hair != null && hair.enabled && hair.gameObject.activeInHierarchy;
            for (int i = 0; i < systems.Count; i++)
            {
                var ps = systems[i];
                if (ps == null) continue;
                var em = ps.emission;
                if (em.enabled != show) { em.enabled = show; if (!show) ps.Clear(true); }
                if (!show) continue;
                em.rateOverTimeMultiplier = baseRates[i] * (1f + k * flareRateBoost);
                var main = ps.main;
                main.startSizeMultiplier = 1f + k * flareSizeBoost;
            }
        }

        /// <summary>舌を作る（作業用の見本撮りからも呼ぶ）。最初の 1 本を返す。</summary>
        public ParticleSystem BuildTongues()
        {
            if (systems.Count > 0) return systems[0];
            Resolve();
            if (hair == null || tongueMaterial == null) return null;
            Transform root = null;
            foreach (var t in GetComponentsInChildren<Transform>(true)) if (t.name == baseBoneName) { root = t; break; }
            if (root == null) root = hair.transform;
            // 大きさの基準は髪のメッシュの大きさ（Majak の素の大きさで 1）
            float s = Mathf.Max(0.05f, hair.bounds.extents.y / 1.2f);
            Vector3 at = root.position + Vector3.up * hair.bounds.extents.y * emitHeight;
            // 大きい舌を後ろ（先に描く）、小さい舌を前に
            Make("FlameTongues_Big", root, at, s, bigRate, bigLifetime, bigSize, bigAspect, bigRadius, bigRise, 0.25f, -1f);
            Make("FlameTongues_Small", root, at, s, smallRate, smallLifetime, smallSize, smallAspect, smallRadius, smallRise, 0.4f, -2f);
            return systems.Count > 0 ? systems[0] : null;
        }

        void Make(string name, Transform root, Vector3 at, float s, float rate, Vector2 life, Vector2 size, float aspect, float radius, Vector2 rise, float wobble, float fudge)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.transform.rotation = Quaternion.identity;
            go.transform.position = at;
            go.layer = hair.gameObject.layer;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true; main.duration = 1f; main.playOnAwake = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
            main.startSpeed = 0f;
            main.startSize3D = true;
            main.startSizeX = new ParticleSystem.MinMaxCurve(size.x * s * 0.6f, size.y * s * 0.6f);
            main.startSizeY = new ParticleSystem.MinMaxCurve(size.x * s * 0.6f * aspect, size.y * s * 0.6f * aspect);
            main.startSizeZ = 1f;
            main.startRotation = new ParticleSystem.MinMaxCurve(-0.1f, 0.1f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Local; // 親（骨）の拡大率は無視する（FBX の骨は 100 倍などになっている）
            main.maxParticles = 120;
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = radius * s;
            shape.radiusThickness = 0.7f;
            shape.scale = new Vector3(1f, 0.5f, 1f);
            var em = ps.emission; em.rateOverTime = rate;
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-0.12f * s, 0.12f * s);
            vel.y = new ParticleSystem.MinMaxCurve(rise.x * s, rise.y * s);
            vel.z = new ParticleSystem.MinMaxCurve(-0.12f * s, 0.12f * s);
            var noise = ps.noise; noise.enabled = true; noise.strength = wobble * s; noise.frequency = 1.1f; noise.scrollSpeed = 0.8f; noise.quality = ParticleSystemNoiseQuality.Medium;
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.75f, 0.5f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sz = ps.sizeOverLifetime; sz.enabled = true; sz.separateAxes = true;
            sz.x = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 0.55f), new Keyframe(0.3f, 1f), new Keyframe(1, 0.4f)));
            sz.y = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 0.45f), new Keyframe(0.35f, 1f), new Keyframe(1, 1.25f)));
            sz.z = 1f;
            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = tongueMaterial;
            pr.renderMode = ParticleSystemRenderMode.VerticalBillboard;
            pr.sortingFudge = fudge;
            pr.SetActiveVertexStreams(new List<ParticleSystemVertexStream>
            {
                ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Color,
                ParticleSystemVertexStream.UV, ParticleSystemVertexStream.StableRandomXY
            });
            ps.Play();
            systems.Add(ps);
            baseRates.Add(rate);
        }

        /// <summary>作業用の見本撮り: 作った舌をすべて返す。</summary>
        public IReadOnlyList<ParticleSystem> Systems => systems;

        // ------------------------------------------------------------------ カード式
        struct Card { public GameObject go; public Material mat; public float scale; public float back; }
        readonly List<Card> cards = new List<Card>();
        float currentFlare, cardH, hairSize;
        Transform cardBase, headBone;

        void BuildCards()
        {
            if (cards.Count > 0 || cardMaterial == null) return;
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name == baseBoneName) cardBase = t;
                if (t.name == "head") headBone = t;
            }
            if (cardBase == null) cardBase = hair.transform;
            hairSize = Mathf.Max(0.1f, hair.bounds.size.y);
            cardH = hairSize * cardHeight;
            Mesh mesh = GridQuad(3, 10);
            if (cardBackLayer) AddCard("FlameCard_Back", mesh, 1.12f, 0.06f, 0.85f, 0.73f, new Color(0.8f, 0.75f, 0.95f, 1f));
            AddCard("FlameCard_Front", mesh, 1f, 0f, 1f, 0f, Color.white);
            if (wisps && wispMaterial != null) BuildWisps();
        }

        void AddCard(string name, Mesh mesh, float scale, float back, float alpha, float phase, Color tint)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.layer = hair.gameObject.layer;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            var m = new Material(cardMaterial) { name = cardMaterial.name + " (" + name + ")" };
            m.SetFloat("_Alpha", alpha);
            m.SetFloat("_Phase", phase);
            if (tint != Color.white)
            {
                m.SetColor("_CoreColor", m.GetColor("_CoreColor") * tint);
                m.SetColor("_MidColor", m.GetColor("_MidColor") * tint);
                m.renderQueue = cardMaterial.renderQueue - 1; // 奥の 1 枚を先に描く
            }
            mr.sharedMaterial = m;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            cards.Add(new Card { go = go, mat = m, scale = scale, back = back });
        }

        /// <summary>0..1 の UV を持つ、縦に細かく割った板（根元が原点、上へ 1）。頂点を揺らすため。</summary>
        static Mesh GridQuad(int nx, int ny)
        {
            var m = new Mesh { name = "FlameCardGrid" };
            var vs = new List<Vector3>(); var uvs = new List<Vector2>(); var tris = new List<int>();
            for (int y = 0; y <= ny; y++)
                for (int x = 0; x <= nx; x++)
                {
                    float u = x / (float)nx, v = y / (float)ny;
                    vs.Add(new Vector3(u - 0.5f, v, 0f)); uvs.Add(new Vector2(u, v));
                }
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    int i = y * (nx + 1) + x;
                    tris.Add(i); tris.Add(i + nx + 1); tris.Add(i + 1);
                    tris.Add(i + 1); tris.Add(i + nx + 1); tris.Add(i + nx + 2);
                }
            m.SetVertices(vs); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
            m.bounds = new Bounds(new Vector3(0, 0.5f, 0), new Vector3(1.5f, 1.5f, 0.5f));
            return m;
        }

        void LateUpdate()
        {
            if (cards.Count == 0) return;
            var cam = Camera.main;
            if (cam != null) PlaceCards(cam.transform.position);
        }

        /// <summary>炎の板をカメラへ向けて頭の上に置く（作業用の見本撮りからも呼ぶ）。</summary>
        public void PlaceCards(Vector3 camPos)
        {
            bool show = hair != null && hair.enabled && hair.gameObject.activeInHierarchy;
            cardH = hairSize * cardHeight;
            Vector3 headUp = headBone != null ? headBone.up : Vector3.up;
            // FBX の骨の up が頭の上を向くとは限らないので、上向き成分の方を使う
            if (Vector3.Dot(headUp, Vector3.up) < 0f) headUp = -headUp;
            Vector3 up = Vector3.Slerp(Vector3.up, headUp, followHeadTilt).normalized;
            Vector3 basePos = cardBase.position + up * cardH * cardBaseLift;
            Vector3 toCam = camPos - basePos; toCam -= up * Vector3.Dot(toCam, up);
            if (toCam.sqrMagnitude < 1e-4f) toCam = transform.forward;
            Quaternion rot = Quaternion.LookRotation(-toCam.normalized, up);
            float flareScale = 1f + currentFlare * 0.28f;
            foreach (var c in cards)
            {
                if (c.go == null) continue;
                var mr = c.go.GetComponent<MeshRenderer>();
                mr.enabled = show;
                c.go.transform.SetPositionAndRotation(basePos - toCam.normalized * cardH * (cardBack + c.back), rot);
                float h = cardH * c.scale * flareScale;
                // 親の拡大率を打ち消して、世界の大きさで置く
                Vector3 ps = transform.lossyScale;
                c.go.transform.localScale = new Vector3(h * cardAspect / Mathf.Max(1e-4f, ps.x), h / Mathf.Max(1e-4f, ps.y), 1f / Mathf.Max(1e-4f, ps.z));
                c.mat.SetFloat("_Flare", currentFlare);
            }
            if (wispSystem != null)
            {
                wispSystem.transform.position = basePos + up * cardH * 0.75f - toCam.normalized * cardH * cardBack;
                var em = wispSystem.emission;
                if (em.enabled != show) { em.enabled = show; if (!show) wispSystem.Clear(true); }
                em.rateOverTimeMultiplier = wispRate * (1f + currentFlare * 2f);
            }
        }

        ParticleSystem wispSystem;

        void BuildWisps()
        {
            var go = new GameObject("FlameWisps");
            go.transform.SetParent(transform, false);
            go.layer = hair.gameObject.layer;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            float s = cardH;
            var main = ps.main;
            main.loop = true; main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 0.9f);
            main.startSpeed = 0f;
            main.startSize3D = true;
            main.startSizeX = new ParticleSystem.MinMaxCurve(0.05f * s, 0.1f * s);
            main.startSizeY = new ParticleSystem.MinMaxCurve(0.1f * s, 0.2f * s);
            main.startSizeZ = 1f;
            main.startRotation = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Local;
            main.maxParticles = 24;
            var shape = ps.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = 0.18f * s; shape.scale = new Vector3(1f, 0.4f, 0.6f);
            var em = ps.emission; em.rateOverTime = wispRate;
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-0.08f * s, 0.08f * s);
            vel.y = new ParticleSystem.MinMaxCurve(0.35f * s, 0.6f * s);
            vel.z = new ParticleSystem.MinMaxCurve(-0.08f * s, 0.08f * s);
            var noise = ps.noise; noise.enabled = true; noise.strength = 0.15f * s; noise.frequency = 1.4f;
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.5f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 0.6f), new Keyframe(0.3f, 1f), new Keyframe(1, 0.3f)));
            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = wispMaterial;
            pr.renderMode = ParticleSystemRenderMode.VerticalBillboard;
            pr.SetActiveVertexStreams(new List<ParticleSystemVertexStream>
            {
                ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Color,
                ParticleSystemVertexStream.UV, ParticleSystemVertexStream.StableRandomXY
            });
            ps.Play();
            wispSystem = ps;
        }

        /// <summary>作業用の見本撮り: カードを作り、指定のマテリアル設定を当てる。</summary>
        public void MockBuildCards() { Resolve(); if (hair != null) { hair.forceRenderingOff = true; BuildCards(); } }
        public IReadOnlyList<Material> CardMaterials { get { var l = new List<Material>(); foreach (var c in cards) l.Add(c.mat); return l; } }
        public ParticleSystem WispSystem => wispSystem;
    }
}
