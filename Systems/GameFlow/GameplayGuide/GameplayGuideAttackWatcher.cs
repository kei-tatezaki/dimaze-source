using UnityEngine;

/// <summary>
/// 「斬る」ビート（<see cref="GameplayGuideBeatIds.Attack"/>）の発火判定。
///
/// 敵が近くにいるだけでは出さない。次の3つが同時に成り立ったときだけ出す。
///   1. プレイヤーから <see cref="TriggerRadius"/> 以内（高さ差 <see cref="MaxHeightDelta"/> 以内）
///   2. カメラのビューポート内（端は除く）
///   3. 壁で遮られていない
/// 判定そのものは <see cref="GameplayGuideSightUtility"/> にある（鍵持ち・ロックオンと共通）。
///
/// 3つを <see cref="DwellSeconds"/> 秒つづけて満たしたら「出せる」状態になる。角の向こうに敵が
/// 1フレームだけちらついた程度で画面を止められると、プレイヤーは何を見せられたのか分からない。
///
/// 出せる状態になってもすぐには出さない（2026-10-21 本人「殴ろうとした瞬間にガイドが出てくる」）。
/// そこから <see cref="WaitForAttackSeconds"/> 秒のあいだに剣を振ったら、もう分かっている人なので出さずに既読にする。
/// 振らなかったら出す。ただし回避・吸い込みの途中には割り込まない（<see cref="NotMidActionSeconds"/>）。
///
/// 配置不要。<see cref="Install"/> が起動時に自分で常駐オブジェクトを作る。
///
/// 既読になっても自分を消さない。展示ではタイトルへ戻るたび既読が全消しされる
/// （<see cref="GameplayGuideDirector.ResetSeenBeatsForNewSession"/>）ので、消してしまうと
/// 次の来場者に二度と出せなくなる。<see cref="Install"/> は
/// <see cref="RuntimeInitializeLoadType.AfterSceneLoad"/> なので起動時1回しか走らない。
/// 既読のあいだは <see cref="Update"/> の頭で抜けるだけなので、常駐コストは無視できる。
/// </summary>
[DisallowMultipleComponent]
public sealed class GameplayGuideAttackWatcher : MonoBehaviour
{
    /// <summary>
    /// この距離まで近づいたら候補にする。剣の間合い（SimpleSwordAttack.defaultAttackRange = 2m）の
    /// 4倍。接敵の直前ではなく「向かっている途中」で読ませたいので、わざと広く取っている。
    /// 狭めると敵の攻撃モーションに被って最悪のタイミングで画面が止まる。
    /// </summary>
    const float TriggerRadius = 8f;

    /// <summary>高さ差の上限。階層違いの敵を壁越しに拾って誤爆するのを防ぐ。</summary>
    const float MaxHeightDelta = 4f;

    /// <summary>条件を満たし続ける必要のある秒数。ちらつき除け。</summary>
    const float DwellSeconds = 0.35f;

    /// <summary>判定の間隔。毎フレーム敵を走査する必要はない。</summary>
    const float PollInterval = 0.15f;

    /// <summary>出せる状態になってから、剣を振るのを待つ秒数。この間に振ったら出さない。</summary>
    const float WaitForAttackSeconds = 3f;

    /// <summary>出す瞬間、直前にこの秒数は戦闘の動き（回避・吸い込みなど）が無いこと。</summary>
    const float NotMidActionSeconds = 0.6f;

    /// <summary>出せる状態になった実時間。負なら未到達。</summary>
    float armedAt = -1f;

    static GameplayGuideAttackWatcher instance;

    /// <summary>2026-11-18 廃止（カードを 1 枚に）。true の間は常駐も判定もしない。</summary>
    const bool Retired = true;

    float nextPollTime;
    float lastPollTime;
    float dwellElapsed;
    bool warnedEnqueueFailed;

