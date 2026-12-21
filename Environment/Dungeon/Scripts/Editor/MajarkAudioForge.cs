using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// マジャークの音を <c>sfx_source</c> の実録素材から焼き直すためのオフライン工房。
///
/// <para>
/// 以前の音は <c>Audio/Majark/_scripts/boss.py</c> が全部合成していた。
/// サイン波と生成ノイズと、引き伸ばした叫び声。素材が3つしか無いので、
/// 地響きも着地音も結局は「落ちるサイン＋引き伸ばした声＋ノイズ」になり、
/// 着地したあと地響きが鳴り続けると<b>着地音の余韻が終わらないように聞こえる</b>。
/// 安っぽさも、鳴りっぱなしに聞こえる問題も、どちらも同じ原因から出ている。
/// </para>
///
/// <para>
/// ここでは素材を実録に置き換える。ただし「マジャークの音はすべて1本の声から
/// 派生する」という元の思想は残す。声は残し、床と瓦礫だけを実録にする。
/// </para>
///
/// <para>
/// <b>numpy が無いので DSP は全部ここに手で置いてある。</b>
/// フィルタは RBJ の biquad を順方向1回だけ。位相は動くが、
/// これは効果音であって計測器ではない。
/// </para>
/// </summary>
public static class MajarkAudioForge
{
    public const int SR = 44100;

    // =========================================================== WAV 読み書き

    /// <summary>
    /// wav を モノラル float[] として読む。16/24/32bit PCM と 32bit float に対応。
    /// ステレオは平均してモノにし、サンプルレートは <see cref="SR"/> へ合わせる。
    /// </summary>
    public static float[] Load(string path)
    {
        byte[] b = File.ReadAllBytes(path);

        int channels = 1;
        int rate = SR;
        int bits = 16;
        int format = 1;
        int dataOffset = -1;
        int dataLength = 0;

        int i = 12;
        while (i + 8 <= b.Length)
        {
            string id = System.Text.Encoding.ASCII.GetString(b, i, 4);
            int size = BitConverter.ToInt32(b, i + 4);

            if (id == "fmt ")
            {
                format = BitConverter.ToInt16(b, i + 8);
                channels = BitConverter.ToInt16(b, i + 10);
                rate = BitConverter.ToInt32(b, i + 12);
                bits = BitConverter.ToInt16(b, i + 22);
            }
            else if (id == "data")
            {
                dataOffset = i + 8;
                dataLength = Mathf.Min(size, b.Length - dataOffset);
                break;
            }

            if (size <= 0)
                break;

            i += 8 + size + (size % 2);
        }

        if (dataOffset < 0)
            throw new IOException("data チャンクが見つかりません: " + path);

        int bytesPerSample = bits / 8;
        int frames = dataLength / (bytesPerSample * channels);
        var mono = new float[frames];

        for (int f = 0; f < frames; f++)
        {
            float sum = 0f;
            for (int c = 0; c < channels; c++)
            {
                int p = dataOffset + ((f * channels) + c) * bytesPerSample;
                sum += ReadSample(b, p, bits, format);
            }

            mono[f] = sum / channels;
        }

        return rate == SR ? mono : Resample(mono, rate, SR);
    }

    static float ReadSample(byte[] b, int p, int bits, int format)
    {
        if (format == 3)
            return BitConverter.ToSingle(b, p);

        switch (bits)
        {
            case 8:
                return (b[p] - 128) / 128f;
            case 16:
                return BitConverter.ToInt16(b, p) / 32768f;
            case 24:
                int v24 = (b[p] | (b[p + 1] << 8) | (b[p + 2] << 16));
                if ((v24 & 0x800000) != 0)
                    v24 |= unchecked((int)0xFF000000);
                return v24 / 8388608f;
            case 32:
                return BitConverter.ToInt32(b, p) / 2147483648f;
            default:
                return 0f;
        }
    }

