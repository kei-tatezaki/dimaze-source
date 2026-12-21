using System;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// マジャークの音を焼き直すレシピ。<see cref="MajarkAudioForge"/> が道具で、こっちが献立。
///
/// <para>
/// <b>直した問題。</b>
/// 前の音は <c>Audio/Majark/_scripts/boss.py</c> が全部合成していた。
/// 地響きも着地音も「落ちるサイン＋引き伸ばした声＋生成ノイズ」で作られ、
/// 着地音の尻尾には地響きそのものが混ぜてあった。実測すると
/// 地響き L3 は sub62% low32% mid6%、着地音は sub45% low41% mid10% で、
/// <b>ほぼ同じ帯域に同じ質感が座っている</b>。着地したあと proximity が 1.0 に
/// 振り切って地響きが鳴り続けるので、耳には「着地音の余韻が終わらない」と聞こえる。
/// </para>
///
/// <para>
/// <b>直し方。</b>
/// 地響きと衝撃の<b>素材を分ける</b>。地響きの床はボイラーと圧縮機の実録、
/// 動きは実録の地震ラトル、粒は砂利。衝撃は石とコンクリの実打。
/// これで地響きには mid の質感が乗り、衝撃には実録の立ち上がりが付くので、
/// 同じ帯域に居ても「鳴りっぱなしの余韻」には聞こえなくなる。
/// </para>
///
/// <para>
/// <b>1本の声から派生させる思想は残してある。</b>
/// 地響きにも衝撃にも、既存の叫び（<c>SFX_Majark_Scream_A2</c>）を
/// 8〜9倍に引き伸ばした層が薄く混ざっている。実録の層はあくまで質感で、
/// 「同じ生き物の音」という繋がりは声が担う。
/// </para>
///
/// <para>
/// <b>咆哮は素材を差し替えない。</b>
/// 叫びは録り直しではなく加工だけで直す。ピークはすでに -1dBFS まで来ていて
/// 音量つまみでは上げられないので、上げるのは密度のほう。
/// あわせて 3.2kHz と 6.3kHz を動的に抑える。耳が痛いのはここで、
/// しかも痛いのは叫びのピークの一瞬だけなので、固定 EQ で削ると音が死ぬ。
/// 前振りは<b>触らない</b>。あれは無音へ落ちるための音なので、
/// 大きくすると叫びとの落差が減って演出ごと弱くなる。
/// </para>
/// </summary>
static class MajarkAudioBuild
{
    const string Src = @"D:\memorial_destivision\sfx_source";
    const string Dst = "Assets/_Project/RogueAI/Audio/Sound/Majark";

    // 既存の wav を上書きするので .meta と GUID はそのまま残る。
    // プレハブの参照を差し直す必要はない。
    const string Backup = @"D:\memorial_destivision\Audio\Majark\_prev";

    // ------------------------------------------------------------- 素材

    // 地響きの床。ボイラーは広帯域で音程が立たない。圧縮機は sub を持っている。
    const string BedBoiler = @"industry\Industry\Industry Ambience Factory Boiler 02.wav";
    const string BedComp = @"industry\Industry\Industry Tool Air Compressor 60GAL Running 01.wav";

    // 地響きの「動き」。名前のとおり地震のラトルで、sub45% を実録で持っている。
    const string Earth = @"foley\Foley Wood Rattle Fast Earthquake 02.wav";

    // 粒。地響きに mid を足して、衝撃と帯域をずらすための層。
    const string Grit = @"industry\Industry\Industry Tool Gravel Raking With Metal Rake 05.wav";
    const string Rattle = @"foley\Foley Rocks On Metal Rattles 01.wav";

