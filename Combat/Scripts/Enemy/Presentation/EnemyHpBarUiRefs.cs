using UnityEngine;

/// <summary>
/// <see cref="EnemyHPBar"/> プレハブ内の UI 参照置き場。
///
/// 以前は敵の頭上に出す Lv 表示（LvText）への参照を持っていたが、
/// レベル表示は廃止したので参照ごと削除した（2026-08-23）。
/// 現在このコンポーネントは何も保持していない。
///
/// クラス自体は残してある。15 体の敵プレハブに付いたままなので、
/// 先に削除すると Missing Script になるため。
/// 不要になったら「各プレハブから本コンポーネントを外す → このファイルを削除」の順で消すこと。
/// </summary>
[DisallowMultipleComponent]
public class EnemyHpBarUiRefs : MonoBehaviour
{
}
