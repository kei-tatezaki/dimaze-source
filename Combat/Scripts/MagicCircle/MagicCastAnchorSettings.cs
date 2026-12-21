using UnityEngine;

/// <summary>
/// 魔法を出す位置（魔法陣の位置）の設定。<b>プレイヤーと敵で共通</b>。
/// Resources フォルダの「MagicCastAnchorSettings」を実行時に読む（<see cref="MagicCastAnchor"/>）。
/// </summary>
[CreateAssetMenu(fileName = "MagicCastAnchorSettings", menuName = "Combat/Magic Cast Anchor Settings")]
public sealed class MagicCastAnchorSettings : ScriptableObject
{
    [Tooltip("体から見た魔法陣の位置（メートル）。右 +x・上 +y・前 +z。体の向き（水平の回転）にだけ付いていく。\n\n"
        + "既定は左肩の上（左 0.45・高さ 1.85・前 0.25）。プレイヤーは右肩越しのカメラなので、左肩の上なら画面中央の照準にかからない。"
        + "敵は正面から見るので、頭の横の高さに出て体に隠れない。")]
    public Vector3 localOffset = new Vector3(-0.45f, 1.85f, 0.25f);
}
