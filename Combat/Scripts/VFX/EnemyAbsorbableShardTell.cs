using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 「この攻撃は渦で飲める」を伝える吸引シャード。
///
/// <b>4-8 が課していた宿題がこれ。</b>
/// 飲める物を魔力に絞ったが、どれが魔力なのかは<b>飛んでくるまで分からなかった</b>。
/// 突進は素通りしてヘドロは飲める、という区別がプレイヤーの側に一切見えないので、
/// ルールとしては正しいのに、遊んでいる側からは理不尽にしか見えない。
///
/// <b>なぜ「集まる」ではなく「吸い込まれる」なのか。</b>
/// 敵が力を溜める絵は普通、外から光が集まってくる。だがそれだと
/// 「敵が強い技を出す」しか言えない ―― どの技にも使える汎用の溜めになってしまう。
/// この技が伝えたいのは強さではなく<b>渦と同じ性質を持っていること</b>なので、
/// 破片が渦を巻きながら1点へ落ちていく、という<b>ドレインホールと同じ動き</b>にする。
/// 同じ動きを見せられた物同士は、プレイヤーの中で勝手に結びつく。
/// 説明文を出すより確実で、しかも言語を持たない。
///
/// <b>手で付けて回らない。</b>
/// この予告は <see cref="EnemySkillRewardOnDeath"/> ―― つまり
/// 「その攻撃が奪えるか」を実際に判定している場所から自動で出す。
/// 攻撃ごとにチェックボックスを置くと、必ずどこかで付け忘れて
/// <b>飲めるのに予告が出ない攻撃</b>が生まれ、そのぶんだけルールが嘘になる。
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemyAbsorbableShardTell : MonoBehaviour
{
    /// <summary>破片1つぶんの状態。GameObject ごとに部品を持たせると数が出たとき重い。</summary>
    struct Shard
    {
        public Transform Body;
        public Vector3 StartOffset;
        public Vector3 SwirlAxis;
        public Vector3 SpinAxis;
        public float SpinSpeed;
        public float BornAt;
        public float Life;
        public float Scale;
    }

    const int MaxShards = 48;

    Transform _anchor;
    Vector3 _localOffset;
    Color _color;
    AudioClip _clip;
    float _clipVolume;
    float _clipInterval;
    float _nextClipAt;
    Material _material;
    Mesh _mesh;
    readonly List<Shard> _shards = new();
    float _nextSpawnAt;
    bool _emitting = true;

    float _spawnInterval = 0.055f;
    float _spawnRadius = 1.9f;
    float _travelSeconds = 0.5f;
    float _shardLength = 0.22f;

    /// <summary>
    /// 予告を始める。既に出ていれば作り直さずそのまま使う。
    /// </summary>
    /// <param name="anchor">吸い込まれる先。敵の胸元あたりを指す Transform。</param>
    /// <param name="localOffset">anchor からのずれ（m）。顔や手の位置へ寄せるのに使う。</param>
    public static EnemyAbsorbableShardTell Begin(
        Transform anchor, Vector3 localOffset, Color color,
        AudioClip clip = null, float clipVolume = 0.35f, float clipInterval = 0.5f,
        float spawnRadius = -1f, float spawnInterval = -1f)
    {
        if (anchor == null)
            return null;

        var tell = anchor.GetComponentInChildren<EnemyAbsorbableShardTell>(true);
        if (tell == null)
        {
            var go = new GameObject("AbsorbableShardTell");
            go.transform.SetParent(anchor, false);
            tell = go.AddComponent<EnemyAbsorbableShardTell>();
            tell.Setup(anchor, localOffset, color);
        }

        // 敵の体（大きい）と飛んでいる弾（小さい）では、湧かせる範囲が違う。
        // 弾に体と同じ 1.9m を使うと、破片が弾から遠すぎて別の物に見える。
        if (spawnRadius > 0f)
            tell._spawnRadius = spawnRadius;
        if (spawnInterval > 0f)
            tell._spawnInterval = spawnInterval;

        tell._clip = clip;
        tell._clipVolume = clipVolume;
        tell._clipInterval = Mathf.Max(0.1f, clipInterval);
        tell._emitting = true;
        return tell;
    }

    /// <summary>
    /// 予告を止める。<b>その場で消さない。</b>
    /// 発生だけ止めて、既に飛んでいる破片は最後まで吸い込ませる ――
    /// 途中で全部消すと、詠唱が中断された瞬間に画面から光が突然抜けて、
    /// 何が起きたのか分からない一瞬ができる。
    /// </summary>
    public static void End(Transform anchor)
    {
        if (anchor == null)
            return;

        var tell = anchor.GetComponentInChildren<EnemyAbsorbableShardTell>(true);
        if (tell != null)
            tell._emitting = false;
    }

    void Setup(Transform anchor, Vector3 localOffset, Color color)
    {
        _anchor = anchor;
        _localOffset = localOffset;
        _color = color;

        _mesh = BuildShardMesh();
        _material = BuildMaterial(color);
    }

    Vector3 CenterWorld =>
        _anchor != null ? _anchor.TransformPoint(_localOffset) : transform.position;

    void Update()
    {
        if (_emitting && Time.time >= _nextSpawnAt && _shards.Count < MaxShards)
        {
            _nextSpawnAt = Time.time + _spawnInterval;
            SpawnShard();
        }

        // 音は破片1つごとではなく、間隔を空けて薄く鳴らす。
        // 破片ごとに鳴らすと、毎秒18発の粒が重なって砂嵐になる。
        // <b>詠唱音より必ず下に置くこと。</b>前に出ると、何の技かより
        // 「何か吸い込まれている」のほうが目立って、予告として読めなくなる。
        if (_emitting && _clip != null && Time.time >= _nextClipAt)
        {
            _nextClipAt = Time.time + _clipInterval;
            CombatOneShotAudio.PlayAtPoint(_clip, CenterWorld, _clipVolume, 0.92f, 1.08f);
        }

        TickShards();

        // 発生が止まって、飛んでいる破片も尽きたら自分を畳む。
        if (!_emitting && _shards.Count == 0)
            Destroy(gameObject);
    }

    void SpawnShard()
    {
        var go = new GameObject("Shard");
        go.transform.SetParent(transform, false);

        var filter = go.AddComponent<MeshFilter>();
        filter.sharedMesh = _mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = _material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        // 湧く位置は球の表面から。ただし<b>下からは湧かせない</b> ――
        // 床から生えてくると、吸い込まれる破片ではなく地面のエフェクトに見える。
        Vector3 dir = Random.onUnitSphere;
        if (dir.y < -0.15f)
            dir.y = -dir.y;

        float scale = Random.Range(0.7f, 1.35f);

        _shards.Add(new Shard
        {
            Body = go.transform,
            StartOffset = dir * (_spawnRadius * Random.Range(0.75f, 1.15f)),

            // 渦を巻かせる軸。まっすぐ落とすと「集まる」になり、
            // 巻きが入って初めて「吸い込まれる」になる。
            SwirlAxis = Random.onUnitSphere,
            SpinAxis = Random.onUnitSphere,
            SpinSpeed = Random.Range(180f, 520f) * (Random.value < 0.5f ? -1f : 1f),
            BornAt = Time.time,
            Life = _travelSeconds * Random.Range(0.85f, 1.2f),
            Scale = scale,
        });
    }

    void TickShards()
    {
        Vector3 center = CenterWorld;

        for (int i = _shards.Count - 1; i >= 0; i--)
        {
            Shard s = _shards[i];
            if (s.Body == null)
            {
                _shards.RemoveAt(i);
                continue;
            }

            float u = (Time.time - s.BornAt) / s.Life;
            if (u >= 1f)
            {
                Destroy(s.Body.gameObject);
                _shards.RemoveAt(i);
                continue;
            }

            // 終わりに向かって<b>速くなる</b>。等速で寄ると「運ばれている」に見える。
            // 加速して最後に消えるから、引きずり込まれたと読める。
            float eased = u * u * u;
            float radius = 1f - eased;

            // 巻き。落ちるほど角速度が上がるのは、渦の芯ほど速いのと同じ理屈。
            float swirl = Mathf.Lerp(0f, 420f, eased);
            Vector3 offset = Quaternion.AngleAxis(swirl, s.SwirlAxis) * s.StartOffset * radius;

            s.Body.position = center + offset;
            s.Body.rotation = Quaternion.AngleAxis((Time.time - s.BornAt) * s.SpinSpeed, s.SpinAxis);

            // 芯に近づくほど細く長く。伸びると「引っ張られている」が形で出る。
            float shrink = Mathf.Clamp01(1f - eased * 0.85f);
            s.Body.localScale = new Vector3(
                s.Scale * shrink,
                s.Scale * shrink,
                s.Scale * Mathf.Lerp(1f, 1.8f, eased));

            _shards[i] = s;
        }
    }

    void OnDestroy()
    {
        // 実行時に作った物は自分で片付ける。戦闘のたびに漏らさない。
        if (_material != null)
            Destroy(_material);
        if (_mesh != null)
            Destroy(_mesh);
    }

    /// <summary>
    /// 破片1枚。<b>丸くしない。</b>
    /// 球や点にすると煙や光の粒に見えて、砕けた物には読めない。
    /// 尖った細長い四面体にすると、小さくても「かけら」として読まれる。
    /// </summary>
    static Mesh BuildShardMesh()
    {
        var mesh = new Mesh { name = "AbsorbShard" };

        const float w = 0.03f;
        const float h = 0.045f;
        const float len = 0.22f;

        var vertices = new[]
        {
            new Vector3(0f, 0f, len * 0.5f),      // 先端
            new Vector3(-w, -h * 0.3f, -len * 0.5f),
            new Vector3(w, -h * 0.3f, -len * 0.5f),
            new Vector3(0f, h, -len * 0.35f),
        };

        var triangles = new[]
        {
            0, 1, 2,
            0, 2, 3,
            0, 3, 1,
            1, 3, 2,
        };

        mesh.vertices = vertices;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static Material BuildMaterial(Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
            ?? Shader.Find("Universal Render Pipeline/Lit")
            ?? Shader.Find("Sprites/Default");

        var mat = new Material(shader);

        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", color);

        // ダンジョンのブルームはしきい値 1.35。ここを超えないと一度も滲まない。
        if (mat.HasProperty("_EmissionColor"))
        {
            mat.SetColor("_EmissionColor", color * 4.5f);
            mat.EnableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }

        // 加算で重ねる。暗いダンジョンで、重なるほど芯が明るくなるのが狙い。
        mat.SetFloat("_Surface", 1f);
        mat.SetFloat("_Blend", 1f);
        mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        mat.SetFloat("_ZWrite", 0f);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = (int)RenderQueue.Transparent;

        return mat;
    }
}
