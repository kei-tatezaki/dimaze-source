#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// テストコース（最初の 5 分）へ行くエディタ専用の仕組み（2026-11-10）。シーンは触らない・保存しない。
///   メニュー DIMAZE/アスレ/テストコースを使う で ON/OFF（EditorPrefs）。
///   ON のとき Play 中: F10 = コースへ行く／（コースの中なら）最後のやり直し地点へ戻る、Shift+F10 = コースの最初へ、F11 = 元の場所へ戻る
///   最初にコースへ入ったとき杭を 10 本もらえる
/// </summary>
public sealed class AthleticCourseDebug : MonoBehaviour
{
    public const string PrefKey = "DIMAZE.AthleticTestCourse";
    const string PrefabPath = "Assets/_Project/RogueAI/Environment/Dungeon/prefab/Athletic/AthleticTest_First5.prefab";
    static readonly Vector3 Origin = new Vector3(-600f, 0f, 600f);

    static AthleticCourseDebug s_instance;
    static bool s_gaveStakes;
    AthleticCourse _course;
    bool _inCourse;
    Vector3 _returnPos;
    Quaternion _returnRot;
    string _toast;
    float _toastUntil;

    public static bool Enabled => EditorPrefs.GetBool(PrefKey, false);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (!Enabled || s_instance != null) return;
        var go = new GameObject("[AthleticCourseDebug]");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<AthleticCourseDebug>();
        s_instance.Toast("テストコース: F10 で行く");
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        var p = GameObject.FindGameObjectWithTag("Player");
        if (p == null) return;
        if (kb.f10Key.wasPressedThisFrame)
        {
            if (!_inCourse || _course == null) Enter(p.transform);
            else if (kb.shiftKey.isPressed) { _course.SendToStart(p.transform); Toast("コースの最初へ"); }
            else { _course.RespawnPlayer(p.transform); Toast("やり直し地点へ（杭も置き直した）"); }
        }
        if (kb.f11Key.wasPressedThisFrame && _inCourse)
        {
            AthleticCourse.Teleport(p.transform, _returnPos, _returnRot);
            _inCourse = false;
            Toast("元の場所へ戻った（F10 でまたコースへ）");
        }
    }

    void Enter(Transform player)
    {
        if (_course == null && AthleticCourse.Active != null)
            _course = AthleticCourse.Active;   // シーンに置いてあるコース（AthleticTest シーン）を優先
        if (_course == null)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null) { Toast("コースの prefab が無い"); return; }
            var go = Instantiate(prefab, Origin, Quaternion.identity);
            go.name = "AthleticTest_First5 (テスト)";
            _course = go.GetComponent<AthleticCourse>();
        }
        _returnPos = player.position; _returnRot = player.rotation;
        _inCourse = true;
        _course.SendToStart(player);
        GiveStakes(10);
        Toast("テストコース。F10: やり直し地点へ / Shift+F10: 最初へ / F11: 戻る");
    }

    static void GiveStakes(int want)
    {
        ItemBox box = ItemBox.ResolveInstance();
        var item = MagicStakeBootstrap.StakeItem;
        if (box == null || item == null) return;
        box.EnsureItemDataRegistered(item);
        if (s_gaveStakes) return;   // 1 回の Play で 1 度だけ
        s_gaveStakes = true;
        for (int i = 0; i < want; i++)
            if (!box.TryAddItemToInventory(item.itemId)) break;
        ItemBoxUI.instance?.RefreshAllSlotsUI();
    }

    void Toast(string m) { _toast = m; _toastUntil = Time.unscaledTime + 5f; }

    void OnGUI()
    {
        if (Time.unscaledTime > _toastUntil || string.IsNullOrEmpty(_toast)) return;
        var st = new GUIStyle(GUI.skin.box) { fontSize = 20, alignment = TextAnchor.MiddleCenter, wordWrap = true };
        GUI.Box(new Rect(Screen.width * 0.5f - 420f, 76f, 840f, 44f), _toast, st);
    }
}

static class AthleticCourseMenu
{
    const string Item = "DIMAZE/アスレ/テストコースを使う";
    [MenuItem(Item)] static void Toggle() => EditorPrefs.SetBool(AthleticCourseDebug.PrefKey, !AthleticCourseDebug.Enabled);
    [MenuItem(Item, true)] static bool V() { Menu.SetChecked(Item, AthleticCourseDebug.Enabled); return true; }
}
#endif
