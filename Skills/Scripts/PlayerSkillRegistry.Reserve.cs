using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// スキルの控え（2026-10-08）。
///
/// - 戦闘で撃てるのはホイール4枠（<c>learned</c>）だけ。控えはためておく場所
/// - 吸ったスキル: ホイールに同じものがあれば積み増し → 控えに同じものがあれば控えで積み増し
///   → ホイールに空きがあれば置く → 控えに空きがあれば控えへ → どちらも満杯なら入れ替え画面（今までどおり）
/// - スキルパネルで 控え ⇄ ホイール、ホイール ⇄ ホイール を入れ替える（ドラッグ／ボタン）
/// - セーブは今までのリスト（skillIds / stocks / infinites）の 5 個目以降に控えを続けて書く
/// </summary>
public partial class PlayerSkillRegistry
{
    public const int DefaultReserveCapacity = 8;

    [Tooltip("控えに置けるスキルの種類数")]
    [SerializeField, Min(0)] int reserveCapacity = DefaultReserveCapacity;

    struct ReserveEntry
    {
        public PlayerSkillDefinition skill;
        public int stock;
        public bool infinite;
    }

    readonly List<ReserveEntry> _reserve = new List<ReserveEntry>();

    public int ReserveCapacity => SpellEaterMinimalRules.NoSkillReserve ? 0 : Mathf.Max(0, reserveCapacity);   // 最小版は控え無し（2026-11-12）
    public int ReserveCount => _reserve.Count;
    public bool IsReserveFull => _reserve.Count >= ReserveCapacity;

    public PlayerSkillDefinition GetReserveSkillAt(int index) =>
        index >= 0 && index < _reserve.Count ? _reserve[index].skill : null;

    public int GetReserveStockAt(int index)
    {
        if (index < 0 || index >= _reserve.Count || _reserve[index].skill == null)
            return 0;
        // 魔力制（2026-10-16）: 今の魔力であと何回撃てるか。
        return _reserve[index].infinite ? _reserve[index].stock : ManaUnitsFor(_reserve[index].skill);
    }

    public bool IsReserveInfinite(int index) =>
        index >= 0 && index < _reserve.Count && _reserve[index].infinite;

    public int FindReserveIndexBySkillId(string skillId)
    {
        if (string.IsNullOrEmpty(skillId))
            return -1;

        for (int i = 0; i < _reserve.Count; i++)
        {
            if (_reserve[i].skill != null && _reserve[i].skill.skillId == skillId)
                return i;
        }

        return -1;
    }

