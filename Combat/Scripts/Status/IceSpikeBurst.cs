using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 地面から突き出す氷の棘の群れ。氷槍の着弾点（予兆の輪）に生える。
///
/// 輪の中心ほど高く太い棘、外ほど低く外へ傾いた棘。床から 0.14 秒で突き上がり（棘ごとに中心から外へずらす）、
/// しばらく立ってから砕けて破片（<see cref="FrostShard"/>）を撒く。当たり判定は持たない（判定は弾の範囲ダメージ）。
/// 形は凍結の氷の塊と同じ作り（<see cref="FrostStatus.BuildCrystalPillarMesh"/>）。
/// 2026-10-03
/// </summary>
public sealed class IceSpikeBurst : MonoBehaviour
{
    struct Spike
    {
        public Transform t;
        public float height;
        public float radius;
        public float delay;
    }

    const float GrowSeconds = 0.14f;

    /// <summary>
    /// 着弾の氷の<b>型</b>。毎回ひとつ選ぶ。
    /// 以前は「中央に主柱 ＋ 2 重の輪」の一つの型で数値の幅も狭く、何度撃っても同じ絵に見えた。
    /// </summary>
    enum Archetype
    {
        /// <summary>中央に高い主柱（従来の型）。</summary>
        Spire,
        /// <summary>高い柱が 2〜3 本、中央からずれて寄り合う。</summary>
        Cluster,
        /// <summary>主柱なし。ほぼ同じ高さの柱が輪になって外へ反る。</summary>
        Crown,
        /// <summary>低く寝た棘が広く散り、中央だけ少し高い。</summary>
        Sprawl,
    }

    readonly List<Spike> _spikes = new List<Spike>();
    readonly List<Mesh> _meshes = new List<Mesh>();
    Material _material;
    float _radius;
    float _hold;
    float _age;
    AudioClip[] _shatterClips;
    float _shatterVolume;
    bool _shattered;

    // ── 発光・閃光・霜の輪（2026-10-04）──────────────────────────────
    /// <summary>生える瞬間の発光の倍率（材質の発光色に掛ける）。</summary>
    const float FlashPeakMultiplier = 2.6f;
    const float FlashDecaySeconds = 0.28f;
    /// <summary>立っている間の、ゆっくりした呼吸（明るさのゆらぎ）の大きさ。</summary>
    const float BreatheAmount = 0.12f;
    /// <summary>砕ける直前に、もう一度明るくなる長さ（秒）。</summary>
    const float PreShatterBoostSeconds = 0.14f;

    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    readonly List<Renderer> _renderers = new List<Renderer>();
    MaterialPropertyBlock _glowBlock;
    Color _baseEmission = new Color(0.35f, 0.95f, 1.6f, 1f);
    Light _flashLight;
    float _flashLightPeak;

    GameObject _ring;
    Renderer _ringRenderer;
    MaterialPropertyBlock _ringBlock;
    float _ringRadius;

    // ── 成長（同じ場所に撃ち続けると氷が大きくなる。2026-10-04）──────────
    /// <summary>この氷が砕けはじめる時刻（_age 基準）。育つたびに先へ延びる。</summary>
    float _shatterAt;
    /// <summary>最後に光った時刻（_age 基準）。育つたびにもう一度光る。</summary>
    float _flashAge;
    int _level;
    float _levelHeightScale = 1f;
    float _levelGirthScale = 1f;
    /// <summary>育った瞬間のぽこっとした膨らみ。すぐ 0 へ減衰する。</summary>
    float _pop;
    float _lastGrowSoundAt = -10f;

    /// <summary>これ以上は育たない（延命だけ）。</summary>
    const int MaxGrowthLevel = 5;
    /// <summary>1 段ごとに増える高さ・太さの割合。</summary>
    const float LevelHeightGain = 0.13f;
    const float LevelGirthGain = 0.08f;
    /// <summary>1 段ごとに増える棘の本数。</summary>
    const int ExtraSpikesPerLevel = 2;