    /// <summary>
    /// 起動時に自前で常駐する。プレイヤー Prefab にもシーンにも手を入れずに済ませるため。
    /// タイトル画面ではプレイヤーが居ないので、毎回タグ検索1回で空振りして終わる。
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
        // 2026-11-18 廃止（カードを 1 枚に）: attack ビートは出さないので常駐させない。
        if (Retired)
            return;

        if (instance != null)
            return;

        var go = new GameObject(nameof(GameplayGuideAttackWatcher));
        DontDestroyOnLoad(go);
        instance = go.AddComponent<GameplayGuideAttackWatcher>();
    }

    /// <summary>
    /// 誰かが誤ってシーンや Prefab にこれを貼った場合の保険。Install が作る個体と
    /// 並走すると、同じ判定が二重に走る（DisallowMultipleComponent は別 GameObject には効かない）。
    /// </summary>
    void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
    }

    void OnDestroy()
    {
        if (instance == this)
            instance = null;
    }

    void Update()
    {
        if (Retired)
            return;

        // timeScale = 0 でも間引きが凍らないよう unscaled で回す。
        float now = Time.unscaledTime;
        if (now < nextPollTime)
            return;

        // 実経過で測る。PollInterval を足すと、フレーム落ちで間隔が伸びたぶん
        // 溜めが実時間より短く見積もられ、DwellSeconds の意味がずれる。
        float delta = lastPollTime > 0f ? Mathf.Min(now - lastPollTime, 1f) : PollInterval;
        lastPollTime = now;
        nextPollTime = now + PollInterval;

        // 既読のあいだはここで寝る。タイトルへ戻って既読が消えたら勝手に起きる。
        if (GameplayGuideDirector.HasSeenBeat(GameplayGuideBeatIds.Attack))
        {
            dwellElapsed = 0f;
            armedAt = -1f;
            return;
        }

        GameplayGuideCombatCalm.Poll(GameplayGuideSightUtility.ResolvePlayer());

        // 出せる状態のあと: 剣を振ったら出さない／振らずに 3 秒たったら出す
        if (armedAt >= 0f)
        {
            if (GameplayGuideCombatCalm.LastAttackUnscaled >= armedAt)
            {
                GameplayGuideDirector.MarkBeatSeen(GameplayGuideBeatIds.Attack);
                armedAt = -1f;
                return;
            }
            if (now - armedAt < WaitForAttackSeconds)
                return;
            if (!GameplayGuideSightUtility.IsSafeMomentToInterrupt()
                || !GameplayGuideCombatCalm.IsCalmFor(NotMidActionSeconds))
                return;
            RequestBeat();
            armedAt = -1f;
            return;
        }

        if (!GameplayGuideSightUtility.IsSafeMomentToInterrupt())
        {
            dwellElapsed = 0f;
            return;
        }

        Transform player = GameplayGuideSightUtility.ResolvePlayer();
        bool visible = GameplayGuideSightUtility.TryFindVisibleEnemy(
            player,
            TriggerRadius,
            MaxHeightDelta,
            null,
            out _);

        if (!visible)
        {
            // 見失ったら溜めをリセット。次に近づいたときにまた最初から測り直す。
            dwellElapsed = 0f;
            return;
        }

        dwellElapsed += delta;
        if (dwellElapsed < DwellSeconds)
            return;

        // ここで出さず、剣を振るかどうか 3 秒見る
        armedAt = now;
        dwellElapsed = 0f;
    }

    void RequestBeat()
    {
        // 積めなければ測り直しになる。
        if (!GameplayGuideDirector.RequestAttackBeat() && !warnedEnqueueFailed)
        {
            // Director のホスト（GameSessionState / MainCanvas）が見つからないと
            // TryEnqueue は黙って false を返す。無言で永久リトライすると原因を追えない。
            warnedEnqueueFailed = true;
            Debug.LogWarning(
                "[GameplayGuide] 発火条件は満たしたが attack ビートを積めなかった。"
                + "GameplayGuideDirector のホストが解決できていない可能性がある。",
                this);
        }
    }
}
