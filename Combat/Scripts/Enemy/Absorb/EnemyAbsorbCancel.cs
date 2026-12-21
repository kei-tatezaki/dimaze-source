using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 吸収（＝スキル奪取）されたとき、その攻撃をどう畳むか。
/// 攻撃コンポーネントごとにインスペクタで選ぶ。
/// </summary>
public enum EnemyAbsorbCancelMode
{
    /// <summary>中断しない。吸収されても攻撃はそのまま最後まで流れる。</summary>
    None = 0,

    /// <summary>攻撃コルーチンごと打ち切る。単発の突進・詠唱・振りはこれ。</summary>
    CancelWholeAttack = 1,

    /// <summary>
    /// 吸収された「その1発」だけを消す。攻撃そのものは続行する。
    /// 広範囲に降る炎の雨のような多段技で、全部消えないようにするためのモード。
    /// </summary>
    CancelDodgedInstanceOnly = 2,
}

/// <summary>吸収が成立した攻撃の情報。奪取判定の後に配られる。</summary>
public readonly struct EnemyAbsorbCancelInfo
{
    public EnemyAbsorbCancelInfo(Transform dealerRoot, string attackId, Component threatSource)
    {
        DealerRoot = dealerRoot;
        AttackId = attackId;
        ThreatSource = threatSource;
    }

    /// <summary>吸収された攻撃を出した敵のルート。</summary>
    public readonly Transform DealerRoot;

    /// <summary>吸収された攻撃の attackId（近接など不明なら null）。</summary>
    public readonly string AttackId;

    /// <summary>
    /// 実際に吸収された脅威の本体（<see cref="EnemyRangedProjectile"/> か
    /// <see cref="MeleeDamageHitbox"/>）。「1発だけ消す」に使う。
    /// </summary>
    public readonly Component ThreatSource;
}

/// <summary>
/// 吸収されたときに攻撃を畳む側。敵の CombatAI が実装する。
/// 実装側は「今その攻撃中か」を自分で確かめてから畳むこと。
/// </summary>
public interface IEnemyAbsorbCancelReceiver
{
    void OnPlayerAbsorbedMyAttack(in EnemyAbsorbCancelInfo info);
}

/// <summary>
/// 吸収成立を、吸収された敵の <see cref="IEnemyAbsorbCancelReceiver"/> へ配る。
///
/// 呼ぶ順番が重要。スキル奪取（<see cref="PlayerSkillAbsorbSteal"/>）は
/// 敵の <see cref="EnemySkillRewardOnDeath.ActiveAttackId"/> を読むので、
/// 攻撃を中断して ID が消える前に奪取を済ませる必要がある。
/// そのため <see cref="Bind"/> は必ず奪取側の購読より後に呼ぶ。
/// </summary>
public static class EnemyAbsorbCancelDispatcher
{
    static readonly List<IEnemyAbsorbCancelReceiver> _receivers = new();
    static bool _bound;

    public static bool EnableDebugLog { get; set; }

    public static void Bind()
    {
        // 既に購読済みでも一度外して付け直す。
        // マルチキャストの呼び出し順＝購読順なので、常に「奪取のあと」に置く。
        PlayerAbsorbState.OnAbsorbSuccessWithDealer -= OnAbsorbSuccess;
        PlayerAbsorbState.OnAbsorbSuccessWithDealer += OnAbsorbSuccess;
        _bound = true;
    }

    public static void Unbind()
    {
        PlayerAbsorbState.OnAbsorbSuccessWithDealer -= OnAbsorbSuccess;
        _bound = false;
    }

    public static bool IsBound => _bound;

    static void OnAbsorbSuccess(Transform dealer) =>
        Dispatch(
            dealer,
            PlayerAbsorbState.LastAbsorbStealAttackId,
            PlayerAbsorbState.LastAbsorbThreatSource);