    /// <summary>いま立っている氷。同じ場所へ撃ち込まれたとき、新しく作らず育てるために探す。</summary>
    static readonly List<IceSpikeBurst> s_live = new List<IceSpikeBurst>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => s_live.Clear();

    public static IceSpikeBurst Spawn(
        Vector3 groundPoint,
        float radius,
        Material material,
        int count,
        float holdSeconds,
        AudioClip[] riseClips,
        float riseVolume,
        AudioClip[] shatterClips,
        float shatterVolume,
        float frostRingRadius = 0f,
        Vector3 surfaceNormal = default)
    {
        if (material == null || radius <= 0.01f)
            return null;

        // 壁・天井（水平に近くない面）に当たったら、その面から面の向きへ生やす。
        // 床・坂・敵に当たったとき（面の向きが無い）は、これまでどおり真下の床から真上へ。
        Vector3 up = Vector3.up;
        Vector3 ground;
        if (surfaceNormal.sqrMagnitude > 1e-4f && Vector3.Dot(surfaceNormal.normalized, Vector3.up) < SurfaceUpThreshold)
        {
            up = surfaceNormal.normalized;
            ground = groundPoint;
        }
        else
        {
            ground = SnapToGround(groundPoint);
        }

        // 近くに立っている氷があれば、新しく作らず育てる（同じ所へ撃ち続けると、氷がどんどん大きくなる）。
        IceSpikeBurst standing = FindGrowable(ground, up, radius);
        if (standing != null)
        {
            standing.Grow(radius, frostRingRadius, riseClips, riseVolume, shatterClips, shatterVolume);
            return standing;
        }

        var go = new GameObject("IceSpikeBurst");
        // この氷の「上」は、生えている面の外向き。棘・光・輪・砕け方はすべてこの向きを基準に組む。
        go.transform.SetPositionAndRotation(ground, Quaternion.FromToRotation(Vector3.up, up));
        var burst = go.AddComponent<IceSpikeBurst>();
        s_live.Add(burst);
        burst.Build(radius, material, Mathf.Max(3, count), holdSeconds);
        burst._shatterClips = shatterClips;
        burst._shatterVolume = shatterVolume;
        // 範囲を地面に見せる霜の輪（0 なら出さない）。半径は範囲攻撃の半径そのもの ―― 輪 = 判定。
        burst.BuildRing(frostRingRadius);

        AudioClip rise = Pick(riseClips);
        if (rise != null && riseVolume > 0f)
            CombatOneShotAudio.PlayAtPoint(rise, go.transform.position, riseVolume, 0.92f, 1.08f);
        return burst;
    }

    /// <summary>
    /// 育てられる氷（その場に立っていて、まだ砕けはじめていない）のうち、最も近いもの。
    /// 近さは水平距離で見る（高さは床に揃えてあるので無関係）。
    /// </summary>
    /// <summary>これより床に近い向きの面（傾き約 45° まで）は「床」として扱い、真下の床から真上へ生やす。</summary>
    const float SurfaceUpThreshold = 0.7f;

    static IceSpikeBurst FindGrowable(Vector3 ground, Vector3 up, float radius)
    {
        s_live.RemoveAll(b => b == null || b._shattered);

        IceSpikeBurst best = null;
        float bestSqr = float.MaxValue;
        for (int i = 0; i < s_live.Count; i++)
        {
            IceSpikeBurst b = s_live[i];

            // 砕けはじめる直前のものは育てない（育てても、すぐ割れて「撃ったのに何も起きない」になる）。
            if (b._age >= b._shatterAt - 0.05f)
                continue;

            // 同じ面に生えている氷だけを育てる（壁へ撃って、床の氷が育つことは無い）。
            if (Vector3.Dot(b.transform.up, up) < 0.8f)
                continue;

            // 面の上での距離で見る（面からの高さは揃えてあるので無関係）。
            Vector3 d = Vector3.ProjectOnPlane(b.transform.position - ground, up);
            float reach = Mathf.Max(0.9f, 0.7f * Mathf.Max(radius, b._radius));
            float sqr = d.sqrMagnitude;
            if (sqr > reach * reach || sqr >= bestSqr)
                continue;

            bestSqr = sqr;
            best = b;
        }

        return best;
    }