    // 衝撃。
    const string Crack = @"industry\Industry\Industry Tool Chisel Hammer Concrete Hit 11.wav";
    const string CrackHard = @"weapons\Weapon Axe Hit Stone 01.wav";
    const string Body = @"foley\Foley Concrete Set On Concrete 01.wav";
    const string Weight = @"foley\Foley Doors Open Heavy Wood On Stone Floor 03.wav";
    const string Rubble = @"weapons\Weapon Axe Miners Pick Into Rock Break Rock 01.wav";
    const string Rubble2 = @"foley\Foley Concrete Pieces Plastic Tub Rattle Fast Rattle 01.wav";
    const string Grind = @"foley\Foley Rock Cinder Block Pieces Rub Together 09.wav";

    const int SR = MajarkAudioForge.SR;

    static float[] S(string rel) => MajarkAudioForge.Load(Path.Combine(Src, rel));

    static string Abs(string clip) => Path.GetFullPath(Path.Combine(Dst, clip));

    /// <summary>
    /// 加工前の音。<see cref="BackupCurrent"/> が最初の1回だけ退避したものを見る。
    /// これが無いと、実行するたびに前回の出力を素材にしてしまい、
    /// 圧縮が二重三重に掛かって音が潰れていく。
    /// </summary>
    static string Origin(string clip)
    {
        string backed = Path.Combine(Backup, clip);
        return File.Exists(backed) ? backed : Abs(clip);
    }

    // ------------------------------------------------------------- メニュー

    [MenuItem("RogueAI/Audio/マジャークの音を焼き直す")]
    static void Build()
    {
        if (!Directory.Exists(Src))
        {
            Debug.LogError($"[マジャーク音響] 素材フォルダが見つかりません: {Src}");
            return;
        }

        BackupCurrent();

        var log = new System.Text.StringBuilder("[マジャーク音響] 焼き直し\n");

        try
        {
            // 声の素材は必ず「加工前」から読む。書き出し先から読むと、
            // 実行するたびに圧縮された叫びをさらに圧縮することになる。
            float[] voice = MajarkAudioForge.Load(Origin("SFX_Majark_Scream_A2.wav"));

            // ① 地響き
            for (int lv = 1; lv <= 3; lv++)
            {
                float[] r = Rumble(lv, voice);
                string path = Abs($"SFX_Majark_Rumble_L{lv}.wav");
                MajarkAudioForge.SavePeak(path, r, -6f - (3 - lv) * 3f);
                log.AppendLine($"  地響き L{lv}  {MajarkAudioForge.Loudness(r)}");
            }

            // ② 咆哮 — 素材はそのまま、加工だけ
            foreach (string name in new[] { "SFX_Majark_Scream_A2", "SFX_Majark_Scream_B" })
            {
                float[] raw = MajarkAudioForge.Load(Origin(name + ".wav"));
                float[] done = Roar(raw);
                MajarkAudioForge.SavePeak(Abs(name + ".wav"), done, -0.8f);
                log.AppendLine($"  {name}\n      前 {MajarkAudioForge.Loudness(raw)}\n      後 {MajarkAudioForge.Loudness(done)}");
            }

            // ③ 衝撃
            MajarkAudioForge.SavePeak(Abs("SFX_Majark_Step_Light.wav"), Impact(Kind.Step, voice), -7f);
            MajarkAudioForge.SavePeak(Abs("SFX_Majark_Stomp_Heavy.wav"), Impact(Kind.Stomp, voice), -3f);
            MajarkAudioForge.SavePeak(Abs("SFX_Majark_Land_Impact.wav"), Impact(Kind.Land, voice), -1f);
            MajarkAudioForge.SavePeak(Abs(LandSubClip + ".wav"), LandSub(), -1f);
            log.AppendLine("  衝撃 3本 + 着地の重低音 書き出し");
        }
        catch (Exception e)
        {
            Debug.LogError($"[マジャーク音響] 焼き直しに失敗: {e}");
            return;
        }

        AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
        Debug.Log(log.ToString());
    }

    /// <summary>着地の重低音だけを鳴らす 2D の層。<see cref="MajarkBossAudio"/> の landSubClip。</summary>
    const string LandSubClip = "SFX_Majark_Land_Sub";

