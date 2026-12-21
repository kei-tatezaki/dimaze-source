using System;
using UnityEngine;

/// <summary>
/// 背骨（spine）の向き（体の根から見た回転）を、クリップの時間 0〜1 ごとに持つ曲線。
///
/// 上半身だけでスキルを流すとき、背骨は下半身の姿勢（走りの前傾・胴のひねり）を受け継いでしまう。
/// 全身で流したときの背骨の向きをここに覚えておき、実行時にその向きへ戻す ―― ひねりも前傾も、本来の詠唱の姿勢になる。
/// 値はエディタのメニュー『RogueAI/Skills/上半身のひねり補正を測り直す』で測る。
/// </summary>
[Serializable]
public class UpperBodyPoseCurve
{
    public AnimationCurve x = new AnimationCurve();
    public AnimationCurve y = new AnimationCurve();
    public AnimationCurve z = new AnimationCurve();
    public AnimationCurve w = new AnimationCurve();

    public bool IsValid => w != null && w.length > 0;

    /// <summary>時間 t01 での、体の根から見た背骨の回転。</summary>
    public Quaternion Evaluate(float t01)
    {
        var q = new Quaternion(x.Evaluate(t01), y.Evaluate(t01), z.Evaluate(t01), w.Evaluate(t01));
        float magnitude = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
        if (magnitude < 1e-5f)
            return Quaternion.identity;

        // 曲線の間を補間すると長さが 1 からずれるので、正規化して回転に戻す。
        return new Quaternion(q.x / magnitude, q.y / magnitude, q.z / magnitude, q.w / magnitude);
    }
}
