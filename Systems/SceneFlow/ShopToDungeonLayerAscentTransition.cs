using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 拠点出撃後：ロード完了から明転まで、外から見た塔を螺旋に回り込みながら上昇する演出。
///
/// <para>
/// 画は <see cref="DungeonLayerAscentStage3D"/> が持つ実物の 3D 舞台。ここが持つのは
/// <b>時間の設計</b>だけ ── どのくらい溜めて、どう加速して、どこで行き過ぎて、いつ戻すか。
/// 画と尺を分けてあるので、見た目を差し替えても緩急はそのまま残る。
/// </para>
///
/// <para>
/// 上昇の緩急は 2D 版から引き継いでいる。等速で流すと「上がっている」ではなく
/// 「スクロールしている」に見えるので、溜め → 鋭い加速 → 長い減速 → 行き過ぎ → 戻り、
/// の非対称な曲線を通す（<see cref="ShapeAscent"/>）。
/// </para>
/// </summary>
public static class ShopToDungeonLayerAscentTransition
{
    // ---------------------------------------------------------------- 尺と緩急

    /// <summary>通過して見せる層の数。多いほど「上がってきた」距離感が出る。</summary>
    const int FloorsToPass = 3;

    /// <summary>動き出す前の溜め。ここで一瞬沈んでから飛び出す。</summary>
    const float AnticipateSeconds = 0.42f;

    /// <summary>巡航中の1層あたりの目安。実際は加減速で前後する。</summary>
    const float SecondsPerFloor = 0.44f;

    /// <summary>最後の減速～行き過ぎ～戻りに使う時間。</summary>
    const float SettleSeconds = 0.95f;

    /// <summary>到達層を見せたまま止める時間。</summary>
    const float ArrivalHoldSeconds = 0.42f;

    /// <summary>溜めで沈む量（1層ぶんに対する比）。</summary>
    const float AnticipateDip = 0.05f;

    /// <summary>行き過ぎる量（1層ぶんに対する比）。</summary>
    const float Overshoot = 0.055f;

    /// <summary>演出を畳むときに幕を落とす時間。</summary>
    const float CoverFadeSeconds = 0.4f;

    /// <summary>
    /// 1フレームで進める時間の上限。
    /// ロード直後はシーン生成やシェーダのコンパイルで 1 フレームが数百 ms になることがあり、
    /// 素の unscaledDeltaTime をそのまま足すと演出が数フレームで終わってしまう。
    /// カクついても「全部の段階が見える」ほうを取る。
    /// </summary>
    const float MaxFrameStepSeconds = 1f / 20f;

    static float StepSeconds() => Mathf.Min(Time.unscaledDeltaTime, MaxFrameStepSeconds);

    static bool _pendingFromShop;

    public static void MarkPendingFromShop() => _pendingFromShop = true;

    public static void CancelPending() => _pendingFromShop = false;

    /// <summary>ShopScene → DungeonScene の出撃だけで再生する。</summary>
    public static bool ShouldPlay(string fromSceneName, string toSceneName)
    {
        if (!_pendingFromShop)
            return false;

        // 遷移元シーンが既にアンロードされていると Scene.name が空になる。
        // 出撃予約は拠点ゲートでしか立たないので、行き先が合っていれば空でも通す。
        bool fromShop = string.IsNullOrEmpty(fromSceneName)
            || string.Equals(fromSceneName, GameSessionState.ShopSceneName, System.StringComparison.Ordinal);

        if (fromShop && string.Equals(toSceneName, "DungeonScene", System.StringComparison.Ordinal))
            return true;

        // 出撃予約が立っているのに経路が想定外＝演出が黙って消える唯一の入口なので、理由を残す。
        Debug.LogWarning(
            "[ShopToDungeonLayerAscentTransition] 出撃予約はあるが経路が想定外のため演出を見送ります。"
            + $" from={fromSceneName} to={toSceneName}");
        return false;
    }

    public static IEnumerator CoPlayIfPending(MonoBehaviour host, string fromSceneName, string toSceneName)
    {
        if (!ShouldPlay(fromSceneName, toSceneName))
            yield break;

        _pendingFromShop = false;
        yield return CoPlay(host);
    }

    public static IEnumerator CoPlay(MonoBehaviour host)
    {
        yield return CoPlay(host, ResolveTargetDepth(), -1);
    }

