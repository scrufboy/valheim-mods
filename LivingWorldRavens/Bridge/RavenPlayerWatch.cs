using System;
using System.Collections.Generic;
using System.Linq;

namespace LwcRavens;

internal sealed class RavenPlayerWatch
{
    private const float EquipmentJournalInterval = 15f;
    private readonly Dictionary<ZDOID, PlayerState> states = new();

    private sealed class PlayerState
    {
        internal string Key = "";
        internal bool InBed;
        internal int[] Slots = Array.Empty<int>();
        internal float NextEquipmentRecord;
    }

    public (bool BedChanged, bool GearChanged) Sample(ZDOID avatar, string key, bool inBed, int[] slots, float now)
    {
        if (!states.TryGetValue(avatar, out var state) || state.Key != key)
        {
            states[avatar] = new PlayerState { Key = key, InBed = inBed, Slots = slots };
            return default;
        }

        bool bedChanged = state.InBed != inBed;
        state.InBed = inBed;
        bool gearChanged = now >= state.NextEquipmentRecord && !state.Slots.SequenceEqual(slots);
        if (gearChanged)
        {
            state.Slots = slots;
            state.NextEquipmentRecord = now + EquipmentJournalInterval;
        }
        return (bedChanged, gearChanged);
    }

    public void Retain(ISet<ZDOID> online)
    {
        foreach (var avatar in states.Keys.Where(avatar => !online.Contains(avatar)).ToArray())
            states.Remove(avatar);
    }

    public void Clear() => states.Clear();
}
