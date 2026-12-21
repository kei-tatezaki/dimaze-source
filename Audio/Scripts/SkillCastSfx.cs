using UnityEngine;

/// <summary>
/// スキルの溜め・発動の音を<b>コードで合成して</b>鳴らす。
///
/// <b>なぜ手続き生成なのか。</b>
/// 渦のメッシュもシェーダーも手続きで作っているので、音だけ素材待ちにすると
/// 「音が無いから感触が分からない」状態が続く。波形を数式で置いておけば、
/// 今すぐ触って速さや長さを判断できる。
///
/// <b>本番の音が用意できたら、クリップを差せば上書きされる。</b>
/// 呼び出し側が <c>overrideClip</c> を渡せばそちらを鳴らすので、
/// 差し替えのときにこのファイルを消す必要はない。
///
/// 生成したクリップは種類ごとに1本だけ作って使い回す（毎回作ると GC が動く）。
/// 再生は <see cref="GameSfx"/> 経由。ミキサーを通さないと音量設定にも
/// ダッキングにも従わない音になる。
/// </summary>
public static class SkillCastSfx
{
    const int SampleRate = 44100;

    static AudioClip s_charge;
    static AudioClip s_release;
    static AudioClip s_absorb;
    static AudioClip s_absorbSub;
    static AudioClip s_absorbSnap;
    static AudioClip s_absorbArrival;

    // ─────────────────────────────────────────────
    // 鳴らす
    // ─────────────────────────────────────────────

    /// <summary>
    /// 溜めの音。低いうなりが、溜めが進むにつれてゆっくり持ち上がる。
    /// 上がっていくピッチは「これから何かが起きる」の合図なので、下げてはいけない。
    /// </summary>
    public static AudioSource PlayCharge(
        Vector3 worldPosition, float volume = 0.7f, AudioClip overrideClip = null)
    {
        AudioClip clip = overrideClip != null ? overrideClip : EnsureChargeClip();
        return GameSfx.PlayAtPoint(clip, worldPosition, volume);
    }

    /// <summary>
    /// 発動の音 ―― <b>ドレインホールが生成される瞬間</b>。炎が点く音で作ってある。
    /// 渦が「開く」より「燃え上がる」ほうが、前に出た手の先で何かが起きたと分かりやすい。
    /// </summary>
    public static AudioSource PlayRelease(
        Vector3 worldPosition, float volume = 0.9f, AudioClip overrideClip = null)
    {
        AudioClip clip = overrideClip != null ? overrideClip : EnsureReleaseClip();
        return GameSfx.PlayAtPoint(clip, worldPosition, volume);
    }

    /// <summary>
    /// 飲み込んだ音。攻撃が消える瞬間。
    /// 設計文書 §5-4 の方針（足すより敵の音を切る）に従い、短く低く抑えてある。
    /// スロー中に前へ出したいので NoDuck バスへ流す。
    /// </summary>
    public static AudioSource PlayAbsorb(
        Vector3 worldPosition, float volume = 1f, AudioClip overrideClip = null)
    {
        AudioClip clip = overrideClip != null ? overrideClip : EnsureAbsorbClip();
        return GameSfx.PlayAtPoint(clip, worldPosition, volume, 1f, GameSfxBus.NoDuck);
    }

    /// <summary>
    /// 飲み込んだ瞬間に<b>下へ敷く</b>重低音。吸収音そのものではない。
    ///
    /// <b>なぜ別レイヤーにするのか。</b>
    /// クリップ側（吸収.mp3）は「何が起きたか」を伝える役で、
    /// 「どれだけの物を飲んだか」は低域の量でしか出せない。
    /// 1本のクリップに混ぜてしまうと、音を差し替えるたびに重さも作り直しになる。
    /// 別に置いておけば、上の音は自由に取り替えて、体に来る量だけ据え置ける。
    ///
    /// <see cref="PlayAbsorb"/> と同じ NoDuck バスへ流す。
    /// スロー中に前へ出したい音なので、ここで絞られると意味が無い。
    /// </summary>
    public static AudioSource PlayAbsorbSub(
        Vector3 worldPosition, float volume = 0.85f, AudioClip overrideClip = null)
    {
        if (volume <= 0.0001f)
            return null;

        AudioClip clip = overrideClip != null ? overrideClip : EnsureAbsorbSubClip();
        return GameSfx.PlayAtPoint(clip, worldPosition, volume, 1f, GameSfxBus.NoDuck);
    }