    static float[] Resample(float[] x, int from, int to)
    {
        int n = Mathf.Max(1, (int)((long)x.Length * to / from));
        var o = new float[n];
        double step = (double)from / to;
        for (int k = 0; k < n; k++)
        {
            double s = k * step;
            int i0 = (int)s;
            int i1 = Mathf.Min(i0 + 1, x.Length - 1);
            float t = (float)(s - i0);
            o[k] = Mathf.Lerp(x[Mathf.Min(i0, x.Length - 1)], x[i1], t);
        }

        return o;
    }

    /// <summary>ピーク値を dBFS で揃えて 16bit モノラル wav に書く。</summary>
    public static void SavePeak(string path, float[] x, float peakDb)
    {
        float max = 0f;
        for (int k = 0; k < x.Length; k++)
        {
            float a = Mathf.Abs(x[k]);
            if (float.IsNaN(a) || float.IsInfinity(a))
                a = 0f;
            if (a > max)
                max = a;
        }

        float gain = Mathf.Pow(10f, peakDb / 20f) / Mathf.Max(1e-9f, max);

        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
        using (var w = new BinaryWriter(fs))
        {
            int dataBytes = x.Length * 2;
            w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            w.Write(36 + dataBytes);
            w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
            w.Write(16);
            w.Write((short)1);
            w.Write((short)1);
            w.Write(SR);
            w.Write(SR * 2);
            w.Write((short)2);
            w.Write((short)16);
            w.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            w.Write(dataBytes);

            for (int k = 0; k < x.Length; k++)
            {
                float v = x[k] * gain;
                if (float.IsNaN(v) || float.IsInfinity(v))
                    v = 0f;
                w.Write((short)Mathf.Clamp(Mathf.RoundToInt(v * 32767f), -32768, 32767));
            }
        }
    }

    // =========================================================== 基本操作

    public static float[] Norm(float[] x, float target = 1f)
    {
        float max = 0f;
        for (int k = 0; k < x.Length; k++)
        {
            float a = Mathf.Abs(x[k]);
            if (a > max)
                max = a;
        }

        if (max < 1e-9f)
            return x;

        float g = target / max;
        var o = new float[x.Length];
        for (int k = 0; k < x.Length; k++)
            o[k] = x[k] * g;

        return o;
    }

    /// <summary>長さを n に合わせる。足りなければ 0 で埋め、余れば切る。</summary>
    public static float[] Fit(float[] x, int n)
    {
        var o = new float[n];
        Array.Copy(x, o, Mathf.Min(n, x.Length));
        return o;
    }

    public static float[] Tile(float[] x, int times)
    {
        var o = new float[x.Length * times];
        for (int t = 0; t < times; t++)
            Array.Copy(x, 0, o, t * x.Length, x.Length);
        return o;
    }

    public static float[] Slice(float[] x, float fromSec, float toSec)
    {
        int a = Mathf.Clamp((int)(fromSec * SR), 0, x.Length);
        int b = Mathf.Clamp((int)(toSec * SR), a, x.Length);
        var o = new float[b - a];
        Array.Copy(x, a, o, 0, b - a);
        return o;
    }

    /// <summary>
    /// テープを遅くする。<paramref name="ratio"/> が 1 未満で遅く・低くなる。
    /// 声を素材に変える一番素直な方法で、元の python もこれを使っていた。
    /// </summary>
    public static float[] Slow(float[] x, float ratio)
    {
        int n = Mathf.Max(2, (int)(x.Length / ratio));
        var o = new float[n];
        for (int k = 0; k < n; k++)
        {
            float s = k * ratio;
            int i0 = (int)s;
            int i1 = Mathf.Min(i0 + 1, x.Length - 1);
            o[k] = Mathf.Lerp(x[Mathf.Min(i0, x.Length - 1)], x[i1], s - i0);
        }

        return o;
    }

    public static float[] Mul(float[] x, float[] env)
    {
        int n = Mathf.Min(x.Length, env.Length);
        var o = new float[n];
        for (int k = 0; k < n; k++)
            o[k] = x[k] * env[k];
        return o;
    }

