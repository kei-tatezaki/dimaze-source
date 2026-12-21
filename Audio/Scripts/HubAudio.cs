using UnityEngine;

/// <summary>
/// 拠点の音を鳴らす窓口。呼び出し側は 1 行で済むようにする。設計 Docs/Hub_Audio_Design.md §5。
///
/// <para>
/// クリップと音量は <see cref="HubAudioBank"/>（Resources/Hub/HubAudio）にまとまっている。
/// バンクが無い・クリップが刺さっていない場合は<b>黙って何もしない</b>。
/// 音が無いことでゲームが止まってはいけないし、毎フレーム警告を出しても直す助けにならない。
/// </para>
///
/// <para>
/// すべて <see cref="GameSfx"/> 経由。<c>AudioSource.PlayClipAtPoint</c> を直接呼ぶと
/// 出力グループを持たない AudioSource ができ、音量設定にもダッキングにも従わなくなる。
/// </para>
/// </summary>
public static class HubAudio
{
    static HubAudioBank Bank => HubAudioBank.Load();

    // ---- 機械: ポータル（§5-4 の受け渡し）----

    public static void PlayPortalAnchorRelease(Vector3 at) => At(B()?.portalAnchorRelease, at, Vol(b => b.portalVolume));
    public static void PlayPortalConduitTransfer(Vector3 at) => At(B()?.portalConduitTransfer, at, Vol(b => b.portalVolume));
    public static void PlayPortalOpen(Vector3 at) => At(B()?.portalOpen, at, Vol(b => b.portalVolume));

    // ---- 機械: 3つの台。E で開いた瞬間に鳴る「触った手応え」----

    /// <summary>台を調べたときの操作音。売却台＝皿、強化台＝レバー、購買棚＝シュート。</summary>
    public static void PlayStationOperate(GuildShopKind kind, Vector3 at)
    {
        HubAudioBank bank = Bank;
        if (bank == null)
            return;

        AudioClip clip = kind switch
        {
            GuildShopKind.Upgrade => bank.stationLever,
            GuildShopKind.Buy => bank.stationChute,
            _ => bank.stationGear,
        };

        At(clip, at, bank.stationVolume);
    }

    public static void PlayStationGear(Vector3 at) => At(B()?.stationGear, at, Vol(b => b.stationVolume));

    // ---- 取引の成否 ----

    public static void PlaySellConfirm() => TwoD(B()?.sellConfirm, Vol(b => b.tradeVolume));
    public static void PlayUpgradeConfirm() => TwoD(B()?.upgradeConfirm, Vol(b => b.tradeVolume));
    public static void PlayBuyConfirm() => TwoD(B()?.buyConfirm, Vol(b => b.tradeVolume));

    /// <summary>買えない・これ以上増やせない。何度も聞く音なので控えめに。</summary>
    public static void PlayDenied() => TwoD(B()?.denied, Vol(b => b.deniedVolume));

    // ---- UI ----

    public static void PlayPanelOpen() => TwoD(B()?.panelOpen, Vol(b => b.uiVolume));
    public static void PlayPanelClose() => TwoD(B()?.panelClose, Vol(b => b.uiVolume));
    public static void PlayTabSwitch() => TwoD(B()?.tabSwitch, Vol(b => b.uiVolume));
    public static void PlayInteractAvailable() => TwoD(B()?.interactAvailable, Vol(b => b.interactAvailableVolume));

    /// <summary>売却の選択オン／オフ。同じクリップのピッチ違いで上下を作る。</summary>
    public static void PlaySlotToggle(bool on)
    {
        HubAudioBank bank = Bank;
        if (bank == null || bank.slotToggle == null)
            return;

        GameSfx.Play2D(bank.slotToggle, bank.uiVolume, on ? 1f : bank.slotToggleOffPitch);
    }

    // ---- 内部 ----

    static HubAudioBank B() => Bank;

    static float Vol(System.Func<HubAudioBank, float> pick)
    {
        HubAudioBank bank = Bank;
        return bank == null ? 0f : pick(bank);
    }

    static void TwoD(AudioClip clip, float volume)
    {
        if (clip != null)
            GameSfx.Play2D(clip, volume);
    }

    static void At(AudioClip clip, Vector3 position, float volume)
    {
        if (clip != null)
            GameSfx.PlayAtPoint(clip, position, volume);
    }
}
