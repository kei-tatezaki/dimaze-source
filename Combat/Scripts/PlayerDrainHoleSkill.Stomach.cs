using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// スペルイーターの枝の「胃袋」・共鳴・頂上「満開」（2026-11-14）。
/// 本人 11-13 21:36「魔法を吸うと持続時間が伸びる」「一回の発動で 5 個魔法を吸うとクソデカくなる」。
/// 設計: design/スペルイーターの枝_全体図_チート級まで_1113.md。数字は全部仮（<see cref="SpellEaterTree"/> にある）。
///
/// <list type="bullet">
/// <item><b>胃袋 段 1</b>: 弾の魔力 ×1.25（PlayerSkillAbsorbSteal）</item>
/// <item><b>胃袋 段 2</b>: 弾・妖精を食べても口が閉じない。食べるたびに口が開いている時間 +0.3 秒（最大 +3 秒）。魔法陣を食べたら今まで通り閉じる</item>
/// <item><b>胃袋 段 3</b>: 食べるたびに魔力が少し戻る</item>
/// <item><b>大輪「暴食」</b>: 1 回の噛みで 5 個（弾 1・魔法陣 2）食べると巨大化（口 ×3・届く距離 ×1.5・8 秒）。巨大化中に食べると 1 秒延びる</item>
/// <item><b>共鳴</b>: 捕食の網（鞭噛みの首の道の弾を吸う）・満腹（吸った弾を次の魔法で撃ち返す）・連続咀嚼（食べるたび遠く大きく）・止まらない口（巨大化中は待ち 0）</item>
/// <item><b>満開</b>: 噛むと近くの魔法陣へ口が向かう・暴食が 3 個で起きる・巨大化中は近くの弾を全部吸う</item>
/// </list>
/// </summary>
public sealed partial class PlayerDrainHoleSkill
{
    float _stomachExtra;          // この噛みで延びた口の時間
    int _gluttonyCount;           // この噛みで食べた数（弾 1・魔法陣 2）
    float _giantUntil = -1f;
    float _giantVisual = 1f;
    int _chewStack;
    static readonly List<EnemyRangedProjectile> s_stomachBuf = new List<EnemyRangedProjectile>(32);

    /// <summary>満腹: 次に撃つ魔法と一緒に出る弾の数（吸った弾 1 つで 1・最大 3）。</summary>
    public static int SatiatedShots { get; private set; }
    public const int SatiatedShotsMax = 3;
    /// <summary>撃つ側（PlayerSwordQiSkill）が受け取って 0 に戻す。</summary>
    public static int TakeSatiatedShots() { int n = SatiatedShots; SatiatedShots = 0; return n; }

    /// <summary>巨大化している（暴食）。</summary>
    public bool GiantActive => CapstonesActive && Time.time < _giantUntil;
    public float GiantSecondsLeft => GiantActive ? _giantUntil - Time.time : 0f;
    /// <summary>見た目の口の大きさの倍率（巨大化でなめらかに大きくなる）。SpellEaterVisual が読む。</summary>
    public static float GiantVisualScale { get; private set; } = 1f;
    /// <summary>どこかで巨大化している（カメラ用）。</summary>
    public static bool AnyGiant { get; private set; }
    /// <summary>この噛みで食べた数（暴食の数え方）。</summary>
    public int GluttonyCountThisCast => _gluttonyCount;
    public int ChewStack => _chewStack;

    int StomachLv => CapstonesActive ? SpellEaterTree.StomachLevel : 0;
    bool GluttonyAvailable => CapstonesActive && SpellEaterTree.CapstoneOn(SpellEaterTree.Branch.Stomach);
    float GiantSizeFactor => GiantActive ? SpellEaterTree.GiantSizeMul : 1f;
    float GiantReachFactor => GiantActive ? SpellEaterTree.GiantReachMul : 1f;
    bool ChewOn => CapstonesActive && SpellEaterTree.ResonanceOn(SpellEaterTree.Resonance.BudsRegrow);
    float ChewReachFactor => ChewOn ? 1f + 0.08f * _chewStack : 1f;
    float ChewSizeFactor => ChewOn ? 1f + 0.05f * _chewStack : 1f;
    /// <summary>口が開いている時間に足す秒（胃袋 段 2）。</summary>
    float StomachExtraOpenSeconds => _stomachExtra;
    /// <summary>食べても口を閉じない（胃袋 段 2・巨大化中）。魔法陣・敵の体を食べた時は閉じる。</summary>
    bool StomachKeepsOpen(AbsorbKind kind) => (StomachLv >= 2 || GiantActive) && kind != AbsorbKind.Circle && kind != AbsorbKind.Body;
    /// <summary>開いている間、閉じた判定を開き直す（胃袋 段 2・巨大化中）。</summary>
    bool StomachHoldsWindow => castActive && collapseStartedUnscaled <= 0f && (StomachLv >= 2 || GiantActive);

