using UnityEngine;

/// <summary>
/// 渦の見た目を、<b>ボーンを動かし終わった後</b>にもう一度合わせ直す。
///
/// <b>なぜ要るのか。</b>
/// <see cref="PlayerDrainHoleSkill"/> は実行順 60 で走る（入力を回避コントローラより
/// 先に読む必要があるため）。渦の配置もそこで行っていた。
/// ところが腕を狙いへ向けるのはその<b>後</b>にいる。
///
///   60 … 渦をワールド座標へ配置
///   90 … <see cref="DrainHoleUpperBodyAim"/> が胸を回す
///   95 … <see cref="DrainHoleArmAim"/> が上腕を回す（最大95度）
///
/// 渦は手の子オブジェクトなので、60 で置いた後に 90・95 で腕が回ると、
/// <b>その回転ぶん丸ごと引きずられる</b>。腕が大きく振れるほど渦は手から離れ、
/// 振られた方向へ飛んでいるように見える ――
/// 「手から離れている」「判定は前なのに絵は横へ飛ぶ」の正体がこれ。
///
/// 判定側は castRotation という<b>ボーンと無関係な値</b>で置かれるので影響を受けない。
/// だから判定だけが真っ直ぐ前に出る、という食い違いになる。
///
/// ここで 96（腕の後、判定の 100 より前）に置き直せば、
/// 最終的な手の位置を見てから渦を合わせられる。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(96)]
public sealed class DrainHoleVisualLateSync : MonoBehaviour
{
    PlayerDrainHoleSkill skill;

    void Awake()
    {
        if (skill == null)
            skill = GetComponent<PlayerDrainHoleSkill>();

        if (skill == null)
        {
            Debug.LogWarning(
                $"[{nameof(DrainHoleVisualLateSync)}] {name}: "
                + $"同じ GameObject に {nameof(PlayerDrainHoleSkill)} がありません。", this);
        }
    }

    void LateUpdate()
    {
        // 腕と胸を動かし終わった今の姿勢で、渦を置き直す。
        skill?.SyncVisualAfterBones();
    }
}
