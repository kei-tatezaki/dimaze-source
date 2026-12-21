using UnityEngine;

/// <summary>
/// 弾が消えるときに、弾自身が出す演出。
///
/// <b>なぜ弾の側に持たせるのか。</b>
/// <see cref="EnemyRangedProjectile"/> は矢もファイアボルトもヘドロも運ぶ共有部品なので、
/// そこに「ヘドロの飛沫」を書くと、弾の種類が増えるたびに共有コードが太っていく。
/// 弾は「消えた」とだけ言い、何を撒くかは載っている演出が決める、という分け方にする。
///
/// 弾は <c>GetComponentInChildren</c> でこれを探すだけなので、
/// 新しい弾を作るときは派生を1枚書いて子に付ければよい。
/// </summary>
public abstract class ProjectileImpactVfx : MonoBehaviour
{
    /// <summary>
    /// 弾が消える瞬間に呼ばれる。
    ///
    /// <b>自分自身は既に破棄されている前提で書くこと。</b>
    /// 呼び出し元はこの直後に弾ごと <c>Destroy</c> するので、
    /// 撒く物は<b>弾の子にしてはいけない</b> ―― 親と一緒に消える。
    /// ワールドに切り離して置くか、専用のルートへ預けること。
    /// </summary>
    /// <param name="point">消えた位置。</param>
    /// <param name="incomingDirection">飛んできた向き（正規化済み）。飛沫を散らす基準。</param>
    public abstract void PlayImpact(Vector3 point, Vector3 incomingDirection);
}
