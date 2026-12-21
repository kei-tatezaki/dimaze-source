using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 重い着地・殻の火花など「物理の衝撃」のエフェクト（2026-10-21）。
///
/// 本人「着地の時のエフェクトは痛そうにしたいから、マジャークの着地みたいな作り方にしよう」。
/// マジャークの登場の着地（DungeonBossRoomDirector.OneTakeV2.V2Landing）と同じ作り方を、小さい敵でも使えるように切り出した:
///   床のひび（しばらく残って消える）＋ひびの奥が一瞬熱く光る＋床を走る輪＋飛び散る石＋砂ぼこり＋砂粒＋重ねた音
///
/// 色の決まり: 物理（吸えない）なので、魔力の青緑・風の刃は使わない。土・石・火花の色だけ。
/// </summary>
public sealed class HeavyImpactFx : MonoBehaviour
{
    [System.Serializable]
    public sealed class Settings
    {
        [Header("床のひび")]
        public Material crackMaterial;
        public Material crackGlowMaterial;
        [Min(0.1f)] public float crackSize = 3.6f;
        [Min(0f)] public float crackHoldSeconds = 4f;
        [Min(0.05f)] public float crackFadeSeconds = 2f;
        public Color crackGlowColor = new Color(3f, 1.1f, 0.35f, 1f);
        [Min(0f)] public float crackGlowSeconds = 0.6f;

        [Header("床を走る輪")]
        public Material ringMaterial;
        [Min(0.1f)] public float ringRadius = 3.2f;
        [Min(0.05f)] public float ringSeconds = 0.35f;
        public Color ringColor = new Color(2.2f, 1.6f, 1.15f, 1f);

        [Header("立ち上がるトゲ（カービィの叩きつけのような、着地点から斜め上へ伸びる薄いトゲ）")]
        public Material spikeMaterial;
        [Min(0)] public int spikeCount = 14;
        [Min(0.1f)] public float spikeLength = 1.5f;
        [Min(0.01f)] public float spikeWidth = 0.26f;
        [Tooltip("真上からの傾き（度）の範囲。")]
        public Vector2 spikeTilt = new Vector2(28f, 62f);
        public Color spikeColor = new Color(3f, 2.3f, 1.4f, 1f);
        [Min(0)] public int innerSpikeCount = 8;
        [Min(0.05f)] public float innerSpikeLength = 0.85f;
        public Color innerSpikeColor = new Color(4f, 3.8f, 3.2f, 1f);
        [Min(0.05f)] public float spikeSeconds = 0.24f;

        [Header("飛び散る石")]
        public Material rockMaterial;
        [Min(0)] public int rockCount = 9;
        public Vector2 rockSize = new Vector2(0.05f, 0.16f);
        public Vector2 rockSpeed = new Vector2(3.5f, 7.5f);

        [Header("砂ぼこり")]
        public GameObject dustPuffPrefab;
        [Min(0)] public int dustPuffCount = 7;
        public Color dustColor = new Color(0.62f, 0.55f, 0.46f, 0.8f);
        [Min(0.05f)] public float dustScale = 0.7f;
        public Material grainMaterial;
        [Min(0)] public int grainCount = 60;

        [Header("音")]
        public AudioClip impactClip;
        public AudioClip heavyClip;
        public AudioClip debrisClip;
        [Range(0f, 1f)] public float volume = 0.9f;

        [Header("揺れ")]
        [Min(0f)] public float shakeAmplitude = 0.5f;
        [Min(0f)] public float shakeRadius = 9f;
    }

    static HeavyImpactFx s_runner;

    static HeavyImpactFx Runner
    {
        get
        {
            if (s_runner == null)
            {
                var go = new GameObject("HeavyImpactFx");
                s_runner = go.AddComponent<HeavyImpactFx>();
            }
            return s_runner;
        }
    }