    /// <summary>
    /// 着地音だけを焼き直す。地響きと咆哮には触らない。
    /// 上書きする前の着地音は <c>_prev/land_日時</c> に退避するので、耳で比べて戻せる。
    /// </summary>
    [MenuItem("RogueAI/Audio/マジャークの着地音だけ焼き直す")]
    static void BuildLandOnly()
    {
        if (!Directory.Exists(Src))
        {
            Debug.LogError($"[マジャーク音響] 素材フォルダが見つかりません: {Src}");
            return;
        }

        BackupCurrent();

        string keep = Path.Combine(Backup, "land_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
        Directory.CreateDirectory(keep);
        foreach (string name in new[] { "SFX_Majark_Land_Impact.wav", LandSubClip + ".wav" })
        {
            string cur = Abs(name);
            if (File.Exists(cur))
                File.Copy(cur, Path.Combine(keep, name), true);
        }

        try
        {
            float[] voice = MajarkAudioForge.Load(Origin("SFX_Majark_Scream_A2.wav"));
            float[] land = Impact(Kind.Land, voice);
            float[] sub = LandSub();
            MajarkAudioForge.SavePeak(Abs("SFX_Majark_Land_Impact.wav"), land, -1f);
            MajarkAudioForge.SavePeak(Abs(LandSubClip + ".wav"), sub, -1f);
            Debug.Log($"[マジャーク音響] 着地音を焼き直しました（前の音: {keep}）\n"
                      + $"  着地   {MajarkAudioForge.Loudness(land)}\n"
                      + $"  重低音 {MajarkAudioForge.Loudness(sub)}");
        }
        catch (Exception e)
        {
            Debug.LogError($"[マジャーク音響] 着地音の焼き直しに失敗: {e}");
            return;
        }

        AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
    }

    static void BackupCurrent()
    {
        Directory.CreateDirectory(Backup);
        foreach (string f in Directory.GetFiles(Path.GetFullPath(Dst), "*.wav"))
        {
            string to = Path.Combine(Backup, Path.GetFileName(f));
            if (!File.Exists(to))
                File.Copy(f, to);
        }
    }

    // ============================================================ ① 地響き

    /// <summary>
    /// 距離ごとの3ループ。<b>音量差ではなく質感差で3段にする。</b>
    ///
    /// <para>
    /// 遠いときは床だけを厚い LP の向こうに置く。近づくにつれ、地震のラトルと
    /// 砂利が前に出てきて、最後に声の層が乗る。音量だけを動かす3段だと、
    /// クロスフェードの途中で「同じ音が大きくなっただけ」に聞こえる。
    /// </para>
    /// </summary>
    static float[] Rumble(int level, float[] voice)
    {
        int loop = 4 * SR;
        int n = loop + (SR * 3 / 4);   // クロスフェードのぶん余分に作る

        float bedA, bedB, earth, grit, rattle, voiceGain, lp, drv;
        switch (level)
        {
            case 1:
                bedA = 0.60f; bedB = 0.28f; earth = 0.10f; grit = 0.00f; rattle = 0.00f;
                voiceGain = 0.12f; lp = 260f; drv = 1.2f;
                break;
            case 2:
                bedA = 0.70f; bedB = 0.52f; earth = 0.34f; grit = 0.22f; rattle = 0.11f;
                voiceGain = 0.28f; lp = 1500f; drv = 1.7f;
                break;
            default:
                bedA = 0.78f; bedB = 0.66f; earth = 0.58f; grit = 0.46f; rattle = 0.28f;
                voiceGain = 0.44f; lp = 4500f; drv = 1.9f;
                break;
        }

        // 床 — ボイラーを1オクターブ以上落とす。音程が立たないので「地面」に聞こえる。
        float[] a = MajarkAudioForge.Slow(MajarkAudioForge.LoudestWindow(S(BedBoiler), 12f), 0.45f);
        a = MajarkAudioForge.Norm(Take(a, n, level * 7919));

        // 圧縮機は sub を足す担当。上は要らないので切る。
        float[] b = MajarkAudioForge.Slow(MajarkAudioForge.LoudestWindow(S(BedComp), 12f), 0.55f);
        b = MajarkAudioForge.Lp(MajarkAudioForge.Norm(Take(b, n, level * 104729)), 180f, 0.8f);

        // 動き — 実録の地震ラトル。合成のサインと違って周期が無いので、
        // 4秒ループでも「同じ形」が返ってこない。
        float[] e = MajarkAudioForge.Slow(S(Earth), 0.70f);
        e = MajarkAudioForge.Norm(Take(e, n, level * 15485863));

        // 粒 — ここが衝撃と帯域をずらす層。近いほど増える。
        float[] g = MajarkAudioForge.Norm(Take(S(Grit), n, level * 32452843));
        g = MajarkAudioForge.Hp(g, 700f, 0.7f);

        float[] rt = MajarkAudioForge.Slow(S(Rattle), 0.80f);
        rt = MajarkAudioForge.Norm(Take(rt, n, level * 49979687));

        // 声 — 8倍に伸ばす。何を鳴らしているか分からない程度でいい。
        float[] v = MajarkAudioForge.Slow(voice, 1f / 8f);
        v = MajarkAudioForge.Lp(MajarkAudioForge.Norm(Take(v, n, level * 86028121)), 300f + 200f * level, 0.8f);

        float[] mix = MajarkAudioForge.Mix(
            MajarkAudioForge.Scale(a, bedA),
            MajarkAudioForge.Scale(b, bedB),
            MajarkAudioForge.Scale(e, earth),
            MajarkAudioForge.Scale(g, grit),
            MajarkAudioForge.Scale(rt, rattle),
            MajarkAudioForge.Scale(v, voiceGain));

        mix = MajarkAudioForge.Drive(MajarkAudioForge.Norm(mix), drv);
        mix = MajarkAudioForge.Lp(mix, lp, 0.7f);
        mix = MajarkAudioForge.Hp(mix, 24f);

        return MajarkAudioForge.Loopify(MajarkAudioForge.Norm(mix), loop, SR * 3 / 5);
    }

    /// <summary>
    /// 素材から n サンプル取る。素材が短ければ繰り返すが、
    /// 毎回同じ場所から始めると層が揃って周期が聞こえるので、種でずらす。
    /// </summary>
    static float[] Take(float[] x, int n, int seed)
    {
        if (x.Length < 2)
            return new float[n];

        int offset = Mathf.Abs(seed) % x.Length;
        var o = new float[n];
        for (int k = 0; k < n; k++)
            o[k] = x[(offset + k) % x.Length];

        // 繋ぎ目に段差が出るので、素材の1周ごとに軽く均す。
        return MajarkAudioForge.Hp(o, 18f);
    }

    // ============================================================ ② 咆哮

    /// <summary>
    /// 叫びを「大きく、痛くなく」する。素材は差し替えない。
    ///
    /// <list type="number">
    /// <item><description>低域だけ飽和させて体格を出す。高域を触らないので痛みは増えない。</description></item>
    /// <item><description>3.2k と 6.3k を<b>動的に</b>抑える。痛いのは叫びのピークの一瞬だけ。</description></item>
    /// <item><description>3段のコンプでクレストを詰める。ピーク -1dBFS のままで平均だけ上がる。</description></item>
    /// <item><description>最後にもう一段、+4dB してからリミッタで止める。ここで一番効く。</description></item>
    /// </list>
    /// </summary>
    static float[] Roar(float[] x)
    {
        float[] y = MajarkAudioForge.Hp(x, 45f);

        float[] lo = MajarkAudioForge.Lp(y, 160f, 0.7f);
        lo = MajarkAudioForge.Lp(MajarkAudioForge.Drive(MajarkAudioForge.Norm(lo), 2.2f), 200f);
        y = MajarkAudioForge.Norm(MajarkAudioForge.Mix(y, MajarkAudioForge.Scale(lo, 0.32f)));

        // 咆哮が BGM を抜けてくる帯。ここを残さないと、ただの低い音になる。
        y = MajarkAudioForge.Peak(y, 900f, 0.9f, 2.5f);

        y = MajarkAudioForge.DuckBand(y, 3200f, 1.0f, -40f, 5f, 2f, 80f);
        y = MajarkAudioForge.DuckBand(y, 6300f, 1.2f, -42f, 6f, 1.5f, 70f);
        y = MajarkAudioForge.HighShelf(y, 6500f, -3.5f);

        y = MajarkAudioForge.Compress(y, -40f, 4f, 3f, 90f);
        y = MajarkAudioForge.Compress(y, -32f, 3.5f, 10f, 220f);
        y = MajarkAudioForge.Compress(y, -24f, 3f, 30f, 500f);
        y = MajarkAudioForge.Norm(y, 0.99f);

        y = MajarkAudioForge.Limit(MajarkAudioForge.Scale(y, 1.6f), -0.8f, 1.5f, 60f);
        y = MajarkAudioForge.Norm(y, 0.99f);

        return MajarkAudioForge.Limit(y, -0.8f, 2.5f, 140f);
    }

    // ============================================================ ③ 衝撃

    enum Kind
    {
        Step,
        Stomp,
        Land,
    }

    /// <summary>
    /// 足音 / 踏みつけ / 着地。
    ///
    /// <para>
    /// <b>着地音に地響きを混ぜない。</b> 前の実装は着地の尻尾に地響きループを
    /// そのまま足していた。着地したあと地響きは鳴り続けるので、
    /// 尻尾と地響きが同じ音になり、余韻が終わらないように聞こえていた。
    /// ここでは尻尾を実録の瓦礫が落ち着く音にしてある。時間とともに減るので終わる。
    /// </para>
    /// </summary>
    static float[] Impact(Kind kind, float[] voice)
    {
        float T, f0, f1, t60, weight, body, crack, crackSlow, rubble, grind, voiceGain, room, drv;

        switch (kind)
        {
            case Kind.Step:
                T = 0.55f; f0 = 95f; f1 = 44f; t60 = 170f;
                weight = 0.00f; body = 0.45f; crack = 0.28f; crackSlow = 0.90f;
                rubble = 0.16f; grind = 0.00f; voiceGain = 0.10f; room = 0.08f; drv = 1.6f;
                break;

            case Kind.Stomp:
                T = 1.10f; f0 = 115f; f1 = 34f; t60 = 420f;
                weight = 0.50f; body = 0.38f; crack = 0.34f; crackSlow = 0.70f;
                rubble = 0.40f; grind = 0.18f; voiceGain = 0.22f; room = 0.18f; drv = 2.2f;
                break;

            default:
                T = 2.20f; f0 = 135f; f1 = 28f; t60 = 760f;
                weight = 0.70f; body = 0.30f; crack = 0.44f; crackSlow = 0.55f;
                rubble = 0.80f; grind = 0.34f; voiceGain = 0.38f; room = 0.32f; drv = 2.6f;
                break;
        }

        int n = (int)(T * SR);

        // 芯 — 実録だけだと 40Hz 以下が空くので、ここだけは合成で足す。
        // 着地だけは芯を別に組む（LandCore）。前は 135Hz→28Hz へ 55ms で落ちきっていて、
        // 耳に残る 40〜60Hz を素通りしていた（実測で 60Hz 以下は全体の 15%）。
        float[] sub = kind == Kind.Land
            ? MajarkAudioForge.Scale(LandCore(n), 1.5f)
            : MajarkAudioForge.SubThump(n, f0, f1, 0.055f, t60);

        // 胴 — コンクリを置いた実打。
        float[] bd = MajarkAudioForge.Fit(
            MajarkAudioForge.TrimHead(S(Body)), n);
        bd = MajarkAudioForge.Mul(MajarkAudioForge.Norm(bd), MajarkAudioForge.Decay(n, t60 * 0.8f, 1.2f));

        // 割れ — チゼルの一撃。頭にしか要らない。
        float[] ck = MajarkAudioForge.TrimHead(S(Crack));
        ck = MajarkAudioForge.Slow(ck, crackSlow);
        ck = MajarkAudioForge.Fit(MajarkAudioForge.Norm(ck), n);
        ck = MajarkAudioForge.Mul(ck, MajarkAudioForge.Decay(n, t60 * 0.35f, 1.4f));

        if (kind == Kind.Step)
        {
            float[] hard = MajarkAudioForge.Fit(
                MajarkAudioForge.Norm(MajarkAudioForge.TrimHead(S(CrackHard))), n);
            ck = MajarkAudioForge.Mix(ck, MajarkAudioForge.Scale(hard, 0.5f));
        }

        // 重さ — 石床に落ちる重い扉。落として使う。
        float[] wt = new float[n];
        if (weight > 0f)
        {
            wt = MajarkAudioForge.Slow(
                MajarkAudioForge.TrimHead(MajarkAudioForge.LoudestWindow(S(Weight), 1.4f)), crackSlow);
            wt = MajarkAudioForge.Fit(MajarkAudioForge.Norm(wt), n);
            wt = MajarkAudioForge.Mul(wt, MajarkAudioForge.Decay(n, t60 * 1.1f, 1.0f));
            wt = MajarkAudioForge.Lp(wt, 700f, 0.7f);
        }

        // 瓦礫 — ここが尻尾。時間で減る実録なので、必ず終わる。
        float[] rb = MajarkAudioForge.Fit(
            MajarkAudioForge.Norm(MajarkAudioForge.TrimHead(S(Rubble))), n);
        rb = MajarkAudioForge.Mul(rb, MajarkAudioForge.Decay(n, t60 * 1.6f, 0.8f));

        if (kind != Kind.Step)
        {
            float[] rb2 = MajarkAudioForge.Fit(
                MajarkAudioForge.Norm(MajarkAudioForge.TrimHead(S(Rubble2))), n);
            // 少し遅らせて置く。衝撃の瞬間ではなく、そのあと崩れる。
            rb2 = Delay(rb2, (int)(0.09f * SR), n);
            rb = MajarkAudioForge.Mix(rb, MajarkAudioForge.Scale(rb2, 0.7f));
        }

        // 石が擦れる
        float[] gr = new float[n];
        if (grind > 0f)
        {
            gr = MajarkAudioForge.Fit(MajarkAudioForge.Norm(S(Grind)), n);
            gr = Delay(gr, (int)(0.05f * SR), n);
            gr = MajarkAudioForge.Mul(gr, MajarkAudioForge.Decay(n, t60 * 1.3f, 0.9f));
        }

        // 声 — 叫びの立ち上がりを9倍に伸ばしたもの。同じ生き物の音だという印。
        float[] v = MajarkAudioForge.Slow(MajarkAudioForge.Slice(voice, 0f, 0.30f), 1f / 9f);
        v = MajarkAudioForge.Fit(MajarkAudioForge.Norm(v), n);
        v = MajarkAudioForge.Lp(MajarkAudioForge.Mul(v, MajarkAudioForge.Decay(n, t60 * 0.9f, 1.3f)), 260f, 0.8f);

        float[] mix = MajarkAudioForge.Mix(
            sub,
            MajarkAudioForge.Scale(bd, body),
            MajarkAudioForge.Scale(ck, crack),
            MajarkAudioForge.Scale(wt, weight),
            MajarkAudioForge.Scale(rb, rubble),
            MajarkAudioForge.Scale(gr, grind),
            MajarkAudioForge.Scale(v, voiceGain));

        mix = MajarkAudioForge.Drive(MajarkAudioForge.Norm(mix), drv);
        mix = MajarkAudioForge.TransientBoost(mix, 1.6f);
        mix = MajarkAudioForge.Hp(mix, 24f);

        if (kind == Kind.Land)
        {
            // 大きくする本体。ピークはもう -1dBFS で頭打ちなので、上げるのは密度。
            // 低域を持ち上げてから圧縮し、頭の一撃はアタック 8ms で素通しにして潰さない。
            mix = MajarkAudioForge.LowShelf(mix, 110f, 4f);
            mix = MajarkAudioForge.Compress(MajarkAudioForge.Norm(mix), -20f, 3f, 8f, 200f, 6f);
            // 最後に +6dB 突っ込んでリミッタで止める。頭の一撃の密度はここで上がる。
            mix = MajarkAudioForge.Limit(MajarkAudioForge.Scale(MajarkAudioForge.Norm(mix), 2f), -1f, 1.5f, 90f);
        }

        if (room > 0f)
        {
            float[] rv = MajarkAudioForge.Room(mix, 0.9f, 1f);
            rv = MajarkAudioForge.Lp(rv, 2200f);
            mix = MajarkAudioForge.Mix(
                MajarkAudioForge.Fit(mix, rv.Length), MajarkAudioForge.Scale(rv, room));
        }

        mix = MajarkAudioForge.Fit(mix, n);
        return MajarkAudioForge.Fades(MajarkAudioForge.Norm(mix), 0.0005f, 0.06f);
    }

    /// <summary>
    /// 着地の芯。95Hz から 40Hz へ 70ms かけて落ち、40Hz 台に 1 秒ほど居座る。
    /// tanh で奇数倍音（120Hz あたり）を足しておくのは、ノート PC や TV の
    /// スピーカーでは 40Hz そのものが鳴らないため。倍音から耳が基音を補う。
    /// </summary>
    static float[] LandCore(int n)
    {
        float[] a = MajarkAudioForge.SubThump(n, 95f, 40f, 0.07f, 1000f);
        return MajarkAudioForge.Drive(a, 1.8f);
    }

    /// <summary>
    /// 着地の重低音（2D で別に鳴らす層）。
    ///
    /// <para>
    /// 着地音は 3D なので距離で減るが、重低音は方向の分からない帯域なので
    /// 2D で足元から鳴らしてよい。別クリップにしておけば
    /// <see cref="MajarkBossAudio"/> の landSubVolume で重さだけを独立に動かせる。
    /// </para>
    ///
    /// <para>
    /// 70Hz から 34Hz へ落ちて 1.4 秒ほどで消える。着地したあと地響き L3（sub62%）が
    /// 至近で鳴り始めるので、尻尾を長くしすぎると前と同じ「余韻が終わらない」に戻る。
    /// </para>
    /// </summary>
    static float[] LandSub()
    {
        int n = (int)(2.2f * SR);
        float[] s = MajarkAudioForge.SubThump(n, 70f, 34f, 0.10f, 1400f);
        s = MajarkAudioForge.Drive(s, 1.5f);
        s = MajarkAudioForge.Lp(s, 180f, 0.7f);
        s = MajarkAudioForge.Hp(s, 22f);
        return MajarkAudioForge.Fades(MajarkAudioForge.Norm(s), 0.002f, 0.25f);
    }

    static float[] Delay(float[] x, int samples, int n)
    {
        var o = new float[n];
        for (int k = samples; k < n; k++)
            o[k] = x[Mathf.Min(k - samples, x.Length - 1)];
        return o;
    }

    // ============================================================ 点検

    [MenuItem("RogueAI/Audio/マジャークの音を数字で見る")]
    static void Inspect()
    {
        var sb = new System.Text.StringBuilder("[マジャーク音響] 現物の数字\n");
        foreach (string f in Directory.GetFiles(Path.GetFullPath(Dst), "*.wav"))
            sb.AppendLine("  " + MajarkAudioForge.Describe(f));

        Debug.Log(sb.ToString());
    }
}