    /// <summary>
    /// 同じ場所へもう一発。氷が一段育つ ―― 高さと太さが増し、棘が増え、ぽこっと膨らんでもう一度光り、
    /// 立っている時間が延びる。<see cref="MaxGrowthLevel"/> で頭打ち（それ以上は延命だけ）。
    ///
    /// <b>新しく作らず育てる理由。</b>連射のたびに氷を作ると、同じ場所に氷が何十個も重なって見た目が潰れ、
    /// 着弾のたびに重くなる。育てれば「撃ち続けるほど大きくなる」が絵になり、数も増えない。
    /// </summary>
    void Grow(
        float radius,
        float frostRingRadius,
        AudioClip[] riseClips,
        float riseVolume,
        AudioClip[] shatterClips,
        float shatterVolume)
    {
        bool leveledUp = _level < MaxGrowthLevel;
        if (leveledUp)
        {
            _level++;
            _levelHeightScale = 1f + LevelHeightGain * _level;
            _levelGirthScale = 1f + LevelGirthGain * _level;
            AddExtraSpikes(ExtraSpikesPerLevel);
        }

        // 立っている時間を延ばす。撃ち続けるあいだは割れない。
        _shatterAt = Mathf.Max(_shatterAt, _age + Mathf.Max(0.3f, _hold * 0.9f));
        _flashAge = _age;
        _pop = leveledUp ? 0.16f : 0.07f;

        // 後で砕けるときの音は、最後に撃った弾の設定を使う。
        if (shatterClips != null && shatterClips.Length > 0)
        {
            _shatterClips = shatterClips;
            _shatterVolume = shatterVolume;
        }

        // 大槍のように輪を持つ弾が後から来たら、輪を足す。
        if (_ring == null && frostRingRadius > 0.05f)
            BuildRing(frostRingRadius);

        // 育つたびに鳴らすと連射でうるさいので、間隔を空ける。育つほど低く重く。
        if (Time.time - _lastGrowSoundAt >= 0.14f)
        {
            AudioClip rise = Pick(riseClips);
            if (rise != null && riseVolume > 0f)
            {
                _lastGrowSoundAt = Time.time;
                float pitch = Mathf.Lerp(1.0f, 0.78f, (float)_level / MaxGrowthLevel);
                CombatOneShotAudio.PlayAtPoint(rise, transform.position, riseVolume * 0.7f, pitch * 0.96f, pitch * 1.04f);
            }
        }
    }

