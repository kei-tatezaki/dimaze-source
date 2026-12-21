using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// アスレチックのコース（2026-11-10）。子の印から、杭・回復の結晶・やり直し地点を作る。
///   Stake_*   … 最初から刺さっている杭（印の前 = 壁の外向き）。1 回使うと消える。<see cref="ResetCourse"/> で刺し直す
///   Anchor_*  … 回復の結晶（何度でも使える。数秒で戻る）
///   Check_*   … やり直し地点（近くを通ると更新。印の前 = 向く方向）
/// 設計: design/アスレチック作り込み_最初の5分_設計.md
/// </summary>
public sealed class AthleticCourse : MonoBehaviour
{
    [Tooltip("回復の結晶の見た目")]
    public GameObject anchorPrefab;
    [Tooltip("回復の結晶が戻るまでの秒数")]
    public float anchorRespawnSeconds = 2.5f;
    [Tooltip("やり直し地点を更新する距離（m）")]
    public float checkpointRadius = 3f;
    [Tooltip("最後のやり直し地点よりこれだけ下へ落ちたら、そこへ戻す（m）。落ちても死なない（決まり）")]
    public float fallRespawnDepth = 4f;
    [Tooltip("始めに杭をこの本数まで持たせる（テスト用。0 で渡さない）")]
    public int giveStakesOnStart = 0;

    public static AthleticCourse Active { get; private set; }

    readonly List<MagicStake> _placed = new List<MagicStake>();
    readonly List<Transform> _checks = new List<Transform>();
    Transform _lastCheck;
    bool _built;

    public Transform LastCheckpoint => _lastCheck;

    void OnEnable() => Active = this;
    void OnDisable() { if (Active == this) Active = null; }

    void Start()
    {
        if (!_built) ResetCourse();
        if (giveStakesOnStart > 0) StartCoroutine(GiveStakesWhenReady());
    }

    System.Collections.IEnumerator GiveStakesWhenReady()
    {
        // プレイヤーと持ち物が出来るまで待つ
        for (int i = 0; i < 300 && (GameObject.FindGameObjectWithTag("Player") == null || ItemBox.ResolveInstance() == null); i++)
            yield return null;
        yield return new WaitForSeconds(0.5f);
        MagicStakeBootstrap.GrantStarterStakes(giveStakesOnStart);
    }

    /// <summary>杭と結晶を全部置き直す。</summary>
    public void ResetCourse()
    {
        _built = true;
        foreach (var s in _placed) if (s != null) Destroy(s.gameObject);
        _placed.Clear();
        _checks.Clear();
        var marks = new List<Transform>();
        foreach (var t in GetComponentsInChildren<Transform>(true)) marks.Add(t);
        foreach (var m in marks)
        {
            if (m == null || m.GetComponent<MagicStake>() != null) continue;
            if (m.name.StartsWith("Stake_"))
                _placed.Add(MagicStake.PlaceStuck(m.position + m.forward * 0.02f, m.forward, m.parent));
            else if (m.name.StartsWith("Anchor_"))
                _placed.Add(MagicStake.PlaceAnchor(m.position, m.parent, anchorPrefab, anchorRespawnSeconds));
            else if (m.name.StartsWith("Check_"))
                _checks.Add(m);
        }
        _checks.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        if (_lastCheck == null && _checks.Count > 0) _lastCheck = _checks[0];
    }

    void Update()
    {
        var p = GameObject.FindGameObjectWithTag("Player");
        if (p == null) return;
        Vector3 pos = p.transform.position;
        // テスター用（2026-11-10）: F10 でやり直し地点へ、Shift+F10 でコースの最初へ（ビルドでも使える）
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb != null && kb.f10Key.wasPressedThisFrame && PlayerInputModeState.IsGameplay)
        {
            if (kb.shiftKey.isPressed) SendToStart(p.transform); else RespawnPlayer(p.transform);
            return;
        }
        // 落ちたら最後のやり直し地点へ（コースの中にいるときだけ）
        if (_lastCheck != null && pos.y < _lastCheck.position.y - fallRespawnDepth && IsInside(pos))
        {
            var cc = p.GetComponent<CharacterController>();
            if (cc != null && cc.isGrounded && !MagicStakeGrapple.IsPulling) { RespawnPlayer(p.transform); return; }
        }
        foreach (var c in _checks)
        {
            if (c == _lastCheck) continue;
            if ((c.position - pos).sqrMagnitude < checkpointRadius * checkpointRadius && _checks.IndexOf(c) > _checks.IndexOf(_lastCheck))
                _lastCheck = c;
        }
    }

    /// <summary>やり直し地点へ戻す（杭も置き直す）。</summary>
    public void RespawnPlayer(Transform player)
    {
        if (player == null) return;
        ResetCourse();
        Transform c = _lastCheck != null ? _lastCheck : transform;
        Teleport(player, c.position + Vector3.up * 0.1f, Quaternion.LookRotation(Flat(c.forward), Vector3.up));
    }

    public void SendToStart(Transform player)
    {
        _lastCheck = _checks.Count > 0 ? _checks[0] : null;
        RespawnPlayer(player);
    }

    Bounds _bounds; bool _hasBounds;
    bool IsInside(Vector3 pos)
    {
        if (!_hasBounds)
        {
            _hasBounds = true;
            bool first = true;
            foreach (var r in GetComponentsInChildren<Renderer>()) { if (first) { _bounds = r.bounds; first = false; } else _bounds.Encapsulate(r.bounds); }
            _bounds.Expand(2f);
        }
        return _bounds.Contains(pos);
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 1e-4f ? v.normalized : Vector3.forward; }

    public static void Teleport(Transform player, Vector3 pos, Quaternion rot)
    {
        var cc = player.GetComponent<CharacterController>();
        bool was = cc != null && cc.enabled;
        if (was) cc.enabled = false;
        player.SetPositionAndRotation(pos, rot);
        if (was) cc.enabled = true;
        Physics.SyncTransforms();
        var move = player.GetComponent<SimplePlayerController>();
        if (move != null) move.StopAfterMantle();
        // カメラを背中側へ（戻った先で向きが迷わないように）
        var cam = Camera.main != null ? Camera.main.GetComponent<ThirdPersonFollowCamera>() : null;
        if (cam == null) cam = Object.FindFirstObjectByType<ThirdPersonFollowCamera>();
        if (cam != null) cam.SnapBehindTargetImmediate();
    }
}
