using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 開く扉を NavMesh に「閉じたまま」焼き込まないための共通処理（2026-11-15 夜の作業）。
///
/// ■ 何が起きていたか
/// 層の NavMesh は扉が閉まっている時に 1 回だけ焼く。扉の絵（メッシュ）も焼き対象に入るので、
/// 扉の所で NavMesh が切れたまま残り、扉を開けた後も敵や相棒が扉を越えて追って来られなかった
/// （11-15 実測: 最初の部屋のレバーの門 GateDoor の手前と奥で PathPartial）。
///
/// ■ 直し方
/// 扉の絵は焼き対象から外し（ignoreFromBuild）、閉まっている間だけ NavMeshObstacle の穴あけで塞ぐ。
/// 開いたら穴あけを切るので、その瞬間から扉を越えて歩ける。
/// 戻す: <see cref="Enabled"/> = false（次に作る扉から前の動き）。
/// </summary>
public static class DoorNavCarve
{
    public static bool Enabled = true;

    /// <summary>
    /// host 以下を焼き対象から外し、col の形で穴をあける障害物を作って返す（閉じた状態で有効）。
    /// col が無い時は何もしない（null）。
    /// </summary>
    public static NavMeshObstacle Attach(GameObject host, Collider col)
    {
        if (!Enabled || host == null || col == null)
            return null;

        var mod = host.GetComponent<NavMeshModifier>();
        if (mod == null)
            mod = host.AddComponent<NavMeshModifier>();
        mod.ignoreFromBuild = true;
        mod.applyToChildren = true;

        var go = new GameObject("NavCarve");
        NavMeshObstacle ob;
        if (col is BoxCollider box)
        {
            go.transform.SetParent(box.transform, false);
            ob = go.AddComponent<NavMeshObstacle>();
            ob.shape = NavMeshObstacleShape.Box;
            ob.center = box.center;
            ob.size = box.size + new Vector3(0.1f, 0f, 0.2f);
        }
        else
        {
            Bounds b = col.bounds;
            go.transform.SetParent(host.transform, true);
            go.transform.SetPositionAndRotation(b.center, Quaternion.identity);
            ob = go.AddComponent<NavMeshObstacle>();
            ob.shape = NavMeshObstacleShape.Box;
            ob.center = Vector3.zero;
            Vector3 ls = go.transform.lossyScale;
            ob.size = new Vector3(b.size.x / Mathf.Max(0.001f, ls.x), b.size.y / Mathf.Max(0.001f, ls.y), b.size.z / Mathf.Max(0.001f, ls.z));
        }
        ob.carving = true;
        ob.carveOnlyStationary = false;
        return ob;
    }

    /// <summary>扉が開いた・閉じた時に呼ぶ。</summary>
    public static void SetClosed(NavMeshObstacle ob, bool closed)
    {
        if (ob == null) return;
        ob.carving = closed;
        ob.enabled = closed;
    }

    /// <summary>BoxCollider の寸法が後から変わった時に合わせ直す。</summary>
    public static void Refit(NavMeshObstacle ob, BoxCollider box)
    {
        if (ob == null || box == null) return;
        ob.center = box.center;
        ob.size = box.size + new Vector3(0.1f, 0f, 0.2f);
    }
}