    public static float[] Scale(float[] x, float g)
    {
        var o = new float[x.Length];
        for (int k = 0; k < x.Length; k++)
            o[k] = x[k] * g;
        return o;
    }

    /// <summary>可変長の層を重ねる。長さは一番長い層に合わせる。</summary>
    public static float[] Mix(params float[][] layers)
    {
        int n = 0;
        foreach (var l in layers)
            if (l != null && l.Length > n)
                n = l.Length;

        var o = new float[n];
        foreach (var l in layers)
        {
            if (l == null)
                continue;
            for (int k = 0; k < l.Length; k++)
                o[k] += l[k];
        }

        return o;
    }

    public static float[] Fades(float[] x, float inSec, float outSec)
    {
        var o = (float[])x.Clone();
        int a = Mathf.Min((int)(inSec * SR), o.Length);
        int b = Mathf.Min((int)(outSec * SR), o.Length);

        for (int k = 0; k < a; k++)
            o[k] *= (float)k / a;
        for (int k = 0; k < b; k++)
            o[o.Length - 1 - k] *= (float)k / b;

        return o;
    }

    /// <summary>t60 ミリ秒で -60dB へ落ちる指数エンベロープ。</summary>
    public static float[] Decay(int n, float t60Ms, float curve = 1f)
    {
        var o = new float[n];
        float tau = t60Ms / 1000f / 6.9f;
        for (int k = 0; k < n; k++)
            o[k] = Mathf.Pow(Mathf.Exp(-(k / (float)SR) / tau), curve);
        return o;
    }

    public static float[] Drive(float[] x, float k)
    {
        var o = new float[x.Length];
        float inv = 1f / (float)Math.Tanh(k);
        for (int i = 0; i < x.Length; i++)
            o[i] = (float)Math.Tanh(x[i] * k) * inv;
        return o;
    }

    // =========================================================== フィルタ

    struct Biquad
    {
        public float b0, b1, b2, a1, a2;
    }

    static Biquad MakeLp(float f, float q)
    {
        float w = 2f * Mathf.PI * f / SR;
        float cs = Mathf.Cos(w), sn = Mathf.Sin(w);
        float al = sn / (2f * q);
        float a0 = 1f + al;
        return new Biquad
        {
            b0 = ((1f - cs) / 2f) / a0,
            b1 = (1f - cs) / a0,
            b2 = ((1f - cs) / 2f) / a0,
            a1 = (-2f * cs) / a0,
            a2 = (1f - al) / a0,
        };
    }

    static Biquad MakeHp(float f, float q)
    {
        float w = 2f * Mathf.PI * f / SR;
        float cs = Mathf.Cos(w), sn = Mathf.Sin(w);
        float al = sn / (2f * q);
        float a0 = 1f + al;
        return new Biquad
        {
            b0 = ((1f + cs) / 2f) / a0,
            b1 = (-(1f + cs)) / a0,
            b2 = ((1f + cs) / 2f) / a0,
            a1 = (-2f * cs) / a0,
            a2 = (1f - al) / a0,
        };
    }

    static Biquad MakeBp(float f, float q)
    {
        float w = 2f * Mathf.PI * f / SR;
        float cs = Mathf.Cos(w), sn = Mathf.Sin(w);
        float al = sn / (2f * q);
        float a0 = 1f + al;
        return new Biquad
        {
            b0 = al / a0,
            b1 = 0f,
            b2 = -al / a0,
            a1 = (-2f * cs) / a0,
            a2 = (1f - al) / a0,
        };
    }

    static float[] Apply(float[] x, Biquad c)
    {
        var o = new float[x.Length];
        float z1 = 0f, z2 = 0f, y1 = 0f, y2 = 0f;
        for (int k = 0; k < x.Length; k++)
        {
            float v = c.b0 * x[k] + c.b1 * z1 + c.b2 * z2 - c.a1 * y1 - c.a2 * y2;
            z2 = z1;
            z1 = x[k];
            y2 = y1;
            y1 = v;
            o[k] = v;
        }

        return o;
    }

