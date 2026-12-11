#nullable enable
using System;
using System.Collections.Generic;

namespace StatKit;

/// <summary>
/// A live set of stat modifiers: add them, expire them, and fold them onto base values.
/// </summary>
/// <remarks>
/// Pure and node-free. It holds no stats of its own — you keep the base values, it tells you
/// what they become. That inversion is what makes the folding rules testable and what lets one
/// implementation serve players, enemies and equipment instead of needing a subclass each.
/// <para>
/// Not thread-safe, and not intended to be: drive it from your frame loop.
/// </para>
/// </remarks>
public sealed class StatSheet
{
    /// <summary>Creates one. The first kit object in a process prints the liveness marker.</summary>
    public StatSheet() => KitLive.Announce();

    private readonly Dictionary<string, StatModifier> _modifiers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, float> _remaining = new(StringComparer.Ordinal);

    /// <summary>Modifiers currently applied, permanent and temporary together.</summary>
    public int Count => _modifiers.Count;

    /// <summary>Of those, how many will expire on their own.</summary>
    public int TemporaryCount => _remaining.Count;

    public bool Has(string modifierId) => _modifiers.ContainsKey(modifierId);

    public IReadOnlyDictionary<string, StatModifier> Modifiers => _modifiers;

    /// <summary>
    /// Adds a modifier under <paramref name="modifierId"/>.
    /// </summary>
    /// <param name="durationSeconds">
    /// Positive for a temporary modifier; zero or negative for a permanent one.
    /// </param>
    /// <returns>
    /// True if it was added. False if that id was already present — in which case a positive
    /// duration <b>refreshes</b> the existing one instead.
    /// </returns>
    /// <remarks>
    /// Refresh-not-stack is deliberate. Re-applying the same effect should extend it, not
    /// double it; a system that stacked here would let any repeating source multiply itself
    /// without limit. If you want stacking, give each application its own id.
    /// </remarks>
    public bool Add(string modifierId, StatModifier modifier, float durationSeconds = -1f)
    {
        if (string.IsNullOrEmpty(modifierId)) throw new ArgumentException("modifier id required", nameof(modifierId));

        if (_modifiers.ContainsKey(modifierId))
        {
            if (durationSeconds > 0f && _remaining.ContainsKey(modifierId))
                _remaining[modifierId] = durationSeconds;
            return false;
        }

        _modifiers[modifierId] = modifier;
        if (durationSeconds > 0f) _remaining[modifierId] = durationSeconds;
        return true;
    }

    public bool Remove(string modifierId)
    {
        _remaining.Remove(modifierId);
        return _modifiers.Remove(modifierId);
    }

    /// <summary>
    /// Removes everything granted by one source. Returns how many went.
    /// </summary>
    /// <remarks>
    /// The reason <see cref="StatModifier.Source"/> exists: when an item is unequipped or a
    /// perk is lost, the granter should not have to have remembered every modifier id it
    /// created. Forgetting one is the classic way a player ends up permanently buffed.
    /// </remarks>
    public int RemoveAllFromSource(string source)
    {
        List<string>? doomed = null;
        foreach (var pair in _modifiers)
        {
            if (!string.Equals(pair.Value.Source, source, StringComparison.Ordinal)) continue;
            doomed ??= new List<string>();
            doomed.Add(pair.Key);
        }

        if (doomed is null) return 0;
        foreach (var id in doomed) Remove(id);
        return doomed.Count;
    }

    /// <summary>Drops every modifier, temporary and permanent.</summary>
    public void Clear()
    {
        _modifiers.Clear();
        _remaining.Clear();
    }

    /// <summary>
    /// Advances temporary modifiers and removes any that ran out.
    /// </summary>
    /// <returns>
    /// What expired this tick, so a consumer can emit signals or refresh only the affected
    /// stats. Empty — and allocation-free — when nothing expired, which is almost every frame.
    /// </returns>
    public IReadOnlyList<ExpiredModifier> Tick(double delta)
    {
        if (_remaining.Count == 0) return Array.Empty<ExpiredModifier>();

        List<string>? expired = null;
        // Snapshot the keys: the loop writes back into the dictionary it is walking.
        foreach (var id in new List<string>(_remaining.Keys))
        {
            var left = _remaining[id] - (float)delta;
            if (left > 0f)
            {
                _remaining[id] = left;
                continue;
            }
            expired ??= new List<string>();
            expired.Add(id);
        }

        if (expired is null) return Array.Empty<ExpiredModifier>();

        var result = new List<ExpiredModifier>(expired.Count);
        foreach (var id in expired)
        {
            // Report the stat name before removing, or the caller cannot tell what to refresh.
            if (_modifiers.TryGetValue(id, out var modifier))
                result.Add(new ExpiredModifier(id, modifier.StatName));
            Remove(id);
        }
        return result;
    }

    /// <summary>
    /// Folds every modifier for one stat onto its base value.
    /// </summary>
    /// <remarks>
    /// Flat modifiers are summed into the base first, then percentages apply <b>additively
    /// with each other and multiplicatively against the result</b> — +20% and +30% give ×1.5,
    /// not ×1.56. Additive percentages are the version players can do in their heads, and they
    /// do not explode when a build stacks six of them.
    /// <para>
    /// A stat whose base and flat total come to zero is special-cased: the first percentage
    /// modifier <em>establishes</em> the value rather than scaling nothing, and later ones
    /// compound onto it. Without that, every percentage modifier on a zero-base stat — life
    /// steal, a crit chance that starts at nothing — silently does nothing at all, which looks
    /// exactly like a broken item.
    /// </para>
    /// </remarks>
    public float Compute(string statName, float baseValue)
    {
        var flat = 0f;
        var percentSum = 0f;
        var percentCount = 0;

        foreach (var modifier in _modifiers.Values)
        {
            if (!string.Equals(modifier.StatName, statName, StringComparison.Ordinal)) continue;
            if (modifier.IsPercentage)
            {
                percentSum += modifier.Value;
                percentCount++;
            }
            else
            {
                flat += modifier.Value;
            }
        }

        var result = baseValue + flat;

        if (percentCount == 0) return result;

        if (result == 0f)
        {
            // Zero base: the first percentage establishes a value, the rest compound on it.
            var established = 0f;
            foreach (var modifier in _modifiers.Values)
            {
                if (!string.Equals(modifier.StatName, statName, StringComparison.Ordinal)) continue;
                if (!modifier.IsPercentage) continue;
                established = established == 0f
                    ? modifier.Value
                    : established + established * modifier.Value;
            }
            return established;
        }

        return result * (1f + percentSum);
    }

    /// <summary>Folds a whole set of base stats at once. Keys are stat names.</summary>
    public Dictionary<string, float> ComputeAll(IReadOnlyDictionary<string, float> baseStats)
    {
        if (baseStats is null) throw new ArgumentNullException(nameof(baseStats));

        var computed = new Dictionary<string, float>(baseStats.Count, StringComparer.Ordinal);
        foreach (var pair in baseStats)
            computed[pair.Key] = Compute(pair.Key, pair.Value);
        return computed;
    }
}