    /// <summary>
    /// 飲み込んだ瞬間の<b>頭の一撃</b>。吸収音の 0ms に重ねる。
    ///
    /// <b>なぜ3層目が要るのか。</b>
    /// 「圧倒的」を重低音の量だけで作ろうとすると必ず失敗する。低域は立ち上がりが遅く、
    /// 耳は低い音から<b>いつ起きたか</b>を読み取れない。量は伝わるのに瞬間が伝わらないので、
    /// 大きくすればするほど「重いが鈍い」になっていく。
    /// 0ms に鋭い立ち上がりを1つ置いて初めて、後ろの低域が質量として効く。
    ///
    /// もう一つ、現実的な理由がある。ノート PC やスマホのスピーカーは 60Hz 以下を
    /// 再生できない。重低音一本に賭けると、そういう環境では飲み込んだ瞬間が<b>ほぼ無音</b>になる。
    /// この層は中域なので、どの環境でも必ず鳴る。
    ///
    /// <b>ただしパリィにしてはいけない。</b>
    /// 吸収成立音をそのまま重ねると、耳には弾いた音のほうが先に立って
    /// 「吸ったのに弾いた」に聞こえる（<see cref="PlayerAbsorbSuccessFeedback"/> が
    /// 渦のとき黙るのはこのため）。呼び出し側はピッチを下げて金属感を殺し、
    /// 音量を吸収音より下に置くこと。対等に混ぜるのではなく、頭の一撃としてだけ使う。
    /// </summary>
    public static AudioSource PlayAbsorbSnap(
        Vector3 worldPosition, float volume = 0.55f, float pitch = 0.82f,
        AudioClip overrideClip = null)
    {
        if (volume <= 0.0001f)
            return null;

        AudioClip clip = overrideClip != null ? overrideClip : EnsureAbsorbSnapClip();
        return GameSfx.PlayAtPoint(clip, worldPosition, volume, pitch, GameSfxBus.NoDuck);
    }

    /// <summary>
    /// <b>手元に収まった瞬間（2拍目）</b>。飲み込んだ 0ms ではなく、
    /// 掴んだものが手へ戻りきったところで鳴らす。
    ///
    /// <b>なぜ2拍目に音が要るのか。</b>
    /// 絵は「捕らえた（口）」→ 0.42 秒 →「収まった（手）」の2拍で作ってあるのに、
    /// 音は 0ms の3層だけで終わっていた。<b>目は2拍、耳は1拍</b>。
    /// 締めが無音だと、後半の 0.4 秒が演出として宙に浮く。
    /// 「手応えが足りない」は 0ms が弱いのではなく、ここが空いていることが多い。
    /// 0ms は既に3層で飽和しているので、<b>足すなら時間軸の後ろ</b>。
    ///
    /// <b>1拍目より必ず小さく、短く、上に置く。</b>
    /// 同じ強さで鳴らすと山が2つになって、どちらが本番か分からなくなる。
    /// 帯域も 1拍目（中低域の塊）より上へ逃がすと、同じ音が2回鳴っているのではなく
    /// 「下で起きたことが手元で閉じた」に聞こえる。
    ///
    /// 吸収音と同じ NoDuck バスへ。ここはまだ吸収スローの最中なので、
    /// 通常バスへ流すと絞られて締めが消える。
    /// </summary>
    public static AudioSource PlayAbsorbArrival(
        Vector3 worldPosition, float volume = 0.42f, float pitch = 1f,
        AudioClip overrideClip = null)
    {
        if (volume <= 0.0001f)
            return null;

        AudioClip clip = overrideClip != null ? overrideClip : EnsureAbsorbArrivalClip();
        return GameSfx.PlayAtPoint(clip, worldPosition, volume, pitch, GameSfxBus.NoDuck);
    }

