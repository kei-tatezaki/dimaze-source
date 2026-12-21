#if UNITY_EDITOR
using System.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// 試作の拠点（SanctumTower_Expandable）を歩いて回るためのエディタ専用の仕組み（2026-11-10）。
/// シーンは触らない。Play 中に塔を遠くに出してプレイヤーを飛ばす。セーブ（聖域の段階）にも書かない。
///   メニュー DIMAZE/拠点/試作の塔を巡回する で ON/OFF（EditorPrefs）。
///   ON のとき: 拠点（ShopScene）に入ると自動で塔へ。どのシーンでも F5 で 塔へ／元の場所へ。
///   塔にいる間だけ: F6 次の通路を開く（東 → 西 → 北） / F7 全部塞ぐ / F8 寝床・売り台の段階を回す（0→1→2→3）
///   塔にいる間は、F6（スキルのストック表示）・F7（スタミナ無限）のデバッグを止める（DebugFunctionKeyGuard）
/// </summary>
public sealed class SanctumPatrolDebug : MonoBehaviour
{
    public const string PrefKey = "DIMAZE.SanctumPatrol";
    const string PrefabPath = "Assets/_Project/RogueAI/Environment/Dungeon/Art/Handmade/Sanctum2/Assemblies/SanctumTower_Wide.prefab";
    // 2026-11-17: 広げた版（差し渡し約 15m・出撃のゲートの目印つき）。無ければ前の狭い版を使う
    const string LegacyPrefabPath = "Assets/_Project/RogueAI/Environment/Dungeon/Art/Handmade/Sanctum2/Assemblies/SanctumTower_Expandable.prefab";
    static readonly Vector3 TowerOrigin = new Vector3(600f, 0f, 600f);
    static readonly string[] OpenOrder = { "east", "west", "north" };

    static SanctumPatrolDebug s_instance;
    GameObject _tower;
    int _opened;
    int _stage;
    bool _inTower;
    Vector3 _returnPos;
    Quaternion _returnRot;
    // 出撃のゲート（ShopScene の SceneGateway_ToDungeon と、その渦の見た目）を塔へ持ってくる。戻る時に元へ返す
    Transform _gateway, _gatePortal;
    Vector3 _gatewayPos, _gatePortalPos;
    Quaternion _gatewayRot, _gatePortalRot;
    bool _gatewayMoved;
    string _toast;
    float _toastUntil;

