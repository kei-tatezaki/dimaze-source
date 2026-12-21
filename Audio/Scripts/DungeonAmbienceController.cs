using System;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// ダンジョンの環境音。曲は流さず、環境音だけで緊張感を作る（2026-09-30 自分の方針）。
///
/// <para>
/// <b>2 種類を切り替えられる。</b> <see cref="AmbienceMode.Nature"/>（風・木の葉・鳥・枝の折れる音）と
/// <see cref="AmbienceMode.DarkCave"/>（低いドローン・水滴）。
/// 自然モードの鳥・葉・枝の音は、マップに置かれた木・茂み（<see cref="NatureSoundEmitter"/>）から鳴る。インスペクタの <c>mode</c> か
/// <see cref="SetMode"/> で切り替える。エディタと開発ビルドでは F8 でも切り替わる（2 秒で入れ替わる）。
/// </para>
///
/// <para>
/// <b>脅威度で鳴り方が変わる。</b> <see cref="GameBgmController.DungeonIntensity01"/>（層の危険度＋近くの敵）を読む。
/// 静かなときは鳥が鳴き、敵が近づくと鳥が黙り、風が強まり、遠くの唸り声が増える。
/// 「鳥が黙る」が曲の転調の代わりになる。
/// </para>
///
/// <para>
/// 演出で BGM を引っ込める <see cref="GameBgmController.CinematicDuck01"/> にも従う。
/// 起床演出の「無音から世界の音が戻る」をそのまま環境音にも効かせるため。
/// </para>
///
/// 素材は <c>Audio/Ambience/Dungeon/</c>。sfx_source から Python で加工した
/// （生成スクリプトは <c>D:\memorial_destivision\sfx_source\_ClaudeAmbience\gen_ambience.py</c>）。
/// </summary>
[DisallowMultipleComponent]
public sealed class DungeonAmbienceController : MonoBehaviour
{
    public enum AmbienceMode
    {
        Nature = 0,
        DarkCave = 1,
    }

    /// <summary>単発音をどこから鳴らすか。</summary>
    public enum SoundSource
    {
        /// <summary>聞き手の周りの適当な位置（姿の見えない遠くの音）</summary>
        Anywhere = 0,
        /// <summary>置かれた木から（<see cref="NatureSoundEmitter"/>）</summary>
        Tree = 1,
        /// <summary>置かれた茂みから</summary>
        Bush = 2,
        /// <summary>木か茂みから（木を優先）</summary>
        TreeOrBush = 3,
    }

    [Serializable]
    public sealed class OneShotLayer
    {
        public string label = "layer";
        public AudioClip[] clips;

        [Tooltip("どこから鳴らすか。木・茂みを選ぶと、近くに無いときは鳴らない")]
        public SoundSource source = SoundSource.Anywhere;

        [Tooltip("source が木・茂みのとき、この距離（m）より遠い木は使わない")]
        public float maxSourceDistance = 30f;

        [Tooltip("音量（最小・最大）")]
        public Vector2 volume = new Vector2(0.4f, 0.7f);

        [Tooltip("ピッチ（最小・最大）")]
        public Vector2 pitch = new Vector2(0.95f, 1.05f);

        [Tooltip("静かなとき（脅威 0）の間隔（秒）。x=最短 y=最長。0,0 で鳴らさない")]
        public Vector2 calmInterval = new Vector2(6f, 14f);

        [Tooltip("緊張しているとき（脅威 1）の間隔（秒）。0,0 で鳴らさない（＝緊張すると黙る）")]
        public Vector2 tenseInterval = new Vector2(6f, 14f);

        [Tooltip("聞き手からの距離（m）")]
        public Vector2 distance = new Vector2(8f, 20f);

        [Tooltip("聞き手からの高さ（m）")]
        public Vector2 height = new Vector2(0f, 3f);

        [Range(0f, 1f), Tooltip("0 = 2D、1 = 完全に 3D。環境音は少し 2D を混ぜて、遠くでも消えすぎないようにする")]
        public float spatialBlend = 0.8f;

        [NonSerialized] public float cooldown = -1f;
        [NonSerialized] public int lastIndex = -1;
    }

    [Serializable]
    public sealed class Profile
    {
        public string label = "profile";
        public AudioClip bedLoop;

        [Range(0f, 1f)] public float bedVolumeCalm = 0.35f;
        [Range(0f, 1f)] public float bedVolumeTense = 0.45f;

        [Tooltip("緊張したときのベッドのピッチ（わずかに下げると不穏になる）")]
        [Range(0.8f, 1.1f)] public float bedPitchTense = 0.97f;

        public OneShotLayer[] layers = Array.Empty<OneShotLayer>();
    }