    // ─────────────────────────────────────────────
    // 波形を作る
    // ─────────────────────────────────────────────

    static AudioClip EnsureChargeClip()
    {
        if (s_charge != null)
            return s_charge;

        const float duration = 0.85f;
        int count = Mathf.CeilToInt(SampleRate * duration);
        var data = new float[count];
        var rng = new System.Random(1701);

        for (int i = 0; i < count; i++)
        {
            float t = i / (float)SampleRate;
            float k = t / duration;

            // 基音を 48Hz から 132Hz へ。位相は積分で作る
            // （周波数を直接入れると、周波数が変わるたびに波形が飛んで「プツ」と鳴る）。
            float freq = Mathf.Lerp(48f, 132f, k * k);
            float phase = Mathf.PI * 2f * (48f * t + (132f - 48f) * t * k * k / 3f);

            float body = Mathf.Sin(phase);
            // 5度上を薄く重ねて厚みを出す。
            float fifth = Mathf.Sin(phase * 1.5f) * 0.35f;
            // ざらつき。渦が空気を巻き込んでいる感じ。
            float grain = ((float)rng.NextDouble() * 2f - 1f) * 0.12f * k;

            // 立ち上がりは速く、終わりは切らずに保つ（発動音が上に乗るので）。
            float attack = Mathf.Clamp01(t / 0.09f);
            float env = attack * Mathf.Lerp(0.35f, 1f, k);

            data[i] = (body + fifth + grain) * env * 0.5f;
        }

        s_charge = Build("SkillCastSfx_Charge", data);
        return s_charge;
    }