    /// <summary>重い着地。<paramref name="ignoreRoot"/> は床の高さを測るときに除くもの（着地した本人）。</summary>
    public static void PlayLanding(Vector3 at, Settings s, Transform ignoreRoot = null)
    {
        if (s == null)
            return;
        Vector3 floor = FindFloor(at, ignoreRoot);

        if (s.crackMaterial != null)
        {
            GameObject c = Quad("HeavyImpactCrack", s.crackMaterial, Color.white);
            c.transform.position = floor + Vector3.up * 0.04f;
            c.transform.rotation = Quaternion.Euler(90f, Random.Range(0f, 360f), 0f);
            c.transform.localScale = Vector3.one * s.crackSize;
            Runner.StartCoroutine(CoFadeQuad(c, 1f, s.crackHoldSeconds, s.crackFadeSeconds));
            if (s.crackGlowMaterial != null && s.crackGlowSeconds > 0f)
            {
                GameObject g = Quad("HeavyImpactCrackGlow", s.crackGlowMaterial, s.crackGlowColor);
                g.transform.SetPositionAndRotation(c.transform.position + Vector3.up * 0.01f, c.transform.rotation);
                g.transform.localScale = c.transform.localScale;
                Runner.StartCoroutine(CoCoolGlow(g, s.crackGlowColor, s.crackGlowSeconds));
            }
        }

        if (s.ringMaterial != null)
            Runner.StartCoroutine(CoRing(floor + Vector3.up * 0.07f, s));

        if (s.spikeMaterial != null)
        {
            // 外側: 長く寝たトゲ／内側: 短く立った白いトゲ。立体に見えるよう、トゲは十字の板にする
            if (s.spikeCount > 0)
                Runner.StartCoroutine(CoSpikes(floor + Vector3.up * 0.05f, s.spikeMaterial, s.spikeCount, s.spikeLength, s.spikeWidth, s.spikeTilt, s.spikeColor, s.spikeSeconds));
            if (s.innerSpikeCount > 0)
                Runner.StartCoroutine(CoSpikes(floor + Vector3.up * 0.05f, s.spikeMaterial, s.innerSpikeCount, s.innerSpikeLength, s.spikeWidth * 0.8f,
                    new Vector2(s.spikeTilt.x * 0.35f, s.spikeTilt.x), s.innerSpikeColor, s.spikeSeconds * 0.8f));
        }

        if (s.rockCount > 0)
            SpawnRocks(floor + Vector3.up * 0.25f, Vector3.up * 0.75f, s.rockCount, s.rockSize, s.rockSpeed, s.rockMaterial, Color.white, 1f, 2.5f);

        if (s.dustPuffPrefab != null && s.dustPuffCount > 0)
        {
            for (int i = 0; i < s.dustPuffCount; i++)
            {
                float a = (i + Random.value * 0.5f) / s.dustPuffCount * Mathf.PI * 2f;
                Vector3 off = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * s.ringRadius * Random.Range(0.25f, 0.5f);
                DustPuff(floor + off + Vector3.up * 0.1f, s.dustPuffPrefab, s.dustColor, s.dustScale * Random.Range(0.8f, 1.2f));
            }
        }

        if (s.grainMaterial != null && s.grainCount > 0)
            GrainBurst(floor + Vector3.up * 0.1f, s.grainMaterial, s.dustColor, s.grainCount, s.ringRadius * 0.3f);

        Play(s.impactClip, floor, s.volume);
        Play(s.heavyClip, floor, s.volume * 0.75f);
        if (s.debrisClip != null)
            Runner.StartCoroutine(CoDelayedSfx(s.debrisClip, floor, s.volume * 0.55f, 0.25f));

        if (s.shakeAmplitude > 0f)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null)
            {
                float d = Vector3.Distance(p.transform.position, floor);
                if (d < s.shakeRadius)
                    GameplayCameraShake.Impulse(s.shakeAmplitude * Mathf.Lerp(1f, 0.35f, d / s.shakeRadius), 0.3f, 28f, 1.2f);
            }
        }
    }

    /// <summary>金属の火花（剣を弾いたとき）。</summary>
    public static void Sparks(Vector3 at, Vector3 normal, Material mat, int count, Color color)
    {
        if (mat == null || count <= 0)
            return;
        var go = new GameObject("HeavyImpactSparks");
        go.transform.position = at;
        go.transform.rotation = Quaternion.LookRotation(normal.sqrMagnitude > 1e-4f ? normal : Vector3.up);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 0.15f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.15f, 0.4f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(3f, 9f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);
        main.startColor = color;
        main.gravityModifier = 1.4f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Cone;
        sh.angle = 55f;
        sh.radius = 0.05f;
        var pr = go.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = mat;
        pr.renderMode = ParticleSystemRenderMode.Stretch;
        pr.velocityScale = 0.05f;
        pr.lengthScale = 2f;
        ps.Play();
        Destroy(go, 1.2f);
    }

    /// <summary>飛び散る破片（石・殻）。</summary>
    public static void SpawnRocks(Vector3 at, Vector3 baseDir, int count, Vector2 size, Vector2 speed, Material mat, Color tint, float spread, float life)
    {
        int ignore = LayerMask.NameToLayer("Ignore Raycast");
        for (int i = 0; i < count; i++)
        {
            GameObject r = GameObject.CreatePrimitive(PrimitiveType.Cube);
            r.name = "HeavyImpactRock";
            if (ignore >= 0)
                r.layer = ignore;
            float s = Random.Range(size.x, size.y);
            r.transform.localScale = new Vector3(s, s * Random.Range(0.5f, 0.9f), s * Random.Range(0.6f, 1f));
            r.transform.position = at + Random.insideUnitSphere * 0.25f * spread;
            r.transform.rotation = Random.rotation;
            var mr = r.GetComponent<MeshRenderer>();
            if (mat != null)
                mr.sharedMaterial = mat;
            if (tint != Color.white)
            {
                var mpb = new MaterialPropertyBlock();
                mpb.SetColor("_BaseColor", tint);
                mpb.SetColor("_Color", tint);
                mr.SetPropertyBlock(mpb);
            }
            mr.shadowCastingMode = ShadowCastingMode.On;
            var rb = r.AddComponent<Rigidbody>();
            rb.mass = s * 10f;
            Vector3 d = (baseDir + Random.insideUnitSphere * 0.55f * spread).normalized;
            rb.linearVelocity = d * Random.Range(speed.x, speed.y);
            rb.angularVelocity = Random.insideUnitSphere * 12f;
            Destroy(r, life + Random.Range(0f, 0.8f));
        }
    }

    /// <summary>砂ぼこりの塊（煙のプレハブの色を土色にして出す）。</summary>
    public static void DustPuff(Vector3 at, GameObject prefab, Color color, float scale)
    {
        if (prefab == null)
            return;
        GameObject g = Instantiate(prefab, at, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
        g.transform.localScale *= scale;
        foreach (ParticleSystem ps in g.GetComponentsInChildren<ParticleSystem>(true))
        {
            var main = ps.main;
            main.startColor = color;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
        }
        Destroy(g, 3f);
    }

    /// <summary>細かい砂粒が跳ねる。</summary>
    public static void GrainBurst(Vector3 at, Material mat, Color color, int count, float radius)
    {
        if (mat == null || count <= 0)
            return;
        var go = new GameObject("HeavyImpactGrain");
        go.transform.position = at;
        go.transform.rotation = Quaternion.LookRotation(Vector3.up);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 0.1f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.1f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 5.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.06f);
        main.startColor = color;
        main.gravityModifier = 1.3f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Cone;
        sh.angle = 50f;
        sh.radius = Mathf.Max(0.05f, radius);
        var pr = go.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = mat;
        pr.renderMode = ParticleSystemRenderMode.Stretch;
        pr.velocityScale = 0.04f;
        pr.lengthScale = 1.5f;
        ps.Play();
        Destroy(go, 2f);
    }

    public static void Play(AudioClip clip, Vector3 at, float volume)
    {
        if (clip != null)
            GameSfx.PlayAtPoint(clip, at + Vector3.up * 0.5f, volume);
    }

    static Vector3 FindFloor(Vector3 at, Transform ignoreRoot)
    {
        Vector3 floor = at;
        float bestY = float.MinValue;
        foreach (RaycastHit hit in Physics.RaycastAll(at + Vector3.up * 2f, Vector3.down, 5f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (ignoreRoot != null && hit.collider.transform.IsChildOf(ignoreRoot)) continue;
            if (hit.collider.GetComponentInParent<CharacterController>() != null) continue;
            if (hit.collider.attachedRigidbody != null) continue;
            if (hit.point.y > bestY && hit.point.y < at.y + 1f) bestY = hit.point.y;
        }
        if (bestY > float.MinValue)
            floor.y = bestY;
        return floor;
    }

    static GameObject Quad(string name, Material mat, Color color)
    {
        GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        q.name = name;
        Destroy(q.GetComponent<Collider>());
        var r = q.GetComponent<MeshRenderer>();
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        if (mat != null)
        {
            var m = new Material(mat);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            r.sharedMaterial = m;
        }
        return q;
    }

    static void SetQuadColor(GameObject q, Color c)
    {
        if (q == null) return;
        var r = q.GetComponent<MeshRenderer>();
        if (r != null && r.sharedMaterial != null && r.sharedMaterial.HasProperty("_BaseColor"))
            r.sharedMaterial.SetColor("_BaseColor", c);
    }

    static void DestroyQuad(GameObject q)
    {
        if (q == null) return;
        var r = q.GetComponent<MeshRenderer>();
        if (r != null && r.sharedMaterial != null) Destroy(r.sharedMaterial);
        Destroy(q);
    }

    static IEnumerator CoFadeQuad(GameObject q, float alpha, float wait, float fade)
    {
        if (q == null) yield break;
        var r = q.GetComponent<MeshRenderer>();
        Color c = r.sharedMaterial.HasProperty("_BaseColor") ? r.sharedMaterial.GetColor("_BaseColor") : Color.white;
        yield return new WaitForSeconds(wait);
        float t = 0f;
        while (q != null && t < fade)
        {
            t += Time.deltaTime;
            c.a = alpha * (1f - t / fade);
            SetQuadColor(q, c);
            yield return null;
        }
        DestroyQuad(q);
    }

    static IEnumerator CoCoolGlow(GameObject g, Color c, float seconds)
    {
        float t = 0f;
        while (g != null && t < seconds)
        {
            t += Time.deltaTime;
            float k = Mathf.Pow(1f - t / seconds, 2f);
            Color cc = c * k; cc.a = k;
            SetQuadColor(g, cc);
            yield return null;
        }
        DestroyQuad(g);
    }

    static IEnumerator CoRing(Vector3 at, Settings s)
    {
        GameObject ring = Quad("HeavyImpactRing", s.ringMaterial, s.ringColor);
        ring.transform.position = at;
        ring.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        float t = 0f, dur = s.ringSeconds;
        while (ring != null && t < dur)
        {
            t += Time.deltaTime;
            float u = t / dur;
            float k = 1f - (1f - u) * (1f - u) * (1f - u);
            ring.transform.localScale = Vector3.one * Mathf.Lerp(0.4f, s.ringRadius * 2f, k);
            Color c = s.ringColor; c.a = Mathf.Clamp01((1f - u) * 1.3f);
            SetQuadColor(ring, c);
            yield return null;
        }
        DestroyQuad(ring);
    }

    static Mesh s_spikeMesh;

    /// <summary>十字に組んだ細い三角（根元 幅1・高さ1）。どの向きから見ても薄くなりすぎない。</summary>
    static Mesh SpikeMesh
    {
        get
        {
            if (s_spikeMesh != null)
                return s_spikeMesh;
            var m = new Mesh { name = "HeavyImpactSpike" };
            m.vertices = new[]
            {
                new Vector3(-0.5f, 0f, 0f), new Vector3(0.5f, 0f, 0f), new Vector3(0f, 1f, 0f),
                new Vector3(0f, 0f, -0.5f), new Vector3(0f, 0f, 0.5f), new Vector3(0f, 1f, 0f),
            };
            // 根元は少し薄く、先へ向かって明るい（先が鋭く見える）
            var c0 = new Color(1f, 1f, 1f, 0.55f);
            var c1 = new Color(1f, 1f, 1f, 1f);
            m.colors = new[] { c0, c0, c1, c0, c0, c1 };
            m.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 1f), new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 1f) };
            m.triangles = new[] { 0, 2, 1, 0, 1, 2, 3, 5, 4, 3, 4, 5 };
            m.RecalculateBounds();
            s_spikeMesh = m;
            return m;
        }
    }

    static IEnumerator CoSpikes(Vector3 at, Material baseMat, int count, float length, float width, Vector2 tilt, Color color, float seconds)
    {
        var mat = new Material(baseMat);
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", null);
        if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
        var spikes = new Transform[count];
        var lens = new float[count];
        float phase = Random.value * Mathf.PI * 2f;
        for (int i = 0; i < count; i++)
        {
            var go = new GameObject("HeavyImpactSpike");
            go.AddComponent<MeshFilter>().sharedMesh = SpikeMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            float yaw = phase + (i + Random.Range(-0.3f, 0.3f)) / count * Mathf.PI * 2f;
            Vector3 outward = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw));
            float tl = Random.Range(tilt.x, tilt.y);
            Vector3 dir = Quaternion.AngleAxis(tl, Vector3.Cross(Vector3.up, outward)) * Vector3.up;
            go.transform.position = at + outward * 0.15f;
            go.transform.rotation = Quaternion.FromToRotation(Vector3.up, dir) * Quaternion.AngleAxis(Random.Range(0f, 90f), Vector3.up);
            go.transform.localScale = Vector3.zero;
            spikes[i] = go.transform;
            lens[i] = length * Random.Range(0.65f, 1.15f);
        }

        float t = 0f;
        while (t < seconds)
        {
            t += Time.deltaTime;
            float u = Mathf.Clamp01(t / seconds);
            float grow = 1f - Mathf.Pow(1f - Mathf.Clamp01(t / 0.05f), 3f); // 0.05 秒で一気に伸びる
            float len = grow * (1f + 0.15f * u);
            float w = width * (1f - Mathf.Pow(u, 1.4f));                    // だんだん細くなって消える
            for (int i = 0; i < count; i++)
                if (spikes[i] != null)
                    spikes[i].localScale = new Vector3(w, lens[i] * len, w);
            Color c = color; c.a = 1f - u * u;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", c);
            yield return null;
        }
        for (int i = 0; i < count; i++)
            if (spikes[i] != null)
                Destroy(spikes[i].gameObject);
        Destroy(mat);
    }

    static IEnumerator CoDelayedSfx(AudioClip clip, Vector3 at, float volume, float delay)
    {
        yield return new WaitForSeconds(delay);
        Play(clip, at, volume);
    }
}
