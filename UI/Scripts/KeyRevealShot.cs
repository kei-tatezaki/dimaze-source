using System.Collections;
using DungeonGen;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 層に着いて目標が出るとき、鍵のある場所（鍵持ちの敵／鍵の祭壇）をカメラで見せる（2026-10-16）。
/// 今のカメラから鍵まで飛んでいき（1.6 秒）、寄りながら見せ（1.8 秒）、プレイヤーのカメラへ戻る（1.3 秒）。カットはしない
///
/// ・層の到着カード（<see cref="FloorTitleCard"/>）の直後に流れる。その間は操作を止める
/// ・どの部屋かを細かく教えるためではなく、「何を・どんな部屋で」を見せるため。地図に印は出さない
/// ・飛ばせる（2026-11-18 に戻した。2026-10-17 は飛ばせなかった）。映し始めから 1 秒後に何かキーで、0.25 秒でカメラが戻る
/// ・カメラは鍵の周りを 12 方向試し、壁に当たらず一番引ける位置から映す。少しずつ寄る
/// </summary>
public static class KeyRevealShot
{

    public static bool IsPlaying { get; private set; }

    static GameObject s_cam;
    static Camera s_hiddenMain;
    static GameObject s_ui;
    static bool s_hudHidden;

    /// <summary>
    /// ON: 鍵持ちを映している間（寄りの 1.8 秒）は HUD を消す（2026-11-16）。黒帯と「THE KEYHOLDER」の画に、体力・地図・アイテム欄が
    /// 重なっていて演出に見えなかった（他のゲームの紹介カメラは HUD を消す）。戻りの飛行で HUD を戻す。
    /// </summary>
    public static bool HideHudDuringShot = true;

    /// <summary>途中で止められたとき（層を出た・作り直した）。操作の封じを必ず戻す。</summary>
    public static void Abort()
    {
        // プレイヤーのカメラを元に戻す（先に戻してから飛行カメラを消す。1 フレームも真っ暗にしない）
        if (s_hiddenMain != null)
            s_hiddenMain.enabled = true;
        s_hiddenMain = null;
        if (s_cam != null) Object.Destroy(s_cam);
        if (s_ui != null) Object.Destroy(s_ui);
        s_cam = null;
        s_ui = null;
        if (s_hudHidden) { s_hudHidden = false; GameplayHudVisibility.ShowImmediate(); }
        if (IsPlaying)
            PlayerInputModeState.SetCinematicBlock(false);
        IsPlaying = false;
    }

    /// <summary>見せる鍵があるか。</summary>
    public static bool HasTarget() => TryResolveTarget(out _, out _, out _);

    /// <summary>
    /// 目標の帯が出た瞬間から操作を止めておく（カメラが飛ぶ前の「読む間」）。
    /// 続けて <see cref="Play"/> を呼ぶこと。Play か <see cref="Abort"/> が必ず解く。
    /// </summary>
    public static void Hold()
    {
        if (IsPlaying)
            return;
        IsPlaying = true;
        PlayerInputModeState.SetCinematicBlock(true);
    }

