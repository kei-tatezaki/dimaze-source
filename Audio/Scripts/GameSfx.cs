using UnityEngine;

/// <summary>行き先のバス。</summary>
public enum GameSfxBus
{
    /// <summary>通常の効果音。スロー中はダッキングで絞られる。</summary>
    Sfx = 0,

    /// <summary>スロー中も絞らない効果音。奪取音など、引いた音の隙間に立たせたい音だけ。</summary>
    NoDuck = 1,
}

/// <summary>
/// ミキサーを必ず経由するワンショット再生。
///
/// <c>AudioSource.PlayClipAtPoint</c> は出力先グループを持たない AudioSource を作るため、
/// 音量設定にもダッキングにも従わない音になる。見た目は鳴っているので気づきにくい。
/// プロジェクト内では PlayClipAtPoint を直接呼ばず、必ずここを通す。
///
/// 3D の既定値は PlayClipAtPoint と同じ（対数減衰・minDistance 1・maxDistance 500）にしてある。
/// 置き換えで音の距離感が変わらないようにするため。
/// </summary>
public static class GameSfx
{
    public const float DefaultMinDistance = 1f;
    public const float DefaultMaxDistance = 500f;

    /// <summary>ワールド座標で 3D 再生する。</summary>
    public static AudioSource PlayAtPoint(
        AudioClip clip,
        Vector3 worldPosition,
        float volume = 1f,
        float pitch = 1f,
        GameSfxBus bus = GameSfxBus.Sfx)
    {
        if (clip == null || volume <= 0.0001f)
            return null;

        AudioSource src = CreateEphemeral("GameSfx (3D)", worldPosition, bus, pitch, clip.length);
        src.spatialBlend = 1f;
        src.rolloffMode = AudioRolloffMode.Logarithmic;
        src.minDistance = DefaultMinDistance;
        src.maxDistance = DefaultMaxDistance;

        // PlayOneShot なら volume に 1 を超える値を渡せる。
        // フィニッシャーだけ持ち上げる、といった呼び出し側の意図を握り潰さない。
        src.volume = 1f;
        src.PlayOneShot(clip, Mathf.Max(0f, volume));
        #if UNITY_EDITOR
        src.gameObject.name += ":" + clip.name; // どの音が鳴ったかを Hierarchy で見分けるため（エディタだけ）
        #endif
        return src;
    }

    /// <summary>距離減衰なしで再生する。UI 音や、プレイヤー本人にだけ紐づく音向け。</summary>
    public static AudioSource Play2D(
        AudioClip clip,
        float volume = 1f,
        float pitch = 1f,
        GameSfxBus bus = GameSfxBus.Sfx)
    {
        if (clip == null || volume <= 0.0001f)
            return null;

        AudioSource src = CreateEphemeral("GameSfx (2D)", Vector3.zero, bus, pitch, clip.length);
        src.spatialBlend = 0f;
        src.volume = 1f;
        src.PlayOneShot(clip, Mathf.Max(0f, volume));
        #if UNITY_EDITOR
        src.gameObject.name += ":" + clip.name; // どの音が鳴ったかを Hierarchy で見分けるため（エディタだけ）
        #endif
        return src;
    }

    /// <summary>
    /// 使い捨ての AudioSource を作って返す。細かい 3D 設定を自前で詰めたい呼び出し側用。
    /// 再生は呼び出し側で行う。寿命は <paramref name="clipLength"/> から実時間で計る。
    /// </summary>
    public static AudioSource CreateEphemeral(
        string name,
        Vector3 worldPosition,
        GameSfxBus bus,
        float pitch,
        float clipLength)
    {
        var go = new GameObject(name)
        {
            // 使い捨てなのでシーンに保存させない。
            // これが無いと、再生中にシーンを保存したぶんだけ .unity ファイルへ焼き付いてしまう。
            hideFlags = HideFlags.DontSave | HideFlags.HideInHierarchy,
        };
        go.transform.position = worldPosition;

        AudioSource src = go.AddComponent<AudioSource>();
        src.playOnAwake = false;
        src.pitch = pitch;
        Route(src, bus);

        // Object.Destroy の遅延は timeScale の影響を受けるため、
        // 吸収のスローや一時停止中に破棄が止まって溜まり続ける。
        // 実時間で自分を片付けるコンポーネントに任せる。
        float lifetime = clipLength / Mathf.Max(0.01f, Mathf.Abs(pitch)) + 0.12f;
        go.AddComponent<CombatOneShotAudioAutoRelease>().Arm(lifetime);

        return src;
    }

    /// <summary>既存の AudioSource をバスへ流す。</summary>
    public static void Route(AudioSource source, GameSfxBus bus)
    {
        if (bus == GameSfxBus.NoDuck)
            GameAudioRouter.RouteAsNoDuck(source);
        else
            GameAudioRouter.RouteAsSfx(source);
    }

    /// <summary>ランダム再生用。variants が空なら primary を返す。</summary>
    public static AudioClip PickRandom(AudioClip primary, AudioClip[] variants)
        => CombatOneShotAudio.PickRandom(primary, variants);
}