    /// <summary>育ったぶんの棘を足す。外側の輪に低めの棘を、ときどき高い 1 本を混ぜる。</summary>
    void AddExtraSpikes(int count)
    {
        var rng = new System.Random(UnityEngine.Random.Range(int.MinValue, int.MaxValue));
        float R() => (float)rng.NextDouble();

        for (int n = 0; n < count; n++)
        {
            float dist01 = Mathf.Lerp(0.15f, 0.95f, R());
            float angle = R() * Mathf.PI * 2f;
            bool tall = R() < 0.25f;
            float h = _radius * (tall ? Mathf.Lerp(1.0f, 1.5f, R()) : Mathf.Lerp(0.45f, 1.0f, R())) * (1f - dist01 * 0.35f);
            float r = _radius * Mathf.Lerp(0.12f, 0.22f, R());
            float tilt = Mathf.Lerp(8f, 36f, R()) * dist01;

            Vector3 dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            // 位置と傾きは、この氷の面（transform の上 = 面の外向き）を基準に組む。
            Vector3 pos = transform.TransformPoint(dir * (_radius * dist01) + Vector3.down * 0.05f);
            Quaternion rot = transform.rotation * Quaternion.AngleAxis(tilt, Vector3.Cross(Vector3.up, dir)) * Quaternion.Euler(0f, R() * 360f, 0f);

            Mesh mesh = FrostStatus.BuildCrystalPillarMesh(r, h, rng);
            _meshes.Add(mesh);
            var go = new GameObject("IceSpike");
            go.transform.SetParent(transform, false);
            go.transform.SetPositionAndRotation(pos, rot);
            go.transform.localScale = new Vector3(0.001f, 0.001f, 0.001f);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _material;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            _renderers.Add(mr);
            // 育った瞬間から、少しずつずらして生える。
            _spikes.Add(new Spike { t = go.transform, height = h, radius = r, delay = _age + 0.02f * n + dist01 * 0.05f });
        }
    }

    /// <summary>真下の床を探す（敵やプレイヤーの体は飛ばす ―― 敵の胸で砕けた槍でも、氷は足元の床から生える）。</summary>
    static Vector3 SnapToGround(Vector3 p)
    {
        RaycastHit[] hits = Physics.RaycastAll(p + Vector3.up * 0.6f, Vector3.down, 6f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        Vector3 found = p;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider c = hits[i].collider;
            if (c == null || c.GetComponentInParent<Health>() != null || c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic)
                continue;
            if (c is CharacterController)
                continue;
            if (hits[i].distance < best)
            {
                best = hits[i].distance;
                found = hits[i].point;
            }
        }
        return found;
    }

