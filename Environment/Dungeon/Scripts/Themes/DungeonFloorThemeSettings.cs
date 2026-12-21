using UnityEngine;

/// <summary>
/// 層の性格の数字と部品（2026-10-15）。<c>Resources/Dungeon/DungeonFloorThemeSettings</c> に 1 つ置く。
/// 使うのは <see cref="DungeonFloorThemePlacer"/>。
/// </summary>
[CreateAssetMenu(menuName = "DIMAZE/ダンジョン/層の性格の設定", fileName = "DungeonFloorThemeSettings")]
public sealed class DungeonFloorThemeSettings : ScriptableObject
{
    [Header("魔法仕掛けの層: 床の魔法陣の罠")]
    public MagicCircleStyle sigilStyle;
    [Tooltip("罠の魔法陣を吸うと手に入る技。")]
    public PlayerSkillDefinition sigilStolenSkill;
    public GameObject sigilEruptVfx;
    [Tooltip("1 部屋に置く数（最小〜最大）。")]
    public Vector2Int sigilsPerRoom = new Vector2Int(2, 4);
    [Min(2f)] public float sigilSpacing = 4.5f;

    [Header("魔法仕掛けの層: 設置罠（2026-10-18）")]
    [Tooltip("ON: 新しい設置罠（爆裂の柱・麻痺・スイッチの陣・糸）を置く。OFF: 前の火球の魔法陣の罠。")]
    public bool useInstalledTraps = true;
    public MagicCircleStyle flameCircleStyle;
    public GameObject flamePillarVfx;
    [Tooltip("炎の柱に焼かれたプレイヤーの体から上がる煙の絵（2026-10-19）。空なら煙なし。")]
    public Texture2D scorchSmokeTexture;
    [Min(1f)] public float flameFloorLength = 5f;
    [Min(1.5f)] public float flameWallMaxLength = 7f;
    public MagicCircleStyle paralysisCircleStyle;
    public MagicCircleStyle switchCircleStyle;
    [Tooltip("スイッチの陣を吸うと覚える技。")]
    public PlayerSkillDefinition switchSkill;
    [Min(2f)] public float trapSpacing = 3.6f;
    [Header("設置罠の音（空なら鳴らさない）")]
    public AudioClip flameTelegraphClip;
    public AudioClip flameEruptClip;
    public AudioClip switchTriggerClip;
    public AudioClip wireSnapClip;
    [Range(0f, 1f)] public float trapWireCorridorChance = 0.6f;

    [Header("魔法仕掛けの層: 敵（2026-10-18）")]
    [Tooltip("ON: 普通の敵を出さず、徘徊する敵だけにする（鍵の待ち伏せは別）。")]
    public bool riggedOnlyRoamers = true;
    public GameObject roamerPrefab;
    [Min(0)] public int roamerCount = 3;

    [Header("魔法仕掛けの層: 祭壇の鍵を取ったときの待ち伏せ")]
    public GameObject[] ambushEnemies;
    [Min(1)] public int ambushCount = 3;
    [Min(2f)] public float ambushRadius = 6.5f;
    [Min(0.3f)] public float ambushTelegraphSeconds = 1.5f;

    [Header("待ち伏せ: 敵が出てくるゲート（2026-10-16）")]
    [Tooltip("敵が出てくるゲートの見た目。空なら上りゲートと同じもの（ボス部屋の設定 → Resources/Dungeon/FloorAscendGate）。")]
    public GameObject ambushGatePrefab;
    [Tooltip("ゲートの直径の下限（m）。実際は出てくる敵の背丈に合わせて広げる。")]
    [Min(1f)] public float ambushGateMinDiameter = 2.6f;
    [Tooltip("ゲートの直径の上限（m）。")]
    [Min(1f)] public float ambushGateMaxDiameter = 5.5f;
    [Tooltip("ゲートが無から開き切るまで（秒）。予兆の秒数より長いときは予兆の秒数に縮める。")]
    [Min(0.1f)] public float ambushGateOpenSeconds = 0.8f;
    [Tooltip("ゲートが閉じ切るまで（秒）。")]
    [Min(0.1f)] public float ambushGateCloseSeconds = 0.55f;
    [Tooltip("ゲートを 1 つずつずらして開く間隔（秒）。0 で一斉。")]
    [Min(0f)] public float ambushGateStaggerSeconds = 0.15f;
    [Tooltip("ゲートから歩み出る速さ（m/s）。")]
    [Min(0.3f)] public float ambushEmergeSpeed = 2.2f;
    [Range(0f, 1f)] public float ambushGateVolume = 0.6f;

    [Header("祭壇の鍵: 部屋の封鎖とケーブル（2026-10-16）")]
    [Tooltip("鍵を取ったら、祭壇の部屋の出入口を全部魔法壁で塞ぐ。待ち伏せを全滅させると解ける。")]
    public bool altarLockdown = true;
    [Tooltip("祭壇から出入口へ走るケーブルの材質（加算の粒子マテリアル）。空なら実行時に作る。")]
    public Material altarCableMaterial;
    [ColorUsage(true, true)] public Color cableColor = new Color(0.45f, 1.6f, 2.6f, 1f);
    [Min(0.02f)] public float cableWidth = 0.11f;
    [Tooltip("ケーブルが祭壇から出入口まで伸び切るまで（秒）。伸び切った所で魔法壁が立つ。")]
    [Min(0.05f)] public float cableGrowSeconds = 0.55f;
    [Tooltip("ケーブルの上を光の粒が流れる速さ（m/s）。")]
    [Min(0f)] public float cableFlowSpeed = 3.5f;

    [Header("祭壇の鍵の光（加算の粒子マテリアル）")]
    public Material altarSparkMaterial;
    public Material altarStarMaterial;
    public Material altarGlowMaterial;

    [Header("静寂の層: 番人")]
    public GameObject wardenPrefab;
    [Tooltip("番人の第 2 段階で床を打った瞬間に出す（砂煙・衝撃の輪など）。空なら跳び攻撃の着地のものを使う。")]
    public GameObject[] wardenPhaseTwoSlamVfx;
    [Tooltip("番人が首元を掴んだ瞬間の音（布を掴む音など）。")]
    public AudioClip[] wardenGrabCatchSfx;
    [Tooltip("持ち上げられてもがく間の音（布の擦れなど）。")]
    public AudioClip[] wardenGrabStruggleSfx;
    [Tooltip("番人の魔法（檻）で立てる魔法壁。空なら檻を使わない。")]
    public MagicWall wardenSpellWallPrefab;
    [Tooltip("番人が溜めて撃つ火球の呪文モジュール（Spell_WardenFireBall）。空なら火球を使わない。")]
    public GameObject wardenSpellFireModule;
    [Tooltip("番人の火球を吸ったときに奪える技。")]
    public PlayerSkillDefinition wardenSpellFireSkill;
    [Tooltip("檻の予兆：壁が立つ場所に出す薄い壁（M_MagicWall）。空なら予兆の壁は出ない。")]
    public Material wardenSpellWallPreviewMaterial;
    [Tooltip("檻を詠唱し始めた瞬間の音。")]
    public AudioClip wardenSpellCageCastSfx;
}
