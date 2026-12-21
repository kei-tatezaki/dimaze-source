using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// タイトル背景を 3D にする。層上昇演出の塔（<see cref="DungeonLayerAscentStage3D"/>）を
/// 壁の裂け目から見える「外の景色」（DIMAZE/OutsideWindow）の空の中に立て、
/// どこまでも上へ伸びる塔をカメラがゆっくり昇りながら周回して見せる。
///
/// <para>
/// <b>無限に見せる仕掛け</b> ── 塔の形・帯・浮遊岩を loopFloors 層ごとにまったく同じ形で作り
/// （舞台の shapePeriodFloors）、地面と雲海はカメラに付いてこさせ、空の高度は固定する。
/// こうすると高度をちょうど loopFloors 層だけ巻き戻しても画面が 1 画素も変わらないので、
/// 暗転なしで永遠に昇り続けて見える。塔は頂上が見えない高さまで余分に建ててある。
/// </para>
///
/// <para>
/// <b>階層番号は作らない</b> ── 舞台の設定 showFloorLabels を切ってあるので
/// 「Floor N」の文字は生成そのものがされない（隠しているのではない）。
/// </para>
///
/// <para>
/// <b>ゲーム開始（一気に昇る）</b> ── <see cref="TitleCameraRig.DiveStarted"/> から自前の時間で進める。
/// 溜め（UI が消えるあいだ少し沈んで止まる）→ 上昇が急加速し、周回も速まり、カメラは塔沿いに見上げていく
/// （塵は縦の光の線になる）→ 頭上が白く飛ぶ → TitleCameraRig の暗転幕で黒へ。
/// 塔は周期の形なので、どれだけ速く昇っても途切れない。
/// </para>
///
/// <para>
/// 旧 2D 背景のカメラ（ロゴ・Dive の暗転幕を写している BackdropCamera）は残し、
/// 塔のカメラの上に Overlay として重ねる。Play 押下の Approach は
/// <see cref="TitleBackdropController"/> の進行度を読んで、塔のカメラも寄せる。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class TitleTowerBackdrop : MonoBehaviour
{
    [Header("舞台（塔・空・雲）")]
    [SerializeField] DungeonLayerAscentStage3D.Settings stage = new()
    {
        showFloorLabels = false,   // 「Floor N」の文字は作らない
        vortexFloor = 0f,          // 頂上の渦は作らない。塔はどこまでも続く
        skyTopFloor = 60f,
        cameraLookUpBias = 15f,    // 見上げて「上へ続いている」を読ませる
        fieldOfView = 46f,
        skyOverrideMaxAltitude = 0.45f,
        // 引きで見るので塔が細く写る。上昇演出の強いブルームのままだと、
        // 帯のにじみが岩全体を覆って塔が白く褪せる。にじみを抑えて岩の暗さを残す。
        bloomIntensity = 0.55f,
        bloomScatter = 0.3f,
        bloomThreshold = 1.1f,
        bandGlowIntensity = 0.6f,
    };

    [Tooltip("空に使う外の景色の材質（M_CrackOutside）。裂け目から見える空と同じ世界になる。空なら従来のマゼンタの空。")]
    [SerializeField] Material outsideSkyMaterial;

    [Tooltip("ON で層上昇の演出と同じ石の塔にする（全部の層に松明、ボス層は bossEveryFloors ごと）。OFF で従来の光る岩の塔。")]
    [SerializeField] bool useStoneTower = true;

    [Tooltip("石の塔のとき、何層ごとにボス層（赤い層）の見た目にするか。0 でボス層なし。loopFloors を割り切れる数にする。")]
    [SerializeField, Min(0)] int stoneBossEveryFloors = 5;

    [Header("上昇（無限ループ）")]
    [Tooltip("周期の頭の高度（階層）。根元の張り出し（1〜3層）がカメラに入らない高さにする。")]
    [SerializeField, Min(1)] int loopStartFloor = 12;

    [Tooltip("1 周期で昇る層数。塔の形もこの層数ごとに繰り返す。")]
    [SerializeField, Min(4)] int loopFloors = 40;

    [Tooltip("周期の終わりより上に建てておく層数。頂上を霧の外へ追い出す余白。")]
    [SerializeField, Min(4)] int headroomFloors = 14;

    [Tooltip("上昇の速さ（層／秒）。ゆっくりほど塔が大きく見える。")]
    [SerializeField, Min(0f)] float ascentFloorsPerSecond = 0.12f;

    [Tooltip("起動直後のフェードインの秒数。")]
    [SerializeField, Min(0.1f)] float loopFadeSeconds = 1.6f;

    [SerializeField] Color loopFadeColor = new(0.05f, 0.025f, 0.09f, 1f);

    [Tooltip("空の高度（0..1）。ループ中は固定する（高度で変わると巻き戻したときに空が飛ぶ）。")]
    [SerializeField, Range(0f, 1f)] float skyAltitude = 0.3f;

    [Header("周回")]
    [Tooltip("塔の周りを回る速さ（度／秒）。正で反時計回り。")]
    [SerializeField] float orbitDegreesPerSecond = 5.5f;

    [SerializeField] float startAzimuthDegrees = 210f;

    [Tooltip("カメラ距離のゆらぎ（比）。一定距離だと模型を回しているように見える。")]
    [SerializeField, Range(0f, 0.3f)] float radiusWobble = 0.07f;

    [SerializeField, Min(1f)] float radiusWobblePeriodSeconds = 23f;

    [Header("タイトル演出との連動")]
    [SerializeField] TitleBackdropController backdrop;

    [Tooltip("ゲーム開始の合図（DiveStarted）をもらうリグ。")]
    [SerializeField] TitleCameraRig cameraRig;

    [Tooltip("ロゴや Dive の暗転幕を写しているカメラ（BackdropCamera）。塔のカメラの上に Overlay で重ねる。")]
    [SerializeField] Camera overlayCamera;

    [Tooltip("Approach（Play 押下）で寄り切ったときのカメラ距離の倍率。")]
    [SerializeField, Range(0.2f, 1f)] float approachRadiusScale = 0.72f;

    [Header("ゲーム開始（一気に昇る）")]
    [Tooltip("溜めの秒数。TitleCameraRig の UI フェード＋溜め（0.2 + 0.25 秒）に合わせる。")]
    [SerializeField, Min(0.05f)] float diveSinkSeconds = 0.45f;

    [Tooltip("溜めで沈み込む量（層）。")]
    [SerializeField, Min(0f)] float diveSinkFloors = 0.35f;

    [Tooltip("溜めのあと、最高速に達するまでの秒数。TitleCameraRig の暗転開始（fadeStartTime）に合わせる。")]
    [SerializeField, Min(0.1f)] float diveRiseSeconds = 2.0f;

    [Tooltip("最高速（層／秒）。塵の伸びはこの速さで頭打ちになる。")]
    [SerializeField, Min(0f)] float diveTopFloorsPerSecond = 22f;

    [Tooltip("周回を最大で何倍速めるか（1 + この値）。")]
    [SerializeField, Min(0f)] float diveOrbitBoost = 2.5f;

    [Tooltip("見上げ切ったときの見上げ量（m）。大きいほど真上を向く。カメラの高さは変えず、見る先だけを上げる。")]
    [SerializeField, Min(0f)] float diveLookUpBias = 70f;

    [Tooltip("昇り切ったときのカメラ距離の倍率。塔に沿って駆け上がる。")]
    [SerializeField, Range(0.2f, 1f)] float diveRiseRadiusScale = 0.6f;

    [Tooltip("昇り切ったときに広げる画角（度）。速度感。")]
    [SerializeField, Min(0f)] float diveFovAdd = 22f;

    [Tooltip("頭上が白く飛ぶ時間帯（上昇開始からの秒数。x で始まり y で最大）。")]
    [SerializeField] Vector2 diveFlashWindow = new(1.5f, 2.0f);

    [SerializeField] Color diveFlashColor = new(1f, 0.93f, 1f, 1f);

    [SerializeField, Range(0f, 1f)] float diveFlashMaxAlpha = 0.92f;

    [Tooltip("塔のカメラと重ねるカメラに使うレンダラー（URP アセットのレンダラー一覧の番号）。"
             + "既定のレンダラーの高さフォグ（DIMAZE Height Fog）は深度で霧をかけるが、塔の岩は深度を書かないので"
             + "画面が灰色に塗り潰される。霧の無いレンダラー（PC_Renderer_NoFog）を指定する。-1 で変更しない。")]
    [SerializeField] int rendererIndex = 1;

    [Tooltip("3D 化で要らなくなった旧 2D 背景のレイヤー。起動時に非表示にする。")]
    [SerializeField] GameObject[] legacyLayersToHide;

    DungeonLayerAscentStage3D _stage;
    float _phase;      // 周期の中で昇った層数
    float _azimuth;    // 現在の方位（度）
    float _time;

    bool _diving;
    float _diveStartTime;
    float _baseLookUpBias;
    float _baseFocusBias;
    float _baseFov;

    void Awake()
    {
        if (legacyLayersToHide != null)
        {
            for (int i = 0; i < legacyLayersToHide.Length; i++)
            {
                if (legacyLayersToHide[i] != null)
                    legacyLayersToHide[i].SetActive(false);
            }
        }

        if (cameraRig != null)
            cameraRig.DiveStarted += OnDiveStarted;
    }

    void Start()
    {
        stage ??= new DungeonLayerAscentStage3D.Settings();
        stage.showFloorLabels = false; // Inspector で誤って ON にされても文字は出さない
        stage.useDungeonKitTower = useStoneTower;
        if (useStoneTower)
        {
            // 石の塔は外の景色を自前で張り、霧と月明かりもそれに合わせる（ここで空を刺すと夜の色にならない）。
            stage.skyOverrideMaterial = null;
            stage.kitAllFloorsLit = true;
            // 0 は「ボス層なし」。周期で割り切れない数だとループの継ぎ目でずれるので、そのときもなしにする。
            stage.kitBossEveryFloors = stoneBossEveryFloors > 0 && loopFloors % stoneBossEveryFloors == 0 ? stoneBossEveryFloors : int.MaxValue;
            stage.kitCameraDynamic = false; // 画角・揺れはこのスクリプトが持つ。速さで勝手に変えるとループの巻き戻しで跳ねる
        }
        else
        {
            stage.skyOverrideMaterial = outsideSkyMaterial;
        }
        stage.shapePeriodFloors = loopFloors;     // 形を周期にする（継ぎ目なしループの要）
        stage.groundFollowsCamera = true;         // 足元の雲海は常に同じ距離に見せる
        stage.groundFollowAnchorFloor = loopStartFloor;
        stage.skyFixedAltitude = skyAltitude;

        _baseLookUpBias = stage.cameraLookUpBias;
        _baseFocusBias = stage.focusHeightBias;
        _baseFov = stage.fieldOfView;

        int top = loopStartFloor + loopFloors + headroomFloors;
        if (useStoneTower)
            top = Mathf.Min(top, DungeonLayerAscentKitTower.MaxFloors); // 石の塔の層ごとの状態は 64 層まで
        _stage = new DungeonLayerAscentStage3D(stage, 1, top, -1);

        _azimuth = startAzimuthDegrees;
        _phase = 0f;

        if (rendererIndex >= 0 && _stage.Camera != null)
            _stage.Camera.GetUniversalAdditionalCameraData().SetRenderer(rendererIndex);

        StackOverlayCamera();
        Tick(0f);
    }

    /// <summary>旧背景のカメラを塔のカメラの上に重ねる（ロゴと Dive の幕はそちらに写っている）。</summary>
    void StackOverlayCamera()
    {
        if (overlayCamera == null || _stage == null || _stage.Camera == null)
            return;

        int fxLayer = LayerMask.NameToLayer(DungeonLayerAscentStage3D.LayerName);
        if (fxLayer >= 0)
            overlayCamera.cullingMask &= ~(1 << fxLayer);

        UniversalAdditionalCameraData overlayData = overlayCamera.GetUniversalAdditionalCameraData();
        overlayData.renderType = CameraRenderType.Overlay;
        if (rendererIndex >= 0)
            overlayData.SetRenderer(rendererIndex);

        UniversalAdditionalCameraData baseData = _stage.Camera.GetUniversalAdditionalCameraData();
        if (!baseData.cameraStack.Contains(overlayCamera))
            baseData.cameraStack.Add(overlayCamera);
    }

    void OnDiveStarted()
    {
        if (_diving)
            return;
        _diving = true;
        _diveStartTime = _time;
    }

    void Update()
    {
        // カクついた 1 フレームで演出が一気に進まないよう上限を付ける（突入の頭は SE の読み込みなどで詰まりやすい）。
        Tick(Mathf.Min(Time.unscaledDeltaTime, MaxStepSeconds));
    }

    const float MaxStepSeconds = 0.1f;

    void Tick(float dt)
    {
        if (_stage == null)
            return;

        _time += dt;

        float approach = backdrop != null ? Smooth(backdrop.Approach01) : 0f;
        float wobble = 1f + radiusWobble * Mathf.Sin(_time * Mathf.PI * 2f / radiusWobblePeriodSeconds);
        float radiusScale = wobble * Mathf.Lerp(1f, approachRadiusScale, approach);

        float speed = ascentFloorsPerSecond;
        float orbit = orbitDegreesPerSecond;
        float altitudeOffset = 0f;
        float lookUp = 0f;     // 0..1 見上げの進み
        float fovAdd = 0f;
        float flash = 0f;

        if (_diving)
        {
            float d = _time - _diveStartTime;

            // 溜め: 上昇を止めて少し沈む。上昇が始まったら沈んだぶんを素早く取り戻す。
            float sink = EaseOutCubic(Mathf.Clamp01(d / diveSinkSeconds));
            float riseT = d - diveSinkSeconds;
            float rise = Mathf.Clamp01(riseT / diveRiseSeconds);
            float accel = rise * rise;          // 急加速（ease-in quad。cubic だと速くなる前に白く飛んでしまう）

            float release = Smooth(Mathf.Clamp01(rise * 4f));
            altitudeOffset = -diveSinkFloors * sink * (1f - release);

            speed = riseT < 0f
                ? ascentFloorsPerSecond * (1f - sink)
                : Mathf.Lerp(0f, diveTopFloorsPerSecond, accel);
            orbit = orbitDegreesPerSecond * (riseT < 0f ? 1f - sink : 1f + diveOrbitBoost * accel);

            lookUp = Smooth(rise);
            fovAdd = diveFovAdd * accel;
            radiusScale *= Mathf.Lerp(1f, diveRiseRadiusScale, Smooth(rise));

            flash = riseT < 0f
                ? 0f
                : Smooth(Mathf.InverseLerp(diveFlashWindow.x, diveFlashWindow.y, riseT)) * diveFlashMaxAlpha;
        }

        _phase += speed * dt;
        while (_phase >= loopFloors)
            _phase -= loopFloors;

        _azimuth = Mathf.Repeat(_azimuth + orbit * dt, 360f);

        // 見上げはカメラの高さを変えずに見る先だけ上げる（下げるとカメラが雲海に沈む）。
        float extraLook = (diveLookUpBias - _baseLookUpBias) * lookUp;
        stage.cameraLookUpBias = _baseLookUpBias + extraLook;
        stage.focusHeightBias = _baseFocusBias + extraLook;
        if (_stage.Camera != null)
            _stage.Camera.fieldOfView = _baseFov + fovAdd;

        _stage.SetView(loopStartFloor + _phase + altitudeOffset, _azimuth, radiusScale);

        // 起動直後のフェードイン、またはゲーム開始で頭上が白く飛ぶ。周期の継ぎ目は形が同じなので幕は要らない。
        float startup = Smooth(1f - _time / loopFadeSeconds);
        if (flash > startup)
            _stage.SetCoverAlpha(flash, diveFlashColor);
        else
            _stage.SetCoverAlpha(startup, loopFadeColor);
    }

    static float Smooth(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }

    static float EaseOutCubic(float t)
    {
        t = 1f - Mathf.Clamp01(t);
        return 1f - t * t * t;
    }

    void OnDestroy()
    {
        if (cameraRig != null)
            cameraRig.DiveStarted -= OnDiveStarted;

        _stage?.Dispose();
        _stage = null;
    }
}
