using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 層の鍵まわりの見た目・手触りを 1 箇所に集めた設定。
    ///
    /// 鍵持ち・落ちた鍵・鍵扉は生成時に動的に作られるので、インスペクタから
    /// プレハブを差せる相手がいない。Resources 経由の単一アセットで解決する
    /// （<see cref="BloodSplatterSettings"/> 等と同じ流儀）。
    ///
    /// <b>この資産が無くてもゲームは進行できること</b>を必須条件にしている。
    /// 見た目が無いだけで、鍵は落ちるし扉は開く。進行不能だけは作らない。
    /// </summary>
    [CreateAssetMenu(menuName = "DIMAZE/Dungeon/Key Visuals", fileName = "DungeonKeyVisuals")]
    public sealed class DungeonKeyVisuals : ScriptableObject
    {
        public const string ResourcePath = "DungeonKeyVisuals";

        [Header("プレハブ")]
        [Tooltip("鍵のメッシュ。原点=弓の中心 / +Z=軸の向き。DungeonKey.fbx から作る。")]
        public GameObject keyModelPrefab;

        [Tooltip("鍵扉一式。KeyDoor_Frame / PanelL / PanelR / Lock / Bar を子に持つ。")]
        public GameObject keyDoorPrefab;

        [Header("鍵持ちの頭上アイコン")]
        [Tooltip("敵の頭頂からどれだけ上に浮かせるか(m)。")]
        public float headIconClearance = 0.55f;
        [Tooltip("頭上アイコンの大きさ。")]
        public float headIconScale = 0.85f;
        [Tooltip("上下に揺れる幅(m)。")]
        public float headIconBob = 0.09f;
        [Tooltip("カメラ正対から左右に振れる周期(s)。")]
        public float headIconSwaySeconds = 2.4f;
        [Tooltip("アイコンに添える点光源の範囲(m)。0 で光源なし。")]
        public float headIconLightRange = 4.5f;
        public float headIconLightIntensity = 2.2f;
        public Color headIconLightColor = new(1f, 0.82f, 0.36f, 1f);

        [Header("ドロップ")]
        [Tooltip("撃破位置から跳ね上がる高さ(m)。")]
        public float dropArcHeight = 1.5f;
        [Tooltip("跳ねてから着地するまでの秒数。")]
        public float dropArcSeconds = 0.7f;
        [Tooltip("着地してからプレイヤーへ吸われ始めるまでの秒数。ここが短いと『落ちた』と認識される前に消える。")]
        public float absorbDelay = 0.9f;
        [Tooltip("吸引の追従速度。CoinMagnet と同じ Lerp 係数。")]
        public float absorbSpeed = 9f;
        [Tooltip("これだけ経っても吸えなかったら強制的に付与する(s)。詰み防止の最後の砦。")]
        public float absorbFailSafeSeconds = 14f;

        [Header("鍵扉")]
        [Tooltip("鍵を持った状態でこの距離まで近づくと、自動で開錠が始まる(m)。")]
        public float doorUnlockRange = 4.2f;
        [Tooltip("施錠中の発光色。")]
        public Color lockedGlow = new(1f, 0.62f, 0.16f, 1f);
        [Tooltip("鍵を持っていて『ここを開けられる』状態の発光色。")]
        public Color readyGlow = new(0.35f, 0.92f, 1f, 1f);
        [Tooltip("開錠が成立した瞬間のフラッシュ色。")]
        public Color unlockFlashGlow = new(1f, 1f, 1f, 1f);

        // ------------------------------------------------------------ 音
        // 演出の節目ごとに 1 枠ずつ用意する。まとめて 1 つにすると、
        // 「刺さった」「回った」「開いた」の区別が音で付かず、映像だけの説明になる。
        // どれも未設定で構わない（無音になるだけで進行は変わらない）。

        [Header("音 / 鍵持ち")]
        [Tooltip("鍵持ちが生きている間ずっと鳴らす微かな音。3D ループ。近くに居ることを音でも伝える。")]
        public KeySfx keyholderLoop = new() { volume = 0.35f, spatial = true };

        [Header("音 / 鍵")]
        [Tooltip("撃破して鍵が飛び出した瞬間。")]
        public KeySfx drop = new() { volume = 0.8f, spatial = true };
        [Tooltip("鍵が床に着地した瞬間。")]
        public KeySfx land = new() { volume = 0.7f, spatial = true };
        [Tooltip("鍵がプレイヤーに吸い込まれた瞬間。ここだけ 2D で確実に聞かせる。")]
        public KeySfx absorb = new() { volume = 0.8f, spatial = false };

        [Header("音 / 扉")]
        [Tooltip("鍵を持って扉に近づき、開錠が始まった合図。")]
        public KeySfx doorReady = new() { volume = 0.7f, spatial = true };
        [Tooltip("鍵が鍵穴に刺さった瞬間。")]
        public KeySfx keyInsert = new() { volume = 0.85f, spatial = true };
        [Tooltip("錠前が回りきった瞬間。")]
        public KeySfx lockTurn = new() { volume = 0.9f, spatial = true };
        [Tooltip("閂が抜ける音。")]
        public KeySfx barSlide = new() { volume = 0.8f, spatial = true };
        [Tooltip("扉が開き始めてから開ききるまで。長めのクリップを想定。")]
        public KeySfx doorOpen = new() { volume = 0.9f, spatial = true };

        [Header("音 / 全体")]
        [Range(0f, 1f)] public float sfxVolume = 0.8f;
        [Tooltip("3D で鳴らすときに減衰しきる距離(m)。")]
        [Min(1f)] public float sfxMaxDistance = 28f;

        static DungeonKeyVisuals s_cached;
        static bool s_lookedUp;

        /// <summary>Resources から 1 度だけ読む。無ければ null（呼び出し側は必ず null を許容すること）。</summary>
        public static DungeonKeyVisuals Load()
        {
            if (s_cached != null)
                return s_cached;
            if (s_lookedUp)
                return null;

            s_lookedUp = true;
            s_cached = Resources.Load<DungeonKeyVisuals>(ResourcePath);
            if (s_cached == null)
            {
                Debug.LogWarning(
                    $"[KeyVisuals] Resources/{ResourcePath} が見つからないため、鍵は簡易表示になります。");
            }

            return s_cached;
        }

        /// <summary>
        /// 位置指定で SE を 1 発鳴らす。AudioSource を持たない動的オブジェクトから使う。
        ///
        /// <see cref="AudioSource.PlayClipAtPoint"/> を使ってはいけない。
        /// あれが内部で作る AudioSource はミキサーに繋がらないので、
        /// 設定画面の SE 音量が効かず、この音だけ独立して鳴り続ける。
        /// 自前で AudioSource を作って <see cref="GameAudioRouter.RouteAsSfx"/> に通す。
        /// </summary>
        public void Play(KeySfx sfx, Vector3 position)
        {
            if (sfx == null || sfx.clip == null)
                return;

            var go = new GameObject("KeySfx_" + sfx.clip.name);
            go.transform.position = position;

            var source = go.AddComponent<AudioSource>();
            ConfigureSource(source, sfx);
            GameAudioRouter.RouteAsSfx(source);
            source.Play();

            // ピッチを下げると再生時間が伸びるので、その分まで待ってから捨てる。
            // Destroy の遅延は timeScale に従うため、実時間で数える方に任せる。
            go.AddComponent<CombatOneShotAudioAutoRelease>()
              .Arm(sfx.clip.length / Mathf.Max(0.05f, source.pitch) + 0.2f);
        }

        /// <summary>鳴らしっぱなしのループ用に AudioSource を仕込む。鍵持ちの気配など。</summary>
        public AudioSource AttachLoop(GameObject host, KeySfx sfx)
        {
            if (host == null || sfx == null || sfx.clip == null)
                return null;

            var source = host.AddComponent<AudioSource>();
            ConfigureSource(source, sfx);
            source.loop = true;
            GameAudioRouter.RouteAsSfx(source);
            source.Play();
            return source;
        }

        void ConfigureSource(AudioSource source, KeySfx sfx)
        {
            source.clip = sfx.clip;
            source.playOnAwake = false;
            source.loop = false;
            source.volume = Mathf.Clamp01(sfx.volume) * sfxVolume;
            source.pitch = sfx.pitch + Random.Range(-sfx.pitchJitter, sfx.pitchJitter);
            source.spatialBlend = sfx.spatial ? 1f : 0f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 2f;
            source.maxDistance = sfxMaxDistance;
        }
    }

    /// <summary>
    /// 鍵まわりの SE 1 つ分の設定。
    /// クリップだけの配列にすると音量とピッチをコード側で決め打ちすることになり、
    /// 差し替えのたびにコードを触る羽目になるので、まとめて Inspector に出す。
    /// </summary>
    [System.Serializable]
    public sealed class KeySfx
    {
        public AudioClip clip;
        [Range(0f, 1f)] public float volume = 0.8f;
        [Range(0.2f, 3f)] public float pitch = 1f;
        [Tooltip("毎回のランダムなピッチ揺らぎ(±)。同じ音の連続を機械的に聞こえなくする。")]
        [Range(0f, 0.3f)] public float pitchJitter = 0.04f;
        [Tooltip("ON で 3D（距離減衰あり）。OFF で 2D（必ず同じ音量で聞こえる）。")]
        public bool spatial = true;
    }
}
