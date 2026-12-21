using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 遠くの点光源の影を切る（2026-11-14 体験版の点検）。
///
/// 1 層に光が 160 個前後あり、そのうち影を出す点光源が 9 個（最初の部屋・下りの部屋・ランプなど）。
/// 点光源の影は 1 個で 6 面ぶん影を描き直すので重い。プレイヤーから 90〜140m 離れて見えない所の影まで毎フレーム描いていた
/// （エディタで 40.9ms → 遠くの影を切ると 32.2ms）。
/// 近づいたら元の影の種類に戻す。影の無い光・太陽（Directional）は触らない。
/// 戻す: <see cref="Enabled"/> = false（次の見回りで全部元に戻す）。
/// </summary>
public sealed class DungeonShadowDistanceCuller : MonoBehaviour
{
    public static bool Enabled = true;
    /// <summary>この距離（＋光の届く距離の半分）より遠い点光源は影を切る。</summary>
    public static float ShadowDistance = 30f;

    readonly Dictionary<Light, LightShadows> _original = new Dictionary<Light, LightShadows>();
    readonly List<Light> _dead = new List<Light>();
    float _nextTick, _nextScan;
    static DungeonShadowDistanceCuller s_inst;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (s_inst != null) return;
        var go = new GameObject("[DungeonShadowDistanceCuller]");
        DontDestroyOnLoad(go);
        s_inst = go.AddComponent<DungeonShadowDistanceCuller>();
        SceneManager.sceneLoaded += (s, m) => { if (s_inst != null) s_inst._nextScan = 0f; };
    }

    void Update()
    {
        float now = Time.unscaledTime;
        if (now < _nextTick) return;
        _nextTick = now + 0.25f;

        if (now >= _nextScan)
        {
            _nextScan = now + 2f;   // 層を作り直した時の新しい光を拾う
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (l == null || l.type == LightType.Directional || _original.ContainsKey(l)) continue;
                if (l.shadows == LightShadows.None) continue;
                if (l.GetComponentInParent<CharacterController>() != null) continue;   // プレイヤーに付いた光はいつも近い
                _original[l] = l.shadows;
            }
        }

        var cam = Camera.main;
        if (cam == null) return;
        Vector3 c = cam.transform.position;
        _dead.Clear();
        foreach (var kv in _original)
        {
            var l = kv.Key;
            if (l == null) { _dead.Add(l); continue; }
            bool near = !Enabled || (l.transform.position - c).sqrMagnitude < Sq(ShadowDistance + l.range * 0.5f);
            var want = near ? kv.Value : LightShadows.None;
            if (l.shadows != want) l.shadows = want;
        }
        foreach (var d in _dead) _original.Remove(d);
    }

    static float Sq(float v) => v * v;
}
