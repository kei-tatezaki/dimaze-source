using UnityEngine;

[System.Serializable]
public class SoulEquipmentPart
{
    [Tooltip("この部位の見た目を有効にするか")]
    public bool isEnabled;

    [Tooltip("このパーツをスポーンさせる物理的なソケット（空のオブジェクト）の場所")]
    public SoulEquipSlot targetSocket;

    [Tooltip("見た目のプレハブ")]
    public GameObject visualPrefab;

    [Tooltip("ボーンからのローカル座標のズレ")]
    public Vector3 localPositionOffset = Vector3.zero;

    [Tooltip("ボーンからのローカル回転のズレ")]
    public Vector3 localRotationOffset = Vector3.zero;

    [Tooltip("最終的な見た目のスケール（親ボーンのスケールを打ち消した上で適用されます）")]
    public Vector3 visualScale = new Vector3(0.01f, 0.01f, 0.01f);
}

/// <summary>
/// 魂（ソウル）ごとの装備データを管理するScriptableObject。
/// 自動設定などは一切なく、リストに追加したパーツがそのまま装備されます。
/// </summary>
[CreateAssetMenu(fileName = "SoulData_", menuName = "Items/Soul Data")]
public class SoulData : ScriptableObject
{
    public string soulId;
    public string soulName;
    [Tooltip("UI一覧で表示するアイコン（敵の3Dアイコン等）")]
    public Sprite soulIcon;

    [Header("頭に装備した時に追加されるパーツリスト")]
    public SoulEquipmentPart[] headParts;
    [Tooltip("頭に装備した時に付与されるスキル")]
    public PlayerSkillDefinition headSkill;

    [Header("胴体に装備した時に追加されるパーツリスト")]
    public SoulEquipmentPart[] chestParts;
    [Tooltip("胴体に装備した時に付与されるスキル")]
    public PlayerSkillDefinition chestSkill;

    [Header("腕に装備した時に追加されるパーツリスト")]
    public SoulEquipmentPart[] armParts;
    [Tooltip("腕に装備した時に付与されるスキル")]
    public PlayerSkillDefinition armSkill;

    [Header("下半身に装備した時に追加されるパーツリスト")]
    public SoulEquipmentPart[] waistParts;
    [Tooltip("下半身に装備した時に付与されるスキル")]
    public PlayerSkillDefinition waistSkill;
}
