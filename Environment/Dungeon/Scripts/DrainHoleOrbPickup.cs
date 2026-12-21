using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// スタート部屋の中央で渦を巻いている「黒渦の球」。触れるとドレインホールが手に入る。
    ///
    /// <b>なぜ物として置くのか。</b>
    /// スキルが最初から使える状態で始まると、プレイヤーは<b>自分が何を持っているのかを知らない</b>。
    /// R を押して初めて渦が出て、そこで初めて存在に気づく ―― これは
    /// <c>DungeonKeyPickup</c> で捨てた「不可視のフラグが立つ」設計と同じ失敗になる。
    /// 空間が裂けて渦が生まれ、部屋の真ん中で回り続け、近づくと手へ寄ってきて体に落ちる。
    /// この順番で見せれば「これは自分のものになった」が絵だけで伝わる。
    ///
    /// <b>見た目はスキル本体と同じ触手。</b><see cref="DrainHoleMesh"/> と
    /// <c>DIMAZE/Combat/DrainHole</c> をそのまま使い、カメラへ口を向け続ける。
    /// 拾う前と拾った後で同じ絵が出るので、<b>拾った物とあとで出る物が一致する</b>。
    /// アイコンで説明する必要がない。
    ///
    /// <b>吸収は手から体へ。</b>渦は手元から出すスキルなので、入り口も手にしておく。
    ///
    /// <b>手に触れてから胸に着くまでが、この演出の本体。</b>
    /// 以前はここで手元の渦を膨らませて縮めるだけだった ―― 光る玉が大きさを変えても、
    /// <b>何が増えたのか</b>は一つも読めない。今は渦が腕を遡る<b>その跡に</b>
    /// <see cref="DrainHoleArmCoil"/> の触手が敷かれていき、胸へ食い込んだところで
    /// 発光が一度跳ねる。拾い終わったあと腕に残っている物は、
    /// 次に R を押したとき手から出ていく物そのもの ――
    /// 「取った」が、増えた持ち物として体の上に残る。
    /// 巻き付きと渦の移動は<b>同じ時計</b>（<see cref="Settings.coilWrapSeconds"/>）で引く。
    ///
    /// 進行不能を作らないための約束:
    /// - 触れる判定は距離ポーリング。コライダーやレイヤー設定の事故で拾えなくならない。
    /// - 演出中に破棄されても <see cref="OnDestroy"/> で付与する。
    /// - 拾わずに層を移っても、次の層のスタート部屋に置き直される（設置役の責任）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DrainHoleOrbPickup : MonoBehaviour, IWorldInteractable
    {
        /// <summary>
        /// 2026-10-17: 近づくだけで拾うのをやめ、F（インタラクト）で触れると取得演出（<see cref="DrainOrbRitualDirector"/>）が始まる。
        /// false に戻すと、以前の「近づくと手へ寄ってくる」に戻る。
        /// </summary>
        const bool UseInteractRitual = true;

        /// <summary>F が出る距離（足元どうしの水平距離, m）。</summary>
        const float InteractRadius = 2.4f;

        /// <summary>まわりに漂わせる回復の妖精の数。演出で 3 匹を渦が食べ、残りをプレイヤーが吸う。</summary>
        const int FairyCount = 5;

        /// <summary>渦を持たずに 1 層で起き上がったときの HP の割合（妖精を吸うと全回復）。</summary>
        const float StartHealthRatio = 0.25f;

        /// <summary>設置役から流し込む見た目と演出の設定。Inspector の調整口はここ 1 つ。</summary>
        [System.Serializable]
        public struct Settings
        {
            /// <summary>
            /// この設定が「どの世代まで項目を知っているか」。
            ///
            /// <b>これが無いと、項目を足すたびに古いシーンで機能が黙って消える。</b>
            /// <see cref="Settings"/> は SerializeField の構造体なので、一度保存されると
            /// 新しい項目は<b>0 のまま</b>復元され、コード側の既定値は使われない。
            /// 0 は多くの項目で「その演出を切る」と同じ意味なので、
            /// 誰も触っていないのに演出だけが無効になる。
            ///
            /// かといって「0 なら既定値を入れる」だけにすると、
            /// <b>意図して 0 にした設定も勝手に戻る</b>ようになって調整できなくなる。
            /// 世代を持たせて<b>一度だけ</b>埋め、以降は書いた値をそのまま尊重する。
            /// </summary>
            [HideInInspector] public int settingsVersion;

            /// <summary>腕への巻き付き・カメラ・体の反応を足した世代。</summary>
            public const int CurrentSettingsVersion = 1;

            [Header("球")]
            [Tooltip("渦の直径(m)。")]
            [Min(0.05f)] public float diameter;

            [Tooltip("口に対する奥行きの倍率。大きいほど触手が奥へ伸びる。")]
            [Range(0.2f, 4f)] public float depthScale;

            [Tooltip("渦が回る速さ(度/秒)。")]
            public float spinDegreesPerSecond;

            [Tooltip("上下にゆっくり漂う幅(m)。")]
            [Min(0f)] public float bobAmplitude;

            [Header("触れる")]
            [Tooltip("プレイヤーの胸がこの距離まで来たら吸い込みが始まる(m)。")]
            [Min(0.2f)] public float touchRadius;

            [Tooltip("ON: 一度この球から離れるまで反応しない。" +
                     "スタート地点は部屋の中央なので、起き上がった瞬間に勝手に拾うのを防ぐ。")]
            public bool requireLeaveBeforeArm;

            [Tooltip("待機に入ってからこの秒数が過ぎたら、離れていなくても拾えるようにする。\n\n"
                + "離れることだけを条件にすると、生まれた球へ即座に触りに行ったプレイヤーが"
                + "『触っているのに何も起きない』に落ちる ―― 起動していないだけなのに、"
                + "拾えない物だと読んで一度引き返す必要が出る。"
                + "止めたかったのは<b>見る前に拾ってしまうこと</b>であって、"
                + "近づいたまま待つことではない。\n\n"
                + "負の値: 従来どおり、離れるまで一切反応しない。\n"
                + "0: 待機に入った時点で起動する（登場演出は見終わっている）。")]
            public float armAfterIdleSeconds;

            [Header("色")]
            [Tooltip("触手の墨の色。ほぼ黒。")]
            public Color inkColor;

            [Tooltip("縁と伸びる先端の色。スキル本体の Rim Color と揃えること。")]
            public Color rimColor;

            [Header("登場")]
            [Tooltip("ON: 起き上がり演出が終わってから、空間が裂けて渦が生まれる。" +
                     "OFF: 最初から回っている。")]
            public bool emergeAfterWakeUp;

            [Tooltip("起き上がり演出が終わってから裂け目が走るまでの間(秒)。")]
            [Min(0f)] public float emergeDelaySeconds;

            [Header("賑やかし")]
            [Tooltip("渦のまわりを回りながら吸い込まれていく粒の数。0 で置かない。")]
            [Range(0, 48)] public int moteCount;

            [Tooltip("床に落とす渦の影の直径倍率。0 で置かない。")]
            [Range(0f, 6f)] public float floorRingScale;

            [Header("明かり")]
            [Tooltip("球が持つ寒色の点光源。スタート部屋は暖色なので、1つ冷たい光があると目が行く。")]
            [Min(0f)] public float lightIntensity;

            [Tooltip("点光源の届く距離(m)。")]
            [Min(0.1f)] public float lightRange;

            [Header("取得の瞬間")]
            [Tooltip("止める長さ(実時間秒)。0 で止めない。")]
            [Range(0f, 0.5f)] public float hitStopSeconds;

            [Tooltip("止めている間の時間倍率。")]
            [Range(0.01f, 1f)] public float hitStopTimeScale;

            [Tooltip("カメラの揺れの強さ。0 で揺らさない。")]
            [Range(0f, 1f)] public float cameraShakeAmplitude;

            [Tooltip("取得の瞬間に外へ弾ける衝撃波の最大直径(m)。0 で出さない。")]
            [Min(0f)] public float burstDiameter;

            [Tooltip("ON: 胸から画面隅のスキル枠(R)までアイコンを飛ばし、着弾でその枠を生む。" +
                     "体に入って終わりだと『何かが入った』までしか伝わらない。" +
                     "どこに置かれたか＝どのボタンで出るかまで見せて、初めて獲得になる。")]
            public bool flyIntoSkillSlot;

            [Header("取得の瞬間 / 腕へ巻きつく")]
            [Tooltip("渦が手から胸へ潜っていく尺(秒)。<b>この間に腕へ触手が巻き上がる。</b>\n\n"
                + "巻き付きと渦の移動を同じ時計で引くので、ここを伸ばすと両方が同じだけ伸びる。"
                + " 短いと『光って消えた』で終わる ―― 腕を這い上がる線が読める長さが要る。\n\n"
                + "0: 巻き付きを見せない（従来どおり 0.42 秒で胸へ落ちるだけ）。")]
            [Range(0f, 2f)] public float coilWrapSeconds;

            [Tooltip("巻き終わってから、触手の発光が待機の暗さへ落ち着くまでの秒数(実時間)。")]
            [Range(0.05f, 3f)] public float coilSettleSeconds;

            [Tooltip("胸へ届いた瞬間の発光の跳ね上がり倍率。\n\n"
                + "巻き終わりと待機が地続きだと句読点が打たれない。"
                + "着床の一瞬だけ明るくしてそこから引くと、終わりが終わりとして読める。")]
            [Range(1f, 8f)] public float coilFlashGlow;

            // カメラはここでは動かさない。
            //
            // 一度は肩ずらしと寄りを入れたが、演出そのものが読めない状態で
            // カメラだけ動かしても<b>関係ない所を映すだけ</b>だった。
            // 構図をいじって誤魔化す前に、腕の上で何が起きているかが
            // 据え置きのカメラで読めることを先に成立させる。

            [Header("取得の瞬間 / 体の反応")]
            [Tooltip("胸へ届いた瞬間に上体をよじらせる強さ。0 で反応しない。\n\n"
                + "エフェクトだけが動いて体が無反応だと、"
                + "起きたことが<b>自分の体の外側</b>の出来事になる。"
                + "一度よじれるだけで、入られた側の話になる。")]
            [Range(0f, 1f)] public float bodyReaction;

            // 音量は場面ごとに分けてある。1つの値を共有すると、
            // 出現を強くした分だけ待機ループまで一緒に持ち上がってしまう。
            // 鳴らしたいのは<b>出現と取得の2つの句読点</b>で、
            // ループはその間をつなぐ気配でしかない。

            [Header("音 / 出現")]
            [Tooltip("空間が裂けて渦が生まれる音。ここは強く鳴らす ―― "
                + "何も無かった所に物が現れる瞬間なので、音が小さいと見逃される。")]
            public AudioClip emergeClip;

            [Range(0f, 2f)] public float emergeVolume;

            [Header("音 / 待機ループ")]
            [Tooltip("待機中に鳴らし続ける3Dループ。"
                + "明かりだけだと視界の外に入った瞬間に見失うが、音があれば耳で位置が追える。\n\n"
                + "あくまで気配なので小さく・近くだけに留める。"
                + "部屋中に響いていると、出現と取得の山が潰れる。")]
            public AudioClip idleLoopClip;

            [Range(0f, 1f)] public float idleLoopVolume;

            [Tooltip("ループが聞こえる距離(m)。これを超えると完全に無音。")]
            [Min(0.5f)] public float idleLoopRange;

            [Tooltip("この距離までは減衰しない(m)。Range より小さくすること。")]
            [Min(0.1f)] public float idleLoopNearDistance;

            [Tooltip("出現音が鳴り終わるまでループを立ち上げない時間(秒)。"
                + "同時に鳴らすと出現の一撃がループに濁る。")]
            [Min(0f)] public float idleLoopFadeInSeconds;

            [Header("音 / 取得")]
            [Tooltip("触れて手へ寄っていくときの音。")]
            public AudioClip absorbClip;

            [Range(0f, 2f)] public float absorbVolume;

            [Tooltip("取得が確定した瞬間の音。ランに一度しか鳴らないので、一番強いものを置く。")]
            public AudioClip grantClip;

            [Range(0f, 2f)] public float grantVolume;

            [Tooltip("アイコンが枠に着弾したときの音。UI 側なので距離減衰させない。")]
            public AudioClip slotLandClip;

            [Range(0f, 2f)] public float slotLandVolume;

            [Header("余韻")]
            [Tooltip("取得後、光と衝撃波が引くまでの秒数。0 で即消える。\n\n"
                + "<b>手元で渦が縮むだけの残り火はやめた。</b>"
                + "拾った物が手の周りで光って小さくなるだけでは、"
                + "何が増えたのか一つも分からない ―― 見せるべきは"
                + "<b>腕へ巻きついた触手そのもの</b>で、それは既に体の側に居る。"
                + "ここはその落ち着きを待つだけの尺。")]
            [Min(0f)] public float afterglowSeconds;

            public static Settings Default => new Settings
            {
                diameter = 0.68f,
                depthScale = 1.1f,
                spinDegreesPerSecond = 95f,
                bobAmplitude = 0.09f,

                touchRadius = 1.15f,
                requireLeaveBeforeArm = true,
                armAfterIdleSeconds = 1.1f,

                inkColor = new Color(0.03f, 0.03f, 0.05f, 1f),
                rimColor = new Color(0.55f, 0.80f, 1f, 1f),

                emergeAfterWakeUp = true,
                emergeDelaySeconds = 0.35f,

                moteCount = 18,
                floorRingScale = 2.6f,

                lightIntensity = 3.4f,
                lightRange = 6f,

                hitStopSeconds = 0.09f,
                hitStopTimeScale = 0.04f,
                cameraShakeAmplitude = 0.24f,
                burstDiameter = 5.5f,
                flyIntoSkillSlot = true,

                emergeVolume = 1.35f,

                idleLoopVolume = 0.12f,
                idleLoopRange = 5.5f,
                idleLoopNearDistance = 1f,
                idleLoopFadeInSeconds = 1.2f,

                absorbVolume = 0.75f,
                grantVolume = 1.25f,
                slotLandVolume = 0.9f,

                coilWrapSeconds = 0.70f,
                coilSettleSeconds = 0.90f,
                coilFlashGlow = 3.4f,

                bodyReaction = 0.55f,

                afterglowSeconds = 1.2f,

                settingsVersion = CurrentSettingsVersion,
            };
        }

        enum Phase
        {
            /// <summary>まだ何も無い。起き上がり演出の終わりを待っている。</summary>
            Dormant,

            /// <summary>空間が裂けて渦が生まれる。</summary>
            Emerge,

            /// <summary>部屋の中央で回りながら待っている。</summary>
            Idle,

            /// <summary>プレイヤーの手へ寄っていく。</summary>
            ToHand,

            /// <summary>手から胸へ潜っていく。同時に、通った跡へ触手が巻き上がる。</summary>
            IntoBody,

            /// <summary>取得済み。渦はもう無い。光と衝撃波が引くのを待つだけ。</summary>
            Settle,

            /// <summary>F で触れた後の演出中。位置・大きさ・口の向きは演出側（DrainOrbRitualDirector）が決める。</summary>
            Ritual,
        }

        // ── シェーダー ──────────────────────────────────────────

        static readonly int InkColorId = Shader.PropertyToID("_CoreColor");
        static readonly int RimColorId = Shader.PropertyToID("_RimColor");
        static readonly int AlphaId = Shader.PropertyToID("_Alpha");
        static readonly int OpenId = Shader.PropertyToID("_Open");
        static readonly int EdgeWidthId = Shader.PropertyToID("_EdgeWidth");
        static readonly int EdgeGainId = Shader.PropertyToID("_EdgeGain");
        static readonly int EdgeSoftnessId = Shader.PropertyToID("_EdgeSoftness");
        static readonly int RoughnessId = Shader.PropertyToID("_Roughness");
        static readonly int RoughScaleId = Shader.PropertyToID("_RoughScale");
        static readonly int TipFrayId = Shader.PropertyToID("_TipFray");

        static Shader s_resolvedShader;

        // ── 実行時 ──────────────────────────────────────────────

        [SerializeField] Settings settings = Settings.Default;
        [SerializeField] Shader vortexShader;

        struct Mote
        {
            public Transform t;
            public Quaternion plane;   // 公転面の傾き。1粒ずつ違う面に乗せて球状に見せる。
            public float angle;
            public float radius;
            public float angularSpeed;
            public float fallSpeed;
        }

        readonly List<Mote> _motes = new List<Mote>();

        Transform _vortex;
        Transform _core;
        Transform _floorRing;
        Transform _burst;
        Transform _moteRoot;
        Light _light;
        AudioSource _loopSource;

        Material _vortexMaterial;
        Material _coreMaterial;
        Material _floorMaterial;
        Material _burstMaterial;
        Material _moteMaterial;
        Mesh _vortexMesh;
        Mesh _moteMesh;

        Transform _player;
        PlayerDrainHoleSkill _playerSkill;
        PlayerProceduralBodyMotion _playerBody;

        Phase _phase = Phase.Dormant;
        Vector3 _anchor;
        Vector3 _from;
        float _t;
        float _age;
        float _spin;
        float _dormantTimer;

        /// <summary>待機に入ってからの経過秒。起動の保険（armAfterIdleSeconds）が読む。</summary>
        float _idleSeconds;
        float _burstTimer = -1f;
        float _burstScale;
        bool _armed;
        bool _absorbing;
        bool _granted;

        // 演出（F で触れた後）
        Vector3 _ritualPos;
        float _ritualDiameter;
        float _mouthDown;
        Vector3 _mouthDir = Vector3.down;
        float _pulse;

        /// <summary>スタート部屋の中央に球を置く。親は部屋（層の破棄と一緒に消える）。</summary>
        public static DrainHoleOrbPickup Spawn(Vector3 worldPosition, Transform parent, Component host)
        {
            var go = new GameObject("DrainHoleOrbPickup");
            go.transform.position = worldPosition;

            if (host != null)
                RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(go, host);

            // 親付けは MoveGameObjectToScene の後（ルートでないと移せない）。
            if (parent != null)
                go.transform.SetParent(parent, true);

            return go.AddComponent<DrainHoleOrbPickup>();
        }

        /// <summary>設置役から設定を流し込む。<see cref="Spawn"/> の直後に呼ぶ。</summary>
        public void Configure(Settings value, Shader shaderOverride)
        {
            settings = Upgrade(value);

            if (shaderOverride != null)
                vortexShader = shaderOverride;

            Rebuild();
        }

        void OnEnable() => WorldInteractableRegistry.Register(this);

        void OnDisable() => WorldInteractableRegistry.Unregister(this);

        void Awake()
        {
            _anchor = transform.position;
            settings = Upgrade(settings);
            Rebuild();
        }

        /// <summary>
        /// 古い世代で保存された設定に、あとから足した項目の既定値を入れる。
        ///
        /// <b>一度きり。</b>埋めたら世代を刻んで、以降は書かれた値をそのまま使う ――
        /// 毎回「0 なら既定値」で埋めると、意図して 0 にした設定まで勝手に戻って
        /// 調整できなくなる（切りたい演出が切れない）。
        ///
        /// 設置役（<c>DungeonStartRoomDrainHoleOrbPlacer</c>）も編集時にここを通すので、
        /// 保存済みのシーンは一度開けば新しい既定値を持った状態で永続化される。
        /// </summary>
        public static Settings Upgrade(Settings value)
        {
            if (value.settingsVersion >= Settings.CurrentSettingsVersion)
                return value;

            Settings d = Settings.Default;

            // 世代 1: 腕への巻き付き・カメラ・体の反応。
            if (value.coilWrapSeconds <= 0f) value.coilWrapSeconds = d.coilWrapSeconds;
            if (value.coilSettleSeconds <= 0f) value.coilSettleSeconds = d.coilSettleSeconds;
            if (value.coilFlashGlow < 1f) value.coilFlashGlow = d.coilFlashGlow;

            if (value.bodyReaction <= 0f) value.bodyReaction = d.bodyReaction;

            // 手元の残り火は廃止した。旧世代の長い尺（2.6秒）をそのまま使うと、
            // 何も映っていない時間だけが残る。
            if (value.afterglowSeconds <= 0f || value.afterglowSeconds > d.afterglowSeconds)
                value.afterglowSeconds = d.afterglowSeconds;

            value.settingsVersion = Settings.CurrentSettingsVersion;
            return value;
        }

        void OnDestroy()
        {
            // 触れる前に作り直された球（ダンジョンの組み直しなど）の妖精は一緒に片付ける。
            // 最初から置くようにしたら、作り直しのたびに妖精が 5 匹ずつ増えた（2026-10-18）
            if (_fairies != null && _phase is Phase.Dormant or Phase.Emerge or Phase.Idle)
                foreach (var f in _fairies) if (f != null) Destroy(f.gameObject);
            // 演出に入った後で破棄されたら、拾えなかったことにはしない。
            // スキルが1つ余分に付くより、ランを通して使えないほうが遥かに悪い。
            if (_absorbing)
                DrainHoleGrantState.Grant();

            // 演出の途中で消されても、巻きかけの触手は必ず畳む。
            // 進める者が居なくなると、途中まで巻いた形で貼り付く。
            if (_absorbing && !_granted)
                FinishCoilWrap();

            DestroyIfAlive(_vortexMaterial);
            DestroyIfAlive(_coreMaterial);
            DestroyIfAlive(_floorMaterial);
            DestroyIfAlive(_burstMaterial);
            DestroyIfAlive(_moteMaterial);
            DestroyIfAlive(_vortexMesh);

            // _moteMesh は CreatePrimitive が返す Unity 組み込みの Sphere（共有アセット）。
            // 借りているだけなので絶対に Destroy しない。
        }

        static void DestroyIfAlive(Object o)
        {
            if (o != null)
                Destroy(o);
        }

        void Update()
        {
            // 取得演出の間は世界の時間を止めている（DrainOrbRitualDirector）。渦だけは実時間で動かす
            float dt = _phase == Phase.Ritual ? GameplayWorldPause.DeltaTime : Time.deltaTime;
            _age += dt;
            _spin += settings.spinDegreesPerSecond * dt;

            switch (_phase)
            {
                case Phase.Dormant: TickDormant(dt); break;
                case Phase.Emerge: TickEmerge(dt); break;
                case Phase.Idle: TickIdle(dt); break;
                case Phase.ToHand: TickToHand(dt); break;
                case Phase.IntoBody: TickIntoBody(dt); break;
                case Phase.Settle: TickSettle(dt); break;
                case Phase.Ritual: TickRitual(dt); break;
            }

            // 吸い込みに入ったらループを畳む。もう探す必要がないので鳴らし続ける理由がない。
            if (_phase is Phase.ToHand or Phase.IntoBody or Phase.Settle or Phase.Ritual)
                FadeOutLoop(dt);
            else if (_phase is Phase.Emerge or Phase.Idle)
                TickLoopFadeIn(dt);

            TickMotes(dt);
            TickBurst(dt);
            FaceCamera();
        }

        // ── 登場 ────────────────────────────────────────────────

        /// <summary>
        /// 起き上がり演出の最中は何も無い。終わってから、無い所に裂け目が走って渦が生まれる。
        /// 先に置いておくと「最初からあった置物」になり、拾う物だと読ませるのに手間がかかる。
        /// </summary>
        bool _startHealthApplied;

        void TickDormant(float dt)
        {
            transform.position = _anchor;

            // 主人公が起き上がる前から、渦と妖精はもうそこにある（裂け目・破裂・音・画面揺れは出さない）
            var fsStart = UseInteractRitual ? DrainFairySettings.Load() : null;
            if (fsStart != null && fsStart.orbPresentFromStart)
            {
                // 見た目も最初から演出と同じに（F を押した瞬間に変わらないように）
                if (fsStart.orbRitualLookFromStart)
                    RitualSphereStyle(true, fsStart.orbRitualRimColor);
                BeginEmerge(silent: true);
                _t = 1f;
                _burstTimer = 0f; // 破裂を出さない
                TickEmerge(0f);
                return;
            }

            // 起き上がる前に HP を減らしておく（2026-10-17 本人「始まってから体力減るんだけど？」）。
            // 渦が生まれる時に減らすと、HUD が出たあとでゲージが目の前で削れて「何かに攻撃された」に見える。
            if (!_startHealthApplied && TryGetPlayerChest(out _) && _player != null)
            {
                _startHealthApplied = true;
                ApplyStartHealth();
            }

            if (!settings.emergeAfterWakeUp)
            {
                BeginEmerge();
                return;
            }

            if (DungeonWakeUpSequence.IsPlaying)
            {
                _dormantTimer = 0f;
                return;
            }

            _dormantTimer += dt;
            if (_dormantTimer >= settings.emergeDelaySeconds)
                BeginEmerge();
        }

        System.Collections.Generic.List<DrainFairy> _fairies;

        void BeginEmerge(bool silent = false)
        {
            _phase = Phase.Emerge;
            _t = 0f;
            SetGroupVisible(true);

            if (!silent) PlayOneShot(settings.emergeClip, settings.emergeVolume);

            if (_loopSource != null && !_loopSource.isPlaying)
                _loopSource.Play();

            if (UseInteractRitual)
            {
                // まわりを漂う回復の妖精
                _fairies = DrainFairy.SpawnAround(_anchor, FairyCount, transform.parent, this);
                if (TryGetPlayerChest(out _) && _player != null) { _startHealthApplied = true; ApplyStartHealth(); }
            }
        }

        /// <summary>
        /// 1 層で渦を持たずに起き上がったら、HP を減らしておく（2026-10-17 本人「最初は体力を減らしておこうか」）。
        /// 妖精を吸うと全回復する ―― 吸うことの手応えを、最初の一回で体に残すため。
        /// </summary>
        void ApplyStartHealth()
        {
            if (RunGoal.Depth != 0 || DrainHoleGrantState.IsGranted)
                return;
            if (!TryGetPlayerChest(out _) || _player == null)
                return;
            Health health = _player.GetComponentOrNull<Health>() ?? _player.GetComponentInChildren<Health>(true);
            if (health == null || health.IsDead)
                return;
            health.SyncMaxHealthFromCombatStatsPublic();
            float max = Mathf.Max(1f, health.maxHealth);
            float target = Mathf.Max(1f, max * StartHealthRatio);
            if (health.CurrentHealth > target)
                health.SetVitality(target, max);
        }

        /// <summary>
        /// 前半 = 縦一本の裂け目。後半 = そこから渦が外へ開く。
        /// 「開く」はシェーダーの <c>_Open</c>（中心から外へ育つ）がそのまま使えるので、
        /// スケールは裂け目の形だけを担当する。役割が混ざらない。
        /// </summary>
        void TickEmerge(float dt)
        {
            const float SlitEnd = 0.34f;
            const float Duration = 1.0f;

            _t = Mathf.Min(1f, _t + dt / Duration);
            transform.position = _anchor;

            float d = settings.diameter;

            if (_t < SlitEnd)
            {
                float k = _t / SlitEnd;
                // 細く高い裂け目。まだ渦にはなっていない。
                ApplyVortexScale(
                    Mathf.Lerp(0.02f, 0.16f, k) * d,
                    Mathf.Lerp(0.35f, 2.1f, k) * d,
                    0.1f * d);
                SetVortexOpen(Mathf.Lerp(0f, 0.25f, k));
                SetVortexAlpha(1f);
                SetLightIntensity(settings.lightIntensity * Mathf.Lerp(0.2f, 2.6f, k));
                SetCoreScale(0f);
                SetFloorAlpha(0f);
                return;
            }

            float e = (_t - SlitEnd) / (1f - SlitEnd);

            // 裂け目が破裂した瞬間。ここで一度だけ弾けさせる。
            if (_burstTimer < 0f && e > 0f)
            {
                FireBurst(settings.burstDiameter * 0.55f);
                if (settings.cameraShakeAmplitude > 0f)
                    GameplayCameraShake.Impulse(settings.cameraShakeAmplitude * 0.6f, 0.28f, 26f, 0.7f);
            }

            float grow = 1f - Mathf.Pow(1f - e, 3f);
            ApplyVortexScale(
                Mathf.Lerp(0.16f, 1f, grow) * d,
                Mathf.Lerp(2.1f, 1f, grow) * d,
                settings.depthScale * d);
            SetVortexOpen(Mathf.Lerp(0.25f, 1f, grow));
            SetLightIntensity(settings.lightIntensity * Mathf.Lerp(2.6f, 1f, grow));
            SetCoreScale(Mathf.Lerp(0f, 1f, grow) * d * (_sphereStyle ? 0.62f : 0.30f));
            SetFloorAlpha(grow * 0.55f);

            if (_t >= 1f)
            {
                _phase = Phase.Idle;
                _burstTimer = -1f;
            }
        }

        // ── 待機 ────────────────────────────────────────────────

        void TickIdle(float dt)
        {
            _idleSeconds += dt;
            // 最初から置いてある時は、主人公が出てきた所で HP を減らす（起き上がる前に）
            if (!_startHealthApplied && UseInteractRitual && TryGetPlayerChest(out _) && _player != null)
            {
                _startHealthApplied = true;
                ApplyStartHealth();
            }

            transform.position = _anchor + Vector3.up * (Mathf.Sin(_age * 1.1f) * settings.bobAmplitude);

            // 渦がゆっくり呼吸する。完全に一定だと置物に見えて、触る物だと読めない。
            float breathe = Mathf.Sin(_age * 1.7f) * 0.5f + 0.5f;
            SetVortexOpen(Mathf.Lerp(0.88f, 1f, breathe));
            SetLightIntensity(settings.lightIntensity * Mathf.Lerp(0.78f, 1.15f, breathe));

            float d = settings.diameter * Mathf.Lerp(0.97f, 1.03f, breathe);
            ApplyVortexScale(d, d, settings.depthScale * settings.diameter);
            SetCoreScale(settings.diameter * (_sphereStyle ? 0.62f : 0.30f));

            if (UseInteractRitual)
                return; // 拾うのは F（TryExecute）から

            if (!TryGetPlayerChest(out Vector3 chest))
                return;

            float distance = Vector3.Distance(transform.position, chest);

            if (!_armed)
            {
                // 一度でも球から離れたら起動する。スタート地点は球の真下なので、
                // これが無いと「目が覚めた瞬間に何かが体に入った」だけになる。
                bool leftOnce = distance > settings.touchRadius * 1.7f;

                // ただし、離れることだけを条件にはしない。
                // 生まれた球へまっすぐ触りに行った人が「触れているのに拾えない」に落ち、
                // 一度引き返さないと進めなくなる。待機に入った時点で登場演出は見終わって
                // いるので、そこから少し待てば近づいたままでも起動してよい。
                bool waitedEnough = settings.armAfterIdleSeconds >= 0f
                    && _idleSeconds >= settings.armAfterIdleSeconds;

                if (!settings.requireLeaveBeforeArm || leftOnce || waitedEnough)
                    _armed = true;
                return;
            }

            if (distance > settings.touchRadius)
                return;

            _phase = Phase.ToHand;
            _absorbing = true;
            _from = transform.position;
            _t = 0f;

            PlayOneShot(settings.absorbClip, settings.absorbVolume);
        }

        // ── 手へ寄る ─────────────────────────────────────────────

        void TickToHand(float dt)
        {
            _t = Mathf.Min(1f, _t + dt / 0.28f);

            Vector3 hand = ResolveHandWorldPosition();

            // 手前で一度ふくらんで、手に触れる。急に縮むと「拾った」より「消えた」に見える。
            float e = 1f - Mathf.Pow(1f - _t, 3f);
            transform.position = Vector3.Lerp(_from, hand, e);

            float d = settings.diameter * Mathf.Lerp(1f, 1.22f, Mathf.Sin(_t * Mathf.PI));
            ApplyVortexScale(d, d, settings.depthScale * d);
            SetCoreScale(d * 0.30f);
            SetFloorAlpha(Mathf.Lerp(0.55f, 0f, _t));
            SetLightIntensity(settings.lightIntensity * Mathf.Lerp(1f, 1.8f, _t));

            if (_t < 1f)
                return;

            _phase = Phase.IntoBody;
            _from = transform.position;
            _t = 0f;

            // 手に触れた。ここから腕を遡る ―― 触手はこの瞬間に生え始める。
            BeginCoilWrap();
        }

        // ── 手から体へ ───────────────────────────────────────────

        void TickIntoBody(float dt)
        {
            // 巻き付きと渦の移動は<b>同じ時計</b>で引く。
            // 別々の尺を持たせると、渦は胸に着いたのに触手はまだ肘、という間ができて
            // 「渦が通った跡に触手が残った」という因果が読めなくなる。
            float duration = settings.coilWrapSeconds > 0.01f ? settings.coilWrapSeconds : 0.42f;
            _t = Mathf.Min(1f, _t + dt / duration);

            if (!TryGetPlayerChest(out Vector3 chest))
            {
                BeginGrant();
                return;
            }

            // 手を離れて胸へ落ちる。手から胸への直線ではなく、一度腕に沿わせる
            // ―― 腕の外を最短で飛ぶと、体に入ったように見えない。
            Vector3 hand = ResolveHandWorldPosition();
            Vector3 a = Vector3.Lerp(Vector3.Lerp(_from, hand, 0.5f), hand, _t);
            Vector3 b = Vector3.Lerp(hand, chest, _t);
            transform.position = Vector3.Lerp(a, b, _t);

            // 通った跡に触手が敷かれていく。渦の位置を引いているのと同じ _t。
            _playerSkill?.SetAcquireCoilWrap01(_t);

            // ── 渦は<b>すぐ退く</b> ──
            //
            // ここが今まで演出が読めなかった正体。
            // 渦は直径 68cm、触手は太さ 4cm ―― <b>17倍の光る球が、
            // 見せたい線とまったく同じ道を、同じ速さで走っていた。</b>
            // 等速で縮めると腕の前半分はずっと球に覆われていて、
            // 何が敷かれたのか一度も見えない。
            //
            // 三乗で落として、腕に入った時点でほぼ消す。
            // 残すのは<b>光だけ</b> ―― 点光源は形を持たないので線を隠さず、
            // 巻き付きの先頭を走る「頭」として腕を照らし続ける。
            float shrink = 1f - _t;
            shrink = shrink * shrink * shrink;
            float d = settings.diameter * Mathf.Lerp(0.04f, 1.22f, shrink);
            ApplyVortexScale(d, d, settings.depthScale * d);
            SetCoreScale(d * 0.30f);
            SetVortexOpen(Mathf.Lerp(1f, 0f, _t));
            SetVortexAlpha(1f - Mathf.Clamp01((_t - 0.20f) / 0.30f));

            // 光は最後まで連れて行く。球が消えても、腕の上を走る明かりが
            // 「今ここまで来た」を示し続ける。
            SetLightIntensity(settings.lightIntensity * Mathf.Lerp(1.8f, 3.0f, _t));

            if (_t >= 1f)
                BeginGrant();
        }

        // ── 腕へ巻きつく ─────────────────────────────────────────

        /// <summary>
        /// 触手を生やし始める。<b>まだ拾い終わっていない。</b>
        ///
        /// 拾い終わってから生やすと、渦が胸に入った<b>後</b>で腕に触手が現れる ――
        /// 入った物と生えた物が別々の出来事に見える。
        /// 手に触れた瞬間から生やして、渦の移動と一緒に伸ばす。
        /// </summary>
        void BeginCoilWrap()
        {
            if (settings.coilWrapSeconds <= 0.01f)
                return;

            ResolvePlayerSkill();
            _playerSkill?.BeginAcquireCoilWrap(Mathf.Max(1f, settings.coilFlashGlow));
        }

        /// <summary>胸へ届いた。発光が跳ねてから、待機の暗さへ落ちていく。</summary>
        void FinishCoilWrap()
        {
            _playerSkill?.FinishAcquireCoilWrap(Mathf.Max(0.05f, settings.coilSettleSeconds));
        }


        /// <summary>
        /// 取得の瞬間。<b>ここだけは強く出す。</b>
        /// ラン中に一度しか起きない上に、これ以降の戦い方が全部この一手に乗るので、
        /// 「今、大きいものを受け取った」が体に残らないと釣り合わない。
        /// </summary>
        void BeginGrant()
        {
            if (_granted)
                return;

            _granted = true;
            if (!_deferAcquire)
                DrainHoleGrantState.Grant();

            PlayOneShot(settings.grantClip, settings.grantVolume);

            if (settings.hitStopSeconds > 0f)
                CombatHitStop.Request(settings.hitStopSeconds, settings.hitStopTimeScale);

            if (settings.cameraShakeAmplitude > 0f)
                GameplayCameraShake.Impulse(settings.cameraShakeAmplitude, 0.38f, 26f, 1.1f);

            FireBurst(settings.burstDiameter);

            // 腕を上がってきた触手が心臓へ食い込む。ここで発光が一度跳ねる。
            // （覚えるのを後にするときは、覚えるときに終える）
            if (!_deferAcquire)
                FinishCoilWrap();

            // 体が反応する。エフェクトだけが動いて本人が無反応だと、
            // 起きたことが自分の体の外側の出来事になる。
            ApplyBodyReaction();

            // 体に入って終わりにしない。胸から画面隅の枠まで運んで、
            // そこで枠が生まれるところまで見せる ―― 持ち物が増えたことが目に見える。
            if ((settings.flyIntoSkillSlot || _quickAcquire) && !_deferAcquire)
                DrainHoleSlotAcquireFx.Play(
                    transform.position, settings.slotLandClip, settings.slotLandVolume);

            if (_quickAcquire)
            {
                ShowQuickAcquireNamePlate();
                FirstAbsorbTargetGuide.Begin();
            }

            if (settings.afterglowSeconds <= 0f)
            {
                Destroy(gameObject);
                return;
            }

            _phase = Phase.Settle;
            _t = 0f;
            SetCoreScale(0f);
            SetFloorAlpha(0f);
            SetVortexAlpha(0f);
            ClearMotes();
        }

        /// <summary>
        /// 上体をよじらせる。方向は<b>手のある側から</b>。
        /// 触手が上がってきた側から押されたように傾くので、
        /// 巻き付いた腕と体の反応が同じ話になる。
        /// </summary>
        void ApplyBodyReaction()
        {
            if (settings.bodyReaction <= 0.001f || _player == null)
                return;

            if (_playerBody == null)
                _playerBody = _player.GetComponentInChildren<PlayerProceduralBodyMotion>(true);

            if (_playerBody == null || !TryGetPlayerChest(out Vector3 chest))
                return;

            _playerBody.ApplyHitRecoil(ResolveHandWorldPosition() - chest, settings.bodyReaction);
        }

        // ── 余韻 ────────────────────────────────────────────────

        /// <summary>
        /// 渦はもう無い。<b>見せる物は腕に移っている。</b>
        ///
        /// 以前はここで手元に残り火の渦を出していたが、
        /// 「光って小さくなる玉」からは何が増えたのか一つも読めなかった。
        /// 増えたのは腕に巻きついた触手そのもので、それは既に体の側で光っている。
        /// ここは胸の光と衝撃波が引くのを待って、静かに退場するだけ。
        /// </summary>
        void TickSettle(float dt)
        {
            // <b>実時間で進める。</b>取得の直後はヒットストップが掛かっているし、
            // 操作ガイドが出ると <c>Time.timeScale</c> が 0 になる。
            // 通常時間で数えると、ここが止まっている間<b>カメラの構えが解かれない</b> ――
            // ガイドを読んでいる数秒間ずっと寄ったままになる。
            // 触手側の落ち着き（DrainHoleArmCoil）も実時間なので、尺も揃う。
            _t = Mathf.Min(
                1f, _t + GameplayWorldPause.DeltaTime / Mathf.Max(0.05f, settings.afterglowSeconds));

            // 光の出どころは胸。ここが動くと「まだ何かが飛んでいる」に見える。
            if (TryGetPlayerChest(out Vector3 chest))
                transform.position = chest;

            // 着床の一撃。跳ね上がってから一気に引く。
            float flash = Mathf.Lerp(2.4f, 0f, _t * _t);
            SetLightIntensity(settings.lightIntensity * flash);

            if (_t >= 1f && _burstTimer < 0f)
                Destroy(gameObject);
        }

        // ── 衝撃波 ──────────────────────────────────────────────

        void FireBurst(float targetDiameter)
        {
            // v3 の真球では、床に寝かせた墨の輪を出さない（球を横切る線と、取得の瞬間に床へ広がる円盤に見えた）
            if (_burst == null || targetDiameter <= 0f || _sphereStyle)
                return;

            _burstTimer = 0f;
            _burstScale = targetDiameter;
            _burst.gameObject.SetActive(true);
        }

        /// <summary>
        /// 外へ弾ける墨。渦と同じ触手メッシュを平らに寝かせて広げているだけなので、
        /// 新しいアセットが要らず、色も筆致も本体と揃う。
        /// </summary>
        void TickBurst(float dt)
        {
            if (_burst == null || _burstTimer < 0f)
                return;

            const float Duration = 0.55f;
            _burstTimer += dt;

            float k = Mathf.Clamp01(_burstTimer / Duration);
            float e = 1f - Mathf.Pow(1f - k, 2.5f);

            _burst.localScale = new Vector3(_burstScale * e, _burstScale * e, _burstScale * e * 0.12f);
            _burst.localRotation = Quaternion.Euler(90f, 0f, _spin * 1.6f);

            if (_burstMaterial != null)
            {
                _burstMaterial.SetFloat(OpenId, Mathf.Lerp(0.35f, 1f, e));
                _burstMaterial.SetFloat(AlphaId, 1f - k * k);
            }

            if (k < 1f)
                return;

            _burstTimer = -1f;
            _burst.gameObject.SetActive(false);

            // 余韻を切ったときは、衝撃波が消えきってから本体を捨てる。
            if (_granted && _phase == Phase.Settle && _t >= 1f)
                Destroy(gameObject);
        }

        // ── 粒 ─────────────────────────────────────────────────

        /// <summary>
        /// 球のまわりを回りながら中心へ落ちていく粒。1 粒ずつ違う傾きの面に乗せてあるので、
        /// 平らな輪ではなく<b>球の表面を流れる</b>ように見える。
        /// 中心へ着いたら外周へ戻す ―― 常に「吸い込まれ続けている」状態が続く。
        /// </summary>
        void TickMotes(float dt)
        {
            if (_motes.Count == 0)
                return;

            bool shrinking = _phase == Phase.ToHand || _phase == Phase.IntoBody;
            float outer = settings.diameter * 1.35f;
            float inner = settings.diameter * 0.14f;

            for (int i = 0; i < _motes.Count; i++)
            {
                Mote m = _motes[i];
                if (m.t == null)
                    continue;

                m.angle += m.angularSpeed * dt;
                m.radius -= m.fallSpeed * dt * (shrinking ? 3.2f : 1f);

                if (m.radius <= inner)
                    m.radius = outer;

                Vector3 local = m.plane * new Vector3(
                    Mathf.Cos(m.angle) * m.radius,
                    Mathf.Sin(m.angle) * m.radius,
                    0f);

                m.t.localPosition = local;

                // 中心へ寄るほど小さく速く見える。落ちている途中だと読める。
                float k = Mathf.InverseLerp(inner, outer, m.radius);
                m.t.localScale = Vector3.one * (settings.diameter * Mathf.Lerp(0.012f, 0.045f, k));

                _motes[i] = m;
            }
        }

        void ClearMotes()
        {
            for (int i = 0; i < _motes.Count; i++)
            {
                if (_motes[i].t != null)
                    Destroy(_motes[i].t.gameObject);
            }

            _motes.Clear();
        }

        // ── プレイヤーの位置 ──────────────────────────────────────

        bool TryGetPlayerChest(out Vector3 chest) =>
            DungeonKeyMarkerUtility.TryGetPlayerChest(ref _player, out chest);

        /// <summary>
        /// 渦を出す手。<see cref="PlayerDrainHoleSkill"/> が解決済みの手を持っているので
        /// そこから借りる ―― 入り口と出口が同じ場所になる。
        /// </summary>
        void ResolvePlayerSkill()
        {
            if (_playerSkill == null && _player != null)
                _playerSkill = _player.GetComponentInChildren<PlayerDrainHoleSkill>(true);
        }

        Vector3 ResolveHandWorldPosition()
        {
            ResolvePlayerSkill();

            if (_playerSkill != null)
                return _playerSkill.HandWorldPosition;

            if (_player != null)
                return _player.position + Vector3.up * 1.25f + _player.forward * 0.35f;

            return transform.position;
        }

        // ── 組み立て ─────────────────────────────────────────────

        void Rebuild()
        {
            ClearMotes();
            DestroyChild(ref _vortex);
            DestroyChild(ref _core);
            DestroyChild(ref _floorRing);
            DestroyChild(ref _burst);
            DestroyChild(ref _moteRoot);

            if (_light != null)
            {
                Destroy(_light.gameObject);
                _light = null;
            }

            if (_loopSource != null)
            {
                Destroy(_loopSource.gameObject);
                _loopSource = null;
            }

            DestroyIfAlive(_vortexMaterial); _vortexMaterial = null;
            DestroyIfAlive(_coreMaterial); _coreMaterial = null;
            DestroyIfAlive(_floorMaterial); _floorMaterial = null;
            DestroyIfAlive(_burstMaterial); _burstMaterial = null;
            DestroyIfAlive(_moteMaterial); _moteMaterial = null;
            DestroyIfAlive(_vortexMesh); _vortexMesh = null;

            BuildCore();
            BuildLight();
            BuildLoopSource();

            if (EnsureShader())
            {
                // 本体はスキルより触手を増やして密にする。近くで止まって見る物なので、
                // 一瞬で読ませる必要がない代わりに、寄っても粗が出ないほうがいい。
                _vortexMesh = DrainHoleMesh.Create(7, 72, 1.6f, 0.04f, 0.15f, 1f);

                _vortex = BuildVortexPiece("Vortex", _vortexMesh, out _vortexMaterial);
                _floorRing = BuildVortexPiece("FloorRing", _vortexMesh, out _floorMaterial);
                _burst = BuildVortexPiece("Burst", _vortexMesh, out _burstMaterial);
                _burst.gameObject.SetActive(false);
            }

            BuildMotes();
            ApplyColors();

            // 登場前は何も見えない状態から始める。
            SetGroupVisible(_phase != Phase.Dormant);
        }

        static void DestroyChild(ref Transform t)
        {
            if (t != null)
                Destroy(t.gameObject);
            t = null;
        }

        Transform BuildVortexPiece(string pieceName, Mesh mesh, out Material material)
        {
            var go = new GameObject(pieceName);
            go.transform.SetParent(transform, false);

            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;

            material = new Material(s_resolvedShader) { name = pieceName + "Mat" };
            material.SetFloat(AlphaId, 1f);
            material.SetFloat(OpenId, 1f);
            material.SetFloat(EdgeWidthId, 0.16f);
            material.SetFloat(EdgeGainId, 5f);
            material.SetFloat(EdgeSoftnessId, 0.35f);
            material.SetFloat(RoughnessId, 0.55f);
            material.SetFloat(RoughScaleId, 26f);
            material.SetFloat(TipFrayId, 0.6f);

            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            return go.transform;
        }

        /// <summary>
        /// 触手の奥に置く黒い玉。触手は隙間だらけなので、これが無いと球にならず
        /// 「回っている線の束」に見える。明るいスタート部屋で灰色にならないよう Unlit。
        /// </summary>
        void BuildCore()
        {
            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = "Core";

            var collider = sphere.GetComponent<Collider>();
            if (collider != null)
                Destroy(collider);

            sphere.transform.SetParent(transform, false);
            _core = sphere.transform;

            // 粒はこの球のメッシュを共有する。プリミティブを人数分作らない。
            _moteMesh = sphere.GetComponent<MeshFilter>().sharedMesh;

            Shader unlit = ResolveUnlitShader();
            if (unlit == null)
                return;

            _coreMaterial = new Material(unlit) { name = "DrainHoleOrbCoreMat" };

            var renderer = sphere.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = _coreMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        void BuildMotes()
        {
            if (settings.moteCount <= 0 || _moteMesh == null)
                return;

            Shader unlit = ResolveUnlitShader();
            if (unlit == null)
                return;

            _moteMaterial = new Material(unlit) { name = "DrainHoleOrbMoteMat" };

            var root = new GameObject("Motes");
            root.transform.SetParent(transform, false);
            _moteRoot = root.transform;

            var random = new System.Random(20260904);

            for (int i = 0; i < settings.moteCount; i++)
            {
                var go = new GameObject("Mote");
                go.transform.SetParent(_moteRoot, false);

                var filter = go.AddComponent<MeshFilter>();
                filter.sharedMesh = _moteMesh;

                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = _moteMaterial;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;

                _motes.Add(new Mote
                {
                    t = go.transform,
                    plane = Quaternion.Euler(
                        (float)random.NextDouble() * 360f,
                        (float)random.NextDouble() * 360f,
                        (float)random.NextDouble() * 360f),
                    angle = (float)random.NextDouble() * Mathf.PI * 2f,
                    radius = Mathf.Lerp(settings.diameter * 0.2f, settings.diameter * 1.35f,
                        (float)random.NextDouble()),
                    angularSpeed = Mathf.Lerp(2.2f, 5.4f, (float)random.NextDouble()),
                    fallSpeed = Mathf.Lerp(0.22f, 0.55f, (float)random.NextDouble()),
                });
            }
        }

        /// <summary>
        /// 待機中の3Dループ。<b>明かりだけだと、視界から外れた瞬間に見失う。</b>
        /// 音があれば背を向けていても位置が分かるので、部屋の中を探し回らずに済む。
        /// 吸い込みに入ったら消す（もう探す必要がない）。
        /// </summary>
        void BuildLoopSource()
        {
            if (settings.idleLoopClip == null || settings.idleLoopVolume <= 0f)
                return;

            var go = new GameObject("OrbLoop");
            go.transform.SetParent(transform, false);

            float range = Mathf.Max(1f, settings.idleLoopRange);

            _loopSource = go.AddComponent<AudioSource>();
            _loopSource.clip = settings.idleLoopClip;
            _loopSource.loop = true;
            _loopSource.playOnAwake = false;

            // 立ち上がりは 0。出現音が鳴っている間はループを持ち上げない。
            _loopSource.volume = 0f;
            _loopSource.spatialBlend = 1f;
            _loopSource.rolloffMode = AudioRolloffMode.Linear;
            _loopSource.minDistance = Mathf.Min(settings.idleLoopNearDistance, range * 0.5f);
            _loopSource.maxDistance = range;
            _loopSource.dopplerLevel = 0f;
        }

        /// <summary>
        /// 出現音が抜けきってからループを立ち上げる。
        /// 同時に鳴らすと出現の一撃がループに濁って、山が1つ減る。
        /// </summary>
        void TickLoopFadeIn(float dt)
        {
            if (_loopSource == null || settings.idleLoopVolume <= 0f)
                return;

            if (settings.idleLoopFadeInSeconds <= 0f)
            {
                _loopSource.volume = settings.idleLoopVolume;
                return;
            }

            float step = settings.idleLoopVolume / settings.idleLoopFadeInSeconds;
            _loopSource.volume = Mathf.MoveTowards(
                _loopSource.volume, settings.idleLoopVolume, step * dt);
        }

        /// <summary>ワンショット。敵の耳には届けない ―― 拾ったご褒美が索敵の材料になる筋合いはない。</summary>
        void PlayOneShot(AudioClip clip, float volume)
        {
            if (clip == null || volume <= 0f)
                return;

            CombatOneShotAudio.PlayAtPoint(
                clip, transform.position, volume, emitWorldSound: false);
        }

        void FadeOutLoop(float dt)
        {
            if (_loopSource == null)
                return;

            _loopSource.volume = Mathf.MoveTowards(_loopSource.volume, 0f, dt * 3f);
            if (_loopSource.volume <= 0.001f)
            {
                Destroy(_loopSource.gameObject);
                _loopSource = null;
            }
        }

        void BuildLight()
        {
            if (settings.lightIntensity <= 0f)
                return;

            var go = new GameObject("OrbLight");
            go.transform.SetParent(transform, false);

            _light = go.AddComponent<Light>();
            _light.type = LightType.Point;
            _light.color = settings.rimColor;
            _light.intensity = settings.lightIntensity;
            _light.range = settings.lightRange;
            _light.shadows = LightShadows.None;
        }

        static Shader ResolveUnlitShader() =>
            Shader.Find("Universal Render Pipeline/Unlit")
            ?? Shader.Find("Unlit/Color")
            ?? Shader.Find("Sprites/Default");

        // ── 見た目の書き込み ──────────────────────────────────────

        void ApplyColors()
        {
            SetPieceColor(_vortexMaterial);
            SetPieceColor(_floorMaterial);
            SetPieceColor(_burstMaterial);

            SetUnlitColor(_coreMaterial, settings.inkColor);
            SetUnlitColor(_moteMaterial, settings.rimColor);

            if (_light != null)
            {
                _light.color = settings.rimColor;
                _light.range = settings.lightRange;
            }
        }

        void SetPieceColor(Material m)
        {
            if (m == null)
                return;

            m.SetColor(InkColorId, settings.inkColor);
            m.SetColor(RimColorId, settings.rimColor);
        }

        // URP の Unlit は _BaseColor、ビルトインの Unlit は _Color。両方に書いておく。
        static void SetUnlitColor(Material m, Color color)
        {
            if (m == null)
                return;

            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
        }

        void ApplyVortexScale(float x, float y, float z)
        {
            if (_vortex != null)
                _vortex.localScale = new Vector3(x, y, Mathf.Max(0.01f, z));

            if (_floorRing != null)
            {
                float s = Mathf.Max(x, y) * settings.floorRingScale;
                _floorRing.localScale = new Vector3(s, s, s * 0.05f);
            }
        }

        void SetCoreScale(float diameterMeters)
        {
            if (_core != null)
                _core.localScale = Vector3.one * Mathf.Max(0f, diameterMeters);
        }

        void SetVortexOpen(float open)
        {
            if (_vortexMaterial != null)
                _vortexMaterial.SetFloat(OpenId, Mathf.Clamp01(open));
        }

        void SetVortexAlpha(float alpha)
        {
            if (_vortexMaterial != null)
                _vortexMaterial.SetFloat(AlphaId, Mathf.Clamp01(alpha));
        }

        void SetFloorAlpha(float alpha)
        {
            if (_floorMaterial != null)
                _floorMaterial.SetFloat(AlphaId, Mathf.Clamp01(alpha));
        }

        void SetLightIntensity(float value)
        {
            if (_light != null)
                _light.intensity = Mathf.Max(0f, value);
        }

        void SetGroupVisible(bool visible)
        {
            if (_vortex != null) _vortex.gameObject.SetActive(visible);
            if (_core != null) _core.gameObject.SetActive(visible);
            if (_floorRing != null) _floorRing.gameObject.SetActive(visible && !_sphereStyle);
            if (_moteRoot != null) _moteRoot.gameObject.SetActive(visible);
            if (_light != null) _light.gameObject.SetActive(visible);
        }

        /// <summary>
        /// 渦の口をカメラへ向け続けながら、自分の軸で回す。
        /// 触手は向きを持つ形なので、置きっぱなしだと横から見たとき線の束になる。
        /// 口を見せ続けることで、どこから見ても「回っている穴」に見える。
        ///
        /// 床の影だけは寝かせたまま。床に張り付いている物がカメラを向くと嘘になる。
        /// </summary>
        void FaceCamera()
        {
            Camera cam = Camera.main;

            if (_vortex != null && cam != null)
            {
                Vector3 away = transform.position - cam.transform.position;
                if (away.sqrMagnitude > 0.0001f)
                {
                    Quaternion facing = Quaternion.LookRotation(away.normalized, Vector3.up);
                    // 演出中は、頭上で口を下（主人公）へ向ける
                    if (_phase == Phase.Ritual && _mouthDown > 0.001f)
                    {
                        // 口（-Z）を _mouthDir へ向ける
                        Vector3 back = -_mouthDir;
                        Vector3 upHint = Mathf.Abs(Vector3.Dot(back, Vector3.up)) > 0.95f ? Vector3.forward : Vector3.up;
                        facing = Quaternion.Slerp(facing, Quaternion.LookRotation(back, upHint), _mouthDown);
                    }
                    _vortex.rotation = facing * Quaternion.Euler(0f, 0f, _spin);
                }
            }

            if (_floorRing != null)
            {
                _floorRing.localRotation = Quaternion.Euler(90f, 0f, -_spin * 0.45f);
                // v3 の真球: 寝かせた輪は球の中心の高さにあるので、横から見ると球を横切る白い線になる。毎フレーム消しておく
                if (_sphereStyle && _floorRing.gameObject.activeSelf) _floorRing.gameObject.SetActive(false);
            }
        }

        bool EnsureShader()
        {
            if (vortexShader != null)
            {
                s_resolvedShader = vortexShader;
                return true;
            }

            if (s_resolvedShader != null)
                return true;

            s_resolvedShader = Shader.Find("DIMAZE/Combat/DrainHole");
            if (s_resolvedShader != null)
                return true;

            Debug.LogWarning(
                $"[{nameof(DrainHoleOrbPickup)}] シェーダー 'DIMAZE/Combat/DrainHole' が見つかりません。"
                + " S_DrainHole.shader が Assets 内にあるか、Vortex Shader に直接割り当ててください。"
                + " 黒い玉だけが置かれます。",
                this);
            return false;
        }

        // ── F で触れる（2026-10-17） ───────────────────────────────

        public bool IsAvailable(Transform player)
        {
            if (!UseInteractRitual || player == null || _phase != Phase.Idle || _granted)
                return false;
            if (DungeonWakeUpSequence.IsPlaying || DrainOrbRitualDirector.IsPlaying)
                return false;
            return GetDistanceSqr(player) <= InteractRadius * InteractRadius;
        }

        public string GetDisplayLabel() => GameStrings.Get("interact.drainorb.touch");

        public Sprite GetDisplayIcon() => null;

        public float GetDistanceSqr(Transform player)
        {
            if (player == null)
                return float.MaxValue;
            Vector3 d = player.position - _anchor;
            if (Mathf.Abs(d.y) > 3f)
                return float.MaxValue;
            d.y = 0f;
            return d.sqrMagnitude;
        }

        public bool TryExecute(Transform player)
        {
            if (!IsAvailable(player))
                return false;
            _player = player;
            // 2026-11-06 本人「演出がどうしても低クオリティだから、演出なしでも能力を手に入れたって分かるようにしたい」:
            // スペルイーターのときは長い取得演出を流さない。触れたら手へ飛びつき → 右下の技の枠へ飛んで光る → 名前の帯、
            // その後は最初に何を吸えばいいかを矢印で指す（FirstAbsorbTargetGuide）。操作は止めない
            if (QuickAcquire && SpellEaterVisual.AnyActive)
            {
                BeginQuickAcquire();
                return true;
            }
            // スペルイーター（2026-11-05）: 有効なら新しい取得演出。流せなければ古い演出
            if (SpellEaterAcquireCinematic.TryPlay(player, this))
                return true;
            DrainOrbRitualDirector director = DrainOrbRitualDirector.For(player);
            if (director == null)
                return false;
            director.Play(this);
            return true;
        }

        /// <summary>ON なら、スペルイーターの取得は長い演出なしの短い取り方にする（2026-11-06）。</summary>
        public static bool QuickAcquire = true;
        bool _quickAcquire;

        void BeginQuickAcquire()
        {
            _quickAcquire = true;
            _phase = Phase.ToHand;
            _absorbing = true;
            _from = transform.position;
            _t = 0f;
            PlayOneShot(settings.absorbClip, settings.absorbVolume);
        }

        void ShowQuickAcquireNamePlate()
        {
            bool pad = ActionGlyph.IsPad;
            string keyText = InputGlyphVisuals.ResolveDisplayText(ActionGlyph.ResolveGlyphKey("Player/Decoy", pad, pad ? "RT" : "R"), pad);
            BossNamePlate.Show("新しい力", "スペルイーター", GameStrings.Latin("NEW ABILITY", "NOVO PODER"), "SPELL EATER", 3.4f,
                new Vector2(0f, -250f), "<b>" + keyText + "</b>   " + GameStrings.T("魔法を喰らう", "Eat magic", "Devorar magia"));
            // 魔力の杭を最初に 5 本（2026-11-09。本数は仮）。スペルイーターで食いついて飛べる
            MagicStakeBootstrap.GrantStarterStakes(5);
        }

        // ── 演出から動かす口 ─────────────────────────────────────

        public float BaseDiameter => settings.diameter;

        public bool IsGrantedNow => _granted;

        public Vector3 PlayerHandPosition => ResolveHandWorldPosition();

        /// <summary>演出が始まった。以後、位置と大きさは <see cref="RitualPose"/> で決まる。</summary>
        public void RitualBegin()
        {
            _phase = Phase.Ritual;
            _absorbing = true; // 演出の途中で消えても、取得はさせる（OnDestroy）
            _ritualPos = transform.position;
            _ritualDiameter = settings.diameter;
            _mouthDown = 0f;
            _pulse = 1f;
            PlayOneShot(settings.absorbClip, settings.absorbVolume);
        }

        /// <summary>演出から位置・大きさ・口の向きを決める。<paramref name="mouthWeight"/> 0 = カメラを向く / 1 = <paramref name="mouthDir"/> を向く。</summary>
        public void RitualPose(Vector3 position, float diameter, Vector3 mouthDir, float mouthWeight)
        {
            _ritualPos = position;
            _ritualDiameter = Mathf.Max(0.05f, diameter);
            if (mouthDir.sqrMagnitude > 1e-4f)
                _mouthDir = mouthDir.normalized;
            float before = _mouthDown;
            _mouthDown = Mathf.Clamp01(mouthWeight);
            // 手から渦が開ききった瞬間に一度だけ大きく鳴らす
            if (before < 0.9f && _mouthDown >= 0.9f)
            {
                PlayOneShot(settings.emergeClip, settings.emergeVolume * 0.8f);
                if (settings.cameraShakeAmplitude > 0f)
                    GameplayCameraShake.Impulse(settings.cameraShakeAmplitude * 0.5f, 0.3f, 22f, 0.7f);
            }
        }

        /// <summary>ドクンと脈打つ。<paramref name="strength"/> が大きいほど大きく膨らみ、光と揺れも強い。</summary>
        public void RitualHeartbeat(float strength)
        {
            _pulse = Mathf.Max(_pulse, strength * 1.6f);
            if (settings.absorbClip != null)
                CombatOneShotAudio.PlayAtPoint(settings.absorbClip, transform.position, settings.absorbVolume * (0.7f + 0.3f * strength), 0.55f, 0.62f, emitWorldSound: false);
            if (settings.grantClip != null && strength >= 1.2f)
                CombatOneShotAudio.PlayAtPoint(settings.grantClip, transform.position, settings.grantVolume * 0.35f, 0.7f, 0.75f, emitWorldSound: false);
            if (settings.cameraShakeAmplitude > 0f)
                GameplayCameraShake.Impulse(settings.cameraShakeAmplitude * 0.35f * strength, 0.22f, 18f, 0.6f);
            FireBurst(settings.burstDiameter * 0.25f * strength);
        }

        /// <summary>妖精を 1 匹食べた。渦がぶるっと膨らむ。</summary>
        public void RitualPulse()
        {
            _pulse = Mathf.Max(_pulse, 1f);
            if (settings.absorbClip != null)
                CombatOneShotAudio.PlayAtPoint(settings.absorbClip, transform.position, settings.absorbVolume * 0.6f, 1.15f, 1.3f, emitWorldSound: false);
        }

        System.Collections.Generic.List<Behaviour> _ritualHiddenLights;
        System.Collections.Generic.List<Renderer> _ritualHiddenRenderers;

        /// <summary>
        /// 球の見た目を隠す／戻す。吸い出す間は、プレイヤーのいつもの渦（<see cref="PlayerDrainHoleSkill.BeginPuppetVortex"/>）に入れ替えるため。
        /// </summary>
        public void RitualSetHidden(bool hidden)
        {
            if (hidden)
            {
                if (_ritualHiddenRenderers != null)
                    return;
                _ritualHiddenRenderers = new System.Collections.Generic.List<Renderer>();
                _ritualHiddenLights = new System.Collections.Generic.List<Behaviour>();
                foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
                    if (r.enabled) { r.enabled = false; _ritualHiddenRenderers.Add(r); }
                foreach (Light l in GetComponentsInChildren<Light>(true))
                    if (l.enabled) { l.enabled = false; _ritualHiddenLights.Add(l); }
            }
            else
            {
                if (_ritualHiddenRenderers != null)
                    foreach (Renderer r in _ritualHiddenRenderers) if (r != null) r.enabled = true;
                if (_ritualHiddenLights != null)
                    foreach (Behaviour l in _ritualHiddenLights) if (l != null) l.enabled = true;
                _ritualHiddenRenderers = null;
                _ritualHiddenLights = null;
            }
        }

        /// <summary>手に触れた。腕から胸へ触手が絡み付き始める。</summary>
        public void RitualBeginWrap() => BeginCoilWrap();

        public void RitualSetWrap(float wrap01) => _playerSkill?.SetAcquireCoilWrap01(wrap01);

        /// <summary>手に収まった。いつもの取得（衝撃・枠へ飛ぶアイコン・巻き付きの発光）。</summary>
        public void RitualGrant() => RitualGrant(false);

        /// <summary>
        /// 取得演出の「取得」の瞬間（光・音・体の反応）。<paramref name="deferAcquire"/> が true なら、
        /// 技を覚える処理（DrainHoleGrantState.Grant と、胸から技の枠へ飛ぶ演出）はまだしない。
        /// 返した処理を演出が終わってから呼ぶと覚える（2026-10-18: 獲得は演出が終わってから）。
        /// </summary>
        public System.Action RitualGrant(bool deferAcquire)
        {
            if (_granted)
                return null;
            _deferAcquire = deferAcquire;
            // 覚えるのを後にするときは、いつもの触手の巻き上がりは演出側が動かす（ここで一気に出さない）
            if (!deferAcquire)
                _playerSkill?.SetAcquireCoilWrap01(1f);
            transform.position = ResolveHandWorldPosition();
            BeginGrant();
            if (!deferAcquire)
                return null;
            bool fly = settings.flyIntoSkillSlot;
            AudioClip clip = settings.slotLandClip;
            float vol = settings.slotLandVolume;
            Transform player = _player;
            PlayerDrainHoleSkill skill = _playerSkill;
            float settle = Mathf.Max(0.05f, settings.coilSettleSeconds);
            return () =>
            {
                DrainHoleGrantState.Grant();
                // 覚えた後で巻き付きを終える（先に終えると、覚えるまでの間に触手が消える）
                skill?.FinishAcquireCoilWrap(settle);
                if (fly)
                {
                    Vector3 from = player != null ? player.position + Vector3.up * 1.2f : Vector3.zero;
                    DrainHoleSlotAcquireFx.Play(from, clip, vol);
                }
            };
        }

        bool _deferAcquire;

        bool _sphereStyle;

        /// <summary>
        /// 取得演出 v3: 球を真球に見せる。床の輪を消し、黒い芯を大きくし、縁の色をいつもの渦と同じにする。
        /// （前は床と平行な青い輪が広がって、水たまりや波紋に見えた）
        /// </summary>
        public void RitualSphereStyle(bool on, Color? rim = null)
        {
            _sphereStyle = on;
            if (_floorRing != null) _floorRing.gameObject.SetActive(!on);
            if (on && rim.HasValue)
            {
                settings.rimColor = rim.Value;
                ApplyColors();
            }
        }

        void TickRitual(float dt)
        {
            _pulse = Mathf.MoveTowards(_pulse, 0f, GameplayWorldPause.DeltaTime * 3.5f);
            transform.position = _ritualPos;
            float d = _ritualDiameter * (1f + 0.22f * _pulse);
            ApplyVortexScale(d, d, settings.depthScale * d);
            SetCoreScale(d * (_sphereStyle ? 0.62f : 0.30f));
            SetVortexOpen(1f);
            SetVortexAlpha(1f);
            SetFloorAlpha(Mathf.Lerp(0.55f, 0f, _mouthDown));
            SetLightIntensity(settings.lightIntensity * Mathf.Lerp(1f, 2.4f, _mouthDown) * (1f + 0.6f * _pulse));
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.55f, 0.80f, 1f, 0.35f);
            Gizmos.DrawWireSphere(transform.position, settings.touchRadius);
        }
    }
}
