/// <summary>
/// 何を吸ったか（2026-10-16）。吸った結果（覚えるか・魔力の量）と、二重に吸わないための判定に使う。
/// 以前は攻撃 ID の末尾 "_Cast" で魔法陣かどうかを推し量っていたが、ID の付け方しだいで外れた。
/// </summary>
public enum AbsorbKind
{
    /// <summary>呼び出し側が種類を渡さなかった（古い呼び方）。中身から推し量る。</summary>
    Unknown = 0,
    /// <summary>詠唱中の魔法陣。覚える＋魔力 2 倍。</summary>
    Circle,
    /// <summary>詠唱中の敵の体そのもの。魔法陣と同じ扱い。</summary>
    Body,
    /// <summary>撃たれた弾。</summary>
    Projectile,
    /// <summary>近接の攻撃判定（突進の体当たりなど）。</summary>
    Melee,
    /// <summary>照射ビーム。</summary>
    Beam,
    /// <summary>敵ではないもの（魔法の壁など）。</summary>
    Other,
}