    void Build(float radius, Material material, int count, float holdSeconds)
    {
        _material = material;
        _radius = radius;
        _hold = Mathf.Max(0.1f, holdSeconds);
        _shatterAt = GrowSeconds + 0.07f + _hold;
        ReadBaseEmission(material);
        CreateFlashLight(radius);
        var rng = new System.Random(GetInstanceID() ^ (Time.frameCount * 7919));
        float R() => (float)rng.NextDouble();

        // 毎回の「型」を引く。型・本数・高さ・太さ・傾きの偏りをぜんぶ引き直すので、同じ氷が二度出ない。
        var archetype = (Archetype)rng.Next(4);
        count = Mathf.Clamp(Mathf.RoundToInt(count * Mathf.Lerp(0.75f, 1.3f, R())), 4, 32);
        float heightScale = Mathf.Lerp(0.8f, 1.25f, R());
        float girthScale = Mathf.Lerp(0.85f, 1.2f, R());

        // 傾きの偏り。4 割ほどの確率で、全体が一方向へ寄って突き上がる（斜めに生えた氷）。
        float leanYaw = R() * Mathf.PI * 2f;
        Vector3 leanDir = new Vector3(Mathf.Cos(leanYaw), 0f, Mathf.Sin(leanYaw));
        float leanBias = R() < 0.4f ? Mathf.Lerp(0.3f, 0.8f, R()) : 0f;

        int centers;
        switch (archetype)
        {
            case Archetype.Cluster: centers = 2 + rng.Next(2); break;   // 2〜3 本
            case Archetype.Crown: centers = 0; break;
            default: centers = 1; break;                                 // Spire / Sprawl
        }
        centers = Mathf.Min(centers, count);

        float angle0 = R() * Mathf.PI * 2f;
        for (int i = 0; i < count; i++)
        {
            float dist01;
            float h;
            float r;
            float tilt;
            float yaw = 0f;
            bool isCenter = i < centers;

            if (isCenter)
            {
                switch (archetype)
                {
                    case Archetype.Cluster:
                        dist01 = Mathf.Lerp(0.1f, 0.4f, R());
                        h = radius * Mathf.Lerp(1.0f, 1.55f, R());
                        r = radius * Mathf.Lerp(0.18f, 0.28f, R());
                        tilt = Mathf.Lerp(4f, 16f, R());
                        break;
                    case Archetype.Sprawl:
                        dist01 = R() * 0.25f;
                        h = radius * Mathf.Lerp(0.9f, 1.2f, R());
                        r = radius * Mathf.Lerp(0.2f, 0.26f, R());
                        tilt = Mathf.Lerp(6f, 20f, R());
                        break;
                    default: // Spire: 中心の主柱。いちばん高く太い。
                        dist01 = R() * 0.12f;
                        h = radius * Mathf.Lerp(1.35f, 1.6f, R());
                        r = radius * Mathf.Lerp(0.26f, 0.32f, R());
                        tilt = Mathf.Lerp(0f, 8f, R());
                        break;
                }
                yaw = R() * 360f;
            }
            else
            {
                int ringIndex = i - centers;
                int ringCount = Mathf.Max(1, count - centers);
                bool outer = ringIndex >= ringCount / 2;
                switch (archetype)
                {
                    case Archetype.Crown:
                        dist01 = Mathf.Lerp(0.45f, 0.85f, R());
                        h = radius * Mathf.Lerp(0.85f, 1.3f, R());
                        r = radius * Mathf.Lerp(0.15f, 0.22f, R());
                        tilt = Mathf.Lerp(16f, 32f, R());
                        break;
                    case Archetype.Sprawl:
                        dist01 = Mathf.Lerp(0.25f, 0.95f, R());
                        h = radius * Mathf.Lerp(0.3f, 0.8f, R()) * (1f - dist01 * 0.3f);
                        r = radius * Mathf.Lerp(0.1f, 0.18f, R());
                        tilt = Mathf.Lerp(30f, 56f, R());
                        break;
                    default: // Spire / Cluster: 内側の輪と外側の輪（外ほど低く・細く・外へ傾く）
                        dist01 = outer ? Mathf.Lerp(0.62f, 0.9f, R()) : Mathf.Lerp(0.3f, 0.55f, R());
                        h = radius * Mathf.Lerp(0.55f, 1.05f, R()) * (1f - dist01 * 0.45f);
                        r = radius * Mathf.Lerp(0.12f, 0.2f, R()) * (outer ? 0.85f : 1f);
                        tilt = Mathf.Lerp(14f, 38f, R()) * (outer ? 1.2f : 0.8f);
                        break;
                }
            }

            h *= heightScale;
            r *= girthScale;

            float a = angle0 + (i / (float)Mathf.Max(1, count - 1)) * Mathf.PI * 2f * 2f + R() * 0.5f;
            Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            // 位置と傾きは、この氷の面（transform の上 = 面の外向き）を基準に組む。壁でも天井でも、面から生える。
            Vector3 pos = transform.TransformPoint(dir * (radius * dist01) + Vector3.down * 0.05f);

            // 傾きの軸。偏りがあるときは、外向きではなく全体の向き（leanDir）へ寄せる。
            Vector3 tiltDir = leanBias > 0f ? Vector3.Slerp(dir, leanDir, leanBias).normalized : dir;
            Quaternion rot = transform.rotation * (isCenter
                ? Quaternion.AngleAxis(tilt * leanBias, Vector3.Cross(Vector3.up, leanDir))
                  * Quaternion.Euler((R() - 0.5f) * tilt, yaw, (R() - 0.5f) * tilt)
                : Quaternion.AngleAxis(tilt, Vector3.Cross(Vector3.up, tiltDir)) * Quaternion.Euler(0f, R() * 360f, 0f));

            Mesh mesh = FrostStatus.BuildCrystalPillarMesh(r, h, rng);
            _meshes.Add(mesh);
            var go = new GameObject("IceSpike");
            go.transform.SetParent(transform, false);
            go.transform.SetPositionAndRotation(pos, rot);
            go.transform.localScale = new Vector3(0.001f, 0.001f, 0.001f);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = material;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            _renderers.Add(mr);
            _spikes.Add(new Spike { t = go.transform, height = h, radius = r, delay = dist01 * 0.07f });
        }
    }