    public static bool Enabled => EditorPrefs.GetBool(PrefKey, false);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (!Enabled || s_instance != null) return;
        var go = new GameObject("[SanctumPatrolDebug]");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<SanctumPatrolDebug>();
    }

    void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
    void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

    void Start()
    {
        if (SceneManager.GetActiveScene().name == "ShopScene") StartCoroutine(AutoWarp());
        Toast("試作の塔: F5 で行く／戻る");
    }

    void OnSceneLoaded(Scene s, LoadSceneMode mode)
    {
        _tower = null; _inTower = false; _gatewayMoved = false; _gateway = null; _gatePortal = null;
        if (s.name == "ShopScene") StartCoroutine(AutoWarp());
    }

    IEnumerator AutoWarp()
    {
        // 拠点の到着処理（スポーン・カメラの接続）が終わるのを待つ
        for (int i = 0; i < 120 && FindPlayer() == null; i++) yield return null;
        // 元の拠点が一瞬見えてから移るのを短くする（1 秒 → 0.15 秒。あとは HoldInTower が見張る）
        yield return new WaitForSeconds(0.15f);
        if (!_inTower) GoToTower();
    }

    void LateUpdate() => DebugFunctionKeyGuard.Claimed = _inTower;
    void OnDestroy() => DebugFunctionKeyGuard.Claimed = false;

    void Update()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        if (kb.f5Key.wasPressedThisFrame) { if (_inTower) GoBack(); else GoToTower(); }
        if (_tower == null || !_inTower) return;
        if (kb.f6Key.wasPressedThisFrame) OpenNext();
        if (kb.f7Key.wasPressedThisFrame) CloseAll();
        if (kb.f8Key.wasPressedThisFrame) CycleStage();
    }

    static GameObject FindPlayer() => GameObject.FindGameObjectWithTag("Player");

    void EnsureTower()
    {
        if (_tower != null) return;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null) prefab = AssetDatabase.LoadAssetAtPath<GameObject>(LegacyPrefabPath);
        if (prefab == null) { Toast("塔のプレハブが見つからない"); return; }
        _tower = Instantiate(prefab, TowerOrigin, Quaternion.identity);
        _tower.name = "SanctumTower_Expandable (巡回)";
        _opened = 0; _stage = 0;
        CloseAll();
        // 寝床・売り台の段階は本物のセーブ（SanctumProgressStore）のまま出す（2026-11-17。その場で直せるようにしたので、見た目だけ差し替えるのをやめた）
    }

    void GoToTower()
    {
        var player = FindPlayer();
        if (player == null) { Toast("プレイヤーがいない"); return; }
        EnsureTower();
        if (_tower == null) return;
        _returnPos = player.transform.position; _returnRot = player.transform.rotation;
        Teleport(player.transform, ArrivalPos(), ArrivalRot());
        SnapCameraBehind();
        _inTower = true;
        MoveGatewayToTower();
        HubAreaMapCollector.MarkDirty();
        StopCoroutine(nameof(HoldInTower));
        StartCoroutine(nameof(HoldInTower));
        Toast("塔に来た。F6: 通路を開く / F7: 塞ぐ / F8: 寝床・売り台の段階 / F5: 戻る");
    }

    // 到着の演出などが直後にプレイヤーを元のスポーンへ戻すことがあるので、しばらく見張って連れ戻す
    IEnumerator HoldInTower()
    {
        float until = Time.unscaledTime + 4f;
        while (_inTower && Time.unscaledTime < until)
        {
            yield return null;
            var player = FindPlayer();
            if (player != null && (player.transform.position - TowerOrigin).sqrMagnitude > 60f * 60f)
                Teleport(player.transform, ArrivalPos(), ArrivalRot());
        }
    }

    void GoBack()
    {
        var player = FindPlayer();
        if (player == null) return;
        Teleport(player.transform, _returnPos, _returnRot);
        _inTower = false;
        RestoreGateway();
        HubAreaMapCollector.MarkDirty();
        Toast("元の場所に戻った（F5 でまた塔へ）");
    }

    // 着いた時、カメラも主人公の背中へ回す（出撃のゲートが正面に見えるように）
    static void SnapCameraBehind()
    {
        var cam = Camera.main != null ? Camera.main.GetComponent<ThirdPersonFollowCamera>() : null;
        if (cam != null) cam.SnapBehindTargetImmediate();
    }

    Vector3 ArrivalPos()
    {
        var a = _tower != null ? _tower.transform.Find("Start/ArrivalPoint") : null;
        return a != null ? a.position : TowerOrigin + new Vector3(0f, 0.1f, -2.8f);
    }

    Quaternion ArrivalRot()
    {
        var a = _tower != null ? _tower.transform.Find("Start/ArrivalPoint") : null;
        return a != null ? a.rotation : Quaternion.identity;
    }

    // 塔に出撃のゲートが無いと次の層へ進めない（2026-11-17 本人）。拠点のゲートと渦を、塔の目印（GatewayAnchor）へ運ぶ。
    // シーンは保存しない（Play 中だけ）。目印の無い前の版の塔では何もしない。
    void MoveGatewayToTower()
    {
        if (_gatewayMoved || _tower == null) return;
        var anchor = _tower.transform.Find("Start/GatewayAnchor");
        if (anchor == null) return;
        var gw = FindFirstObjectByType<WorldGatewayInteractable>(FindObjectsInactive.Include);
        if (gw == null) return;
        _gateway = gw.transform;
        // 「触れる」の見せ方をゲートにも付ける（印と、物のすぐ上のキー表示。渦は大きいのでふちの線は出さない）
        if (gw.GetComponent<InteractableAffordance>() == null)
            gw.gameObject.AddComponent<InteractableAffordance>().Configure(false, new Vector3(0f, 2.3f, 0f), null, false);
        _gatewayPos = _gateway.position; _gatewayRot = _gateway.rotation;
        // 元は北の壁ぎわで南向き（Y=180）。目印は「部屋の内側を向く」向きで置いてある
        Vector3 flat = new Vector3(_gatewayPos.x, 0f, _gatewayPos.z);
        _gatePortal = null;
        foreach (var ps in FindObjectsByType<HubPortalState>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            Vector3 d = ps.transform.position - flat; d.y = 0f;
            if (d.sqrMagnitude < 1.5f * 1.5f) { _gatePortal = ps.transform; break; }
        }
        _gateway.SetPositionAndRotation(anchor.position + Vector3.up * _gatewayPos.y, anchor.rotation);
        if (_gatePortal != null)
        {
            _gatePortalPos = _gatePortal.position; _gatePortalRot = _gatePortal.rotation;
            _gatePortal.SetPositionAndRotation(anchor.position + Vector3.up * _gatePortalPos.y, anchor.rotation);
        }
        Physics.SyncTransforms();
        ShowConduit(false);
        _gatewayMoved = true;
    }

    // 渦の輪から天井へ伸びる導管（紫に光る管）は、元の拠点の天井の機械へつながる物。塔では宙に突き出すので隠す。
    void ShowConduit(bool show)
    {
        if (_gatePortal == null) return;
        foreach (var r in _gatePortal.GetComponentsInChildren<Renderer>(true))
            if (r.name.StartsWith("HR_Cond")) r.enabled = show;
    }

    void RestoreGateway()
    {
        if (!_gatewayMoved) return;
        if (_gateway != null) _gateway.SetPositionAndRotation(_gatewayPos, _gatewayRot);
        if (_gatePortal != null) _gatePortal.SetPositionAndRotation(_gatePortalPos, _gatePortalRot);
        ShowConduit(true);
        Physics.SyncTransforms();
        _gatewayMoved = false;
    }

    static void Teleport(Transform player, Vector3 pos, Quaternion rot)
    {
        var cc = player.GetComponent<CharacterController>();
        bool was = cc != null && cc.enabled;
        if (was) cc.enabled = false;
        var rb = player.GetComponent<Rigidbody>();
        if (rb != null && !rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.position = pos; }
        player.SetPositionAndRotation(pos, rot);
        if (was) cc.enabled = true;
        Physics.SyncTransforms();
        PlayerSpawnUtility.SnapCharacterControllerToGround(player);
    }

    void SetPassage(string id, bool open)
    {
        var seal = _tower.transform.Find("Passages/Passage_" + id + "/Seal");
        var wing = _tower.transform.Find("Wings/Wing_" + id);
        if (seal != null) seal.gameObject.SetActive(!open);
        if (wing != null) wing.gameObject.SetActive(open);
    }

    void OpenNext()
    {
        if (_opened >= OpenOrder.Length) { Toast("通路はもう全部開いている（F7 で塞ぐ）"); return; }
        string id = OpenOrder[_opened++];
        SetPassage(id, true);
        Toast((id == "east" ? "東の工房" : id == "west" ? "西の書庫" : "北の大広間") + " が開いた");
    }

    void CloseAll()
    {
        foreach (var id in OpenOrder) SetPassage(id, false);
        _opened = 0;
        Toast("通路を全部塞いだ");
    }

    void CycleStage()
    {
        // デバッグ: 寝床と売り台の段階を、セーブの上で 1 つ進める（最後まで行ったら 0 に戻す）
        foreach (var plot in _tower.GetComponentsInChildren<SanctumPlot>(true))
        {
            if (plot.plotId != "plot_bed" && plot.plotId != "plot_shop") continue;
            var def = plot.Definition != null ? plot.Definition : SanctumCatalog.FindByPlot(plot.plotId);
            if (def == null) continue;
            int next = (SanctumProgressStore.GetLevel(def.stationId) + 1) % (def.MaxLevel + 1);
            SanctumProgressStore.SetLevel(def.stationId, next);
            _stage = next;
        }
        SanctumProgressStore.FlushIfDirty();   // 変更はメモリだけなので、書いたと言う前に書く
        Toast("寝床・売り台: 段階 " + _stage + "（セーブに書いた）");
    }

    void Toast(string msg) { _toast = msg; _toastUntil = Time.unscaledTime + 5f; }

    void OnGUI()
    {
        if (Time.unscaledTime > _toastUntil || string.IsNullOrEmpty(_toast)) return;
        var style = new GUIStyle(GUI.skin.box) { fontSize = 20, alignment = TextAnchor.MiddleCenter, wordWrap = true };
        GUI.Box(new Rect(Screen.width * 0.5f - 420f, 24f, 840f, 44f), _toast, style);
    }
}
#endif

/// <summary>デバッグの F キーを、いま別の仕組みが使っているか（2026-11-10。試作の塔の巡回中は F6/F7 のデバッグを止める）。</summary>
public static class DebugFunctionKeyGuard
{
    public static bool Claimed;
}
