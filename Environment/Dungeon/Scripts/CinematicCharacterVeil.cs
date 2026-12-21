using System.Collections.Generic;
using DungeonGen;
using UnityEngine;

/// <summary>
/// 演出のあいだ主人公の見た目を伏せる幕。ワールド UI（スタミナバー等）は巻き込まない。
///
/// <para>
/// もとは <see cref="DungeonPortalArrivalSequence"/> の内部クラス。
/// 1層のゲート到着（<see cref="DungeonWakeUpSequence"/>）でも同じ伏せ方が要るので、ここへそのまま移した。
/// </para>
///
/// <para>
/// 倒すのは <c>Renderer.enabled</c> ではなく <c>forceRenderingOff</c>。
/// enabled は装備の同期やアウトラインが自分の都合で触る値なので、幕に使うと
/// 「元に戻す」で本来消えているはずのものまで点いてしまう。
/// forceRenderingOff は影も一緒に消えるので、姿より先に影だけ床に落ちる事故も起きない。
/// </para>
///
/// <para>
/// <see cref="Tick"/> を毎フレーム呼ぶこと。装備の同期は場面の切り替わりから
/// 1〜2 フレーム遅れて武器を生成し直すため、生えたてのその一本が
/// 幕をすり抜けて先に見えてしまう。
/// </para>
/// </summary>
public sealed class CinematicCharacterVeil
{
    readonly Transform _root;
    readonly List<Renderer> _veiled = new List<Renderer>(32);
    readonly List<Renderer> _scratch = new List<Renderer>(32);

    bool _active;
    System.Predicate<Renderer> _exclude;

    public CinematicCharacterVeil(Transform root) => _root = root;

    /// <summary>
    /// 条件に合う Renderer を幕の対象から外し、既に伏せていたものは戻す。
    /// 別の方法で隠す（<see cref="GateRevealMask"/> のシェーダのクリップ等）Renderer を渡す。
    /// </summary>
    public void Exclude(System.Predicate<Renderer> exclude)
    {
        _exclude = exclude;
        if (_exclude == null)
            return;

        for (int i = _veiled.Count - 1; i >= 0; i--)
        {
            Renderer r = _veiled[i];
            if (r != null && !_exclude(r))
                continue;

            if (r != null)
                r.forceRenderingOff = false;
            _veiled.RemoveAt(i);
        }
    }

    /// <summary>幕が張られている間 true。</summary>
    public bool IsActive => _active;

    public void Hide()
    {
        _active = true;
        Sweep();
    }

    public void Tick()
    {
        if (_active)
            Sweep();
    }

    /// <summary>幕を畳む。二度呼んでも害は無い。</summary>
    public void Reveal()
    {
        _active = false;

        for (int i = 0; i < _veiled.Count; i++)
        {
            if (_veiled[i] != null)
                _veiled[i].forceRenderingOff = false;
        }

        _veiled.Clear();
    }

    void Sweep()
    {
        if (_root == null)
            return;

        _root.GetComponentsInChildren<Renderer>(true, _scratch);

        for (int i = 0; i < _scratch.Count; i++)
        {
            Renderer r = _scratch[i];
            if (r == null || r.forceRenderingOff)
                continue;

            // Canvas 配下は UI。伏せるとスタミナバーなどが道連れになる。
            if (r.GetComponentInParent<Canvas>() != null)
                continue;

            if (_exclude != null && _exclude(r))
                continue;

            r.forceRenderingOff = true;
            _veiled.Add(r);
        }
    }
}

/// <summary>演出で使うゲート（<c>FloorAscendGate</c>）の共有処理。</summary>
public static class CinematicGateUtility
{
    /// <summary>
    /// 生成した門から「ゲートとしての機能」を全部落とす。ここでは見た目だけが要る。
    /// インタラクト・当たり判定・自前の出現演出が残っていると、
    /// 演出中に E が出たり、主人公が門に押し返されたりする。
    /// </summary>
    public static void NeutralizePortalInstance(GameObject portal)
    {
        if (portal == null)
            return;

        var grow = portal.GetComponentInChildren<AscendGateAppearGrow>(true);
        if (grow != null)
            Object.Destroy(grow);

        var interactables = portal.GetComponentsInChildren<FloorAscendGateInteractable>(true);
        for (int i = 0; i < interactables.Length; i++)
            Object.Destroy(interactables[i]);

        var passages = portal.GetComponentsInChildren<GatePassageDemo>(true);
        for (int i = 0; i < passages.Length; i++)
            Object.Destroy(passages[i]);

        var colliders = portal.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
            colliders[i].enabled = false;
    }

    const string PortalPrefabResourcePath = "Dungeon/FloorAscendGate";

    /// <summary>
    /// ゲート Prefab を探す。Inspector 指定 → <see cref="DungeonBossRoomDirector"/> の上りゲート →
    /// Resources/Dungeon/FloorAscendGate の順。
    /// </summary>
    public static GameObject ResolveGatePrefab(GameObject overridePrefab)
    {
        if (overridePrefab != null)
            return overridePrefab;

        // ボス部屋が使う上りゲートと同じ見た目にする。設定を二重に持たなくて済む。
        DungeonBossRoomDirector boss = Object.FindFirstObjectByType<DungeonBossRoomDirector>(FindObjectsInactive.Include);
        if (boss != null && boss.AscendGatePrefab != null)
            return boss.AscendGatePrefab;

        return Resources.Load<GameObject>(PortalPrefabResourcePath);
    }
}
