using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 3 層の設置罠（2026-10-18）で共通に使うもの。
///  ・<see cref="ISwitchableSigil"/>: スイッチ（スイッチの陣・糸・プレイヤーのスイッチ魔法）で起動できる陣
///  ・<see cref="SigilRegistry"/>: 場面にある起動できる陣の一覧（部屋ごとの一斉起動・狙いの検索に使う）
///  ・<see cref="MagicImpactSignal"/>: 魔法（弾・光線）がどこを通ったかの知らせ。スイッチの陣が聞いて起動する
///  ・<see cref="TrapRefs"/>: プレイヤー・HP・ドレインホールの取り出し（毎フレーム探さない）
/// 設計: design/3層_魔法仕掛けの層_罠と敵の配分.md
/// </summary>
public interface ISwitchableSigil
{
    /// <summary>陣の中心（世界座標）。</summary>
    Vector3 SigilCenter { get; }
    /// <summary>陣の面の向き（床なら上）。</summary>
    Vector3 SigilNormal { get; }
    /// <summary>陣の半径（m）。狙いの当たりの大きさにも使う。</summary>
    float SigilRadius { get; }
    /// <summary>今スイッチで起動できるか（休み中など起動できないときは false）。</summary>
    bool CanBeSwitched { get; }
    /// <summary>どの部屋の陣か（部屋の外枠）。部屋が無ければ size 0。</summary>
    Bounds RoomBounds { get; }
    /// <summary>スイッチの信号で起動する。</summary>
    void ActivateBySignal();
    Transform transform { get; }
}

public static class SigilRegistry
{
    static readonly List<ISwitchableSigil> s_all = new List<ISwitchableSigil>();

    public static IReadOnlyList<ISwitchableSigil> All => s_all;

    public static void Register(ISwitchableSigil s)
    {
        if (s != null && !s_all.Contains(s))
            s_all.Add(s);
    }

    public static void Unregister(ISwitchableSigil s) => s_all.Remove(s);

    /// <summary>同じ部屋の陣を集める。部屋が無いときは中心から <paramref name="fallbackRadius"/> m 以内。</summary>
    public static void CollectInRoom(Bounds room, Vector3 center, float fallbackRadius, ISwitchableSigil except, List<ISwitchableSigil> into)
    {
        into.Clear();
        bool hasRoom = room.size.sqrMagnitude > 0.01f;
        for (int i = s_all.Count - 1; i >= 0; i--)
        {
            ISwitchableSigil s = s_all[i];
            if (s == null || (s as UnityEngine.Object) == null)
            {
                s_all.RemoveAt(i);
                continue;
            }
            if (ReferenceEquals(s, except))
                continue;
            Vector3 p = s.SigilCenter;
            bool inside = hasRoom
                ? (p.x >= room.min.x - 0.5f && p.x <= room.max.x + 0.5f && p.z >= room.min.z - 0.5f && p.z <= room.max.z + 0.5f)
                : (p - center).sqrMagnitude <= fallbackRadius * fallbackRadius;
            if (inside)
                into.Add(s);
        }
    }

    /// <summary>
    /// 狙いの線に一番近い陣を返す。線から陣までの距離が「陣の半径＋余裕」以内のものだけ。
    /// 壁の向こうの陣は選ばない（<paramref name="blockCheck"/> が true を返したら遮られている）。
    /// </summary>
    public static ISwitchableSigil FindAlongRay(Vector3 origin, Vector3 dir, float maxDistance, float extraRadius,
        Func<Vector3, Vector3, bool> blockCheck)
    {
        dir = dir.normalized;
        ISwitchableSigil best = null;
        float bestScore = float.MaxValue;
        for (int i = s_all.Count - 1; i >= 0; i--)
        {
            ISwitchableSigil s = s_all[i];
            if (s == null || (s as UnityEngine.Object) == null)
            {
                s_all.RemoveAt(i);
                continue;
            }
            if (!s.CanBeSwitched)
                continue;
            Vector3 c = s.SigilCenter;
            Vector3 to = c - origin;
            float along = Vector3.Dot(to, dir);
            if (along < 0.5f || along > maxDistance)
                continue;
            float off = (to - dir * along).magnitude;
            float allow = s.SigilRadius + extraRadius + along * 0.03f;
            if (off > allow)
                continue;
            if (blockCheck != null && blockCheck(origin, c + s.SigilNormal * 0.15f))
                continue;
            float score = off / Mathf.Max(0.01f, allow) + along * 0.01f;
            if (score < bestScore)
            {
                bestScore = score;
                best = s;
            }
        }
        return best;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => s_all.Clear();
}

/// <summary>魔法（弾・光線）が通った所の知らせ。</summary>
public static class MagicImpactSignal
{
    /// <summary>a から b へ半径 radius の魔法が通った（光線・弾の 1 フレームの移動）。</summary>
    public static event Action<Vector3, Vector3, float, Transform> Segment;

