using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 魔法壁が吸われたときの破片。<b>割れて一瞬弾け、真ん中から順に口へ吸い込まれる。</b>
///
/// 時間は実時間で進める ―― 吸った瞬間は世界がスローになるので、スケール時間だと破片が宙で止まって見える。
/// 行き先はドレインホールの口。口が畳まれたら手元へ。
/// </summary>
public sealed class MagicWallShatter : MonoBehaviour
{
    sealed class Shard
    {
        public Transform transform;
        public MeshRenderer renderer;
        public Vector3 velocity;
        public Vector3 spinAxis;
        public float spinSpeed;
        public float delay;
        public Vector3 startScale;
        public Vector3 suckStart;
        public bool sucking;
        public bool done;
        public float spiralPhase;
    }

    static readonly int PullId = Shader.PropertyToID("_Pull");
    static readonly int TilingId = Shader.PropertyToID("_Tiling");
    static readonly int AlphaId = Shader.PropertyToID("_Alpha");
    static readonly int EdgeWidthId = Shader.PropertyToID("_EdgeWidth");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int LineColorId = Shader.PropertyToID("_LineColor");
    static readonly int EdgeColorId = Shader.PropertyToID("_EdgeColor");

    /// <summary>削り切られて割れた（吸われていない）。破片は口へ行かず、飛び散って落ち、消える。</summary>
    bool _noSuck;
    const float BreakFallSeconds = 1.1f;
    static Mesh s_quad;

    readonly List<Shard> _shards = new List<Shard>();
    PlayerDrainHoleSkill _hole;
    Vector3 _mouth;
    float _burst;
    float _suck;
    float _age;
    MaterialPropertyBlock _block;

    /// <summary>
    /// 削り切られて割れた（2026-10-14）。破片は <paramref name="away"/> の側へ飛び散り、重さで落ちながら縮んで消える。
    /// 色は割れる直前の赤のまま。
    /// </summary>
    public static MagicWallShatter SpawnBreak(
        Transform wall, Vector2 size, Material material, float shardSize, Vector3 away,
        Color color, Color lineColor, Color edgeColor)
    {
        var go = new GameObject("MagicWallBreak");
        var fx = go.AddComponent<MagicWallShatter>();
        fx._noSuck = true;
        fx.Build(wall, size, material, shardSize, away, null, wall.position, 0f, 0.1f);
        for (int i = 0; i < fx._shards.Count; i++)
        {
            Shard sh = fx._shards[i];
            sh.velocity = sh.velocity * 1.6f + Vector3.up * Random.Range(0.5f, 2f);
            sh.renderer.GetPropertyBlock(fx._block);
            fx._block.SetColor(ColorId, color);
            fx._block.SetColor(LineColorId, lineColor);
            fx._block.SetColor(EdgeColorId, edgeColor);
            sh.renderer.SetPropertyBlock(fx._block);
        }
        return fx;
    }

    public static MagicWallShatter Spawn(
        Transform wall, Vector2 size, Material material, float shardSize, Vector3 toward,
        PlayerDrainHoleSkill hole, Vector3 mouth, float burstSeconds, float suckSeconds)
    {
        var go = new GameObject("MagicWallShatter");
        var fx = go.AddComponent<MagicWallShatter>();
        fx.Build(wall, size, material, shardSize, toward, hole, mouth, burstSeconds, suckSeconds);
        return fx;
    }

