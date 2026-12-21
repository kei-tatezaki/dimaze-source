using UnityEngine;

/// <summary>
/// アイテム取得時の SE。WorldDroppedItem の取得イベントを購読して 2D ワンショット再生する。
/// レア度でクリップとピッチを切り替え、連続取得時は音量を絞って重なりを防ぐ。
/// Main Canvas 直下など、常駐する UI オブジェクトにアタッチして使う。
/// </summary>
[DisallowMultipleComponent]
public sealed class ItemPickupSfx : MonoBehaviour
{
    public static ItemPickupSfx Instance { get; private set; }

    [Header("クリップ（レア度別）")]
    [Tooltip("Common / Uncommon 用。未設定なら SE は鳴らない")]
    [SerializeField] AudioClip commonClip;

    [Tooltip("Rare / Epic 用。未設定なら commonClip にフォールバック")]
    [SerializeField] AudioClip rareClip;

    [Tooltip("Legendary 用。未設定なら rareClip → commonClip の順にフォールバック")]
    [SerializeField] AudioClip legendaryClip;

    [Tooltip("所持枠が無くて拾えなかったときの拒否音")]
    [SerializeField] AudioClip blockedClip;

    [Range(0f, 1f)]
    [Tooltip("拒否音の音量")]
    [SerializeField] float blockedVolume = 0.55f;

    [Header("音量・ピッチ")]
    [Range(0f, 1f)]
    [SerializeField] float volume = 0.5f;

    [Tooltip("レア度ごとのピッチ倍率。Common / Uncommon / Rare / Epic / Legendary の順")]
    [SerializeField] float[] rarityPitch = { 1.00f, 1.04f, 1.00f, 1.05f, 1.00f };

    [Tooltip("毎回のランダムなピッチ揺らぎ（±）。音階を使う場合は 0 でよい")]
    [Range(0f, 0.2f)]
    [SerializeField] float pitchJitter = 0f;

    [Header("連続取得の音階")]
    [Tooltip("連続で拾うほどピッチを音階に沿って上げていく（マリオのコイン方式）")]
    [SerializeField] bool useAscendingScale = true;

    [Tooltip("この秒数以内に次を拾うと音階が 1 段上がる。過ぎるとリセット（unscaled）")]
    [SerializeField] float scaleWindowSeconds = 1.6f;

    [Tooltip("音階の各段（半音）。メジャーペンタトニック")]
    [SerializeField] int[] scaleSemitones = { 0, 2, 4, 7, 9, 12 };

    [Header("連続取得の抑制")]
    [Tooltip("この秒数以内に連続で鳴らすと音量を段階的に絞る（unscaled）")]
    [SerializeField] float burstWindowSeconds = 0.12f;

    [Tooltip("連続再生時に掛かる最小音量倍率")]
    [Range(0.05f, 1f)]
    [SerializeField] float burstMinVolumeScale = 0.35f;

    [Tooltip("この秒数以内の再生はスキップする（同フレーム大量取得の保険）")]
    [SerializeField] float minIntervalSeconds = 0.03f;

    AudioSource _source;
    float _lastPlayUnscaledTime = -99f;
    int _burstCount;
    int _scaleStep;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("[ItemPickupSfx] 複数存在します。後から Awake した方を無効化します。", this);
            enabled = false;
            return;
        }

        Instance = this;
        EnsureAudioSource();
    }

    void OnEnable()
    {
        WorldDroppedItem.ItemPickedUpDetailed += HandleItemPickedUp;
    }

    void OnDisable()
    {
        WorldDroppedItem.ItemPickedUpDetailed -= HandleItemPickedUp;
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    void EnsureAudioSource()
    {
        if (_source != null)
            return;

        _source = GetComponent<AudioSource>();
        if (_source == null)
            _source = gameObject.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsSfxIfUnset(_source);

        _source.playOnAwake = false;
        _source.loop = false;
        _source.spatialBlend = 0f;              // 2D。取得位置に関係なく一定で聞こえる
        _source.ignoreListenerPause = true;     // インベントリ等で timeScale=0 でも鳴らす
        _source.dopplerLevel = 0f;
    }

    void HandleItemPickedUp(string itemId, int count, ItemRarity rarity)
    {
        Play(rarity);
    }

    /// <summary>レア度を指定して取得音を鳴らす。外部（宝箱演出など）からも呼べる。</summary>
    public void Play(ItemRarity rarity)
    {
        if (!isActiveAndEnabled)
            return;

        AudioClip clip = ResolveClip(rarity);
        if (clip == null)
            return;

        float now = Time.unscaledTime;
        float since = now - _lastPlayUnscaledTime;

        if (since < minIntervalSeconds)
            return;

        _burstCount = since < burstWindowSeconds ? _burstCount + 1 : 0;

        // 連続で拾うほど音階を 1 段ずつ上げる。間が空いたら最初の音に戻る。
        // 同じ音が繰り返されるより、上がっていく方が耳に残りにくく報酬感が出る。
        _scaleStep = since < scaleWindowSeconds ? _scaleStep + 1 : 0;
        _lastPlayUnscaledTime = now;

        EnsureAudioSource();

        float burstScale = Mathf.Lerp(1f, burstMinVolumeScale, Mathf.Clamp01(_burstCount / 4f));
        _source.pitch = ResolvePitch(rarity) * ResolveScaleMultiplier()
                        + (pitchJitter > 0f ? Random.Range(-pitchJitter, pitchJitter) : 0f);
        _source.PlayOneShot(clip, Mathf.Clamp01(volume * burstScale));
    }

    float ResolveScaleMultiplier()
    {
        if (!useAscendingScale || scaleSemitones == null || scaleSemitones.Length == 0)
            return 1f;

        int step = Mathf.Clamp(_scaleStep, 0, scaleSemitones.Length - 1);
        return Mathf.Pow(2f, scaleSemitones[step] / 12f);
    }

    /// <summary>シーン内の ItemPickupSfx を探して鳴らす（静的ヘルパー）。</summary>
    public static void PlayIfAvailable(ItemRarity rarity) => Instance?.Play(rarity);

    /// <summary>所持枠が無くて拾えなかったときの拒否音。</summary>
    public void PlayBlocked()
    {
        if (!isActiveAndEnabled || blockedClip == null)
            return;

        EnsureAudioSource();
        _source.pitch = 1f;
        _source.PlayOneShot(blockedClip, blockedVolume);
    }

    /// <summary>シーン内の ItemPickupSfx を探して拒否音を鳴らす（静的ヘルパー）。</summary>
    public static void PlayBlockedIfAvailable() => Instance?.PlayBlocked();

    AudioClip ResolveClip(ItemRarity rarity)
    {
        switch (rarity)
        {
            case ItemRarity.Legendary:
                return legendaryClip != null ? legendaryClip
                     : rareClip != null ? rareClip
                     : commonClip;

            case ItemRarity.Rare:
            case ItemRarity.Epic:
                return rareClip != null ? rareClip : commonClip;

            default:
                return commonClip;
        }
    }

    float ResolvePitch(ItemRarity rarity)
    {
        int index = (int)rarity;
        if (rarityPitch == null || index < 0 || index >= rarityPitch.Length)
            return 1f;

        return rarityPitch[index] <= 0f ? 1f : rarityPitch[index];
    }
}