    static Biquad MakeShelf(float f, float gainDb, bool low)
    {
        float A = Mathf.Pow(10f, gainDb / 40f);
        float w = 2f * Mathf.PI * f / SR;
        float cs = Mathf.Cos(w), sn = Mathf.Sin(w);
        float al = sn / 2f * Mathf.Sqrt((A + 1f / A) * (1f / 0.9f - 1f) + 2f);
        float sq = 2f * Mathf.Sqrt(A) * al;

        float b0, b1, b2, a0, a1, a2;
        if (low)
        {
            b0 = A * ((A + 1f) - (A - 1f) * cs + sq);
            b1 = 2f * A * ((A - 1f) - (A + 1f) * cs);
            b2 = A * ((A + 1f) - (A - 1f) * cs - sq);
            a0 = (A + 1f) + (A - 1f) * cs + sq;
            a1 = -2f * ((A - 1f) + (A + 1f) * cs);
            a2 = (A + 1f) + (A - 1f) * cs - sq;
        }
        else
        {
            b0 = A * ((A + 1f) + (A - 1f) * cs + sq);
            b1 = -2f * A * ((A - 1f) + (A + 1f) * cs);
            b2 = A * ((A + 1f) + (A - 1f) * cs - sq);
            a0 = (A + 1f) - (A - 1f) * cs + sq;
            a1 = 2f * ((A - 1f) - (A + 1f) * cs);
            a2 = (A + 1f) - (A - 1f) * cs - sq;
        }

        return new Biquad { b0 = b0 / a0, b1 = b1 / a0, b2 = b2 / a0, a1 = a1 / a0, a2 = a2 / a0 };
    }

    static Biquad MakePeak(float f, float q, float gainDb)
    {
        float A = Mathf.Pow(10f, gainDb / 40f);
        float w = 2f * Mathf.PI * f / SR;
        float cs = Mathf.Cos(w), sn = Mathf.Sin(w);
        float al = sn / (2f * q);
        float a0 = 1f + al / A;
        return new Biquad
        {
            b0 = (1f + al * A) / a0,
            b1 = (-2f * cs) / a0,
            b2 = (1f - al * A) / a0,
            a1 = (-2f * cs) / a0,
            a2 = (1f - al / A) / a0,
        };
    }

    public static float[] Lp(float[] x, float f, float q = 0.707f) => Apply(x, MakeLp(Mathf.Min(f, SR * 0.45f), q));
    public static float[] Hp(float[] x, float f, float q = 0.707f) => Apply(x, MakeHp(Mathf.Max(f, 5f), q));
    public static float[] Bp(float[] x, float f, float q = 1f) => Apply(x, MakeBp(Mathf.Min(f, SR * 0.45f), q));
    public static float[] LowShelf(float[] x, float f, float gainDb) => Apply(x, MakeShelf(f, gainDb, true));
    public static float[] HighShelf(float[] x, float f, float gainDb) => Apply(x, MakeShelf(Mathf.Min(f, SR * 0.45f), gainDb, false));
    public static float[] Peak(float[] x, float f, float q, float gainDb) => Apply(x, MakePeak(Mathf.Min(f, SR * 0.45f), q, gainDb));

    // =========================================================== 音量まわり

    /// <summary>
    /// コンプレッサ。<b>ここが「大きくする」の本体。</b>
    ///
    /// <para>
    /// 叫びのピークはすでに -1dBFS まで来ている。つまり音量つまみでは
    /// もう上げられない。上げられるのは<b>密度</b>のほうで、
    /// クレストファクタ（ピークと平均の差）を詰めれば、ピークを変えずに
    /// 聞こえる大きさだけが上がる。今の叫びは 20dB もあるので、
    /// 12dB あたりまで詰めると体感で 8dB ぶん大きくなる。
    /// </para>
    /// </summary>
    public static float[] Compress(
        float[] x, float thresholdDb, float ratio, float attackMs, float releaseMs, float makeupDb = 0f)
    {
        var o = new float[x.Length];
        float atk = Mathf.Exp(-1f / (attackMs * 0.001f * SR));
        float rel = Mathf.Exp(-1f / (releaseMs * 0.001f * SR));
        float makeup = Mathf.Pow(10f, makeupDb / 20f);
        float env = 0f;

        for (int k = 0; k < x.Length; k++)
        {
            float a = Mathf.Abs(x[k]);
            env = a > env ? atk * env + (1f - atk) * a : rel * env + (1f - rel) * a;

            float db = 20f * Mathf.Log10(Mathf.Max(env, 1e-7f));
            float over = db - thresholdDb;
            float gainDb = over > 0f ? -over * (1f - 1f / ratio) : 0f;
            o[k] = x[k] * Mathf.Pow(10f, gainDb / 20f) * makeup;
        }

        return o;
    }