    void Build(
        Transform wall, Vector2 size, Material material, float shardSize, Vector3 toward,
        PlayerDrainHoleSkill hole, Vector3 mouth, float burstSeconds, float suckSeconds)
    {
        _hole = hole;
        _mouth = mouth;
        _burst = Mathf.Max(0f, burstSeconds);
        _suck = Mathf.Max(0.1f, suckSeconds);
        _block = new MaterialPropertyBlock();

        int cols = Mathf.Max(2, Mathf.RoundToInt(size.x / Mathf.Max(0.1f, shardSize)));
        int rows = Mathf.Max(2, Mathf.RoundToInt(size.y / Mathf.Max(0.1f, shardSize)));
        float cw = size.x / cols;
        float ch = size.y / rows;
        Vector2 center = new Vector2(0f, size.y * 0.5f);
        float maxDist = new Vector2(size.x * 0.5f, size.y * 0.5f).magnitude;

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                float lx = -size.x * 0.5f + (c + 0.5f) * cw + Random.Range(-0.18f, 0.18f) * cw;
                float ly = (r + 0.5f) * ch + Random.Range(-0.18f, 0.18f) * ch;

                var go = new GameObject("Shard");
                go.transform.SetParent(transform, false);
                go.transform.position = wall.TransformPoint(new Vector3(lx, ly, 0f));
                go.transform.rotation = wall.rotation * Quaternion.Euler(0f, 0f, Random.Range(-30f, 30f));
                float sx = cw * Random.Range(0.7f, 1.05f);
                float sy = ch * Random.Range(0.7f, 1.05f);
                go.transform.localScale = new Vector3(sx, sy, 1f);

                go.AddComponent<MeshFilter>().sharedMesh = Quad();
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = material;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;

                // 破片ごとに縁を光らせる（膜の紋様を、破片の大きさで描き直す）。
                mr.GetPropertyBlock(_block);
                _block.SetVector(TilingId, new Vector4(sx, sy, 0f, 0f));
                _block.SetFloat(PullId, 0.35f);
                _block.SetFloat(EdgeWidthId, Mathf.Min(sx, sy) * 0.18f);
                _block.SetFloat(AlphaId, 0.55f);
                mr.SetPropertyBlock(_block);

                Vector3 inPlane = wall.TransformDirection(new Vector3(lx - center.x, ly - center.y, 0f));
                float dist01 = Mathf.Clamp01(new Vector2(lx - center.x, ly - center.y).magnitude / maxDist);

                _shards.Add(new Shard
                {
                    transform = go.transform,
                    renderer = mr,
                    velocity = toward * Random.Range(1.2f, 3.2f) + inPlane.normalized * Random.Range(0.4f, 1.6f) + Vector3.up * Random.Range(0f, 0.8f),
                    spinAxis = Random.onUnitSphere,
                    spinSpeed = Random.Range(180f, 540f),
                    // 魔法陣のある真ん中から先に吸われ、外側の破片が後を追う。
                    delay = dist01 * 0.28f + Random.Range(0f, 0.07f),
                    startScale = go.transform.localScale,
                    spiralPhase = Random.Range(0f, Mathf.PI * 2f),
                });
            }
        }
    }

    Vector3 Target()
    {
        if (_hole != null)
        {
            if (_hole.IsNetActive)
                return _hole.CurrentBoxCenter;
            return _hole.HandWorldPosition;
        }

        return _mouth;
    }

    void Update()
    {
        float dt = GameplayWorldPause.DeltaTime;
        _age += dt;
        if (_noSuck)
        {
            TickBreak(dt);
            return;
        }
        Vector3 target = Target();
        bool any = false;

        for (int i = 0; i < _shards.Count; i++)
        {
            Shard s = _shards[i];
            if (s.done)
                continue;
            any = true;

            float suckAt = _burst + s.delay;
            if (_age < suckAt)
            {
                // 割れて弾ける。すぐ減速して、宙に浮いた破片になる。
                s.transform.position += s.velocity * dt;
                s.velocity *= Mathf.Max(0f, 1f - 4f * dt);
                s.transform.Rotate(s.spinAxis, s.spinSpeed * 0.3f * dt, Space.World);
                continue;
            }

            if (!s.sucking)
            {
                s.sucking = true;
                s.suckStart = s.transform.position;
            }

            float k = Mathf.Clamp01((_age - suckAt) / _suck);
            // 出だしはゆっくり、口に近づくほど速く（吸い込まれる加速）。
            float e = k * k * k;
            Vector3 pos = Vector3.LerpUnclamped(s.suckStart, target, e);

            // 口へ向かいながら渦を巻く。近づくほど小さく回る。
            Vector3 axis = (target - s.suckStart);
            if (axis.sqrMagnitude > 1e-4f)
            {
                Vector3 side = Vector3.Cross(axis.normalized, Vector3.up);
                if (side.sqrMagnitude < 1e-4f)
                    side = Vector3.right;
                side.Normalize();
                Vector3 up2 = Vector3.Cross(side, axis.normalized);
                float a = s.spiralPhase + k * 9f;
                float r = (1f - e) * 0.45f;
                pos += (side * Mathf.Cos(a) + up2 * Mathf.Sin(a)) * r;
            }

            s.transform.position = pos;
            s.transform.Rotate(s.spinAxis, s.spinSpeed * dt, Space.World);
            s.transform.localScale = s.startScale * Mathf.Lerp(1f, 0.08f, e);

            if (k >= 1f)
            {
                s.done = true;
                s.transform.gameObject.SetActive(false);
            }
        }

        if (!any || _age > _burst + _suck + 2f)
            Destroy(gameObject);
    }

    /// <summary>割れた破片: 飛び散り、落ち、回りながら縮んで消える。</summary>
    void TickBreak(float dt)
    {
        float fade = Mathf.Clamp01((_age - BreakFallSeconds * 0.45f) / (BreakFallSeconds * 0.55f));
        for (int i = 0; i < _shards.Count; i++)
        {
            Shard sh = _shards[i];
            if (sh.done)
                continue;
            sh.velocity += Vector3.down * 9f * dt;
            sh.velocity *= Mathf.Max(0f, 1f - 0.8f * dt);
            sh.transform.position += sh.velocity * dt;
            sh.transform.Rotate(sh.spinAxis, sh.spinSpeed * dt, Space.World);
            sh.transform.localScale = sh.startScale * Mathf.Lerp(1f, 0.05f, fade * fade);
        }

        if (_age >= BreakFallSeconds)
            Destroy(gameObject);
    }

    static Mesh Quad()
    {
        if (s_quad != null)
            return s_quad;

        s_quad = new Mesh { name = "MagicWallShardQuad" };
        s_quad.vertices = new[]
        {
            new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
            new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f),
        };
        s_quad.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
        s_quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        s_quad.RecalculateNormals();
        s_quad.RecalculateBounds();
        return s_quad;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => s_quad = null;
}
