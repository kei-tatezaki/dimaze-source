using UnityEngine;

/// <summary>
/// 「この技を当てられたら一撃で倒れる」印。
///
/// 奪ったものが鍵になる、を一番はっきり見せる形。見張りに付けて、
/// 見張りから奪える光線（<see cref="FireLaserBeamSkillEffect"/>）の baneKey と揃える。
///
/// 技の側が当てる直前に <see cref="IsBaneFor"/> を見て、真なら残り HP ぶんを防御無視で入れる。
/// 印を付けた敵が増えても、技の側は何も変えなくてよい。
/// </summary>
[DisallowMultipleComponent]
public sealed class SkillBaneTarget : MonoBehaviour
{
    [Tooltip("この鍵を持つ技で一撃になる。技の側（スキル効果アセット）の baneKey と同じ文字列にする。")]
    [SerializeField] string baneKey = "WatcherLaser";

    public string BaneKey => baneKey;

    /// <summary>この Health の持ち主が、baneKey の技で一撃になるか。</summary>
    public static bool IsBaneFor(Health health, string key)
    {
        if (health == null || string.IsNullOrEmpty(key))
            return false;

        SkillBaneTarget bane = health.GetComponent<SkillBaneTarget>();
        if (bane == null)
            bane = health.GetComponentInParent<SkillBaneTarget>();

        return bane != null
            && bane.isActiveAndEnabled
            && string.Equals(bane.baneKey, key, System.StringComparison.Ordinal);
    }
}