    /// <summary>
    /// 炎の音。<b>「明るさが時間で下がらない」こと</b>が全て。
    ///
    /// 湿った音（液体が出た音）と炎を分けているのは、音量でも音程でもなく
    /// <b>スペクトル重心が下がるかどうか</b>。ノイズの明るさが落ちていくと、
    /// 耳はそれを「口や管から液体が出た」と解釈する。落ちなければ炎に聞こえる。
    /// この版は重心が 0.65 秒ずっと 4kHz 台で平ら。前の2版はここで落ちていた。
    ///
    /// だから<b>この関数では次を絶対にやらない</b>。
    /// ・カットオフを時間で動かす（下向きのフィルタースイープ＝湿りの正体）
    /// ・下がるサインを重ねる（炎は音程を持たない）
    /// ・低域をゆっくり揺らす（遅い揺れはゴボゴボになる）
    ///
    /// 代わりに「たき火をそのまま置く」構成にする。フィルターの定数は<b>全部固定</b>。
    ///   1) ゴォという低い層（120〜700Hz）―― 炎の重さ。
    ///   2) 燃える空気の層（1.5k〜6kHz）―― 乾いている証拠。
    ///   3) パチパチ ―― 短い<b>広帯域</b>のインパルス。<b>ここが炎の正体</b>。
    ///      サインの粒は「チン」と鳴って鈴になるので、粒の中身は毎サンプル新しいノイズ。
    ///      振幅は3乗分布。ほとんど小さく、たまに大きい ―― これが実際の炎の粒の分布。
    ///
    /// 頭の「ボッ」は独立した一撃を置かず、2) を頭だけ持ち上げて作る。
    /// 別レイヤーで殴ると、炎ではなく「ノイズがひとつ挟まった」に聞こえる。
    ///
    /// なお本番の炎素材が用意できたら、PlayerDrainHoleSkill の
    /// <c>releaseClipOverride</c> に挿すだけでこの合成は使われなくなる。
    /// </summary>
    static AudioClip EnsureReleaseClip()
    {
        if (s_release != null)
            return s_release;

        const float duration = 0.7f;
        int count = Mathf.CeilToInt(SampleRate * duration);
        var data = new float[count];
        var rng = new System.Random(9142);

        // 帯域は固定。上下2つのローパスの差でバンドを切り出す。
        float roarHi = 0f, roarLo = 0f;   // 120〜700Hz
        float hissHi = 0f, hissLo = 0f;   // 1.5k〜6kHz

        // 炎の揺れ。1.0 の周りを速くふらつかせる（遅くするとゴボゴボになる）。
        float roarFlutter = 1f, hissFlutter = 1f;

        // パチパチは8声。声が足りないと粒が上書きされて等間隔に並ぶ。
        var sparkAmp = new float[8];
        var sparkDecay = new float[8];
        int sparkNext = 0;

        for (int i = 0; i < count; i++)
        {
            float t = i / (float)SampleRate;
            float k = t / duration;

            // 層ごとに別のノイズを引く。同じ種を分けると、足したとき元のノイズに
            // 戻ってしまって帯域を分けた意味が消える。
            float n1 = (float)rng.NextDouble() * 2f - 1f;
            float n2 = (float)rng.NextDouble() * 2f - 1f;

            // ── 1) ゴォ。係数は定数。ここを時間で動かした瞬間に湿る。
            roarHi += (n1 - roarHi) * 0.085f;
            roarLo += (roarHi - roarLo) * 0.017f;
            float roar = (roarHi - roarLo) * 3.2f;

            // ── 2) 燃える空気。
            hissHi += (n2 - hissHi) * 0.60f;
            hissLo += (hissHi - hissLo) * 0.20f;
            float hiss = (hissHi - hissLo) * 1.6f;

            roarFlutter += (((float)rng.NextDouble() * 2f - 1f) * 0.4f - (roarFlutter - 1f)) * 0.03f;
            hissFlutter += (((float)rng.NextDouble() * 2f - 1f) * 0.4f - (hissFlutter - 1f)) * 0.05f;
            roar *= roarFlutter;
            hiss *= hissFlutter;

            // ── 3) パチパチ。着火直後を密に。粒ごとに減衰時間もばらす（0.7〜4.7ms）。
            float sparkChance = 0.0065f * Mathf.Lerp(1.6f, 0.7f, k);
            if (rng.NextDouble() < sparkChance)
            {
                float u = (float)rng.NextDouble();
                sparkAmp[sparkNext] = 0.18f + 0.82f * u * u * u;
                sparkDecay[sparkNext] =
                    Mathf.Exp(-1f / (SampleRate * (0.0007f + 0.004f * (float)rng.NextDouble())));
                sparkNext = (sparkNext + 1) & 7;
            }

            float crackle = 0f;
            for (int v = 0; v < 8; v++)
            {
                if (sparkAmp[v] <= 0.0008f)
                    continue;

                // 粒の中身は毎サンプル新しいノイズ＝広帯域のパチッ。
                crackle += ((float)rng.NextDouble() * 2f - 1f) * sparkAmp[v];
                sparkAmp[v] *= sparkDecay[v];
            }

            // 頭の「ボッ」。空気の層を一瞬だけ厚くするだけ。90ms で戻る。
            float whoosh = Mathf.Exp(-11f * t);

            // 尾は 0 まで落とさない。落とすと「一発の噴射」に戻る。
            // 残った分をパチパチが埋めて、燃え続けている感じになる。
            float attack = Mathf.Clamp01(t / 0.006f);
            float env = 0.4f + 0.6f * Mathf.Exp(-3f * k);

            data[i] = (roar * 0.5f + hiss * (0.5f + 0.9f * whoosh) + crackle)
                      * attack * env * 0.62f;
        }

        s_release = Build("SkillCastSfx_Release", data);
        return s_release;
    }