    public static void Dispatch(Transform dealer, string attackId, Component threatSource)
    {
        if (dealer == null)
            return;

        // .root はダンジョン／部屋の親（複数の敵のコンテナ）になり得るので使わない。
        Transform root = EnemyAbsorbCancelUtility.ResolveSingleEnemyRoot(dealer);

        // 敵 1 体に絞れず、部屋やダンジョンの親（敵を何体も抱えた入れ物）のままなら配らない。
        // 配ると 1 体を吸っただけで全員の攻撃が中断され、「？」が出る（2026-10-16）。
        if (root.GetComponentsInChildren<EnemyCombatVitality>(true).Length > 1)
        {
            Debug.LogWarning($"[AbsorbCancel] 敵 1 体に絞れなかったので中断を配らない: {root.name}", root);
            return;
        }

        _receivers.Clear();
        root.GetComponentsInChildren(true, _receivers);
        if (_receivers.Count == 0)
        {
            if (EnableDebugLog)
            {
                Debug.Log(
                    $"[AbsorbCancel] 受け手なし: {root.name} " +
                    $"（CombatAI が IEnemyAbsorbCancelReceiver を実装していない）");
            }

            return;
        }

        var info = new EnemyAbsorbCancelInfo(root, attackId, threatSource);
        for (int i = 0; i < _receivers.Count; i++)
        {
            IEnemyAbsorbCancelReceiver receiver = _receivers[i];
            if (receiver == null)
                continue;

            // 1体が例外を出しても、他の受け手と以降の演出を止めない。
            try
            {
                receiver.OnPlayerAbsorbedMyAttack(in info);
            }
            catch (System.Exception e)
            {
                Debug.LogException(e, root);
            }
        }

        _receivers.Clear();
    }
}

/// <summary>吸収キャンセルの共通処理。</summary>
public static class EnemyAbsorbCancelUtility
{
    /// <summary>
    /// 吸収された「その1発」だけを消す。
    /// 弾なら弾を消し、近接判定ならヒット窓を閉じる。
    /// 攻撃コルーチン自体には触らないので、多段技は次弾から続行する。
    /// </summary>
    public static bool CancelDodgedInstance(in EnemyAbsorbCancelInfo info)
    {
        Component source = info.ThreatSource;
        if (source == null)
            return false;

        if (source is EnemyRangedProjectile projectile)
        {
            projectile.DespawnForAbsorb();
            return true;
        }

        if (source is MeleeDamageHitbox hitbox)
        {
            // 無敵が切れたあとに同じ振りで当たり直すのを防ぐ。
            hitbox.EndMeleeHitWindow();
            return true;
        }

        return false;
    }

    /// <summary>中断できたことを相手側の絵で見せる（頭上の「？」）。</summary>
    public static void ShowConfusedMark(Transform enemyRoot) =>
        EnemyConfusedMark.Show(enemyRoot);

    /// <summary>
    /// 吸収された敵「1体ぶん」の本体を返す。
    ///
    /// <b><c>Transform.root</c> は使わないこと。</b>スポーナーは敵を部屋・ダンジョンの親の下に
    /// 入れるので、root は複数の敵をまとめたコンテナになる。そこから GetComponentsInChildren すると、
    /// 1体を吸っただけで部屋じゅうの敵の詠唱が畳まれ、奪取の窓（ActiveAttackId）まで消える。
    ///
    /// 受け手（CombatAI）は全プレハブで EnemyCombatVitality / Health と同じ GameObject に付いているので、
    /// そこを本体とみなす（<see cref="EnemyDimGlitch"/> と同じ解決の仕方）。
    /// </summary>
    public static Transform ResolveSingleEnemyRoot(Transform from)
    {
        if (from == null)
            return null;

        // 決め方は CombatRoot に一本化（2026-10-16）。敵でなければ渡されたものをそのまま返す。
        Transform enemy = CombatRoot.EnemyBodyOrNull(from);
        return enemy != null ? enemy : from;
    }
}