    public static IEnumerator Play(MonoBehaviour host, int depth)
    {
        if (!TryResolveTarget(out Vector3 target, out string captionKey, out float lookHeight))
        {
            Abort();
            yield break;
        }
        Transform targetRoot = s_targetRoot;

        Camera main = Camera.main;
        if (main == null)
        {
            Abort();
            yield break;
        }

        IsPlaying = true;
        PlayerInputModeState.SetCinematicBlock(true);

        Vector3 look = target + Vector3.up * lookHeight;
        // 見たい所が壁の中なら（浮いている見張りが壁際にいる）、部屋の床の一番近い所の上へずらす（2026-11-16）
        if (LookInsideWall(look, targetRoot) && UnityEngine.AI.NavMesh.SamplePosition(target, out UnityEngine.AI.NavMeshHit navHit, 4f, UnityEngine.AI.NavMesh.AllAreas))
            look = navHit.position + Vector3.up * lookHeight;
        Vector3 shotPos = ResolveCameraPosition(look, targetRoot);
        Vector3 dolly = Vector3.Lerp(shotPos, look, 0.15f);

        var camGo = new GameObject("KeyRevealCamera");
        s_cam = camGo;
        var cam = camGo.AddComponent<Camera>();
        cam.depth = main.depth + 50f;
        cam.nearClipPlane = 0.6f; // 手前の小物（壁飾りなど）で画面が塞がらないように
        cam.farClipPlane = Mathf.Max(300f, main.farClipPlane);
        cam.cullingMask = main.cullingMask;
        cam.clearFlags = main.clearFlags;
        cam.backgroundColor = main.backgroundColor;
        cam.fieldOfView = main.fieldOfView;
        camGo.transform.SetPositionAndRotation(main.transform.position, main.transform.rotation);

        // 画づくり（ポストエフェクト・ボリューム）はプレイヤーのカメラと揃える
        var srcData = main.GetComponent<UniversalAdditionalCameraData>();
        var dstData = cam.GetUniversalAdditionalCameraData();
        if (srcData != null && dstData != null)
        {
            dstData.renderPostProcessing = srcData.renderPostProcessing;
            dstData.antialiasing = srcData.antialiasing;
            dstData.volumeLayerMask = srcData.volumeLayerMask;
            dstData.stopNaN = srcData.stopNaN;
            dstData.dithering = srcData.dithering;
        }

        // 画面に描くカメラを 1 台にする。2 台が同時に画面へ描くと、画面に重ねる UI（HUD・目標の帯）が消えるため。
        // プレイヤーのカメラは描かないだけで、Cinemachine は動き続ける（戻り先の位置はそこから取る）
        main.enabled = false;
        s_hiddenMain = main;
        camGo.tag = "MainCamera"; // その間 Camera.main を引く処理（頭上アイコンの向きなど）はこちらを見る

        // 画面の上下の黒帯と、見出し
        var ui = BuildOverlay(cam, GameStrings.Get(captionKey), AllowSkip ? GameStrings.Get("keyshot.skip") : string.Empty,
            out CanvasGroup group, out RectTransform top, out RectTransform bottom, out CanvasGroup skipGroup);
        s_ui = ui;
        Image flightDark = DarkenDuringFlight ? BuildFlightVignette(ui.transform) : null;

        // ゼルダの祠カメラのように、今のカメラから鍵まで飛んでいき、見せたら戻る（カットしない）
        Vector3 startPos = main.transform.position;
        Quaternion startRot = main.transform.rotation;
        float startFov = main.fieldOfView;
        Quaternion shotRot = Quaternion.LookRotation(look - shotPos, Vector3.up);
        // 壁を突き抜けないよう、いったん真上へ抜けて部屋の上を滑り、鍵の部屋へ降りる
        float arc = Mathf.Clamp(Vector3.Distance(startPos, shotPos) * 0.35f, 7f, 13f);

        bool skipped = false;
        float t = 0f;
        float shotElapsed = 0f; // 映し始めからの経過（スキップの受付開始に使う）

        // 行き（風を切って昇る音）
        PlaySfx("SFX_KeyReveal_FlyOut", 0.7f);
        while (t < FlyOutSeconds && !skipped)
        {
            float dt = Dt();
            t += dt;
            shotElapsed += dt;
            float e = SmootherStep(t / FlyOutSeconds);
            Vector3 pos = OverheadPath(startPos, shotPos, arc, e);
            camGo.transform.position = pos;
            // 向きは早めに鍵へ向ける（行き先が先に見える）
            float r = SmootherStep(Mathf.Clamp01(t / (FlyOutSeconds * 0.75f)));
            Quaternion toward = Quaternion.LookRotation(look - pos, Vector3.up);
            camGo.transform.rotation = Quaternion.Slerp(startRot, toward, r);
            cam.fieldOfView = Mathf.Lerp(startFov, ShotFov, e);
            SetOverlay(group, top, bottom, Mathf.Clamp01(t / 0.35f), 0f);
            SetFlightDark(flightDark, e);
            SetSkipHint(skipGroup, shotElapsed);
            if (AnyPressed(shotElapsed))
                skipped = true;
            yield return null;
        }

        // 見せる（ゆっくり寄る）。着いたら低い鐘ときらめき
        if (!skipped)
            PlaySfx("SFX_KeyReveal_Arrive", 0.8f);
        if (HideHudDuringShot && !skipped) { GameplayHudVisibility.HideImmediate(); s_hudHidden = true; }
        t = 0f;
        while (t < HoldSeconds && !skipped)
        {
            float dt = Dt();
            t += dt;
            shotElapsed += dt;
            float e = 1f - Mathf.Pow(1f - Mathf.Clamp01(t / HoldSeconds), 2f);
            Vector3 pos = Vector3.Lerp(shotPos, dolly, e);
            camGo.transform.position = pos;
            camGo.transform.rotation = Quaternion.LookRotation(look - pos, Vector3.up);
            cam.fieldOfView = ShotFov;
            SetOverlay(group, top, bottom, 1f, Mathf.Clamp01(t / 0.3f));
            SetFlightDark(flightDark, 1f);
            SetSkipHint(skipGroup, shotElapsed);
            if (AnyPressed(shotElapsed))
                skipped = true;
            yield return null;
        }

        // 帰り（飛ばしたときは SkipBlendSeconds で素早く戻る。後始末は通常と同じ道を通る）
        if (skipGroup != null) skipGroup.alpha = 0f;
        PlaySfx("SFX_KeyReveal_FlyBack", 0.55f);
        if (s_hudHidden) { s_hudHidden = false; GameplayHudVisibility.FadeIn(0.8f); }
        Vector3 fromPos = camGo.transform.position;
        Quaternion fromRot = camGo.transform.rotation;
        float fromFov = cam.fieldOfView;
        float back = skipped ? SkipBlendSeconds : FlyBackSeconds;
        float pathArc = skipped ? 0f : arc; // 飛ばしたときは高く昇らず、まっすぐ戻る
        t = 0f;
        while (t < back)
        {
            t += Dt();
            float e = SmootherStep(t / back);
            // 戻り先はプレイヤーのカメラの「今」の位置（その間に動いていても合う）
            Vector3 endPos = main.transform.position;
            Quaternion endRot = main.transform.rotation;
            camGo.transform.position = OverheadPath(fromPos, endPos, pathArc, e);
            // 前半は鍵を見たまま上がり、後半でプレイヤーのカメラの向きへ戻す
            Quaternion keep = Quaternion.LookRotation(look - camGo.transform.position, Vector3.up);
            Quaternion rot = Quaternion.Slerp(fromRot, keep, Mathf.Clamp01(t / (back * 0.3f)));
            camGo.transform.rotation = Quaternion.Slerp(rot, endRot, SmootherStep(Mathf.Clamp01((t / back - 0.35f) / 0.65f)));
            cam.fieldOfView = Mathf.Lerp(fromFov, main.fieldOfView, e);
            float o = 1f - Mathf.Clamp01(t / (back * 0.6f));
            SetOverlay(group, top, bottom, o, o);
            SetFlightDark(flightDark, e);
            yield return null;
        }

        // 飛ばした入力が、そのまま操作（攻撃・回避など）として通らないよう、離されるまで操作の封じを解かない
        if (skipped)
        {
            float release = 0f;
            while (AnyHeld() && release < SkipReleaseWaitMax)
            {
                release += Dt();
                yield return null;
            }
        }

        Abort();
    }