    static AudioClip EnsureAbsorbClip()
    {
        if (s_absorb != null)
            return s_absorb;

        const float duration = 0.5f;
        int count = Mathf.CeilToInt(SampleRate * duration);
        var data = new float[count];

        for (int i = 0; i < count; i++)
        {
            float t = i / (float)SampleRate;
            float k = t / duration;

            // 上がるピッチ＝得た。下げると「奪われた」に聞こえる（StolenSkillStealSfx と同じ理屈）。
            float phase = Mathf.PI * 2f * (90f * t + (420f - 90f) * t * k / 2f);
            float body = Mathf.Sin(phase);
            float sub = Mathf.Sin(phase * 0.5f) * 0.5f;

            // 前半で吸い込み、後半で締める。
            float env = Mathf.Sin(Mathf.PI * Mathf.Clamp01(k)) * Mathf.Exp(-1.4f * k);

            data[i] = (body + sub) * env * 0.45f;
        }

        s_absorb = Build("SkillCastSfx_Absorb", data);
        return s_absorb;
    }

    /// <summary>
    /// 吸収の下に敷く重低音。
    ///
    /// <b>設計の要は3つ。</b>
    ///
    /// 1) <b>頭で落として、あとは伸ばす。</b> 58Hz から 34Hz へ、指数で一気に落ちる。
    ///    等速で下げると「下降音」＝メロディとして聞こえてしまい、
    ///    <see cref="EnsureAbsorbClip"/> の上がるピッチ（＝得た）と喧嘩する。
    ///    頭だけで落としきれば、耳はこれを音程ではなく<b>質量</b>として受け取る。
    ///
    /// 2) <b>倍音を必ず足す。</b> ノート PC やスマホのスピーカーは 60Hz 以下を
    ///    そもそも再生できない。基音だけで作ると、良いヘッドホンでしか存在しない音になる。
    ///    2倍・3倍を薄く重ねておくと、低域が出ない環境でも脳が基音を補完する
    ///    （missing fundamental）ので、どの環境でも「低い」と聞こえる。
    ///
    /// 3) <b>軽く潰す。</b> tanh でピークだけ削ると、同じピーク値のまま平均が上がる。
    ///    音量を上げずに体に来る量だけが増える ―― これが「気持ちいい」の実体。
    ///
    /// 位相は周波数の積分で作る。周波数を直接 sin に入れると、
    /// 値が変わるたびに波形が飛んで「プツ」と鳴る。
    /// </summary>
    static AudioClip EnsureAbsorbSubClip()
    {
        if (s_absorbSub != null)
            return s_absorbSub;

        const float duration = 0.6f;
        const float startHz = 58f;
        const float endHz = 34f;
        const float fallRate = 6f;      // 大きいほど頭で急に落ちる

        int count = Mathf.CeilToInt(SampleRate * duration);
        var data = new float[count];
        var rng = new System.Random(4483);

        // 吸い込む空気。帯域を絞るためのローパス2段。
        float airHi = 0f, airLo = 0f;

        for (int i = 0; i < count; i++)
        {
            float t = i / (float)SampleRate;
            float k = t / duration;

            // freq(t) = start + (end - start) * (1 - e^(-a t)) を積分したもの。
            float phase = Mathf.PI * 2f
                * (startHz * t
                   + (endHz - startHz) * (t - (1f - Mathf.Exp(-fallRate * t)) / fallRate));

            float sub = Mathf.Sin(phase);
            float harmonics = Mathf.Sin(phase * 2f) * 0.30f + Mathf.Sin(phase * 3f) * 0.13f;

            // 空気。輪郭を出すだけなので薄く。
            float n = (float)rng.NextDouble() * 2f - 1f;
            airHi += (n - airHi) * 0.05f;
            airLo += (airHi - airLo) * 0.012f;
            float air = (airHi - airLo) * 2.6f;

            // 立ち上がりは 4ms。ここが鈍いと「掴んだ」ではなく「鳴り始めた」になる。
            float attack = Mathf.Clamp01(t / 0.004f);

            // 尻は 0 で閉じる。低音を途中で切ると必ず「ボツ」と鳴る。
            float env = attack * Mathf.Exp(-3.2f * k) * (1f - k * k);

            float mixed = (sub + harmonics) * env + air * env * 0.35f;

            data[i] = (float)System.Math.Tanh(mixed * 1.6f) * 0.8f;
        }

        s_absorbSub = Build("SkillCastSfx_AbsorbSub", data);
        return s_absorbSub;
    }

