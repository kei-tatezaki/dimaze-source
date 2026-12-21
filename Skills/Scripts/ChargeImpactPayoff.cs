using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 長押しで溜めた魔法の「撃った瞬間」と「着弾」の手応え（2026-10-14 自分「デカくなればなるほど、撃った後の余波とか明るさが気持ちよく」）。
///
/// 段階（注いだストックの数）に比例して強くする。上限は無い（無限に溜められる）ので、揺れ・止める長さだけは頭打ちにする。
/// <list type="bullet">
/// <item>1〜2: 今までどおり（光と揺れが少し）</item>
/// <item>3〜4: 地面を走る衝撃の輪・強い光・画面の揺れ・ヒットストップ</item>
/// <item>5〜: 一瞬だけ画面を白く・短いスロー・遅れて届く低い「ドン」</item>
/// </list>
/// </summary>
public static class ChargeImpactPayoff
{
    public const int ShockwaveLevel = 3;
    public const int FinisherLevel = 5;

    static Material s_ringMaterial;
    static Material s_flashMaterial;
    static bool s_materialsResolved;

    /// <summary>撃った瞬間。手元が光り、カメラが少し押される。必殺の段階では一瞬だけ止めてから放つ。</summary>
    public static void PlayRelease(Vector3 position, int level, Color color)
    {
        if (level < ShockwaveLevel)
            return;

        float k = level - ShockwaveLevel + 1;
        ChargePayoffRunner.Ensure().FlashLight(position, color, 5f + 3f * k, 3f + 0.8f * k, 0.22f);
        GameplayCameraShake.Impulse(Mathf.Min(0.35f, 0.05f + 0.03f * k), 0.2f, 18f, Mathf.Min(2.5f, 0.6f + 0.3f * k));
        if (level >= FinisherLevel)
            GameplayHitStop.Play(0.09f, 0.05f);
    }