    /// <summary>溜めの始め（OnChargeBeganForCapstones から）。</summary>
    void OnCastBeganForStomach()
    {
        _stomachExtra = 0f;
        _gluttonyCount = 0;
    }

    /// <summary>口が何かを食べた（HandleAbsorbSuccess・口が開いている時だけ）。</summary>
    void OnAbsorbedForStomach(AbsorbKind kind)
    {
        if (!CapstonesActive) return;
        bool circle = kind == AbsorbKind.Circle || kind == AbsorbKind.Body;
        if (StomachLv >= 2)
            _stomachExtra = Mathf.Min(SpellEaterTree.StomachExtendMax, _stomachExtra + SpellEaterTree.StomachExtendPerAbsorb);
        if (StomachLv >= 3)
            PlayerMana.Add(PlayerMana.Cap * SpellEaterTree.StomachManaOnEatRatio, PlayerMana.Reason.Absorb, currentBoxCenter);
        if (!circle && SpellEaterTree.ResonanceOn(SpellEaterTree.Resonance.SuctionBuds) && SatiatedShots < SatiatedShotsMax)
        {
            SatiatedShots++;
            Log($"満腹: 撃ち返す弾 {SatiatedShots}");
        }
        if (GiantActive)
        {
            _giantUntil = Mathf.Min(Time.time + SpellEaterTree.GiantMaxSeconds, _giantUntil + SpellEaterTree.GiantExtendPerEat);
            return;
        }
        if (!GluttonyAvailable) return;
        _gluttonyCount += circle ? 2 : 1;
        if (_gluttonyCount >= SpellEaterTree.GluttonyNeedNow) BeginGiant();
    }

    /// <summary>暴食: 巨大化する。</summary>
    public void BeginGiant()
    {
        _giantUntil = Time.time + SpellEaterTree.GiantSeconds;
        _gluttonyCount = 0;
        Log($"暴食！ 巨大化（口 ×{SpellEaterTree.GiantSizeMul:0.#}・届く距離 ×{SpellEaterTree.GiantReachMul:0.#}・{SpellEaterTree.GiantSeconds:0} 秒）");
        GameplayCameraShake.Impulse(0.3f, 0.5f, 16f, 1f);
        SpellEaterLevelUpFx.PlayLevelUp();
        GiantBegan?.Invoke();
    }

    public static event System.Action GiantBegan;

    /// <summary>技が終わった（BeginCooldown → AdjustCooldownForCapstones の頭）。連続咀嚼を数える。</summary>
    void NoteCastEndForStomach(bool ate)
    {
        if (!ChewOn) { _chewStack = 0; return; }
        if (ate) _chewStack = Mathf.Min(5, _chewStack + 1);
        else _chewStack = 0;
    }

    /// <summary>止まらない口: 巨大化している間は外しても待たない。</summary>
    bool GiantSkipsCooldown => GiantActive && SpellEaterTree.ResonanceOn(SpellEaterTree.Resonance.RegrowStomach);

    /// <summary>満開「千の口」: 噛む向きを近くの魔法陣へ向ける（FireFromCharge から）。</summary>
    Quaternion AimForSummit(Quaternion aim, Vector3 hand)
    {
        if (!CapstonesActive || !SpellEaterTree.SummitOn) return aim;
        float range = Mathf.Max(4f, EffectiveTravelDistance + SpellEaterTree.SuctionRadius);
        Vector3 fwd = aim * Vector3.forward;
        MagicCircleController best = null;
        float bestScore = float.MaxValue;
        foreach (var c in FindObjectsByType<MagicCircleController>(FindObjectsSortMode.None))
        {
            if (c == null || !c.IsVisible || c.IsCarried) continue;
            Vector3 d = c.CenterWorld - hand;
            float dist = d.magnitude;
            if (dist > range || dist < 0.2f) continue;
            float ang = Vector3.Angle(fwd, d);
            if (ang > 75f) continue;
            float score = dist * (1f + ang / 45f);
            if (score < bestScore) { bestScore = score; best = c; }
        }
        if (best == null) return aim;
        Log($"満開「千の口」: {best.name} へ向かう");
        return Quaternion.LookRotation((best.CenterWorld - hand).normalized, Vector3.up);
    }

    // ── 見た目（2026-11-14）──
    Light _giantLight;

    /// <summary>鞭噛みが溜まった瞬間: 手が橙に光って、画面が前へ少し突く。</summary>
    void PlayWhipChargedFx()
    {
        StartCoroutine(FlashAt(ResolveHandWorldPosition(), new Color(1f, 0.6f, 0.25f), 3.5f, 6f, 0.28f));
        GameplayCameraShake.Kick(chargeAimRotation * Vector3.forward, 0.12f, 0.22f);
        SpellEaterLevelUpFx.PlayRaise(SpellEaterTree.Branch.Reach);
    }