    /// <summary>
    /// 頭の一撃の合成版。吸収成立クリップが未設定でも 3 層が成立するようにしておく。
    ///
    /// <b>金属にしないことが全て。</b>
    /// 高い帯域を残すと「キン」＝弾いた音になる。ここが欲しいのは「ドッ」なので、
    /// 帯域は 700Hz〜3.5kHz に閉じて、それより上は作らない。
    ///
    /// 構成は2つだけ。
    ///   1) 帯域を絞ったノイズの一撃 ―― 12ms で消える。<b>いつ起きたか</b>を担当。
    ///   2) 120Hz の短い胴鳴り ―― 40ms。1) と重低音のあいだを繋いで、
    ///      別々の音が2つ鳴っているのではなく<b>1つの衝撃</b>に聞こえるようにする。
    ///
    /// 音程を持たせないのは、上に乗る <see cref="EnsureAbsorbClip"/> が
    /// 上がるピッチ（＝得た）を担当しているため。ここで音程を出すと和音になって、
    /// 打撃ではなく効果音の合奏になる。
    /// </summary>
    static AudioClip EnsureAbsorbSnapClip()
    {
        if (s_absorbSnap != null)
            return s_absorbSnap;

        const float duration = 0.13f;
        int count = Mathf.CeilToInt(SampleRate * duration);
        var data = new float[count];
        var rng = new System.Random(20911);

        // 帯域を切り出すローパス2段。係数は固定 ―― 時間で動かすと湿った音になる
        // （EnsureReleaseClip と同じ理屈）。
        float hi = 0f, lo = 0f;

        for (int i = 0; i < count; i++)
        {
            float t = i / (float)SampleRate;

            float n = (float)rng.NextDouble() * 2f - 1f;
            hi += (n - hi) * 0.42f;          // ~3.5kHz より上を落とす
            lo += (hi - lo) * 0.085f;        // ~700Hz より下を落とす
            float crack = (hi - lo) * 3.4f;

            // 1) 一撃。12ms で消える。ここが「いつ」を決める。
            float crackEnv = Mathf.Exp(-t / 0.012f);

            // 2) 胴鳴り。音程には聞こえない長さ（40ms）に留める。
            float thud = Mathf.Sin(Mathf.PI * 2f * 120f * t) * Mathf.Exp(-t / 0.040f);

            // 立ち上がりは 0.4ms。ここを鈍らせると打撃が「鳴り始め」になる。
            float attack = Mathf.Clamp01(t / 0.0004f);

            float mixed = crack * crackEnv + thud * 0.75f;

            // 軽く潰す。ピークを削って平均を上げると、音量を上げずに体に来る量が増える。
            data[i] = (float)System.Math.Tanh(mixed * 1.5f) * attack * 0.85f;
        }

        s_absorbSnap = Build("SkillCastSfx_AbsorbSnap", data);
        return s_absorbSnap;
    }