    /// <summary>映し始めから、この秒数がたつとスキップを受け付ける（出だしの誤爆・押しっぱなしを避ける）。</summary>
    const float SkipDelaySeconds = 1.0f;

    /// <summary>スキップしたときに、プレイヤーのカメラへ戻るまでの秒数。</summary>
    const float SkipBlendSeconds = 0.25f;

    /// <summary>スキップ後、入力が離されるのを待つ上限（秒）。押しっぱなしでも詰まらない。</summary>
    const float SkipReleaseWaitMax = 0.6f;

    const float FlyOutSeconds = 1.6f;
    const float HoldSeconds = 1.8f;
    const float FlyBackSeconds = 1.3f;
    const float ShotFov = 48f;

    // 重いフレーム（層の生成直後など）で一気に飛ばないように
    static float Dt() => Mathf.Min(Time.unscaledDeltaTime, 1f / 30f);

    /// <summary>a から真上へ上がり、高いところを渡って b へ降りる（3 次ベジェ）。</summary>
    static Vector3 OverheadPath(Vector3 a, Vector3 b, float height, float u)
    {
        float top = Mathf.Max(a.y, b.y) + height;
        Vector3 p1 = new Vector3(a.x, top, a.z);
        Vector3 p2 = new Vector3(b.x, top, b.z);
        float v = 1f - u;
        return v * v * v * a + 3f * v * v * u * p1 + 3f * v * u * u * p2 + u * u * u * b;
    }

