using UnityEngine;

/// <summary>
/// プレイヤー剣：振り抜き音と空振り音。
///
/// この2つは別物。
///   ・振り抜き音（whoosh）= 攻撃を始めた瞬間。当たっても当たらなくても鳴る
///   ・空振り音（miss）    = 判定窓が閉じて誰にも当たらなかったときだけ
/// 元は同じフラグを共有していて、開始時に鳴らした時点で空振り側が永久に潰れていた。
/// </summary>
[System.Serializable]
public class PlayerSwordMissSfx
{
    [Tooltip("振り抜き音の既定クリップ。swingVariants が空のときに使う。")]
    public AudioClip clip;

    [Tooltip("振り抜き音のバリエーション。1本きりだと連打で耳につくので複数入れる。")]
    public AudioClip[] swingVariants;

    [Range(0f, 1f)]
    public float volume = 0.75f;

    [Tooltip("誰にも当たらなかったときだけ、振り抜き音に重ねて鳴らす音。"
        + " 空なら何も鳴らさない（＝従来どおり振り抜き音だけ）。")]
    public AudioClip[] missOnlyClips;

    [Tooltip("空振り音の音量。振り抜き音より小さくする。")]
    [Range(0f, 1f)]
    public float missOnlyVolume = 0.45f;

    [Range(0.85f, 1.15f)]
    public float pitchMin = 0.94f;

    [Range(0.85f, 1.15f)]
    public float pitchMax = 1.06f;

    [Tooltip("空振り専用。ヒット音とは別の AudioSource を指定してください。")]
    public AudioSource audioSource;
}

/// <summary>プレイヤー剣：ヒット時の SE（Inspector でクリップを割り当て）。</summary>
[System.Serializable]
public class PlayerSwordHitSfx
{
    [Tooltip("敵にダメージが入ったとき")]
    public AudioClip clip;

    [Tooltip("ヒット時にランダムで選ぶ追加クリップ")]
    public AudioClip[] clipVariants;

    [Header("段別（肉のレイヤー）")]
    [Tooltip("1段目のヒット音。空なら clip / clipVariants にフォールバックする。")]
    public AudioClip[] stage1Clips;

    [Tooltip("2段目のヒット音。")]
    public AudioClip[] stage2Clips;

    [Tooltip("3段目（フィニッシャー）のヒット音。重い素材を入れる。")]
    public AudioClip[] stage3Clips;

    [Header("刃のレイヤー（重ねて鳴らす）")]
    [Tooltip("肉の音に重ねる金属音。厚みが出る。空なら1レイヤーのまま。")]
    public AudioClip[] bladeLayerClips;

    [Range(0f, 1f)]
    [Tooltip("刃レイヤーの音量。肉より小さくする。")]
    public float bladeLayerVolume = 0.45f;

    [Range(0f, 1f)]
    [Tooltip("3段目のときの刃レイヤー音量。")]
    public float bladeLayerFinisherVolume = 0.6f;

    [Tooltip("刃・衝撃レイヤーを何秒で切るか。長い素材の尾が肉の音に被って濁るのを防ぐ。")]
    [Range(0.1f, 1f)] public float layerTrimSeconds = 0.25f;

    [Header("衝撃のレイヤー（重ねて鳴らす・低音の厚み）")]
    [Tooltip("肉・刃に重ねる重い打撃音。素手の殴り音のような手応えを剣にも足す。空なら無し。")]
    public AudioClip[] impactLayerClips;

    [Tooltip("衝撃レイヤーの音量（1・2・3段目）。フィニッシャーほど重くする。")]
    public float[] impactLayerVolumeByStage = new float[] { 0.35f, 0.5f, 0.8f };

    [Tooltip("衝撃レイヤーのピッチ（低いほど重い）。")]
    [Range(0.6f, 1.2f)] public float impactLayerPitch = 1f;

    [Range(0f, 1f)]
    public float volume = 0.82f;
    [Range(1f, 4f)]
    [Tooltip("剣の命中音の素材は音圧が低い（素手の約1/3）ので、再生時に掛ける増幅。")]
    public float loudnessGain = 1.8f;

    [Range(0f, 1f)]
    [Tooltip("0=2D（左右にも距離にも振らない） / 1=完全な3D。命中音は報酬の音なので0が基本。")]
    public float spatialBlend = 0f;


    [Tooltip("ヒット専用。空振り音とは別の AudioSource を指定してください。")]
    public AudioSource audioSource;

    [Range(0.85f, 1.15f)]
    public float pitchMin = 0.92f;

    [Range(0.85f, 1.15f)]
    public float pitchMax = 1.08f;

    /// <summary>段別クリップがあればそこから、無ければ既定へフォールバックして1本選ぶ。</summary>
    public AudioClip PickFleshClipForStage(int comboStageIndex)
    {
        AudioClip[] table = comboStageIndex >= 2 ? stage3Clips
            : comboStageIndex == 1 ? stage2Clips
            : stage1Clips;

        if (table != null && table.Length > 0)
        {
            AudioClip picked = table[Random.Range(0, table.Length)];
            if (picked != null)
            {
                return picked;
            }
        }

        return CombatOneShotAudio.PickRandom(clip, clipVariants);
    }

    public AudioClip PickImpactLayerClip()
    {
        if (impactLayerClips == null || impactLayerClips.Length == 0) return null;
        return impactLayerClips[Random.Range(0, impactLayerClips.Length)];
    }

    public float ImpactLayerVolume(int comboStageIndex)
    {
        if (impactLayerVolumeByStage == null || impactLayerVolumeByStage.Length == 0) return 0.5f;
        return impactLayerVolumeByStage[Mathf.Clamp(comboStageIndex, 0, impactLayerVolumeByStage.Length - 1)];
    }

    public AudioClip PickBladeLayerClip()
    {
        if (bladeLayerClips == null || bladeLayerClips.Length == 0)
        {
            return null;
        }

        return bladeLayerClips[Random.Range(0, bladeLayerClips.Length)];
    }
}

/// <summary>プレイヤー素手：コンボ段ごとのヒット SE（1→2→3 段目の順）。</summary>
[System.Serializable]
public class PlayerPunchHitSfx
{
    [Tooltip("1段目・2段目・3段目のヒット音")]
    public AudioClip[] comboHitClips = new AudioClip[3];

    [Range(0f, 1f)]
    public float volume = 0.82f;

    [Tooltip("ヒット専用。空ならワールド位置で再生。")]
    public AudioSource audioSource;

    [Range(0.85f, 1.15f)]
    public float pitchMin = 0.96f;

    [Range(0.85f, 1.15f)]
    public float pitchMax = 1.04f;

    public bool HasClips =>
        comboHitClips != null && comboHitClips.Length > 0 && comboHitClips[0] != null;

    public AudioClip GetClipForComboStage(int comboStageIndex)
    {
        if (comboHitClips == null || comboHitClips.Length == 0)
            return null;

        int index = Mathf.Clamp(comboStageIndex, 0, comboHitClips.Length - 1);
        return comboHitClips[index];
    }
}
