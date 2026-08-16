#nullable enable
namespace StatKit;

/// <summary>
/// One change to one stat.
/// </summary>
/// <param name="StatName">Caller-defined stat id. This module never interprets it.</param>
/// <param name="Value">
/// The amount. For a percentage modifier this is a fraction — <c>0.15f</c> is +15%, and
/// <c>-0.2f</c> is −20%. Not 15 and not 115.
/// </param>
/// <param name="IsPercentage">
/// True to scale the stat, false to add to it. Flat modifiers are summed into the base
/// <em>before</em> percentages apply, so the two kinds compose predictably.
/// </param>
/// <param name="Source">
/// Who granted it — an item id, a perk id, a status effect. Lets everything from one source
/// be removed together when that source goes away, without the granter having to remember
/// every modifier id it created.
/// </param>
public readonly record struct StatModifier(
    string StatName,
    float Value,
    bool IsPercentage = true,
    string Source = "unknown")
{
    /// <summary>A flat addition: <c>+12 armour</c>.</summary>
    public static StatModifier Flat(string statName, float value, string source = "unknown") =>
        new(statName, value, IsPercentage: false, source);

    /// <summary>A proportional change: <c>Percent("damage", 0.15f)</c> is +15%.</summary>
    public static StatModifier Percent(string statName, float fraction, string source = "unknown") =>
        new(statName, fraction, IsPercentage: true, source);
}

/// <summary>A modifier that expired this tick, reported by <see cref="StatSheet.Tick"/>.</summary>
/// <param name="ModifierId">The id it was added under.</param>
/// <param name="StatName">The stat it affected, so a consumer can refresh just that one.</param>
public readonly record struct ExpiredModifier(string ModifierId, string StatName);