    /// <summary>
    /// 到達層と通過層数を指定して再生する。TGSデモの層3→層5のように
    /// 拠点を経由しない層移動から呼ぶための入口。
    /// </summary>
    /// <param name="targetDepth">到達 depth（0 始まり）。表示は +1 して「第 N 層」。</param>
    /// <param name="floorsToPassOverride">通過して見せる層数。0 以下で既定（3層）。</param>
    public static IEnumerator CoPlay(MonoBehaviour host, int targetDepth, int floorsToPassOverride)
    {
        yield return CoPlay(host, targetDepth, floorsToPassOverride, true);
    }

    /// <param name="waitForSceneSettle">
    /// 遷移先が落ち着くのを待つか。拠点出撃はシーンロード直後なので true。
    /// 同一シーン内の層移動（TGSデモの層3→層5）は呼ぶ前に生成が終わっているので false。
    /// true のまま呼ぶと、NavMesh ベイク直後のフレーム乱れで待ちが長引き、
    /// その間ロード画面（ScreenSpaceOverlay なので舞台より手前）が演出に被る。
    /// </param>
    public static IEnumerator CoPlay(MonoBehaviour host, int targetDepth, int floorsToPassOverride, bool waitForSceneSettle)
    {
        yield return CoPlay(host, targetDepth, floorsToPassOverride, waitForSceneSettle, false);
    }

    /// <param name="fadeInFromBlackAtStart">
    /// 舞台を組み終えてから暗幕を開けて演出を見せる。呼び出し側が先に暗転している
    /// （同一シーン内の層移動）ときに使う。false なら従来どおり即座に舞台が出る。
    /// </param>
    public static IEnumerator CoPlay(MonoBehaviour host, int targetDepth, int floorsToPassOverride, bool waitForSceneSettle, bool fadeInFromBlackAtStart)
    {
        Debug.Log($"[ShopToDungeonLayerAscentTransition] 層上昇演出を開始します（到達層={targetDepth + 1}）。");

        MonoBehaviour runner = host != null ? host : SceneFlowCoordinator.ResolveActive();
        if (runner == null)
        {
            // 走らせる相手がいないならロード画面だけは閉じておく（暗転したまま止まるのを防ぐ）。
            SceneLoadOverlay.Instance?.Hide();
            yield break;
        }

        yield return runner.StartCoroutine(CoRunAscent(runner, targetDepth, floorsToPassOverride, waitForSceneSettle, fadeInFromBlackAtStart));
    }

    static int ResolveTargetDepth()
    {
        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot)
            return 0;

