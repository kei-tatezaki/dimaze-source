using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// ボス登場演出の「段取り」。カメラの構図・尺、松明を点けるタイミング、
    /// 主人公のひるみまでを 1 枚のアセットにまとめる。
    ///
    /// <para>
    /// 演出の流れ（<see cref="DungeonBossRoomDirector"/> がこの順で回す）:
    /// <list type="number">
    /// <item>暗転 ── 部屋の松明を全部消す。何も見えない。</item>
    /// <item>1 本目が「ボォッ」と点く ── 直後にボスが落ちてくる。</item>
    /// <item>着地 ── 衝撃と同時に 2 本目。カメラは足元に付いている。</item>
    /// <item>舐め上げ ── 足元から顔まで、カメラがゆっくり昇る。</item>
    /// <item>咆哮 ── 顔のアップで吼える。3 本目が点く。主人公がひるむ。</item>
    /// <item>引き ── 吼え続けるボスからカメラが離れていく。残りの松明が次々点いて部屋が現れる。</item>
    /// <item>2 ショット ── 斜めから主人公とボスを 1 枚に収めて終わる。</item>
    /// </list>
    /// </para>
    ///
    /// <para>
    /// 距離は m、高さの「比率」はボスの身長に対する割合。身長は実行時に
    /// Renderer の境界から測るので、体格の違うボスでも同じアセットで成立する。
    /// </para>
    /// </summary>
    [CreateAssetMenu(
        fileName = "BossIntroStagingProfile",
        menuName = "Dungeon/Boss Intro Staging Profile")]
    public class BossIntroStagingProfile : ScriptableObject
    {
        static BossIntroStagingProfile s_fallback;

        /// <summary>アセットが未設定のときに使う既定値。実行時に 1 つだけ作る。</summary>
        public static BossIntroStagingProfile Fallback
        {
            get
            {
                if (s_fallback == null)
                {
                    s_fallback = CreateInstance<BossIntroStagingProfile>();
                    s_fallback.name = "BossIntroStagingProfile (Fallback)";
                    s_fallback.hideFlags = HideFlags.HideAndDontSave;
                }

                return s_fallback;
            }
        }

        // ─────────────────────────────────────────────
        [Header("① 暗転")]
        [Tooltip("演出の頭で部屋の松明を全部消す。OFF なら消灯せず、明るいまま演出が進む。")]
        public bool extinguishTorchesAtStart = true;

        [Tooltip("消してから 1 本目が点くまでの静寂（秒）。ここで観客が「何も見えない」に気づく。")]
        [Min(0f)] public float darknessSeconds = 1.1f;

        // ─────────────────────────────────────────────
        [Header("② 1 本目の松明 → 落下")]
        [Tooltip("1 本目が点いてから落下が始まるまでの待ち（秒）。\n"
            + "明かりが点いて、部屋の形が見えて、そこへ落ちてくる。0 だと点火と落下が重なって読めない。")]
        [Min(0f)] public float afterFirstTorchSeconds = 0.75f;

        [Tooltip("落下の前に地鳴りと砂埃を挟む（BossEncounterDefinition の予兆設定を使う）。")]
        public bool useDropPremonition = true;

        // ─────────────────────────────────────────────
        [Header("③ 着地")]
        [Tooltip("着地と同時に点ける松明の本数。衝撃で炎が飛び移ったように見える。")]
        [Min(0)] public int torchesOnLanding = 1;

        [Tooltip("着地してから舐め上げが始まるまでの溜め（秒）。足元を見せたまま止まる時間。")]
        [Min(0f)] public float feetHoldSeconds = 0.55f;

        // ─────────────────────────────────────────────
        [Header("④ 舐め上げ（足元 → 顔）")]
        [Tooltip("足元から顔まで昇りきるのにかける秒数。長いほど「見上げた」感じが強くなるが、\n"
            + "3 秒を超えると間延びする。")]
        [Min(0.1f)] public float craneUpSeconds = 1.9f;

        [Tooltip("顔に着いてから咆哮までの溜め（秒）。目が合っている時間。")]
        [Min(0f)] public float faceHoldSeconds = 0.45f;

        // ─────────────────────────────────────────────
        [Header("⑤ 咆哮")]
        [Tooltip("咆哮と同時に点ける松明の本数。")]
        [Min(0)] public int torchesOnRoar = 1;

        [Tooltip("咆哮を顔のアップのまま見せる秒数。この後で引きに入る。\n"
            + "下の『クリップに合わせる』が ON なら、この値は寄りと引きの<b>比率</b>としてだけ使われる。")]
        [Min(0f)] public float roarCloseSeconds = 1.7f;

        [Tooltip("咆哮の寄り＋引きの合計尺を、実際の咆哮アニメの長さに合わせる。\n\n"
            + "固定秒数だと必ずどちらかがずれる。クリップが 3.43 秒なのに演出が 5.1 秒使えば、\n"
            + "吼え終わった棒立ちのボスをカメラが 1.7 秒かけて引く。逆に短ければ\n"
            + "吼えている途中で 2 ショットへ移ってしまう。\n"
            + "ボスごとにクリップの長さは違う（このプロジェクトでは 3.43 秒と 1.97 秒）ので、\n"
            + "尺のほうをアニメに合わせるのが唯一の噛み合わせ方。\n\n"
            + "ステート名は BossEncounterDefinition.introRoarStateName で指定する。")]
        public bool fitRoarBeatsToClip = true;

        [Tooltip("咆哮アニメの何割を演出に使うか。\n"
            + "1.0＝吼え終わりと引き終わりがちょうど重なる。\n"
            + "0.9 くらいにすると、引き切ってから一瞬だけ余韻が残る。")]
        [Range(0.5f, 1.3f)] public float roarBeatClipCoverage = 0.95f;

        // ─────────────────────────────────────────────
        [Header("⑥ 引き（咆哮しながら離れる）")]
        [Tooltip("顔から全身の引きへ移るのにかける秒数。\n"
            + "ここは急がない。吼え続けているボスから少しずつ離れていく時間が、\n"
            + "そのまま『相手の全体像を知る』時間になる。")]
        [Min(0.1f)] public float pullBackSeconds = 2.9f;

        [Tooltip("引ききってから 2 ショットへ移るまでの間（秒）。")]
        [Min(0f)] public float roarWideHoldSeconds = 0.9f;

        // ─────────────────────────────────────────────
        [Header("⑥-b 松明の連鎖")]
        [Tooltip("残りの松明を、引き〜2 ショットのカメラ移動が終わるまでに点け切る。\n"
            + "ON なら間隔は本数から自動計算されるので、松明を増減しても\n"
            + "「カメラが止まった時にはもう全部点いている」が崩れない。\n"
            + "OFF にすると下の固定間隔を使う。")]
        public bool fitTorchTrickleToCameraMove = true;

        [Tooltip("カメラ移動の尺の何割で点け切るか。1.0 だと着いた瞬間に最後の 1 本が点いて慌ただしい。\n"
            + "0.85 くらいにして、止まる少し手前で点け終えるのが落ち着く。")]
        [Range(0.4f, 1f)] public float torchTrickleFinishRatio = 0.85f;

        [Tooltip("自動計算を切ったときの固定間隔（秒）。")]
        [Min(0.05f)] public float torchTrickleIntervalSeconds = 0.32f;

        // ─────────────────────────────────────────────
        [Header("⑦ 2 ショット")]
        [Tooltip("引きの位置から 2 ショットへ<b>カットで切り替える</b>。\n\n"
            + "引きのカメラはボスとプレイヤーの間（プレイヤーの前方）に居るのに対し、\n"
            + "2 ショットはプレイヤーの後ろにある。この 2 点を補間で繋ぐと、\n"
            + "カメラがプレイヤーの脇をすり抜けて正面を舐めてから背後へ回り込む。\n"
            + "『なぜか一度プレイヤーを正面から映す』のはこれ。カットなら起きない。")]
        public bool cutToTwoShot = true;

        [Tooltip("補間で繋ぐ場合（上が OFF）の秒数。カットなら使われない。")]
        [Min(0.1f)] public float toTwoShotSeconds = 1.7f;

        [Tooltip("2 ショットを見せてから操作を返すまでの秒数。ここが対峙の間になる。")]
        [Min(0f)] public float twoShotHoldSeconds = 1.4f;

        [Tooltip("2 ショットに着いた時点で、残っている松明を必ず全部点ける。\n"
            + "最後に映る 1 枚は、部屋が完全に照らされた状態でなければならない。\n"
            + "OFF だと本数と尺の噛み合わせ次第で点け残る。")]
        public bool igniteAllTorchesOnTwoShot = true;

        // ─────────────────────────────────────────────
        [Header("構図：ボスの体格への追従")]
        [Tooltip("カメラの『距離』もボスの身長に比例させる。\n"
            + "高さは既に身長比で持っているが、距離を絶対値のままにすると、\n"
            + "身長 11m のボスと 5.6m のボスで同じ 4.2m から顔を撮ることになり、\n"
            + "大きい方は顔が画面から溢れ、小さい方は遠すぎて寄りに見えない。")]
        public bool scaleDistancesWithBossHeight = true;

        [Tooltip("下の距離を『身長何 m のボス向けに決めた値か』。\n"
            + "実際のボスがこれより大きければ距離も比例して伸びる。")]
        [Min(0.5f)] public float referenceBossHeight = 11f;

        [Tooltip("伸縮の下限／上限。極端な体格でも部屋の外へ出ないための歯止め。")]
        public Vector2 distanceScaleClamp = new Vector2(0.45f, 1.6f);

        // ─────────────────────────────────────────────
        [Header("構図：足元ショット")]
        [Tooltip("ボスの正面 何 m の位置に立つか。小さいほど圧が強い。")]
        [Min(0.5f)] public float feetDistance = 3.4f;

        [Tooltip("正面から左右へずらす量（m）。0 だと真正面で図解っぽくなる。")]
        public float feetSideOffset = 1.1f;

        [Tooltip("カメラの高さ（m）。低いほど見上げる角度が付く。")]
        [Min(0.05f)] public float feetCameraHeight = 0.45f;

        [Tooltip("見る点の高さ（m）。足そのもの。")]
        [Min(0f)] public float feetLookHeight = 0.35f;

        [Range(20f, 90f)] public float feetFieldOfView = 42f;

        // ─────────────────────────────────────────────
        [Header("構図：顔ショット（高さはボスの身長比）")]
        [Min(0.5f)] public float faceDistance = 4.2f;
        public float faceSideOffset = 1.0f;

        [Tooltip("カメラの高さ ÷ ボスの身長。0.75 で「やや見上げる」。1.0 で目線の高さ。")]
        [Range(0.1f, 1.4f)] public float faceCameraHeightRatio = 0.78f;

        [Tooltip("見る点の高さ ÷ ボスの身長。0.88 あたりが顔。")]
        [Range(0.1f, 1.2f)] public float faceLookHeightRatio = 0.88f;

        [Range(20f, 90f)] public float faceFieldOfView = 38f;

        // ─────────────────────────────────────────────
        [Header("構図：引きショット")]
        [Min(1f)] public float roarWideDistance = 11f;
        public float roarWideSideOffset = 3.2f;

        [Range(0.1f, 2f)] public float roarWideCameraHeightRatio = 0.95f;
        [Range(0.05f, 1.2f)] public float roarWideLookHeightRatio = 0.55f;

        [Range(20f, 90f)] public float roarWideFieldOfView = 46f;

        // ─────────────────────────────────────────────
        [Header("構図：2 ショット（主人公＋ボス）")]
        [Tooltip("主人公の真後ろから何度回り込むか。\n"
            + "0°＝真後ろ。背中は一番よく見えるが、主人公がボスを隠す。\n"
            + "20〜35°＝肩越し。背中を見せたまま、ボスが肩の横に抜ける。\n"
            + "55〜70°＝斜め。2 人を横から並べて見る。背中はほぼ見えない。\n"
            + "90°＝真横。")]
        [Range(0f, 90f)] public float twoShotYawDegrees = 27f;

        [Tooltip("主人公を画面の左に置く（ボスは右奥になる）。OFF で左右が入れ替わる。\n"
            + "カメラは主人公の反対側の肩の後ろに立つので、ON ならカメラは主人公の右後ろ。")]
        public bool twoShotPlayerOnScreenLeft = true;

        [Tooltip("主人公の後ろ何 m にカメラを置くか（体格で伸縮する）。\n"
            + "小さいほど背中が大きく写る。肩越しなら 3〜5m。")]
        [Min(0.5f)] public float twoShotBackDistance = 4f;

        [Tooltip("後退距離の下限／上限（伸縮とボスの収まり補正を掛けたあとの最終値）。")]
        [Min(1f)] public float twoShotMinBackDistance = 3f;
        [Min(2f)] public float twoShotMaxBackDistance = 14f;

        [Tooltip("カメラの高さ ÷ ボスの身長。")]
        [Range(0.1f, 2f)] public float twoShotCameraHeightRatio = 0.62f;

        [Tooltip("カメラの高さの下限（m）。小さいボスでも主人公の頭より上から見下ろすために要る。\n"
            + "身長比だけだと、小さいボスでカメラが腰の高さまで落ちて背中が画面を覆う。")]
        [Min(0.5f)] public float twoShotMinCameraHeight = 2.1f;

        [Tooltip("ボスを画面のどこに置くか。0＝中央、+1＝右端、-1＝左端。\n"
            + "主人公を左に置くなら +0.25〜0.35 くらい。\n"
            + "ここを 0 のままにすると、カメラがボスを正面に捉えるので\n"
            + "ボスは必ず画面中央に来て『右奥』にならない。")]
        [Range(-0.8f, 0.8f)] public float twoShotBossScreenX = 0.3f;

        [Tooltip("注視点の高さをどちら寄りにするか。0＝主人公の胸、1＝ボスの体。\n"
            + "上げるほどカメラが上を向き、主人公が画面の下へ沈む（肩越しらしくなる）。")]
        [Range(0f, 1f)] public float twoShotFocusBias = 0.58f;

        [Tooltip("注視点の主人公側の高さ（m）。胸のあたり。")]
        [Min(0f)] public float twoShotPlayerFocusHeight = 1.2f;

        [Tooltip("注視点のボス側の高さ ÷ 身長。")]
        [Range(0.1f, 1.2f)] public float twoShotBossFocusRatio = 0.5f;

        [Tooltip("縦の余白（m）。ボスの頭上と足元の余裕。\n"
            + "ボスがこの余白ごと画角に入るまで、カメラは後ろへ下がる。")]
        [Min(0f)] public float twoShotVerticalMargin = 1.6f;

        [Range(20f, 90f)] public float twoShotFieldOfView = 48f;

        // ─────────────────────────────────────────────
        [Header("天井抜け防止")]
        [Tooltip("カメラを着地点から何 m より上へ上げないか。\n"
            + "ボス部屋は箱なので、大きいボスの顔を狙うと引きの構図がそのまま天井を突き抜ける。\n"
            + "部屋の内寸より少し低い値を入れる（この部屋は内寸およそ 7.8m なので 6.6m）。")]
        [Min(1f)] public float maxCameraHeight = 6.6f;

        [Header("壁抜け防止")]
        [Tooltip("カメラが壁に刺さらないよう、注視点側へ引き寄せる。")]
        public bool avoidWalls = true;

        [Tooltip("壁とみなすレイヤ。プレイヤーや敵のレイヤは外しておくこと。")]
        public LayerMask wallMask = ~0;

        [Tooltip("壁を探す線の太さ（m）。ニアクリップより大きくする。")]
        [Min(0.05f)] public float wallProbeRadius = 0.35f;

        [Tooltip("壁に寄せたとき、注視点からこれ以上は近づけない（m）。")]
        [Min(0.5f)] public float wallMinDistance = 1.8f;

        // ─────────────────────────────────────────────
        [Header("主人公のひるみ（咆哮のピーク）")]
        [Tooltip("咆哮に合わせて主人公をひるませる。声を浴びた側が無反応だと、\n"
            + "咆哮が『音が鳴っただけ』になる。")]
        public bool playerFlinchOnRoar = true;

        [Tooltip("咆哮のトリガーからひるむまでの待ち（秒）。実際に声を上げる瞬間に合わせる。\n"
            + "BossEncounterDefinition の roarDistortionDelaySeconds と揃えるのが基本。")]
        [Min(0f)] public float playerFlinchDelaySeconds = 0.9f;

        [Tooltip("主人公の Animator に打つトリガー名。無ければ後ずさりだけで成立させる。")]
        public string playerFlinchTriggerName = "Flinch";

        [Tooltip("後ろへ下がる距離（m）。大きいと逃げに見えるので 0.5m 前後。")]
        [Min(0f)] public float playerFlinchBackDistance = 0.55f;

        [Tooltip("後ずさりにかける秒数。")]
        [Min(0.05f)] public float playerFlinchSeconds = 0.42f;

        [Tooltip("ひるんでいる間、主人公をボスの方へ向ける。目を逸らさず後ずさる形になる。")]
        public bool playerFacesBossWhileFlinching = true;

        // ─────────────────────────────────────────────
        [Header("デバッグ")]
        [Tooltip("各ビートの開始を Console へ出す。尺の調整中だけ ON にする。")]
        public bool logStaging;

        /// <summary>
        /// 演出全体のおおよその尺（秒）。
        /// <see cref="BossEncounterDefinition.introTimeoutSeconds"/> がこれより短いと
        /// 途中で打ち切られるので、突き合わせに使う。
        /// </summary>
        /// <summary>
        /// このボスに対する距離の伸縮率。
        ///
        /// <para>
        /// 高さは身長比で持っているので体格に自動で追従するが、距離だけは絶対値なので
        /// 置き去りになる。同じ 4.2m から撮っても、11m のボスは顔が溢れ、
        /// 5.6m のボスは寄りきらない。距離もここで揃える。
        /// </para>
        /// </summary>
        public float ResolveDistanceScale(float bossHeight)
        {
            if (!scaleDistancesWithBossHeight || referenceBossHeight <= 0.01f)
                return 1f;

            float scale = bossHeight / referenceBossHeight;
            return Mathf.Clamp(scale, distanceScaleClamp.x, distanceScaleClamp.y);
        }

        /// <summary>
        /// 残りの松明を <paramref name="remainingTorches"/> 本、カメラ移動の間に
        /// 点け切るための間隔（秒）を返す。
        ///
        /// <para>
        /// 固定間隔だと、松明を 1 本足しただけで点け終わりがカメラの停止より後ろへずれる。
        /// 最後の 1 枚に暗い壁が残っていると、それまでの積み上げが台無しになるので、
        /// 本数のほうを尺に合わせる。
        /// </para>
        /// </summary>
        /// <param name="actualPullBackSeconds">
        /// 実際に使う引きの秒数。咆哮アニメに合わせて縮んでいることがあるので、
        /// <see cref="pullBackSeconds"/> ではなく走る直前の実値を渡す。
        /// </param>
        public float ResolveTorchTrickleInterval(int remainingTorches, float actualPullBackSeconds)
        {
            if (!fitTorchTrickleToCameraMove || remainingTorches <= 0)
                return torchTrickleIntervalSeconds;

            // カットで切り替えるなら回り込みの尺は存在しない。
            // ここに足したままだと、点け終わる前に 2 ショットへ飛んで暗い壁が残る。
            float window = (actualPullBackSeconds
                    + roarWideHoldSeconds
                    + (cutToTwoShot ? 0f : toTwoShotSeconds))
                * torchTrickleFinishRatio;

            return Mathf.Max(0.06f, window / remainingTorches);
        }

        public float EstimatedTotalSeconds =>
            darknessSeconds
            + afterFirstTorchSeconds
            + feetHoldSeconds
            + craneUpSeconds
            + faceHoldSeconds
            + roarCloseSeconds
            + pullBackSeconds
            + roarWideHoldSeconds
            + toTwoShotSeconds
            + twoShotHoldSeconds;
    }
}