    public static void ReportSegment(Vector3 a, Vector3 b, float radius, Transform source)
    {
        Segment?.Invoke(a, b, Mathf.Max(0.05f, radius), source);
    }

    public static void ReportPoint(Vector3 p, float radius, Transform source)
    {
        Segment?.Invoke(p, p, Mathf.Max(0.05f, radius), source);
    }

    public static float DistancePointSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float len2 = ab.sqrMagnitude;
        if (len2 < 1e-6f)
            return (p - a).magnitude;
        float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / len2);
        return (p - (a + ab * t)).magnitude;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => Segment = null;
}

/// <summary>罠が使うプレイヤー側の参照。</summary>
public static class TrapRefs
{
    static Transform s_player;
    static Health s_playerHealth;
    static float s_nextPlayerLookup;
    static PlayerDrainHoleSkill s_hole;
    static float s_nextHoleLookup;

    public static bool TryPlayer(out Transform player, out Health health)
    {
        if (s_player == null || s_playerHealth == null)
        {
            if (Time.unscaledTime >= s_nextPlayerLookup)
            {
                s_nextPlayerLookup = Time.unscaledTime + 0.5f;
                GameObject p = GameObject.FindGameObjectWithTag("Player");
                if (p != null)
                {
                    s_player = p.transform;
                    s_playerHealth = p.GetComponentOrNull<Health>() ?? p.GetComponentInChildren<Health>();
                }
            }
        }
        player = s_player;
        health = s_playerHealth;
        return s_player != null && s_playerHealth != null;
    }

    public static PlayerDrainHoleSkill DrainHole
    {
        get
        {
            if (s_hole != null && s_hole.isActiveAndEnabled)
                return s_hole;
            if (Time.unscaledTime < s_nextHoleLookup)
                return null;
            s_nextHoleLookup = Time.unscaledTime + 1f;
            s_hole = UnityEngine.Object.FindFirstObjectByType<PlayerDrainHoleSkill>();
            return s_hole;
        }
    }

    /// <summary>ドレインホールの吸う箱が、<paramref name="center"/> の半径 r の球に重なっているか。</summary>
    public static bool DrainHoleOverlaps(Vector3 center, float r)
    {
        PlayerDrainHoleSkill hole = DrainHole;
        if (hole == null || !hole.IsNetActive)
            return false;
        Vector3 local = Quaternion.Inverse(hole.CastRotation) * (center - hole.CurrentBoxCenter);
        Vector3 half = hole.CurrentBoxSize * 0.5f;
        return Mathf.Abs(local.x) <= half.x + r && Mathf.Abs(local.y) <= half.y + r && Mathf.Abs(local.z) <= half.z + r;
    }

    /// <summary>罠の陣を吸った手応え（吸う窓を開けて成功を知らせる）。技を覚えるかは呼び出し側。</summary>
    public static void OpenAbsorbWindowForHole()
    {
        PlayerDrainHoleSkill hole = DrainHole;
        if (hole == null)
            return;
        if (!PlayerAbsorbState.IsAbsorbWindowActive())
        {
            PlayerAbsorbState.OpenAbsorbWindowWithMovingBox(
                AbsorbCastSource.DrainHole, hole.CurrentBoxCenter, hole.CastRotation, hole.CurrentBoxSize);
        }
    }

    /// <summary>敵の Health か（プレイヤー・置物は除く）。</summary>
    public static bool IsEnemy(Health h)
    {
        if (h == null || h.CompareTag("Player"))
            return false;
        return h.GetComponent<EnemyCombatVitality>() != null || h.GetComponentInParent<EnemyCombatVitality>() != null;
    }

    /// <summary>死亡画面の死因に出す名前。</summary>
    public static void SetDisplayName(GameObject go, string key) => MagicSigilTrap.SetDisplayName(go, key);

    /// <summary>加算の粒子マテリアル（光の線・刻み用）。</summary>
    public static Material MakeAdditiveMaterial(Color color)
    {
        Shader s = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (s == null) s = Shader.Find("Sprites/Default");
        var m = new Material(s);
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 2f); // Additive
        m.SetOverrideTag("RenderType", "Transparent");
        m.renderQueue = 3100;
        m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
        m.SetInt("_ZWrite", 0);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.EnableKeyword("_BLENDMODE_ADD");
        m.SetColor("_BaseColor", color);
        if (m.HasProperty("_Color")) m.SetColor("_Color", color);
        return m;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_player = null;
        s_playerHealth = null;
        s_hole = null;
    }
}