    [Header("切り替え")]
    [SerializeField] AmbienceMode mode = AmbienceMode.Nature;
    [SerializeField, Min(0.1f)] float crossfadeSeconds = 2f;
    [Tooltip("エディタ・開発ビルドで F8 を押すとモードが切り替わる")]
    [SerializeField] bool devToggleKey = true;

    [Header("全体")]
    [SerializeField, Range(0f, 1f)] float masterVolume = 1f;
    [SerializeField, Min(0.1f), Tooltip("脅威度を追う速さ（/秒）。遅いほど急に鳥が黙らない")]
    float intensityFollowSpeed = 0.35f;
    [SerializeField, Range(2, 16)] int oneShotVoices = 8;

    [Header("プロファイル")]
    [SerializeField] Profile nature = new Profile { label = "自然" };
    [SerializeField] Profile darkCave = new Profile { label = "暗い洞窟" };

    public static DungeonAmbienceController Instance { get; private set; }

    public AmbienceMode Mode => mode;

    AudioSource[] _beds;          // 0 と 1 を交互に使ってクロスフェード
    int _activeBed;
    float _fade01 = 1f;           // 現在のベッドの入り具合
    float _oldBedStartVolume;     // 切り替えた瞬間の前のベッドの音量
    AmbienceMode _playingMode;
    bool _hasPlayingMode;

    AudioSource[] _voices;
    int _nextVoice;

    float _intensity01;
    float _activeWeight;          // ダンジョンにいる間 1 へ、出たら 0 へ

    /// <summary>モードを切り替える。同じモードなら何もしない。</summary>
    public static void SetMode(AmbienceMode next)
    {
        if (Instance != null)
            Instance.mode = next;
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }

        Instance = this;
        EnsureSources();
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    void Update()
    {
        EnsureSources();
        HandleDevToggle();

        float dt = Time.unscaledDeltaTime;
        GameBgmController bgm = GameBgmController.Instance;
        bool inDungeon = bgm != null && bgm.IsDungeonActive;

        _activeWeight = Mathf.MoveTowards(_activeWeight, inDungeon ? 1f : 0f, dt / crossfadeSeconds);
        float targetIntensity = inDungeon ? bgm.DungeonIntensity01 : 0f;
        _intensity01 = Mathf.MoveTowards(_intensity01, targetIntensity, intensityFollowSpeed * dt);

        if (_activeWeight <= 0f)
        {
            StopAll();
            return;
        }

        UpdateBeds(dt);

        if (inDungeon)
            TickLayers(CurrentProfile(), dt);
    }

    // ---------------------------------------------------------------- beds

    void UpdateBeds(float dt)
    {
        Profile profile = CurrentProfile();

        if (!_hasPlayingMode || _playingMode != mode)
        {
            // 新しいベッドを裏のソースで始め、今のベッドと入れ替える
            int next = _hasPlayingMode ? 1 - _activeBed : _activeBed;
            AudioSource src = _beds[next];
            src.clip = profile.bedLoop;
            if (src.clip != null)
            {
                src.time = UnityEngine.Random.Range(0f, Mathf.Max(0f, src.clip.length - 1f));
                src.volume = 0f;
                src.Play();
            }

            _oldBedStartVolume = _hasPlayingMode ? _beds[1 - next].volume : 0f;
            _activeBed = next;
            _fade01 = 0f;
            _playingMode = mode;
            _hasPlayingMode = true;

            // 前のモードの鳴り途中の単発音はそのまま鳴り終わらせる（ぶつ切りにしない）
            ResetLayerCooldowns(profile);
        }

        _fade01 = Mathf.MoveTowards(_fade01, 1f, dt / crossfadeSeconds);

        float shaped = GameBgmController.ShapeIntensityForArrangement(_intensity01);
        float duck = Mathf.Clamp01(GameBgmController.CinematicDuck01) * Mathf.Clamp01(GameBgmController.FloorSilence01);
        float master = masterVolume * duck * _activeWeight;

        AudioSource cur = _beds[_activeBed];
        cur.volume = Mathf.Lerp(profile.bedVolumeCalm, profile.bedVolumeTense, shaped) * master * EqualPower(_fade01);
        cur.pitch = Mathf.Lerp(1f, profile.bedPitchTense, shaped);

        AudioSource old = _beds[1 - _activeBed];
        if (old.isPlaying)
        {
            old.volume = _oldBedStartVolume * EqualPower(1f - _fade01);
            if (_fade01 >= 1f)
            {
                old.Stop();
                old.clip = null;
            }
        }
    }

