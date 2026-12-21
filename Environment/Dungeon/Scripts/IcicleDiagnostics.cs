using UnityEngine;

/// <summary>
/// つららが落ちない原因を切り分けるための調査役。
///
/// **どのシーンにも置かなくていい。** 起動時に自分で常駐する（GrassStealthSystem と同じ方式）。
/// シーンを編集するとプレハブ再インポート → プレイモードが落ちる、という事故が起きるので、
/// 調査用のものはシーンに触らずに済ませる。
///
/// 切り分けの筋道:
///   1. ダッシュ判定が true にならない        → 入力かゲート条件の問題
///   2. ダッシュは true だが発信数が増えない   → PlayerVibrationEmitter の問題
///   3. 発信はあるが届いた数が 0              → 距離・高さ・登録の問題
///   4. 届いているが揺れが溜まらない           → 減衰か閾値の問題
///
/// 不要になったら <see cref="Enabled"/> を false にするか、このファイルごと消してよい。
/// </summary>
[DisallowMultipleComponent]
public class IcicleDiagnostics : MonoBehaviour
{
    /// <summary>常駐させるか。false にすると何もしない。</summary>
    public static bool Enabled = false;

    /// <summary>この間隔で1行だけ出す。毎フレーム出すと Console が使い物にならなくなる。</summary>
    const float LogInterval = 1.0f;

    /// <summary>プレイヤーがつららからこの距離以内のときだけ報告する。</summary>
    const float ReportRange = 25f;