    // 鍵へのカメラの音（Resources/KeyReveal）。止まっている時間でも鳴るように 2D で鳴らす
    static void PlaySfx(string name, float volume)
    {
        AudioClip clip = Resources.Load<AudioClip>("KeyReveal/" + name);
        if (clip != null)
            GameSfx.Play2D(clip, volume);
    }

    static float SmootherStep(float x)
    {
        x = Mathf.Clamp01(x);
        return x * x * x * (x * (x * 6f - 15f) + 10f);
    }

    /// <summary>
    /// ON: 部屋の上を渡る間だけ、画面の周りを暗くする（2026-11-16）。部屋には天井が無いので、上から見ると
    /// 壁の上端と、まわりの真っ黒な何も無い所がそのまま見え、作りかけの模型に見えていた。
    /// 真ん中（鍵の方）は見せたまま、渡っている途中の周りを闇に沈める。カットはしない。
    /// </summary>
    public static bool DarkenDuringFlight = true;

    static Image BuildFlightVignette(Transform parent)
    {
        var go = new GameObject("FlightDark", typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.SetAsFirstSibling();   // 黒帯と字より後ろ
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(-200f, -200f); rt.offsetMax = new Vector2(200f, 200f);
        var img = go.AddComponent<Image>();
        img.sprite = ScreenVignetteSpriteFactory.Get(0.3f, 0.95f);
        img.color = new Color(0f, 0f, 0f, 0f);
        img.raycastTarget = false;
        return img;
    }

    // u = 渡りの進み具合 0..1。真ん中（いちばん高い所）で最も暗い
    static void SetFlightDark(Image img, float u)
    {
        if (img == null) return;
        float k = Mathf.Sin(Mathf.Clamp01(u) * Mathf.PI);
        img.color = new Color(0f, 0f, 0f, 0.95f * k);
    }

    static void SetOverlay(CanvasGroup group, RectTransform top, RectTransform bottom, float bars, float text)
    {
        float h = BarHeight * bars;
        top.sizeDelta = new Vector2(0f, h);
        bottom.sizeDelta = new Vector2(0f, h);
        group.alpha = text;
    }

    const float BarHeight = 110f;

    static bool TryResolveTarget(out Vector3 target, out string captionKey, out float lookHeight)
    {
        DungeonKeyAltar altar = DungeonKeyAltar.Active;
        if (altar != null && !altar.IsTaken && altar.Depth == RunGoal.Depth)
        {
            target = altar.transform.position;
            // 祭壇の中から球を飛ばすので、祭壇自身の当たり判定で距離 0 になり、カメラが祭壇の中に入っていた（2026-10-28 本人「2層の鍵の祭壇、カメラ近すぎて写ってない」）
            s_targetRoot = altar.transform;
            captionKey = "keyshot.altar";
            lookHeight = 1.2f;
            return true;
        }

        DungeonKeyholder holder = DungeonKeyholder.Active;
        if (holder != null && holder.isActiveAndEnabled)
        {
            target = holder.transform.position;
            s_targetRoot = holder.transform.root;
            captionKey = "keyshot.keyholder";
            lookHeight = 1.3f;
            return true;
        }

        target = default;
        captionKey = null;
        lookHeight = 0f;
        return false;
    }

    /// <summary>鍵持ち（敵）の体。カメラ位置を探すとき、この当たり判定は壁として扱わない。</summary>
    static Transform s_targetRoot;

    /// <summary>
    /// 死んで 1 層から出直した直後は true（DungeonWakeUpSequence が立てる）。次の 1 回だけ鍵持ちのカメラを流さない（2026-10-27）。
    /// </summary>
    public static bool SkipNextBecauseRespawn;

    static readonly RaycastHit[] s_hits = new RaycastHit[16];

    /// <summary>
    /// 鍵持ちの体の中から外へ球を飛ばしていたので、敵自身の当たり判定（体・部位）に当たって距離 0 付近になり、
    /// カメラが敵の目の前に来て影の耳しか映らないことがあった（2026-10-26 の通しプレイ）。敵自身は無視する。
    /// </summary>
    /// <summary>これより近いと、映したい物が画面からはみ出す。</summary>
    const float MinShotDistance = 2.5f;

    static Vector3 ResolveCameraPosition(Vector3 look, Transform ignoreRoot)
    {
        Vector3 best = look + new Vector3(0f, 3f, -6f);
        float bestDist = -1f;
        for (int i = 0; i < 12; i++)
        {
            Vector3 dir = Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward;
            Vector3 desired = look + dir * 7f + Vector3.up * 2.6f;
            Vector3 d = desired - look;
            float dist = d.magnitude;
            int n = Physics.SphereCastNonAlloc(look, 0.3f, d.normalized, s_hits, dist, ~0, QueryTriggerInteraction.Ignore);
            float nearest = dist;
            for (int h = 0; h < n; h++)
            {
                Collider c = s_hits[h].collider;
                if (c == null || (ignoreRoot != null && c.transform.IsChildOf(ignoreRoot)))
                    continue;
                // 始点で既に重なっている当たり判定（祭壇・柱など、見たい物そのもの）は壁ではない
                if (s_hits[h].distance <= 0.0001f && s_hits[h].point == Vector3.zero)
                    continue;
                if (c.GetComponentInParent<CharacterController>() != null)
                    continue; // プレイヤーも壁ではない
                if (s_hits[h].distance < nearest)
                    nearest = s_hits[h].distance;
            }
            if (nearest < dist)
                dist = Mathf.Max(0f, nearest - 0.3f);
            // 逆向きにも確かめる（2026-11-16）。鍵持ち（浮いている見張り）が壁にめり込んでいると、中から外へ向けた球は
            // 壁を見落とし、壁の外から壁を大写しにしていた（「THE KEYHOLDER」なのに石の壁しか映らない）
            if (dist > 0.5f && BlockedFromCamera(look + d.normalized * dist, look, ignoreRoot))
                dist = 0f;
            if (dist > bestDist)
            {
                bestDist = dist;
                best = look + d.normalized * dist;
            }
        }
        // どの向きも近すぎる（狭い部屋）なら、真上寄りから見下ろす
        if (bestDist < MinShotDistance)
        {
            Vector3 up = look + Vector3.up * 4.5f + (best - look).normalized * 1.5f;
            if (!Physics.Linecast(look + Vector3.up * 0.5f, up, out RaycastHit ceil, ~0, QueryTriggerInteraction.Ignore)
                || (ignoreRoot != null && ceil.collider.transform.IsChildOf(ignoreRoot)))
                best = up;
        }
        return best;
    }

    static readonly Collider[] s_overlap = new Collider[8];

    static bool LookInsideWall(Vector3 look, Transform ignoreRoot)
    {
        int n = Physics.OverlapSphereNonAlloc(look, 0.25f, s_overlap, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = s_overlap[i];
            if (c == null || (ignoreRoot != null && c.transform.IsChildOf(ignoreRoot))) continue;
            if (c.GetComponentInParent<CharacterController>() != null) continue;
            return true;
        }
        return false;
    }

    /// <summary>カメラの位置から見たい所までの間に、壁がある（見たい物そのもの・プレイヤーは数えない）。</summary>
    static bool BlockedFromCamera(Vector3 camPos, Vector3 look, Transform ignoreRoot)
    {
        Vector3 d = look - camPos;
        float len = d.magnitude;
        if (len < 0.3f) return false;
        int n = Physics.RaycastNonAlloc(camPos, d / len, s_hits, len - 0.25f, ~0, QueryTriggerInteraction.Ignore);
        for (int h = 0; h < n; h++)
        {
            Collider c = s_hits[h].collider;
            if (c == null || (ignoreRoot != null && c.transform.IsChildOf(ignoreRoot))) continue;
            if (c.GetComponentInParent<CharacterController>() != null) continue;
            return true;
        }
        return false;
    }

    /// <summary>何か押したら飛ばせるか。2026-10-17 に飛ばせなくしたが、2026-11-18 に戻した（映し始めから 1 秒後から）。</summary>
    const bool AllowSkip = true;

    /// <summary>
    /// スキップの入力。ガイドのカードを閉じる入力と同じ（キーボード全部・マウスのボタン・パッドの顔/肩/Start/Select/十字。
    /// スティックとトリガーは見ない）。
    /// </summary>
    static bool AnyPressed(float shotElapsed)
    {
        if (!AllowSkip || shotElapsed < SkipDelaySeconds)
            return false;
        return GameplayGuideDirector.WasAnyDismissPressed();
    }

    /// <summary>押しっぱなしのキー・ボタンがあるか（スキップの入力が操作に流れ込むのを防ぐ待ちに使う）。</summary>
    static bool AnyHeld()
    {
        if (Keyboard.current != null && Keyboard.current.anyKey.isPressed)
            return true;
        Mouse mouse = Mouse.current;
        if (mouse != null && (mouse.leftButton.isPressed || mouse.rightButton.isPressed || mouse.middleButton.isPressed))
            return true;
        Gamepad pad = Gamepad.current;
        return pad != null
            && (pad.buttonSouth.isPressed || pad.buttonEast.isPressed || pad.buttonWest.isPressed || pad.buttonNorth.isPressed
                || pad.leftShoulder.isPressed || pad.rightShoulder.isPressed || pad.startButton.isPressed || pad.selectButton.isPressed
                || pad.dpad.up.isPressed || pad.dpad.down.isPressed || pad.dpad.left.isPressed || pad.dpad.right.isPressed);
    }

    // 「何かキーで飛ばす」の表示。スキップを受け付け始めてから薄く出す
    static void SetSkipHint(CanvasGroup skipGroup, float shotElapsed)
    {
        if (skipGroup == null) return;
        skipGroup.alpha = AllowSkip ? Mathf.Clamp01((shotElapsed - SkipDelaySeconds) / 0.3f) : 0f;
    }

    static GameObject BuildOverlay(Camera cam, string caption, string skipHint, out CanvasGroup group, out RectTransform top, out RectTransform bottom, out CanvasGroup skipGroup)
    {
        var go = new GameObject("KeyRevealOverlay");
        var canvas = go.AddComponent<Canvas>();
        // 別カメラで映している間は、画面に重ねる UI が描かれないことがある。黒帯はこのカメラに直接描く
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = cam;
        canvas.planeDistance = 1f;
        canvas.sortingOrder = 460;
        var scaler = go.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        top = Bar(go.transform, true);
        bottom = Bar(go.transform, false);

        // 文字は黒帯の上に載せる（鍵の光に負けないように）
        var textRoot = new GameObject("Texts", typeof(RectTransform));
        var trt = (RectTransform)textRoot.transform;
        trt.SetParent(go.transform, false);
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = trt.offsetMax = Vector2.zero;
        group = textRoot.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.alpha = 0f;

        var label = NewText(textRoot.transform, caption, 40f, new Vector2(0f, 540f - BarHeight * 0.5f), UiTheme.BrassLight);
        label.font = UiTheme.FontHeading != null ? UiTheme.FontHeading : label.font;
        label.characterSpacing = 8f;

        // スキップの表示は見出しとは別のグループ（見出しは行きの間は消えているので、フェードを分ける）
        var hintRoot = new GameObject("SkipHint", typeof(RectTransform));
        var hrt = (RectTransform)hintRoot.transform;
        hrt.SetParent(go.transform, false);
        hrt.anchorMin = Vector2.zero;
        hrt.anchorMax = Vector2.one;
        hrt.offsetMin = hrt.offsetMax = Vector2.zero;
        skipGroup = hintRoot.AddComponent<CanvasGroup>();
        skipGroup.blocksRaycasts = false;
        skipGroup.alpha = 0f;
        NewText(hintRoot.transform, skipHint, 26f, new Vector2(0f, -540f + BarHeight * 0.5f), UiTheme.TextBody);   // 暗い字だと黒帯の上で読めなかった
        return go;
    }

    static RectTransform Bar(Transform parent, bool isTop)
    {
        var go = new GameObject(isTop ? "BarTop" : "BarBottom", typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = new Vector2(0f, isTop ? 1f : 0f);
        rt.anchorMax = new Vector2(1f, isTop ? 1f : 0f);
        rt.pivot = new Vector2(0.5f, isTop ? 1f : 0f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = new Vector2(0f, 0f);
        var img = go.AddComponent<Image>();
        img.color = Color.black;
        img.raycastTarget = false;
        return rt;
    }

    static TextMeshProUGUI NewText(Transform parent, string text, float size, Vector2 pos, Color color)
    {
        var go = new GameObject("Text", typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(1200f, 60f);
        var label = go.AddComponent<TextMeshProUGUI>();
        UiTheme.StyleBody(label, color);
        label.text = text;
        label.fontSize = size;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.raycastTarget = false;
        return label;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => IsPlaying = false;
}