    /// <summary>着弾。段階に比例して光・揺れ・止める長さを増やし、段階しだいで衝撃の輪・閃光・スロー・遅れた低音を足す。</summary>
    public static void PlayImpact(Vector3 position, int level, float radius, Color color, AudioClip lowBoom)
    {
        level = Mathf.Max(1, level);
        float k = level - 1;
        radius = Mathf.Max(0.5f, radius);

        // 光: 段階が上がるほど強く、遠くまで、長く。
        ChargePayoffRunner.Ensure().FlashLight(
            position + Vector3.up * 0.4f, color,
            6f + 5f * k,
            radius * 2.5f + 3f + 1.2f * k,
            Mathf.Min(1.4f, 0.3f + 0.08f * k));

        // 揺れ: 比例。頭打ちあり（画面が読めなくなるので）。
        GameplayCameraShake.Impulse(
            Mathf.Min(0.9f, 0.04f + 0.05f * k),
            Mathf.Min(0.9f, 0.22f + 0.06f * k),
            22f,
            Mathf.Min(4f, 0.6f + 0.4f * k));

        if (level >= ShockwaveLevel)
        {
            // 止める: 3 段から。長いほど重い。
            GameplayHitStop.Play(Mathf.Min(0.16f, 0.04f + 0.02f * (level - ShockwaveLevel)), 0.04f);

            // 地面を走る衝撃の輪（床に寝かせる）。
            ResolveMaterials();
            Vector3 ground = position;
            if (Physics.Raycast(position + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                ground = hit.point + Vector3.up * 0.05f;
            DrainHoleAbsorbShockwave.Spawn(
                s_ringMaterial, s_flashMaterial, ground,
                Quaternion.LookRotation(Vector3.up, Vector3.forward),
                color, radius * (2.2f + 0.25f * k), 0.35f + 0.04f * k, radius * 1.6f);
        }

        if (level >= FinisherLevel)
        {
            // 必殺: 画面を一瞬白く → 短いスロー → 遅れて届く低い音。
            ChargePayoffRunner.Ensure().ScreenFlash(color, Mathf.Min(0.85f, 0.45f + 0.05f * (level - FinisherLevel)), 0.22f);
            CombatHitStop.Request(Mathf.Min(0.6f, 0.3f + 0.04f * (level - FinisherLevel)), 0.3f, 0.2f);
            if (lowBoom != null)
                ChargePayoffRunner.Ensure().PlayDelayed(lowBoom, position, 0.9f, 0.68f, 0.18f);
        }
    }

    static void ResolveMaterials()
    {
        if (s_materialsResolved)
            return;
        s_materialsResolved = true;
        PlayerDrainHoleSkill hole = Object.FindFirstObjectByType<PlayerDrainHoleSkill>();
        if (hole == null)
            return;
        s_ringMaterial = hole.AbsorbShockwaveRingMaterial;
        s_flashMaterial = hole.AbsorbShockwaveFlashMaterial;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_ringMaterial = null;
        s_flashMaterial = null;
        s_materialsResolved = false;
    }
}

/// <summary>余波の光・画面の閃光・遅れた音を、実時間で動かす係（ヒットストップ中でも止まらない）。</summary>
public sealed class ChargePayoffRunner : MonoBehaviour
{
    static ChargePayoffRunner s_instance;
    Image _flash;

    public static ChargePayoffRunner Ensure()
    {
        if (s_instance != null)
            return s_instance;
        var go = new GameObject("ChargePayoffRunner");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<ChargePayoffRunner>();
        return s_instance;
    }

    public void FlashLight(Vector3 position, Color color, float intensity, float range, float seconds) =>
        StartCoroutine(CoLight(position, color, intensity, range, seconds));

    IEnumerator CoLight(Vector3 position, Color color, float intensity, float range, float seconds)
    {
        var go = new GameObject("ChargePayoffLight");
        go.transform.position = position;
        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = color;
        light.range = range;
        light.intensity = intensity;
        light.shadows = LightShadows.None;
        float t = 0f;
        while (t < seconds)
        {
            t += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(t / seconds);
            light.intensity = intensity * (1f - u) * (1f - u);
            yield return null;
        }
        Destroy(go);
    }

    public void ScreenFlash(Color color, float alpha, float seconds) =>
        StartCoroutine(CoScreenFlash(color, alpha, seconds));

    IEnumerator CoScreenFlash(Color color, float alpha, float seconds)
    {
        if (_flash == null)
        {
            var canvasGo = new GameObject("ChargePayoffFlash", typeof(Canvas));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 30000;
            var imageGo = new GameObject("Flash", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            imageGo.transform.SetParent(canvasGo.transform, false);
            var rect = imageGo.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            _flash = imageGo.GetComponent<Image>();
            _flash.raycastTarget = false;
        }

        // 白に寄せた色（真っ白だと色が抜けるので、魔法の色を少しだけ残す）。
        Color c = Color.Lerp(Color.white, color, 0.25f);
        float t = 0f;
        while (t < seconds)
        {
            t += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(t / seconds);
            c.a = alpha * (1f - u) * (1f - u);
            _flash.color = c;
            yield return null;
        }
        c.a = 0f;
        _flash.color = c;
    }

    public void PlayDelayed(AudioClip clip, Vector3 position, float volume, float pitch, float delaySeconds) =>
        StartCoroutine(CoDelayed(clip, position, volume, pitch, delaySeconds));

    IEnumerator CoDelayed(AudioClip clip, Vector3 position, float volume, float pitch, float delaySeconds)
    {
        float t = 0f;
        while (t < delaySeconds)
        {
            t += Time.unscaledDeltaTime;
            yield return null;
        }
        var go = new GameObject("ChargePayoffBoom");
        go.transform.position = position;
        var source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.volume = volume;
        source.pitch = pitch;
        source.spatialBlend = 0.3f;
        source.Play();
        Destroy(go, clip.length / Mathf.Max(0.1f, pitch) + 0.2f);
    }
}

/// <summary>
/// その場に残って爆発し続ける火球（2026-10-14 自分「すぐに爆発して消えるんじゃなくて、その場に爆発しながら残って範囲ダメージを与え続ける」）。
/// tickSeconds ごとに輪の中の敵へダメージを与え、輪の中のどこかで小さな爆発を起こす。
/// </summary>
public sealed class LingeringExplosion : MonoBehaviour
{
    Transform _owner;
    float _radius;
    float _tickDamage;
    float _tickSeconds;
    float _endsAt;
    float _nextTickAt;
    GameObject _burstPrefab;
    float _burstScale;
    Light _light;
    float _lightIntensity;
    Transform _dome;
    MeshRenderer _domeRenderer;
    MaterialPropertyBlock _mpb;
    float _startedAt;
    float _duration;
    int _tickCount;
    bool _visualOnly;

    /// <summary>
    /// 見た目と音だけの炎のドーム（10/16）。敵のファイアボールの着弾に使う ―― プレイヤーの火球と同じ絵にするため。
    /// 持続ダメージは与えない（敵の弾のダメージは弾の直撃と範囲で済ませている）。
    /// </summary>
    public static LingeringExplosion SpawnVisualOnly(
        Vector3 position, float radius, float durationSeconds, GameObject burstPrefab, float burstScale, Color color,
        Material domeMaterial, AudioClip loopClip, AudioClip igniteClip, float audioVolume)
    {
        LingeringExplosion e = Spawn(position, null, radius, 0.05f, 1f, durationSeconds, burstPrefab, burstScale, color,
            domeMaterial, default, loopClip, igniteClip, audioVolume);
        if (e != null)
            e._visualOnly = true;
        return e;
    }
    static readonly int FadeId = Shader.PropertyToID("_Fade");

    public static LingeringExplosion Spawn(
        Vector3 position, Transform owner, float radius, float tickDamage, float tickSeconds, float durationSeconds,
        GameObject burstPrefab, float burstScale, Color color, Material domeMaterial = null, Vector3 surfaceNormal = default,
        AudioClip loopClip = null, AudioClip igniteClip = null, float audioVolume = 0.8f)
    {
        // 壁・天井に当たったら、当たった所を中心に、面から生えるドームにする（2026-10-14 自分「壁に当てた時も炎と同じように、
        // 当たったとこを中心に」）。床や敵・空中で当たったときは、足元の床で燃え続ける。
        Quaternion rotation = Quaternion.identity;
        bool onWall = surfaceNormal.sqrMagnitude > 1e-6f && Vector3.Dot(surfaceNormal.normalized, Vector3.up) < 0.6f;
        if (onWall)
        {
            rotation = Quaternion.FromToRotation(Vector3.up, surfaceNormal.normalized);
            position += surfaceNormal.normalized * 0.05f;
        }
        else if (Physics.Raycast(position + Vector3.up * 0.3f, Vector3.down, out RaycastHit hit, 8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            position = hit.point + Vector3.up * 0.1f;
        }

        var go = new GameObject("LingeringExplosion");
        go.transform.SetPositionAndRotation(position, rotation);
        var e = go.AddComponent<LingeringExplosion>();
        e._owner = owner != null ? owner.root : null;
        e._radius = Mathf.Max(0.3f, radius);
        e._tickDamage = Mathf.Max(0.05f, tickDamage);
        e._tickSeconds = Mathf.Max(0.08f, tickSeconds);
        e._endsAt = Time.time + Mathf.Max(0.1f, durationSeconds);
        e._nextTickAt = Time.time + e._tickSeconds;
        e._burstPrefab = burstPrefab;
        e._burstScale = Mathf.Max(0.1f, burstScale);
        e._light = go.AddComponent<Light>();
        e._light.type = LightType.Point;
        e._light.color = color;
        e._light.range = e._radius * 3f + 2f;
        e._lightIntensity = 3f + e._radius * 1.5f;
        e._light.intensity = e._lightIntensity;
        e._light.shadows = LightShadows.None;
        e._startedAt = Time.time;
        e._duration = Mathf.Max(0.1f, durationSeconds);
        e.StartAudio(loopClip, igniteClip, audioVolume, e._duration);
        if (domeMaterial != null)
        {
            // 炎のドーム（ワンピースの炎帝のように、着弾した所に半球の炎が燃え続ける）。球の下半分は床に埋まる。
            GameObject dome = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dome.name = "FireDome";
            Object.Destroy(dome.GetComponent<Collider>());
            dome.transform.SetParent(go.transform, false);
            e._dome = dome.transform;
            e._domeRenderer = dome.GetComponent<MeshRenderer>();
            e._domeRenderer.sharedMaterial = domeMaterial;
            e._domeRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            e._domeRenderer.receiveShadows = false;
            e._mpb = new MaterialPropertyBlock();
            e._dome.localScale = Vector3.zero;
        }
        return e;
    }

    // 燃えている間の音（2026-10-14 自分「ドームが出てる時に音をつけたい」）。
    // 点火のボウッ（一度だけ）と、燃え続けるゴォォ（ループ）。大きいドームほど低く、大きく鳴る。
    AudioSource _loopSource;
    float _loopVolume;
    float _loopPitch;

    void StartAudio(AudioClip loopClip, AudioClip igniteClip, float volume, float duration)
    {
        float big = Mathf.Clamp01((_radius - 1f) / 3f);
        float pitch = Mathf.Lerp(1.08f, 0.78f, big);
        float vol = Mathf.Clamp01(volume * Mathf.Lerp(0.75f, 1.1f, big));
        if (igniteClip != null)
            CombatOneShotAudio.PlayAtPoint(igniteClip, transform.position, vol, pitch * 0.97f, pitch * 1.03f);
        if (loopClip == null)
            return;
        _loopSource = GameSfx.CreateEphemeral("FireDomeLoop", transform.position, GameSfxBus.Sfx, pitch, duration + 1f);
        _loopSource.clip = loopClip;
        _loopSource.loop = true;
        _loopSource.spatialBlend = 1f;
        _loopSource.dopplerLevel = 0f;
        _loopSource.rolloffMode = AudioRolloffMode.Linear;
        _loopSource.minDistance = 2f;
        _loopSource.maxDistance = 32f;
        _loopSource.volume = 0f;
        _loopSource.time = Random.Range(0f, loopClip.length * 0.9f);
        _loopSource.Play();
        _loopVolume = vol;
        _loopPitch = pitch;
    }

    void TickAudio(float remain)
    {
        if (_loopSource == null)
            return;
        float age = Time.time - _startedAt;
        // 点火の音が先に立ち、ゴォォは少し遅れて膨らむ。終わりはドームと一緒に絞る。
        float fadeIn = Mathf.Clamp01((age - 0.1f) / 0.35f);
        _loopSource.volume = _loopVolume * fadeIn * remain;
        _loopSource.pitch = _loopPitch * (1f + 0.03f * Mathf.Sin(age * 1.7f));
    }

    void OnDestroy()
    {
        if (_loopSource != null)
            Destroy(_loopSource.gameObject);
    }

    void Update()
    {
        // 火がゆらぐ光。
        float remain = Mathf.Clamp01((_endsAt - Time.time) / 0.4f);
        TickDome(remain);
        TickAudio(remain);
        _light.intensity = _lightIntensity * (0.75f + 0.25f * Mathf.PerlinNoise(Time.time * 9f, 0.3f)) * remain;

        if (Time.time >= _endsAt)
        {
            Destroy(gameObject);
            return;
        }

        if (Time.time < _nextTickAt)
            return;
        _nextTickAt += _tickSeconds;
        Tick();
    }

    /// <summary>ドームの大きさと濃さ。ボンッと膨らんで少し戻り、ゆっくり呼吸し、終わりは縮みながら消える。</summary>
    void TickDome(float remain)
    {
        if (_dome == null)
            return;
        float age = Time.time - _startedAt;
        float grow = Mathf.Clamp01(age / 0.18f);
        // 行き過ぎてから戻る膨らみ。
        float pop = grow < 1f ? 1f - Mathf.Pow(1f - grow, 3f) : 1f;
        float overshoot = 1f + 0.18f * Mathf.Sin(Mathf.Clamp01(age / 0.45f) * Mathf.PI) * (1f - Mathf.Clamp01((age - 0.2f) / 0.3f));
        float breathe = 1f + 0.035f * Mathf.Sin(age * 7f) + 0.02f * Mathf.Sin(age * 13f + 1.3f);
        float shrink = Mathf.Lerp(0.8f, 1f, remain);
        float d = _radius * 2f * pop * overshoot * breathe * shrink;
        _dome.localScale = new Vector3(d, d * 0.85f, d);
        _mpb.SetFloat(FadeId, Mathf.Clamp01(remain) * Mathf.Clamp01(age / 0.06f));
        _domeRenderer.SetPropertyBlock(_mpb);
    }

    /// <summary>当たった敵の体で小さく燃える。</summary>
    void SpawnBurnAt(Vector3 point)
    {
        if (_burstPrefab == null)
            return;
        Vector3 jitter = new Vector3(Random.Range(-0.15f, 0.15f), Random.Range(-0.1f, 0.2f), Random.Range(-0.15f, 0.15f));
        GameObject burst = Instantiate(_burstPrefab, point + jitter, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
        burst.transform.localScale *= Mathf.Min(1f, _burstScale) * Random.Range(0.35f, 0.5f);
        Destroy(burst, 2f);
    }

    void Tick()
    {
        if (_visualOnly)
            return;
        Vector3 center = transform.position;
        _tickCount++;

        // 燃える小爆発は、持続ダメージが当たった敵の位置にだけ出す（2026-10-14 自分「ところどころ燃えるのは安っぽい。
        // 敵に持続ダメが当たったときにその位置に出して」）。何も無い所では燃やさない ―― 当たったことが目で分かる。

        var seen = new System.Collections.Generic.HashSet<int>();
        Collider[] hits = Physics.OverlapSphere(center, _radius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
        for (int i = 0; i < hits.Length; i++)
        {
            Collider other = hits[i];
            if (other == null)
                continue;
            if (_owner != null && other.transform.root == _owner)
                continue;
            if (EnemySolidBody.IsBlockingCollider(other))
                continue;

            Health health = null;
            if (EnemyHurtVolume.IsWeaponDamageTarget(other))
                health = other.GetComponentInParent<Health>();
            else if (CombatHitTagRules.PlayerAttackHitValidOnCollider(other))
                health = other.GetComponentOrNull<Health>() ?? other.GetComponentInParent<Health>();
            if (health == null || health.IsDead || !seen.Add(health.GetInstanceID()))
                continue;

            var context = DamageHitContext.AtPoint(health.transform.position, -1, _owner != null ? _owner : transform).AsSkillDamage();
            CombatHit.Apply(health, _tickDamage, in context, HitFeedback.DamageOnly);
            SpawnBurnAt(other.bounds.center);
        }
    }
}

/// <summary>鳴っている音を、実時間で素早く絞ってから消す（ブツッと切らないため）。</summary>
public sealed class AudioFadeOutAndDestroy : MonoBehaviour
{
    AudioSource _source;
    float _seconds;
    float _start;
    float _from;

    public static void Begin(AudioSource source, float seconds)
    {
        if (source == null)
            return;
        var f = source.gameObject.AddComponent<AudioFadeOutAndDestroy>();
        f._source = source;
        f._seconds = Mathf.Max(0.01f, seconds);
        f._start = Time.unscaledTime;
        f._from = source.volume;
    }

    void Update()
    {
        float u = (Time.unscaledTime - _start) / _seconds;
        if (_source == null || u >= 1f)
        {
            Destroy(gameObject);
            return;
        }
        _source.volume = _from * (1f - u);
    }
}
