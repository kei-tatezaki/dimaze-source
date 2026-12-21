using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// スペルイーターの枝の大輪（2026-11-13 夜・本人 20:41「2 はよくわからんからとりあえず実装してくれ」）。
/// 設計: design/スペルイーターの枝_中身を増やす_設計_1113.md §1。数字は仮。
///
/// <list type="bullet">
/// <item><b>鞭噛み</b>（長さ）: ボタンを <see cref="WhipHoldSeconds"/> 以上押してから離すと、首がしなって届く距離が 2 倍。外すと待ちも 2 倍</item>
/// <item><b>渦</b>（吸い込み）: 口が開いている間、吸い込みの範囲に入った敵の弾も口へ引き寄せる（届けば今まで通り魔力になる）</item>
/// <item><b>噛み直し</b>（生え直し）: 外した直後 <see cref="RebiteWindowSeconds"/> 秒だけ、もう一度噛める（1 回だけ）。噛み直しも外したら普通の待ち</item>
/// </list>
/// 二輪咲き（つぼみ）は撃つ側（PlayerSwordQiSkill の FirePendingShot）にある。
/// </summary>
public sealed partial class PlayerDrainHoleSkill
{
    public static float WhipHoldSeconds = 0.35f;
    public static float WhipReachMul = 2f;
    public static float RebiteWindowSeconds = 0.7f;

    bool _whipThisCast, _whipDecided;
    bool _rebiteArmed, _rebiteThisCast;
    float _rebiteUntil, _rebitePendingSeconds;
    static readonly List<EnemyRangedProjectile> s_vortexBuf = new List<EnemyRangedProjectile>(32);

    bool CapstonesActive => SpellEaterMode && SpellEaterMinimalRules.Enabled;
    bool WhipAvailable => CapstonesActive && SpellEaterTree.CapstoneOn(SpellEaterTree.Branch.Reach);
    bool VortexAvailable => CapstonesActive && SpellEaterTree.CapstoneOn(SpellEaterTree.Branch.Suction);
    bool RebiteAvailable => CapstonesActive && SpellEaterTree.CapstoneOn(SpellEaterTree.Branch.Mouth);

    /// <summary>この技は鞭噛み（届く距離 2 倍）。</summary>
    public bool WhipThisCast => _whipThisCast;
    /// <summary>噛み直しを待っている（外した直後の短い時間）。HUD 用。</summary>
    public bool RebiteArmed => _rebiteArmed;
    float WhipReachFactor => _whipThisCast ? WhipReachMul : 1f;

    /// <summary>
    /// 口が増えた分（つぼみ 2〜4）、食べる箱を横に広げる。口の扇（<see cref="SpellEaterTree.MouthAngles"/>）が届く幅。
    /// 1 つ 1 つの口は少し小さくなる（<see cref="SpellEaterTree.MouthScale"/>）。
    /// </summary>
    Vector3 WidenForMouths(Vector3 size, float reach)
    {
        if (!CapstonesActive) return size;
        int n = SpellEaterTree.MouthCount;
        if (n <= 1) return size;
        size *= SpellEaterTree.MouthScale(n);
        float half = SpellEaterTree.MouthFanHalfAngle(n);
        float dist = Mathf.Max(0.3f, reach + size.z * 0.5f);
        size.x += 2f * dist * Mathf.Tan(half * Mathf.Deg2Rad);
        return size;
    }

    /// <summary>溜めの始め（TryBeginCharge）から。</summary>
    void OnChargeBeganForCapstones()
    {
        OnCastBeganForStomach();
        _whipThisCast = false;
        _whipDecided = !WhipAvailable;
        if (_rebiteArmed)
        {
            _rebiteArmed = false;
            _rebiteThisCast = true;
            Log("噛み直し！");
        }
        else _rebiteThisCast = false;
    }

    /// <summary>溜めの途中（TickCharge）。true の間は溜めを続ける（鞭噛みのための長押しを待つ）。</summary>
    bool HoldChargeForWhip()
    {
        if (_whipDecided) return false;
        float held = Time.unscaledTime - chargeStartedUnscaled;
        if (IsCastHeld() && held < WhipHoldSeconds) return true;
        _whipDecided = true;
        _whipThisCast = held >= WhipHoldSeconds;
        if (_whipThisCast) { Log($"鞭噛み: 届く距離 ×{WhipReachMul:0.#}"); PlayWhipChargedFx(); }
        return false;
    }

    /// <summary>
    /// BeginCooldown から。外した時の待ちを噛み直し・鞭噛みで変える。
    /// true を返したら、待ちはここで決めた（呼び出し側は外しの知らせを出さない）。
    /// </summary>
    bool AdjustCooldownForCapstones(ref float seconds, bool ate, bool torn)
    {
        NoteCastEndForStomach(ate);   // 連続咀嚼（2026-11-14）
        if (!SpellEaterMinimalRules.HitMissCooldown || ate) { _rebiteThisCast = false; return false; }
        if (GiantSkipsCooldown) { seconds = 0f; _rebiteThisCast = false; Log("止まらない口: 巨大化中は待ち 0"); return false; }
        if (_whipThisCast) seconds *= 2f;
        if (!torn && !_rebiteThisCast && RebiteAvailable)
        {
            _rebiteArmed = true;
            _rebiteUntil = Time.time + RebiteWindowSeconds;
            _rebitePendingSeconds = seconds;
            _lastCooldownSeconds = RebiteWindowSeconds;
            cooldownUntilScaled = Time.time + 0.05f;
            Log($"外した → 噛み直し（{RebiteWindowSeconds:0.0} 秒の間にもう一度噛める）");
            return true;
        }
        _rebiteThisCast = false;
        return false;
    }

    /// <summary>毎フレーム（Update の頭）。</summary>
    void TickCapstones()
    {
        TickStomach();   // 胃袋・巨大化・共鳴・満開（2026-11-14）
        // 噛み直しの時間切れ → 本当の外しの待ち
        if (_rebiteArmed && !charging && !castActive && Time.time >= _rebiteUntil)
        {
            _rebiteArmed = false;
            _lastCooldownSeconds = _rebitePendingSeconds;
            cooldownUntilScaled = Time.time + _rebitePendingSeconds;
            Log($"噛み直さなかった → クールタイム {_rebitePendingSeconds:F1}s");
            RaiseMissedOrTorn();
        }

        // 渦: 口が開いている間、範囲の中の敵の弾を口へ
        if (castActive && VortexAvailable)
        {
            float radius = SpellEaterTree.SuctionRadius;
            float speed = SpellEaterTree.SuctionSpeed * 2.2f;
            EnemyRangedProjectile.CopyActiveThreats(s_vortexBuf);
            bool any = false;
            for (int i = 0; i < s_vortexBuf.Count; i++)
            {
                var p = s_vortexBuf[i];
                if (p == null) continue;
                if (p.DealerRoot != null && p.DealerRoot.root == transform.root) continue;   // 自分の弾は引かない
                float d = Vector3.Distance(p.transform.position, currentBoxCenter);
                if (d > radius) continue;
                p.PullToward(currentBoxCenter, speed);
                any = true;
            }
            s_vortexBuf.Clear();
            if (any) NotifySuctionPulling();
        }
    }
}