    System.Collections.IEnumerator FlashAt(Vector3 pos, Color c, float range, float peak, float dur)
    {
        var go = new GameObject("SpellEaterFlash");
        go.transform.position = pos;
        var l = go.AddComponent<Light>(); l.type = LightType.Point; l.color = c; l.range = range;
        float t = 0f;
        while (t < dur && go != null) { t += Time.unscaledDeltaTime; float k = 1f - t / dur; l.intensity = peak * k * k; yield return null; }
        if (go != null) Destroy(go);
    }

    /// <summary>巨大化している間、手に紫の光。残りが少ないと点滅する。</summary>
    void TickGiantLight(bool giant)
    {
        if (!giant)
        {
            if (_giantLight != null) { Destroy(_giantLight.gameObject); _giantLight = null; }
            return;
        }
        if (_giantLight == null)
        {
            var go = new GameObject("GiantAura");
            _giantLight = go.AddComponent<Light>();
            _giantLight.type = LightType.Point; _giantLight.color = new Color(0.75f, 0.35f, 1f); _giantLight.range = 5f;
        }
        _giantLight.transform.position = ResolveHandWorldPosition() + Vector3.up * 0.2f;
        float left = GiantSecondsLeft;
        float pulse = 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 6f);
        bool blinkOff = left < 2f && Mathf.FloorToInt(Time.unscaledTime * 8f) % 2 == 0;
        _giantLight.intensity = blinkOff ? 0.6f : 4f * pulse;
    }

    /// <summary>毎フレーム（TickCapstones から）。</summary>
    void TickStomach()
    {
        bool giant = GiantActive;
        TickGiantLight(giant);
        if (giant) GiantCameraPull.Tick();   // 大きな口が画面に収まるよう、カメラを少し引く
        if (!giant && _giantUntil > 0f && Time.time >= _giantUntil)
        {
            _giantUntil = -1f;
            Log("巨大化が終わった");
        }
        _giantVisual = Mathf.MoveTowards(_giantVisual, giant ? 2.8f : 1f, Time.unscaledDeltaTime * 3f);
        GiantVisualScale = _giantVisual;
        AnyGiant = giant;

        // 捕食の網: 鞭噛みの首が通った道（手 → 口）の弾を口へ
        if (castActive && _whipThisCast && SpellEaterTree.ResonanceOn(SpellEaterTree.Resonance.ReachSuction))
        {
            EnemyRangedProjectile.CopyActiveThreats(s_stomachBuf);
            for (int i = 0; i < s_stomachBuf.Count; i++)
            {
                var p = s_stomachBuf[i];
                if (p == null || (p.DealerRoot != null && p.DealerRoot.root == transform.root)) continue;
                if (DistanceToSegment(p.transform.position, castOriginWorld, currentBoxCenter) > 1.3f) continue;
                p.PullToward(currentBoxCenter, 30f);
            }
            s_stomachBuf.Clear();
        }

        // 満開: 巨大化している間は、体の近くまで来た弾を全部吸う（当たらない）
        if (giant && SpellEaterTree.SummitOn)
        {
            Vector3 body = transform.position + Vector3.up * 1f;
            EnemyRangedProjectile.CopyActiveThreats(s_stomachBuf);
            for (int i = 0; i < s_stomachBuf.Count; i++)
            {
                var p = s_stomachBuf[i];
                if (p == null || (p.DealerRoot != null && p.DealerRoot.root == transform.root)) continue;
                if ((p.transform.position - body).sqrMagnitude > 2.4f * 2.4f) continue;
                PlayerMana.Add(3f, PlayerMana.Reason.Absorb, p.transform.position);
                p.DespawnForAbsorb();
                _giantUntil = Mathf.Min(Time.time + SpellEaterTree.GiantMaxSeconds, _giantUntil + SpellEaterTree.GiantExtendPerEat * 0.5f);
            }
            s_stomachBuf.Clear();
        }
    }

    public static float GiantMaxBoxWidth = 12f;   // 11-14 06:18「もっと壊れてもいい」で 8 → 12
    /// <summary>巨大化で口 4 つの扇を広げると幅が 12m を超えた → 8m まで。</summary>
    Vector3 CapGiantBox(Vector3 size) { if (GiantActive) size.x = Mathf.Min(size.x, GiantMaxBoxWidth); return size; }

    static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
        return Vector3.Distance(p, a + ab * t);
    }

    /// <summary>OnDisable から（巨大化の見た目を戻す）。</summary>
    void ResetGiantStatics()
    {
        AnyGiant = false;
        GiantVisualScale = 1f;
    }

    // ── 通しチェック・写真用 ──
    public void DebugBeginGiant() => BeginGiant();
    public void DebugEndGiant() { _giantUntil = -1f; }
    public static void DebugSetSatiated(int n) => SatiatedShots = Mathf.Clamp(n, 0, SatiatedShotsMax);
}