    /// <summary>
    /// 特定の帯域だけを、そこが暴れたときにだけ下げる。
    /// 耳が痛いのは常時ではなく叫びのピークの一瞬なので、
    /// 固定の EQ で削ると音が死に、これで削ると痛みだけ消える。
    /// </summary>
    public static float[] DuckBand(
        float[] x, float centerHz, float q, float thresholdDb, float ratio, float attackMs, float releaseMs)
    {
        float[] band = Bp(x, centerHz, q);
        var o = new float[x.Length];

        float atk = Mathf.Exp(-1f / (attackMs * 0.001f * SR));
        float rel = Mathf.Exp(-1f / (releaseMs * 0.001f * SR));
        float env = 0f;

        for (int k = 0; k < x.Length; k++)
        {
            float a = Mathf.Abs(band[k]);
            env = a > env ? atk * env + (1f - atk) * a : rel * env + (1f - rel) * a;

            float db = 20f * Mathf.Log10(Mathf.Max(env, 1e-7f));
            float over = db - thresholdDb;
            float gainDb = over > 0f ? -over * (1f - 1f / ratio) : 0f;
            float g = Mathf.Pow(10f, gainDb / 20f);

            // 帯域ぶんだけ引いて、下げたものを足し戻す。
            o[k] = x[k] - band[k] + band[k] * g;
        }

        return o;
    }

    /// <summary>
    /// 先読みリミッタ。頭を潰さずに天井を守る。
    /// クリップと違って歪みが出ないので、痛くならない。
    /// </summary>
    public static float[] Limit(float[] x, float ceilingDb, float lookaheadMs = 2f, float releaseMs = 120f)
    {
        float ceil = Mathf.Pow(10f, ceilingDb / 20f);
        int look = Mathf.Max(1, (int)(lookaheadMs * 0.001f * SR));
        float rel = Mathf.Exp(-1f / (releaseMs * 0.001f * SR));

        // 先読みぶんの最大値を見てからゲインを決める。
        var need = new float[x.Length];
        for (int k = 0; k < x.Length; k++)
        {
            float m = 0f;
            int end = Mathf.Min(x.Length, k + look);
            for (int j = k; j < end; j++)
            {
                float a = Mathf.Abs(x[j]);
                if (a > m)
                    m = a;
            }

            need[k] = m > ceil ? ceil / m : 1f;
        }

        var o = new float[x.Length];
        float g = 1f;
        for (int k = 0; k < x.Length; k++)
        {
            g = need[k] < g ? need[k] : rel * g + (1f - rel) * need[k];
            o[k] = x[k] * g;
        }

        return o;
    }

    /// <summary>ピーク・RMS・クレストを dB で返す。加工の前後を比べる用。</summary>
    public static string Loudness(float[] x)
    {
        float pk = 0f;
        double sum = 0;
        for (int k = 0; k < x.Length; k++)
        {
            float a = Mathf.Abs(x[k]);
            if (a > pk)
                pk = a;
            sum += x[k] * (double)x[k];
        }

        double rms = Math.Sqrt(sum / Mathf.Max(1, x.Length));
        return string.Format("peak{0,6:F1}dB rms{1,6:F1}dB crest{2,5:F1}dB",
            20 * Math.Log10(pk + 1e-9), 20 * Math.Log10(rms + 1e-9),
            20 * Math.Log10((pk + 1e-9) / (rms + 1e-9)));
    }