    /// <summary>
    /// 2拍目の締めの合成版。<b>「閉じた」であって「得た」ではない。</b>
    ///
    /// <b>音程を動かさない。</b>
    /// 上げると <see cref="EnsureAbsorbClip"/>（＝得た）ともう一度同じことを言うので、
    /// 「2回得た」に聞こえて 1拍目の価値が下がる。
    /// 下げると「奪われた」になる（StolenSkillStealSfx と同じ理屈）。
    /// 収まった感じは音程ではなく<b>減衰の速さ</b>で作る ―― 短く切れる音は、
    /// それだけで「止まった・閉じた」として聞こえる。
    ///
    /// 構成は2つだけ。
    ///   1) 400Hz〜2.2kHz の短いノイズの粒（6ms）―― いつ収まったか。
    ///      金属域（3.5kHz より上）は作らない。残すと「キン」＝弾いた音になる。
    ///   2) 190Hz の短い胴鳴り（42ms）―― 手元の容器。
    ///      1拍目の胴鳴りが 120Hz なので、<b>意図的に上へずらす</b>。
    ///      同じ高さにすると 1拍目のこだまに聞こえて、2拍目として立たない。
    ///
    /// 全体で 0.12 秒。1拍目（吸収音 0.5s ＋ 重低音 0.6s）の半分以下に収めて、
    /// 尻が次の行動に被らないようにする。
    /// </summary>
    static AudioClip EnsureAbsorbArrivalClip()
    {
        if (s_absorbArrival != null)
            return s_absorbArrival;

        const float duration = 0.12f;
        int count = Mathf.CeilToInt(SampleRate * duration);
        var data = new float[count];
        var rng = new System.Random(7734);

        // 帯域を切り出すローパス2段。係数は固定（時間で動かすと湿る）。
        float hi = 0f, lo = 0f;

        for (int i = 0; i < count; i++)
        {
            float t = i / (float)SampleRate;

            float n = (float)rng.NextDouble() * 2f - 1f;
            hi += (n - hi) * 0.28f;          // ~2.2kHz より上を落とす（金属にしない）
            lo += (hi - lo) * 0.050f;        // ~400Hz より下を落とす
            float click = (hi - lo) * 3.6f;

            // 1) 粒。6ms で消える。ここが「いつ収まったか」。
            float clickEnv = Mathf.Exp(-t / 0.006f);

            // 2) 胴鳴り。音程には聞こえない長さ（42ms）に留める。
            float body = Mathf.Sin(Mathf.PI * 2f * 190f * t) * Mathf.Exp(-t / 0.042f);

            // 倍音を薄く。低域の出ないスピーカーでも胴鳴りが残るように。
            float harm = Mathf.Sin(Mathf.PI * 2f * 380f * t) * Mathf.Exp(-t / 0.022f) * 0.22f;

            // 立ち上がりは 0.3ms。鈍らせると「収まった」ではなく「鳴り始めた」になる。
            float attack = Mathf.Clamp01(t / 0.0003f);

            float mixed = click * clickEnv + (body + harm) * 0.70f;

            data[i] = (float)System.Math.Tanh(mixed * 1.35f) * attack * 0.8f;
        }

        s_absorbArrival = Build("SkillCastSfx_AbsorbArrival", data);
        return s_absorbArrival;
    }

    /// <summary>クリップの上限。1.0 まで振らせると波形の頭が潰れて歪む。</summary>
    const float PeakCeiling = 0.9f;

    static AudioClip Build(string name, float[] data)
    {
        // 端で切ると必ず「プツ」と鳴る。頭と尻を短くフェードして閉じる。
        int fade = Mathf.Min(256, data.Length / 4);
        for (int i = 0; i < fade; i++)
        {
            float g = i / (float)fade;
            data[i] *= g;
            data[data.Length - 1 - i] *= g;
        }

        // 正規化。式をいじるたびに振幅が変わるので、
        // 「うっかり 1.0 を超えて歪む」を式ごとに気にしなくて済むようにする。
        float peak = 0f;
        for (int i = 0; i < data.Length; i++)
            peak = Mathf.Max(peak, Mathf.Abs(data[i]));

        if (peak > PeakCeiling && peak > 0.0001f)
        {
            float gain = PeakCeiling / peak;
            for (int i = 0; i < data.Length; i++)
                data[i] *= gain;
        }

        var clip = AudioClip.Create(name, data.Length, 1, SampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