    void Update()
    {
        if (_shattered)
            return;

        _age += Time.deltaTime;
        _pop = _pop > 0.001f ? _pop * Mathf.Exp(-Time.deltaTime / 0.10f) : 0f;
        for (int i = 0; i < _spikes.Count; i++)
        {
            Spike s = _spikes[i];
            if (s.t == null)
                continue;
            float u = Mathf.Clamp01((_age - s.delay) / GrowSeconds);
            // 突き上げて少し行き過ぎてから戻る（ガツッと生える）。
            float y = u < 1f ? EaseOutBack(u) : 1f;
            float xz = Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(u * 1.6f));
            // 育ったぶん（段ごとの高さ・太さ）と、育った瞬間のぽこっとした膨らみを重ねる。
            float pop = 1f + _pop;
            s.t.localScale = new Vector3(
                xz * _levelGirthScale * pop,
                Mathf.Max(0.001f, y * _levelHeightScale * pop),
                xz * _levelGirthScale * pop);
        }

        UpdateGlow();
        UpdateRing();

        if (_age >= _shatterAt)
            Shatter();
    }

    /// <summary>材質の発光色を、閃光・呼吸の基準にする。発光色が空（黒）の材質は既定の青白を使う。</summary>
    void ReadBaseEmission(Material material)
    {
        if (material == null || !material.HasProperty(EmissionColorId))
            return;

        Color c = material.GetColor(EmissionColorId);
        if (c.maxColorComponent > 0.01f)
            _baseEmission = c;
    }

    /// <summary>
    /// 着弾の一瞬だけ周りを照らす点光源。氷が生える瞬間に「光った」と読めるようにする。
    /// 大きい範囲ほど明るく・遠くまで届く。影は出さない（安く済ませる）。
    /// </summary>
    void CreateFlashLight(float radius)
    {
        var lightObject = new GameObject("IceFlash");
        lightObject.transform.SetParent(transform, false);
        lightObject.transform.position = transform.position + transform.up * Mathf.Max(0.5f, radius * 0.45f);

        _flashLight = lightObject.AddComponent<Light>();
        _flashLight.type = LightType.Point;
        _flashLight.color = new Color(0.55f, 0.85f, 1f);
        _flashLight.range = Mathf.Max(3f, radius * 3.2f);
        _flashLight.shadows = LightShadows.None;
        _flashLight.intensity = 0f;
        _flashLightPeak = Mathf.Lerp(3f, 6f, Mathf.Clamp01((radius - 0.8f) / 1.6f));
    }

    /// <summary>
    /// 氷の発光。生える瞬間にぱっと光ってすぐ落ち着き、立っている間はゆっくり呼吸し、
    /// 砕ける直前にもう一度明るくなる。材質の発光色に倍率を掛けるだけなので、色は材質で決まる。
    /// </summary>
    void UpdateGlow()
    {
        float untilShatter = _shatterAt - _age;

        float sinceFlash = Mathf.Max(0f, _age - _flashAge);
        float flash = Mathf.Exp(-sinceFlash / FlashDecaySeconds) * (FlashPeakMultiplier - 1f);
        float breathe = 1f + BreatheAmount * Mathf.Sin(_age * 7f);
        float preShatter = untilShatter < PreShatterBoostSeconds
            ? Mathf.InverseLerp(PreShatterBoostSeconds, 0f, Mathf.Max(0f, untilShatter)) * 0.9f
            : 0f;
        float k = (1f + flash + preShatter) * breathe;

        if (_glowBlock == null)
            _glowBlock = new MaterialPropertyBlock();

        Color glow = _baseEmission * k;
        glow.a = 1f;
        for (int i = 0; i < _renderers.Count; i++)
        {
            Renderer r = _renderers[i];
            if (r == null)
                continue;
            r.GetPropertyBlock(_glowBlock);
            _glowBlock.SetColor(EmissionColorId, glow);
            r.SetPropertyBlock(_glowBlock);
        }

        if (_flashLight != null)
        {
            // 立ち上がりは瞬間（0.04 秒）、そこから指数で落ちる。立っている間は弱く残り、砕ける直前にまた強まる。
            float rise = Mathf.Clamp01(sinceFlash / 0.04f);
                float fade = Mathf.Exp(-Mathf.Max(0f, sinceFlash - 0.04f) / 0.22f);
            _flashLight.intensity = _flashLightPeak * (rise * fade + 0.10f * breathe + preShatter * 0.5f);
        }
    }

    /// <summary>
    /// 範囲攻撃の半径ぴったりの霜の輪を、地面に出す。
    /// 輪の縁 = 判定の縁（<b>輪 = 判定</b>）なので、「どこまで凍るか」が撃った瞬間に読める。
    /// </summary>
    void BuildRing(float radius)
    {
        if (radius <= 0.05f)
            return;

        _ringRadius = radius;

        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = "FrostRing";
        Collider col = go.GetComponent<Collider>();
        if (col != null)
            Destroy(col);

        go.transform.SetParent(transform, false);
        // 面に貼り付ける（床なら床、壁なら壁）。
        go.transform.position = transform.position + transform.up * 0.04f;
        go.transform.rotation = transform.rotation * Quaternion.Euler(90f, 0f, 0f);
        go.transform.localScale = new Vector3(0.001f, 0.001f, 1f);

        var mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = RingMaterial();
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;

        _ring = go;
        _ringRenderer = mr;
    }

    /// <summary>輪を勢いよく広げ（0.2 秒）、氷が立っている間はうっすら脈打たせ、砕ける前に薄れさせる。</summary>
    void UpdateRing()
    {
        if (_ring == null || _ringRenderer == null)
            return;

        float grow = Mathf.Clamp01(_age / 0.20f);
        float eased = 1f - Mathf.Pow(1f - grow, 3f);
        float diameter = _ringRadius * 2f * Mathf.Lerp(0.35f, 1f, eased);
        _ring.transform.localScale = new Vector3(diameter, diameter, 1f);

        float total = _shatterAt;
        float fadeOut = Mathf.Clamp01((total - _age) / Mathf.Max(0.2f, _hold * 0.6f));
        float alpha = Mathf.Clamp01(_age / 0.04f) * fadeOut * (0.85f + 0.15f * Mathf.Sin(_age * 9f));

        if (_ringBlock == null)
            _ringBlock = new MaterialPropertyBlock();
        _ringRenderer.GetPropertyBlock(_ringBlock);
        _ringBlock.SetColor(ColorId, new Color(0.65f, 0.92f, 1f, alpha));
        _ringRenderer.SetPropertyBlock(_ringBlock);
    }

    static Material s_ringMaterial;
    static Texture2D s_ringTexture;

    /// <summary>輪の材質。アルファ付きでそのまま透けて描ける Sprites/Default を使う（なければ URP のパーティクル）。</summary>
    static Material RingMaterial()
    {
        if (s_ringMaterial != null)
            return s_ringMaterial;

        if (s_ringTexture == null)
            s_ringTexture = BuildRingTexture();

        Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Particles/Unlit");
        s_ringMaterial = new Material(shader) { name = "FrostRing (runtime)", mainTexture = s_ringTexture };
        return s_ringMaterial;
    }

    /// <summary>
    /// 下端〜上端の間をなめらかに 0 → 1 へ立ち上げる（シェーダーの smoothstep と同じ）。
    /// Mathf.SmoothStep は「from〜to を t で補間する」関数で、意味が違う ―― 取り違えると輪が消える。
    /// </summary>
    static float Smooth(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    /// <summary>外縁にくっきりした輪、内側にうっすらした霜。縁（d≈1）が範囲の半径に当たる。</summary>
    static Texture2D BuildRingTexture()
    {
        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "FrostRingTex",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };

        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f;
                float dy = (y + 0.5f) / size * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);

                float ring = Smooth(0.80f, 0.93f, d) * (1f - Smooth(0.96f, 1.0f, d));
                float fill = (1f - Smooth(0f, 0.92f, d)) * 0.10f
                    + Smooth(0.5f, 0.9f, d) * 0.10f * (1f - Smooth(0.9f, 1f, d));

                byte a = (byte)(Mathf.Clamp01(ring + fill) * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, a);
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        return tex;
    }

    static float EaseOutBack(float u)
    {
        const float c1 = 1.9f;
        const float c3 = c1 + 1f;
        float x = u - 1f;
        return 1f + c3 * x * x * x + c1 * x * x;
    }

    void Shatter()
    {
        _shattered = true;
        AudioClip clip = Pick(_shatterClips);
        if (clip != null && _shatterVolume > 0f)
            CombatOneShotAudio.PlayAtPoint(clip, transform.position, _shatterVolume, 0.95f, 1.12f);

        var rng = new System.Random(GetInstanceID() ^ 0x5bd1e995);
        float R() => (float)rng.NextDouble();
        // 欠片が落ちる床。床に生えた氷はその高さ、壁・天井に生えた氷は真下の床。
        float floorY = transform.up.y > SurfaceUpThreshold ? transform.position.y : SnapToGround(transform.position).y;
        for (int i = 0; i < _spikes.Count; i++)
        {
            Spike s = _spikes[i];
            if (s.t == null)
                continue;
            int chunks = i == 0 ? 5 : 2;
            for (int k = 0; k < chunks; k++)
            {
                Vector3 pos = s.t.position + s.t.up * s.height * Mathf.Lerp(0.15f, 0.9f, R());
                float size = Mathf.Max(0.08f, s.radius * Mathf.Lerp(0.8f, 1.5f, R()));
                Mesh mesh = FrostStatus.BuildShardMesh(size, rng);
                var go = new GameObject("FrostShard");
                go.transform.SetPositionAndRotation(pos, Quaternion.Euler(R() * 360f, R() * 360f, R() * 360f));
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _material;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                // 面に沿って外へ、面から離れる向きへ弾ける（壁なら壁から、天井なら下へ）。
                Vector3 surfaceUp = transform.up;
                Vector3 outward = Vector3.ProjectOnPlane(pos - transform.position, surfaceUp);
                if (outward.sqrMagnitude < 1e-4f) outward = Vector3.ProjectOnPlane(new Vector3(R() - 0.5f, R() - 0.5f, R() - 0.5f), surfaceUp);
                outward.Normalize();
                Vector3 vel = outward * Mathf.Lerp(1.5f, 4.5f, R()) + surfaceUp * Mathf.Lerp(1.5f, 4.5f, R());
                Vector3 spin = new Vector3(R() - 0.5f, R() - 0.5f, R() - 0.5f) * 800f;
                go.AddComponent<FrostShard>().Init(vel, spin, floorY, Mathf.Lerp(0.7f, 1.2f, R()), mesh);
            }
            Destroy(s.t.gameObject);
        }
        _spikes.Clear();
        Destroy(gameObject, 0.1f);
    }

    void OnDestroy()
    {
        s_live.Remove(this);
        for (int i = 0; i < _meshes.Count; i++)
            if (_meshes[i] != null)
                Destroy(_meshes[i]);
        _meshes.Clear();
    }

    static AudioClip Pick(AudioClip[] list)
    {
        if (list == null || list.Length == 0)
            return null;
        return list[Random.Range(0, list.Length)];
    }
}