    // =========================================================== 素材の生成

    /// <summary>ピッチが落ちるサイン。衝撃の「ドスン」の芯。</summary>
    public static float[] SubThump(int n, float f0, float f1, float tauSec, float t60Ms)
    {
        var o = new float[n];
        float[] env = Decay(n, t60Ms);
        double phase = 0;
        for (int k = 0; k < n; k++)
        {
            float t = k / (float)SR;
            float f = f1 + (f0 - f1) * Mathf.Exp(-t / tauSec);
            phase += 2 * Math.PI * f / SR;
            o[k] = (float)Math.Sin(phase) * env[k];
        }

        return o;
    }

    /// <summary>素材の中で一番よく鳴っている区間を切り出す。ライブラリは頭と尻に無音が多い。</summary>
    public static float[] LoudestWindow(float[] x, float seconds)
    {
        int w = Mathf.Min(x.Length, (int)(seconds * SR));
        int step = Mathf.Max(1, w / 8);
        int best = 0;
        double bestV = -1;

        for (int s = 0; s + w <= x.Length; s += step)
        {
            double a = 0;
            for (int k = s; k < s + w; k++)
                a += x[k] * (double)x[k];
            if (a > bestV)
            {
                bestV = a;
                best = s;
            }
        }

        var o = new float[w];
        Array.Copy(x, best, o, 0, w);
        return o;
    }

    /// <summary>頭の無音を落として、立ち上がりを 0 に揃える。</summary>
    public static float[] TrimHead(float[] x, float thresholdDb = -45f)
    {
        float th = Mathf.Pow(10f, thresholdDb / 20f);
        int s = 0;
        while (s < x.Length && Mathf.Abs(x[s]) < th)
            s++;

        s = Mathf.Max(0, s - (int)(0.002f * SR));
        var o = new float[x.Length - s];
        Array.Copy(x, s, o, 0, o.Length);
        return o;
    }

    // =========================================================== 共鳴・残響

    /// <summary>フィードバックコム。金属の筒の鳴りはこれで足す。</summary>
    public static float[] CombFb(float[] x, float ms, float fb, float mix)
    {
        int d = Mathf.Max(1, (int)(ms * 0.001f * SR));
        var buf = new float[x.Length + d];
        var o = new float[x.Length];
        for (int k = 0; k < x.Length; k++)
        {
            float v = x[k] + (k >= d ? buf[k - d] * fb : 0f);
            buf[k] = v;
            o[k] = x[k] * (1f - mix) + v * mix;
        }

        return o;
    }

    /// <summary>Schroeder の簡易残響。石の部屋を1つ足すだけ。</summary>
    public static float[] Room(float[] x, float sizeSec, float mix)
    {
        float[] combs = { 29.7f, 37.1f, 41.1f, 43.7f };
        var acc = new float[x.Length + (int)(sizeSec * SR)];
        var pad = Fit(x, acc.Length);

        foreach (float ms in combs)
        {
            int d = (int)(ms * 0.001f * SR);
            float fb = Mathf.Pow(10f, -3f * (ms * 0.001f) / Mathf.Max(0.05f, sizeSec));
            var buf = new float[acc.Length];
            for (int k = 0; k < acc.Length; k++)
            {
                buf[k] = pad[k] + (k >= d ? buf[k - d] * fb : 0f);
                acc[k] += buf[k] * 0.25f;
            }
        }

        foreach (float ms in new[] { 5.0f, 1.7f })
        {
            int d = (int)(ms * 0.001f * SR);
            var buf = new float[acc.Length];
            var outp = new float[acc.Length];
            const float g = 0.7f;
            for (int k = 0; k < acc.Length; k++)
            {
                float bufout = k >= d ? buf[k - d] : 0f;
                buf[k] = acc[k] + bufout * g;
                outp[k] = bufout - g * buf[k];
            }

            acc = outp;
        }

        var res = new float[acc.Length];
        for (int k = 0; k < acc.Length; k++)
            res[k] = pad[k] * (1f - mix) + acc[k] * mix;

        return res;
    }