    static float EqualPower(float t) => Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI * 0.5f);

    // ---------------------------------------------------------------- one-shots

    void TickLayers(Profile profile, float dt)
    {
        if (profile.layers == null)
            return;

        float duck = Mathf.Clamp01(GameBgmController.CinematicDuck01) * Mathf.Clamp01(GameBgmController.FloorSilence01);
        if (duck <= 0.01f)
            return; // 演出で音を引っ込めている間は湧かせない

        Transform listener = ResolveListener();
        if (listener == null)
            return;

        float t = GameBgmController.ShapeIntensityForArrangement(_intensity01);

        for (int i = 0; i < profile.layers.Length; i++)
        {
            OneShotLayer layer = profile.layers[i];
            if (layer == null || layer.clips == null || layer.clips.Length == 0)
                continue;

            Vector2 range = LerpInterval(layer.calmInterval, layer.tenseInterval, t);
            if (range.y <= 0f)
            {
                layer.cooldown = -1f; // この脅威度では鳴らさない。戻ったら改めて間隔を引く
                continue;
            }

            if (layer.cooldown < 0f)
            {
                layer.cooldown = UnityEngine.Random.Range(range.x, range.y) * UnityEngine.Random.Range(0.3f, 1f);
                continue;
            }

            layer.cooldown -= dt;
            if (layer.cooldown > 0f)
                continue;

            PlayLayer(layer, listener, duck);
            layer.cooldown = UnityEngine.Random.Range(range.x, range.y);
        }
    }

    /// <summary>
    /// 間隔の補間。片方が 0,0（鳴らさない）なら、脅威度に応じて「だんだん間遠になって黙る」
    /// ように、鳴る側の間隔を引き伸ばしながら途中で打ち切る。
    /// </summary>
    static Vector2 LerpInterval(Vector2 calm, Vector2 tense, float t)
    {
        bool calmOff = calm.y <= 0f;
        bool tenseOff = tense.y <= 0f;
        if (calmOff && tenseOff)
            return Vector2.zero;
        if (tenseOff)
            return t >= 0.6f ? Vector2.zero : calm * Mathf.Lerp(1f, 3f, t / 0.6f);
        if (calmOff)
            return t <= 0.25f ? Vector2.zero : tense * Mathf.Lerp(3f, 1f, (t - 0.25f) / 0.75f);
        return Vector2.Lerp(calm, tense, t);
    }

    void PlayLayer(OneShotLayer layer, Transform listener, float duck)
    {
        int idx = UnityEngine.Random.Range(0, layer.clips.Length);
        if (layer.clips.Length > 1 && idx == layer.lastIndex)
            idx = (idx + 1) % layer.clips.Length;
        layer.lastIndex = idx;

        AudioClip clip = layer.clips[idx];
        if (clip == null)
            return;

        Vector3 pos;
        if (layer.source == SoundSource.Anywhere)
        {
            float angle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            float dist = UnityEngine.Random.Range(layer.distance.x, layer.distance.y);
            pos = listener.position
                  + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * dist
                  + Vector3.up * UnityEngine.Random.Range(layer.height.x, layer.height.y);
        }
        else if (!TryPickEmitter(layer, listener.position, out pos))
        {
            layer.cooldown = 2f; // 近くに木が無い。少し待って探し直す
            return;
        }

        AudioSource v = _voices[_nextVoice];
        _nextVoice = (_nextVoice + 1) % _voices.Length;

        v.Stop();
        v.transform.position = pos;
        v.clip = clip;
        v.spatialBlend = layer.spatialBlend;
        v.minDistance = Mathf.Max(1f, layer.distance.x * 0.5f);
        v.maxDistance = Mathf.Max(v.minDistance + 1f, layer.distance.y * 2.5f);
        v.volume = UnityEngine.Random.Range(layer.volume.x, layer.volume.y) * masterVolume * duck * _activeWeight;
        v.pitch = UnityEngine.Random.Range(layer.pitch.x, layer.pitch.y);
        v.Play();
    }

    static readonly System.Collections.Generic.List<NatureSoundEmitter> s_candidates =
        new System.Collections.Generic.List<NatureSoundEmitter>(32);

    /// <summary>
    /// 近くの木・茂みを 1 つ選ぶ。近いものほど選ばれやすい（遠い木ばかり鳴ると、音が見えている木と結びつかない）。
    /// </summary>
    static bool TryPickEmitter(OneShotLayer layer, Vector3 listenerPos, out Vector3 pos)
    {
        pos = default;
        s_candidates.Clear();
        float maxSqr = layer.maxSourceDistance * layer.maxSourceDistance;
        float totalWeight = 0f;

        var all = NatureSoundEmitter.All;
        for (int i = 0; i < all.Count; i++)
        {
            NatureSoundEmitter e = all[i];
            if (e == null)
                continue;
            bool ok = layer.source == SoundSource.TreeOrBush
                      || (layer.source == SoundSource.Tree && e.EmitterKind == NatureSoundEmitter.Kind.Tree)
                      || (layer.source == SoundSource.Bush && e.EmitterKind == NatureSoundEmitter.Kind.Bush);
            if (!ok)
                continue;
            if ((e.transform.position - listenerPos).sqrMagnitude > maxSqr)
                continue;
            s_candidates.Add(e);
        }

        if (s_candidates.Count == 0)
            return false;

        for (int i = 0; i < s_candidates.Count; i++)
            totalWeight += EmitterWeight(layer, s_candidates[i], listenerPos);

        float pick = UnityEngine.Random.value * totalWeight;
        NatureSoundEmitter chosen = s_candidates[s_candidates.Count - 1];
        for (int i = 0; i < s_candidates.Count; i++)
        {
            pick -= EmitterWeight(layer, s_candidates[i], listenerPos);
            if (pick <= 0f)
            {
                chosen = s_candidates[i];
                break;
            }
        }

        pos = chosen.SoundPoint + UnityEngine.Random.insideUnitSphere * 0.8f;
        return true;
    }

    static float EmitterWeight(OneShotLayer layer, NatureSoundEmitter e, Vector3 listenerPos)
    {
        float d = Vector3.Distance(e.transform.position, listenerPos);
        // 風の当たっている木ほど葉が鳴る（裂け目から遠い木はほとんど選ばれない）
        float w = (0.08f + e.WindExposure) / (4f + d);
        if (layer.source == SoundSource.TreeOrBush && e.EmitterKind == NatureSoundEmitter.Kind.Tree)
            w *= 2.5f; // 鳥は木に多い
        return w;
    }

    void ResetLayerCooldowns(Profile profile)
    {
        if (profile.layers == null)
            return;
        foreach (OneShotLayer layer in profile.layers)
        {
            if (layer != null)
                layer.cooldown = -1f;
        }
    }

    // ---------------------------------------------------------------- misc

    Profile CurrentProfile() => mode == AmbienceMode.DarkCave ? darkCave : nature;

    void StopAll()
    {
        _hasPlayingMode = false;
        _intensity01 = 0f;
        if (_beds != null)
        {
            foreach (AudioSource b in _beds)
            {
                if (b != null && b.isPlaying)
                    b.Stop();
            }
        }

        ResetLayerCooldowns(nature);
        ResetLayerCooldowns(darkCave);
    }

    void HandleDevToggle()
    {
        if (!devToggleKey || !(Application.isEditor || Debug.isDebugBuild))
            return;
#if ENABLE_INPUT_SYSTEM
        Keyboard kb = Keyboard.current;
        if (kb != null && kb.f8Key.wasPressedThisFrame)
        {
            mode = mode == AmbienceMode.Nature ? AmbienceMode.DarkCave : AmbienceMode.Nature;
            Debug.Log($"[Ambience] モード切り替え → {mode}", this);
        }
#endif
    }

    static Transform ResolveListener()
    {
        AudioListener l = FindAnyObjectByType<AudioListener>();
        if (l != null && l.isActiveAndEnabled)
            return l.transform;
        return Camera.main != null ? Camera.main.transform : null;
    }

    void EnsureSources()
    {
        if (_beds == null || _beds.Length != 2 || _beds[0] == null || _beds[1] == null)
        {
            _beds = new AudioSource[2];
            for (int i = 0; i < 2; i++)
            {
                AudioSource s = CreateChildSource($"AmbienceBed_{i}");
                s.loop = true;
                s.spatialBlend = 0f;
                s.priority = 16;
                _beds[i] = s;
            }
        }

        if (_voices == null || _voices.Length != oneShotVoices || Array.Exists(_voices, v => v == null))
        {
            _voices = new AudioSource[oneShotVoices];
            for (int i = 0; i < oneShotVoices; i++)
            {
                AudioSource s = CreateChildSource($"AmbienceVoice_{i}");
                s.loop = false;
                s.rolloffMode = AudioRolloffMode.Logarithmic;
                s.dopplerLevel = 0f;
                s.spread = 60f;
                s.priority = 96;
                _voices[i] = s;
            }
        }
    }

    AudioSource CreateChildSource(string childName)
    {
        Transform child = transform.Find(childName);
        GameObject host = child != null ? child.gameObject : new GameObject(childName);
        host.transform.SetParent(transform, false);
        AudioSource s = host.GetComponent<AudioSource>();
        if (s == null)
            s = host.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsBgm(s);
        s.playOnAwake = false;
        s.mute = false;
        s.bypassListenerEffects = false;
        return s;
    }
}