    /// <summary>控えに入れる。同じスキルがあれば積み増し。満杯で新しいスキルなら false。</summary>
    public bool TryAddToReserve(PlayerSkillDefinition skill, int amount)
    {
        if (skill == null || !skill.HasValidId || amount <= 0)
            return false;

        int index = FindReserveIndexBySkillId(skill.skillId);
        if (index >= 0)
        {
            ReserveEntry e = _reserve[index];
            e.stock = (int)Math.Min((long)e.stock + amount, MaxStockPerSlot);
            _reserve[index] = e;
            SkillsChanged?.Invoke();
            return true;
        }

        if (IsReserveFull)
            return false;

        _reserve.Add(new ReserveEntry { skill = skill, stock = Math.Min(amount, MaxStockPerSlot) });
        SkillsChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// 控えのスキルをホイールの枠へ。枠にスキルがあれば、それは控えの同じ位置へ入れ替わる。
    /// 選択中の枠に入れたら、そのまま撃てる。
    /// </summary>
    public bool EquipFromReserve(int reserveIndex, int wheelSlot)
    {
        if (reserveIndex < 0 || reserveIndex >= _reserve.Count || wheelSlot < 0 || wheelSlot >= 4)
            return false;

        ReserveEntry incoming = _reserve[reserveIndex];
        if (incoming.skill == null)
            return false;

        PlayerSkillDefinition outgoing = learned[wheelSlot];
        if (outgoing != null)
        {
            _reserve[reserveIndex] = new ReserveEntry
            {
                skill = outgoing,
                stock = stockCounts[wheelSlot],
                infinite = infiniteFlags[wheelSlot],
            };
        }
        else
        {
            _reserve.RemoveAt(reserveIndex);
        }

        learned[wheelSlot] = incoming.skill;
        stockCounts[wheelSlot] = incoming.stock;
        infiniteFlags[wheelSlot] = incoming.infinite;

        if (learned[wheelSelectedIndex] == null || outgoing == null && GetOccupiedWheelCount() == 1)
        {
            wheelSelectedIndex = wheelSlot;
            wheelVisualStep = wheelSlot & 3;
        }

        AfterWheelEdited();
        return true;
    }

    /// <summary>ホイールの枠を控えへ戻す。控えが満杯なら false。</summary>
    public bool UnequipToReserve(int wheelSlot, int insertAt = -1)
    {
        if (wheelSlot < 0 || wheelSlot >= 4 || learned[wheelSlot] == null || IsReserveFull)
            return false;

        var entry = new ReserveEntry
        {
            skill = learned[wheelSlot],
            stock = stockCounts[wheelSlot],
            infinite = infiniteFlags[wheelSlot],
        };

        if (insertAt < 0 || insertAt > _reserve.Count)
            _reserve.Add(entry);
        else
            _reserve.Insert(insertAt, entry);

        learned[wheelSlot] = null;
        stockCounts[wheelSlot] = 0;
        infiniteFlags[wheelSlot] = false;

        AfterWheelEdited();
        return true;
    }

    /// <summary>ホイールの枠どうしを入れ替える（空き枠への移動も）。選んでいたスキルは選んだまま。</summary>
    public bool SwapWheelSlots(int a, int b)
    {
        if (a == b || a < 0 || a >= 4 || b < 0 || b >= 4)
            return false;
        if (learned[a] == null && learned[b] == null)
            return false;

        PlayerSkillDefinition selected = learned[wheelSelectedIndex];

        (learned[a], learned[b]) = (learned[b], learned[a]);
        (stockCounts[a], stockCounts[b]) = (stockCounts[b], stockCounts[a]);
        (infiniteFlags[a], infiniteFlags[b]) = (infiniteFlags[b], infiniteFlags[a]);

        if (selected != null)
        {
            int follow = selected == learned[a] ? a : selected == learned[b] ? b : wheelSelectedIndex;
            wheelSelectedIndex = follow;
            wheelVisualStep = follow & 3;
        }

        AfterWheelEdited();
        return true;
    }

    /// <summary>控えの並びを入れ替える（ドラッグで控えの中を動かしたとき）。</summary>
    public bool MoveReserve(int from, int to)
    {
        if (from < 0 || from >= _reserve.Count)
            return false;

        to = Mathf.Clamp(to, 0, _reserve.Count - 1);
        if (from == to)
            return false;

        ReserveEntry e = _reserve[from];
        _reserve.RemoveAt(from);
        _reserve.Insert(to, e);
        SkillsChanged?.Invoke();
        return true;
    }

    /// <summary>控えの 2 つを入れ替える（マイクラ風の置き方で、控えのスキルの上に置いたとき）。</summary>
    public bool SwapReserve(int a, int b)
    {
        if (a == b || a < 0 || b < 0 || a >= _reserve.Count || b >= _reserve.Count)
            return false;

        (_reserve[a], _reserve[b]) = (_reserve[b], _reserve[a]);
        SkillsChanged?.Invoke();
        return true;
    }

    int GetOccupiedWheelCount()
    {
        int n = 0;
        for (int i = 0; i < 4; i++)
            if (learned[i] != null)
                n++;
        return n;
    }

    void AfterWheelEdited()
    {
        EnsureSelectedSlotOccupied();
        SyncWheelToSlot1();
        SkillsChanged?.Invoke();
    }

    void ClearReserve() => _reserve.Clear();

    void AppendReserveTo(List<string> skillIds, List<int> stocks, List<bool> infinites)
    {
        for (int i = 0; i < _reserve.Count; i++)
        {
            ReserveEntry e = _reserve[i];
            skillIds?.Add(e.skill != null && e.skill.HasValidId ? e.skill.skillId : "");
            stocks?.Add(e.stock);
            infinites?.Add(e.infinite);
        }
    }

    void RestoreReserveFrom(IReadOnlyList<string> skillIds, IReadOnlyList<int> stocks, IReadOnlyList<bool> infinites, int wheelCount)
    {
        _reserve.Clear();
        if (skillIds == null)
            return;

        for (int i = wheelCount; i < skillIds.Count; i++)
        {
            PlayerSkillDefinition def = PlayerSkillDefinitionLookup.FindBySkillId(skillIds[i]);
            if (def == null)
                continue;

            int stock = stocks != null && i < stocks.Count ? stocks[i] : 1;
            bool inf = infinites != null && i < infinites.Count && infinites[i];
            if (stock <= 0 && !inf)
                continue;

            _reserve.Add(new ReserveEntry { skill = def, stock = stock, infinite = inf });
        }
    }
}