    /// <summary>頭の一撃だけ持ち上げる。実録の衝撃は先端が丸まっていることが多い。</summary>
    public static float[] TransientBoost(float[] x, float amount)
    {
        var o = new float[x.Length];
        float env = 0f;
        for (int k = 0; k < x.Length; k++)
        {
            float a = Mathf.Abs(x[k]);
            env = a > env ? a : Mathf.Lerp(env, a, 0.0006f);
            float slow = env;
            float g = 1f + amount * Mathf.Clamp01(a - slow * 0.6f);
            o[k] = x[k] * g;
        }

        return o;
    }

    // =========================================================== ループ化

    /// <summary>
    /// 末尾を先頭へ折り返してクロスフェードし、長さ <paramref name="loopLen"/> の
    /// 継ぎ目の無いループにする。out[-1] → out[0] が元素材の連続点になる。
    /// </summary>
    public static float[] Loopify(float[] x, int loopLen, int cross = -1)
    {
        if (cross < 0)
            cross = SR / 2;

        if (x.Length < loopLen + cross)
            x = Fit(Tile(x, (loopLen + cross) / Mathf.Max(1, x.Length) + 2), loopLen + cross);

        var o = new float[loopLen];
        Array.Copy(x, o, loopLen);

        for (int k = 0; k < cross; k++)
        {
            float f = (float)k / cross;
            o[k] = x[k] * f + x[loopLen + k] * (1f - f);
        }

        return o;
    }

    // =========================================================== 素材の下見

    /// <summary>
    /// 素材を耳で確かめられないので、数値で見る。
    /// 長さ・ピーク・帯域バランス・時間ごとの RMS を1行で返す。
    /// </summary>
    public static string Describe(string path)
    {
        float[] x;
        try
        {
            x = Load(path);
        }
        catch (Exception e)
        {
            return Path.GetFileName(path) + "  読めません: " + e.Message;
        }

        float peak = 0f;
        double sum = 0;
        for (int k = 0; k < x.Length; k++)
        {
            float a = Mathf.Abs(x[k]);
            if (a > peak)
                peak = a;
            sum += x[k] * (double)x[k];
        }

        float rms = (float)Math.Sqrt(sum / Mathf.Max(1, x.Length));

        float sub = BandRms(Lp(x, 90f));
        float low = BandRms(Lp(Hp(x, 90f), 350f));
        float mid = BandRms(Lp(Hp(x, 350f), 2000f));
        float high = BandRms(Hp(x, 2000f));
        float tot = sub + low + mid + high + 1e-9f;

        var env = new System.Text.StringBuilder();
        int win = Mathf.Max(1, x.Length / 12);
        for (int s = 0; s + win <= x.Length; s += win)
        {
            double a = 0;
            for (int k = s; k < s + win; k++)
                a += x[k] * (double)x[k];
            env.Append(Mathf.RoundToInt((float)Math.Sqrt(a / win) * 99f).ToString("00")).Append(' ');
        }

        return string.Format(
            "{0,-72} {1,5:F2}s pk{2,5:F2} rms{3,5:F3} | sub{4,3:P0} low{5,3:P0} mid{6,3:P0} hi{7,3:P0} | {8}",
            Path.GetFileNameWithoutExtension(path), x.Length / (float)SR, peak, rms,
            sub / tot, low / tot, mid / tot, high / tot, env);
    }

    static float BandRms(float[] x)
    {
        double a = 0;
        for (int k = 0; k < x.Length; k++)
            a += x[k] * (double)x[k];
        return (float)Math.Sqrt(a / Mathf.Max(1, x.Length));
    }

    /// <summary>フォルダの中から名前で拾って、まとめて下見する。</summary>
    public static string DescribeMany(string folder, IEnumerable<string> names)
    {
        var sb = new System.Text.StringBuilder();
        foreach (string n in names)
            sb.AppendLine(Describe(Path.Combine(folder, n)));
        return sb.ToString();
    }
}