        return Mathf.Max(0, session.ActiveSave.run.dungeonDepth);
    }

    static IEnumerator CoRunAscent(MonoBehaviour runner, int targetDepth, int floorsToPassOverride, bool waitForSceneSettle, bool fadeInFromBlackAtStart)
    {
        int destinationFloor = targetDepth + 1;

        // 何層ぶん通過して見せるか。1階より下からは始められないので、
        // 到達層が浅いほど助走は短くなる。
        int requestedFloorsToPass = floorsToPassOverride > 0 ? floorsToPassOverride : FloorsToPass;
        int floorsToPass = Mathf.Clamp(requestedFloorsToPass, 1, Mathf.Max(1, destinationFloor - 1));
        int startFloor = destinationFloor - floorsToPass;

        // 舞台は上下に大きく余分を建てる。到達層のすぐ上で塔が終わっていると、
        // そこが天辺に見えて「まだ上がある」という気配が消える。
        // 遠い層は距離フォグで空に溶けるので、建て過ぎても画は汚れない。
        DungeonLayerAscentStage3D.Settings settings = DungeonLayerAscentVisuals.Stage3DSettings;
        var stage = new DungeonLayerAscentStage3D(
            settings,
            originFloor: startFloor - 4,
            topFloor: destinationFloor + 9,
            destinationFloor: destinationFloor);

        var audio = new DungeonLayerAscentAudio(DungeonAscentAudioBank.Load());
        bool destinationIsBoss = DungeonGen.DungeonBossFloorRule.IsBossFloorNumber(destinationFloor);
        stage.DestinationIgnited += () => audio.Ignite(destinationIsBoss);

        // 画面に重なる UI（HUD、HP が低いときの赤い警告など）は全カメラの上に描かれるので、演出のあいだ隠す。
        var hiddenOverlays = HideGameplayOverlays();

        try
        {
            stage.SetAltitude(startFloor);

            // ロード画面を閉じるのは「演出の絵が完成し、かつ遷移先が本当に落ち着いてから」。順番が重要。
            //   先に閉じる          → 組み立て中の数フレームが素の画面になる
            //   落ち着く前に動かす  → シーン生成やシェーダのコンパイルで 1 フレームに数百 ms 飛び、
            //                         unscaledDeltaTime がその停止時間ぶん一気に進んで演出が一瞬で終わる
            // 演出カメラは不透明にクリアしてロード画面より後に描くので、
            // 待っている間も画面が素通しになる隙間は出ない。
            if (waitForSceneSettle)
            {
                yield return CoWaitUntilSceneSettled(stage, startFloor);
            }
            else
            {
                // 舞台が最低1フレーム描かれてから幕を落とす。ここを待たずに畳むと
                // 素の画面が1フレーム覗く。
                yield return null;
            }

            SceneLoadOverlay.Instance?.Hide();
            yield return null;

            // 舞台が組み上がってから暗幕を開ける。ここを飛ばすと
            // 「切り替わる前に演出が始まっている」ように見える。
            if (fadeInFromBlackAtStart)
            {
                SceneTransitionScreenFade reveal = SceneTransitionScreenFade.Resolve(runner);
                if (reveal != null)
                    yield return reveal.CoFadeInIfOpaque();
            }

            // 閉じた直後のフレームはロード画面の破棄ぶんだけ重い。その差分は演出に食わせない。
            yield return null;

            // ---- 上昇本体 ----
            // 音はここから。飛び出しの一撃と、速さに追従するうねりが同時に立ち上がる。
            audio.Begin(startFloor);

            float duration = AnticipateSeconds + floorsToPass * SecondsPerFloor + SettleSeconds;
            float elapsed = 0f;

            while (elapsed < duration)
            {
                float step = StepSeconds();
                elapsed += step;
                float shaped = ShapeAscent(Mathf.Clamp01(elapsed / duration), floorsToPass);

                float altitude = startFloor + floorsToPass * shaped;
                stage.SetAltitude(altitude);
                audio.Tick(altitude, step);
                yield return null;
            }

            stage.SetAltitude(destinationFloor);
            audio.Arrive();

            // 到達層を一拍見せる。ここが無いと着地の余韻が出ない。
            float hold = 0f;
            while (hold < ArrivalHoldSeconds)
            {
                float step = StepSeconds();
                hold += step;

                // 止まっていても呼び続ける。番号のパルスとカメラの姿勢はここで維持される。
                stage.SetAltitude(destinationFloor);
                audio.Tick(destinationFloor, step);
                yield return null;
            }

            // ---- 畳む ----
            // 自前の幕を落としてから、シーン側の暗幕を不透明にして舞台を捨てる。
            // 「幕 → 暗幕 → 舞台を捨てる」の順でないと、片付けの数フレームが素の画面になる。
            // 明けるのは次の演出（ポータル登場）か SceneFlowCoordinator の明転。
            // 音も画と一緒に引く。画だけ落として音が鳴り続けると、
            // 次のシーンに前の演出が取り残されているように聞こえる。
            audio.BeginFadeOut(CoverFadeSeconds);

            float fade = 0f;
            while (fade < CoverFadeSeconds)
            {
                float step = StepSeconds();
                fade += step;
                stage.SetCoverAlpha(Mathf.Clamp01(fade / CoverFadeSeconds), Color.black);
                stage.SetAltitude(destinationFloor);
                audio.Tick(destinationFloor, step);
                yield return null;
            }

            stage.SetCoverAlpha(1f, Color.black);
            SceneTransitionScreenFade.Resolve(runner)?.SetOpaqueImmediate();
            yield return null;
        }
        finally
        {
            RestoreOverlays(hiddenOverlays);
            audio.Dispose();
            stage.Dispose();
        }
    }

    /// <summary>
    /// 演出のあいだ、画面に重なるゲームの UI を隠す。暗転幕・ロード画面と、
    /// 長押しスキップの表示（CutsceneSkipUiView）は残す。隠したものだけを覚えて、終わったらそれだけ戻す。
    /// </summary>
    static List<Canvas> HideGameplayOverlays()
    {
        var hidden = new List<Canvas>();
        Canvas[] canvases = UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None);
        for (int i = 0; i < canvases.Length; i++)
        {
            Canvas canvas = canvases[i];
            if (canvas == null || !canvas.isRootCanvas || !canvas.enabled)
                continue;
            if (canvas.renderMode == RenderMode.WorldSpace)
                continue;
            // 残すのは暗転幕・ロード画面・長押しスキップの表示だけ。並び順が高くても、
            // 照準のカーソル・敵の方向・ダメージ数字などゲームの UI は隠す。
            if (canvas.GetComponentInChildren<SceneTransitionScreenFade>(true) != null
                || canvas.GetComponentInChildren<SceneLoadOverlay>(true) != null
                || canvas.GetComponentInChildren<CutsceneSkipUiView>(true) != null)
                continue;

            canvas.enabled = false;
            hidden.Add(canvas);
        }

        return hidden;
    }

    static void RestoreOverlays(List<Canvas> hidden)
    {
        if (hidden == null)
            return;

        for (int i = 0; i < hidden.Count; i++)
        {
            if (hidden[i] != null)
                hidden[i].enabled = true;
        }
    }

    /// <summary>
    /// 遷移先が本当に動き出すまで待つ。判定は2つ。
    ///   1. アクティブなカメラが居ること（＝カメラが遷移先に切り替わった）
    ///   2. フレーム時間が連続して安定していること（＝生成・ベイク・シェーダ待ちが抜けた）
    /// どちらも満たさないまま待機上限を過ぎたら諦めて進む。
    /// 待っている間も演出の絵は出ているので、画面は止まって見えない。
    /// </summary>
    static IEnumerator CoWaitUntilSceneSettled(DungeonLayerAscentStage3D stage, float startFloor)
    {
        const float steadyFrameSeconds = 0.05f;   // これ以下なら「普通に回っている」フレーム
        const int requiredSteadyFrames = 6;       // 連続で必要な本数
        const float waitTimeoutSeconds = 8f;

        // 直前のフレームはロード全体の停止時間を含むので必ず1本捨てる。
        yield return null;

        int steady = 0;
        float waited = 0f;

        while (waited < waitTimeoutSeconds)
        {
            waited += Time.unscaledDeltaTime;

            // ここでの Camera.main は遷移先のカメラ。演出カメラは main タグを持たない。
            bool cameraReady = Camera.main != null;
            bool frameOk = Time.unscaledDeltaTime <= steadyFrameSeconds;
            steady = cameraReady && frameOk ? steady + 1 : 0;

            if (steady >= requiredSteadyFrames)
                yield break;

            // 待っている間も舞台を回し続ける。塵と番号のパルスが止まると画が死んで見える。
            stage.SetAltitude(startFloor);
            yield return null;
        }

        Debug.LogWarning(
            "[ShopToDungeonLayerAscentTransition] 遷移先が安定しないまま待機上限に達しました。そのまま演出を始めます。"
            + $" camera={(Camera.main != null ? Camera.main.name : "なし")}");
    }

    /// <summary>
    /// 進行度 0..1 を「溜め → 加速 → 巡航 → 減速 → 行き過ぎて戻る」に整形する。
    /// 戻り値は移動量の比。溜めの区間だけ負（＝わずかに沈む）になる。
    /// </summary>
    static float ShapeAscent(float t, int floorsToPass)
    {
        // 全体に対する各区間の割合。合計が 1 になるように正規化する。
        float total = AnticipateSeconds + floorsToPass * SecondsPerFloor + SettleSeconds;
        float anticipateEnd = AnticipateSeconds / total;
        float overshootEnd = 1f - SettleSeconds * 0.42f / total;

        if (t < anticipateEnd)
        {
            // 沈んで戻るだけ。山ひとつぶんのサインで、始点と終点は必ず 0。
            float u = t / Mathf.Max(0.0001f, anticipateEnd);
            return -AnticipateDip * Mathf.Sin(u * Mathf.PI);
        }

        if (t < overshootEnd)
        {
            float u = (t - anticipateEnd) / Mathf.Max(0.0001f, overshootEnd - anticipateEnd);

            // 前半は指数を強めて鋭く加速、後半は指数を寝かせて長く減速させる。
            // 対称な smoothstep だと「一定速度」に見えるので、わざと非対称にしている。
            float eased = u < 0.5f
                ? 0.5f * Mathf.Pow(u * 2f, 2.6f)
                : 1f - 0.5f * Mathf.Pow((1f - u) * 2f, 1.55f);

            return eased * (1f + Overshoot);
        }

        // 行き過ぎたぶんをゆっくり戻して着地。
        float s = (t - overshootEnd) / Mathf.Max(0.0001f, 1f - overshootEnd);
        s = 1f - Mathf.Pow(1f - s, 3f);
        return Mathf.Lerp(1f + Overshoot, 1f, s);
    }
}
