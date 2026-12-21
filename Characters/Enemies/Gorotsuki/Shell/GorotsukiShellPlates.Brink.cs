using System.Collections;
using UnityEngine;

/// <summary>
/// 割れる寸前の殻と、殻が割れた瞬間の手応え（2026-11-14 本人「最初の戦闘を気持ちよくしたいからやっぱ殻が割れるのを追加して、
/// 突進一回で壊れる様にしよう。最初のごろつきだけ、割れる寸前の殻にするとかね」「最初のごろつきの殻が割れた瞬間ヒットストップを出すとかね」）。
///
/// <list type="bullet">
/// <item><b>割れる寸前の殻</b>（<see cref="MakeBrink"/>）: 最初の檻の間のゴロツキだけ。初めからひびだらけで、起きている間は時々ミシッと鳴る。
/// 突進 1 回で割れる（11-14 06:18 本人「突進だけ」。<see cref="BrinkRushOnly"/>）。割れると欠片が倍、ダウンが <see cref="BrinkExtraDownSeconds"/> 秒長い</item>
/// <item><b>割れた瞬間</b>（全部の殻）: ヒットストップ・画面の揺れ・光。割れる寸前の殻は強め（止めてからゆっくり戻す・殴られた向きへ画面を突く・低い割れ音を重ねる）</item>
/// </list>
/// 数字は仮。
/// </summary>
public sealed partial class GorotsukiShellPlates
{
    public static float BrinkCrack = 0.78f;
    /// <summary>割れる寸前の殻は突進でだけ割れる（本人 11-14 06:18「突進だけ」）。false でどの技でも。</summary>
    public static bool BrinkRushOnly = true;
    public static float BrinkExtraDownSeconds = 2f;
    public static bool BreakImpactEnabled = true;

    bool _brink;
    Coroutine _brinkCreak;

    /// <summary>割れる寸前の殻（どの技でも 1 回で割れる）。</summary>
    public bool IsBrink => _brink && !_peeled;

    /// <summary>殻を割れる寸前にする（ひびだらけ）。最初の檻の間（FirstRoomLockdown）から。</summary>
    public void MakeBrink()
    {
        if (_t == null || _peeled || _brink) return;
        _brink = true;
        _crackDirty = true;
        if (_brinkCreak == null) _brinkCreak = StartCoroutine(BrinkCreakLoop());
        if (logPlates) Debug.Log($"[ShellPlates] {name}: 割れる寸前の殻にした", this);
    }

    /// <summary>板ごとに少しずつ違う濃さのひび（全部同じだと模様に見える）。</summary>
    float BrinkCrackOf(int i) => _brink ? BrinkCrack * (0.82f + 0.18f * Mathf.Abs(Mathf.Sin(i * 1.7f + 0.4f))) : 0f;

    /// <summary>起きている間、時々ミシッと鳴る（今にも割れそう）。</summary>
    IEnumerator BrinkCreakLoop()
    {
        var ai = GetComponent<GorotsukiCombatAI>();
        while (!_peeled && this != null)
        {
            yield return new WaitForSeconds(Random.Range(2.6f, 4.2f));
            if (_peeled) break;
            if (_health != null && _health.IsDead) break;
            if (ai != null && ai.IsSleeping) continue;
            Play(crackClip, crackVolume * 0.45f, Center(), Random.Range(1.15f, 1.3f));
        }
        _brinkCreak = null;
    }

    /// <summary>PeelAll から。割れた瞬間の手応え。</summary>
    void OnPeeledForImpact(Vector3 at)
    {
        if (!BreakImpactEnabled) return;
        if (_health != null && _health.IsDead) return;   // とどめで剥がれた時は倒した時の止めに任せる
        var player = GameObject.FindWithTag("Player");
        // 眠ったまま割られた → その場で起こす（ダウンの間も Z が出続けていた）
        var sleeper = GetComponent<GorotsukiCombatAI>();
        if (sleeper != null && sleeper.IsSleeping) sleeper.WakeUp(player != null ? player.transform : null);
        if (player != null && (player.transform.position - at).sqrMagnitude > 30f * 30f) return;   // 遠くで割れた（巻き添え）

        bool strong = _brink;
        if (!CombatHitStop.IsActive)
        {
            if (strong) CombatHitStop.RequestFreezeThenSlow(0.14f, 0.02f, 0.3f, 0.3f, 0.25f);
            else CombatHitStop.Request(0.07f, 0.04f, 0.1f);
        }
        GameplayCameraShake.Impulse(strong ? 0.42f : 0.2f, strong ? 0.45f : 0.28f, 22f, strong ? 1.2f : 0.6f);
        if (strong && player != null)
        {
            Vector3 dir = at - player.transform.position;
            dir.y = 0f;
            GameplayCameraShake.Kick(dir, 0.22f, 0.32f);
            Play(breakClip, breakVolume, at, 0.62f);   // 低い割れ音を重ねる（重さ）
        }
        StartCoroutine(BreakFlash(at, strong));
    }

    IEnumerator BreakFlash(Vector3 at, bool strong)
    {
        var go = new GameObject("ShellBreakFlash");
        go.transform.position = at + Vector3.up * 0.3f;
        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1f, 0.93f, 0.78f);
        light.range = strong ? 7f : 4.5f;
        float peak = strong ? 9f : 4f;
        float dur = strong ? 0.42f : 0.25f;
        float t = 0f;
        while (t < dur && go != null)
        {
            t += Time.unscaledDeltaTime;
            float k = 1f - t / dur;
            light.intensity = peak * k * k;
            yield return null;
        }
        if (go != null) Destroy(go);
    }
}