    static IcicleDiagnostics _instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
#if !UNITY_EDITOR && !DEVELOPMENT_BUILD
        return; // 配信ビルドでは常駐させない（つららの強制落下テスト・毎秒の全検索を防ぐ）
#else
        if (!Enabled || _instance != null) return;
        var go = new GameObject("[IcicleDiagnostics]") { hideFlags = HideFlags.DontSave };
        _instance = go.AddComponent<IcicleDiagnostics>();
        DontDestroyOnLoad(go);
#endif
    }

    Transform player;
    SimplePlayerController controller;
    CharacterController cc;
    PlayerVibrationEmitter emitter;

    float nextLog;
    int lastEmitCount;
    bool everDashed;
    int maxDelivered;
    float maxShakeSeen;
    bool dropTestDone;

    /// <summary>
    /// **1本を強制的に落として、最後まで走りきるかを1回のプレイ中に確かめる。**
    ///
    /// なぜ必要か: エディタ経由で「落とす → 数秒後に結果を見る」を複数回の呼び出しに分けると、
    /// 合間にプレイモードが入り直して毎回まっさらな状態を見てしまう
    /// （Time.frameCount が 10932 → 1448 に戻る事故が実際に起きた）。
    /// 判定は必ず1本のコルーチンの中で完結させる。
    /// </summary>
    System.Collections.IEnumerator DropTest(Icicle target)
    {
        Vector3 at = target.transform.position;
        int before = FindObjectsByType<Icicle>(FindObjectsSortMode.None).Length;
        float t0 = Time.time;
        int f0 = Time.frameCount;
        target.DropNow();

        bool gone = false;
        while (Time.time - t0 < 4f)
        {
            if (target == null) { gone = true; break; }
            yield return null;
        }
        int after = FindObjectsByType<Icicle>(FindObjectsSortMode.None).Length;

        int stubs = 0;
        var gos = FindObjectsByType<GameObject>(FindObjectsSortMode.None);
        for (int i = 0; i < gos.Length; i++)
            if (gos[i].name.StartsWith("Icicle_Stub_")) stubs++;

        Debug.Log(string.Format(
            "[IcicleDiag/落下テスト] {0}  所要{1:F2}秒 / {2}フレーム | つらら {3}→{4} | 床の残骸{5} | 位置{6}",
            gone ? "成功: 最後まで落ちた" : "★失敗: 4秒経っても消えない",
            Time.time - t0, Time.frameCount - f0, before, after, stubs, at.ToString("F1")));
    }

    void Update()
    {
        if (!Enabled) return;
        if (Time.time < nextLog) { TrackPeaks(); return; }
        nextLog = Time.time + LogInterval;
        TrackPeaks();

        // ★ 落下テストはプレイヤーの有無と無関係に走らせる。
        //   プレイヤーがまだ出ていない段階（タイトル→ダンジョン生成の間）でも、
        //   つららさえ在れば落下シーケンスの検証はできる。
        Icicle[] pre = FindObjectsByType<Icicle>(FindObjectsSortMode.None);
        if (!dropTestDone && pre.Length > 0)
        {
            dropTestDone = true;
            StartCoroutine(DropTest(pre[0]));
        }

        if (!ResolvePlayer()) { return; }

        // 一番近いつららを探す
        Icicle[] all = pre;
        Icicle nearest = null;
        float nd = float.MaxValue, ndFlat = 0f, dy = 0f;
        for (int i = 0; i < all.Length; i++)
        {
            Vector3 d = all[i].transform.position - player.position;
            float flat = new Vector2(d.x, d.z).magnitude;
            if (flat < nd) { nd = flat; nearest = all[i]; ndFlat = flat; dy = d.y; }
        }
        if (nearest == null) return;
        if (ndFlat > ReportRange) return;   // 部屋から遠いときは黙る

        // **今どの部屋の中にいるのか。**「つらら部屋にいるつもりで実は隣の部屋」を弾くため。
        string room = "(どの部屋の床にも乗っていない)";
        var mods = FindObjectsByType<DungeonGen.DungeonModule>(FindObjectsSortMode.None);
        for (int i = 0; i < mods.Length; i++)
        {
            if (mods[i].ContainsWorldPositionXZ(player.position))
            {
                room = mods[i].name + " @" + mods[i].transform.position.ToString("F0");
                break;
            }
        }
        // つらら部屋がどこにあるかも一緒に出す（距離を測れるように）
        string rooms = "";
        for (int i = 0; i < mods.Length; i++)
        {
            if (!mods[i].name.Contains("Icicle")) continue;
            Vector3 d = mods[i].transform.position - player.position;
            rooms += string.Format(" [{0:F0}m先 @{1}]", new Vector2(d.x, d.z).magnitude,
                                   mods[i].transform.position.ToString("F0"));
        }
        Debug.Log("[IcicleDiag] 現在地の部屋= " + room + " | つらら部屋:" + (rooms == "" ? "無し" : rooms));

        int emits = DungeonVibration.EmitCount;
        int newEmits = emits - lastEmitCount;
        lastEmitCount = emits;

        bool dashing = controller != null && controller.IsDashingForAttack;
        bool grounded = controller != null && controller.IsGroundedNow;
        bool boost = controller != null && controller.IsLocomotionBoostActive;
        if (dashing) everDashed = true;
        float hz = 0f;
        if (cc != null) { Vector3 v = cc.velocity; v.y = 0f; hz = v.magnitude; }

        Debug.Log(string.Format(
            "[IcicleDiag] つらら{0}本 登録{1} | 最寄り 水平{2:F1}m 高さ差{3:F1}m shake={4:F2}(最大{5:F2}) " +
            "| 接地{6} boost{7} dash{8}(これまで{9}) 速度{10:F1} " +
            "| 発信 累計{11} 直近1秒{12} 直近の到達数{13}(最大{14}) emitter{15}",
            all.Length, DungeonVibration.ReceiverCount,
            ndFlat, dy, nearest.Shake01, maxShakeSeen,
            grounded, boost, dashing, everDashed, hz,
            emits, newEmits, DungeonVibration.LastDeliveredTo, maxDelivered,
            emitter != null ? "有" : "無"));
    }

    void TrackPeaks()
    {
        if (DungeonVibration.LastDeliveredTo > maxDelivered)
            maxDelivered = DungeonVibration.LastDeliveredTo;
    }

    bool ResolvePlayer()
    {
        if (player != null) return true;
        var go = GameObject.FindWithTag("Player");
        if (go == null) return false;
        player = go.transform;
        controller = go.GetComponent<SimplePlayerController>();
        cc = go.GetComponent<CharacterController>();
        emitter = go.GetComponent<PlayerVibrationEmitter>();
        return true;
    }
}
