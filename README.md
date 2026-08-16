# StatKit (Godot C# addon)

Stat modifiers for Godot 4 / C#: add flat and percentage modifiers from named
sources, expire the temporary ones, and fold them onto base values.

Dependency-free, and Godot-free in fact — nothing here has `using Godot`.

## Files

| File | Role |
|------|------|
| `StatModifier.cs` | `StatModifier` (with `Flat`/`Percent` factories) and `ExpiredModifier`. |
| `StatSheet.cs` | `StatSheet` — the live modifier set and the folding maths. |

No `Log.cs`: nothing here logs.

## Install

The repository is private, so whoever installs it needs access to
`repo.billbert.co`.

As a submodule, if you want `git pull` to bring updates:

```bash
git submodule add git@repo.billbert.co:yalt/StatKit.git addons/StatKit
```

Or copy the folder into `res://addons/StatKit/`. There is no build step and no
dependencies, so a plain copy works exactly as well and is easier to edit in
place — which the porting caveats below assume you may want to.

If you already committed the folder inline, `git rm -r --cached addons/StatKit`
first; `git submodule add` refuses a path that is already in the index.

## Setup

No autoload, no scene. Copy/clone to `res://addons/StatKit/`.

Stat names are caller-defined strings. **The sheet holds no stats of its own** —
you keep the base values, it tells you what they become. That inversion is why one
implementation serves players, enemies and equipment instead of needing a
subclass each.

## API

```csharp
using StatKit;

private readonly StatSheet _stats = new();

// Grant.
_stats.Add("sword_dmg", StatModifier.Percent("damage", 0.15f, source: "sword"));
_stats.Add("rage",      StatModifier.Percent("damage", 0.5f, "rage"), durationSeconds: 6f);
_stats.Add("plating",   StatModifier.Flat("armour", 12f, "plating"));

// Read.
float damage = _stats.Compute("damage", BaseDamage);

// Per frame.
foreach (var expired in _stats.Tick(delta))
    EmitSignal(SignalName.StatChanged, expired.StatName);

// When the sword is unequipped.
_stats.RemoveAllFromSource("sword");
```

## Design notes

**Percentages are fractions.** `0.15f` is +15%. Not 15, not 1.15.

**Flat first, then percentage.** Flats are summed into the base, then percentages
apply to the result. `100 base + 10 flat + 50%` is `165`, not `160`.

**Percentages stack additively.** +20% and +30% give ×1.5, not ×1.56. That is the
version a player can do in their head, and it does not explode when a build
stacks six of them.

**A zero-base stat is special-cased, and it matters.** If base plus flats come to
zero, the first percentage modifier *establishes* the value rather than scaling
nothing, and later ones compound onto it. Without this, every percentage modifier
on a stat that starts at zero — lifesteal, a crit chance beginning at nothing —
silently does nothing, which looks exactly like a broken item. Preserved from the
source, which had learned it the hard way.

**Re-adding an id refreshes, it does not stack.** Re-applying the same effect
should extend it, not double it; otherwise any repeating source multiplies itself
without limit. Want stacking? Give each application its own id.

**`Source` is why unequipping works.** `RemoveAllFromSource` means a granter never
has to have remembered every modifier id it created — forgetting one is the
classic route to a permanently buffed player.

**`Tick` allocates nothing when nothing expires**, which is almost every frame,
and reports the stat name alongside the id so a consumer can refresh just that one.

## Porting caveats

Coupling-cut of `Astracide/Scripts/Components/StatManager/` (764 lines, 3 files).

- **The `StatsManager` / `PlayerStatManager` / `EntityStatManager` inheritance was
  dropped.** The base was `abstract partial class : Node` with four abstract
  members (`Initialize`, `RecomputeAllStats`, `GetBaseStat`, `SetComputedStat`)
  that each subclass filled in for its own stat vocabulary. Inverting it — the
  caller supplies base values to `Compute` — removes the need for subclasses
  entirely, and with them the 546 lines of the two concrete ones.
- **`[Export] Health` and `[Export] Resonance` were left behind.** The base class
  held direct references to two of the game's components purely so subclasses
  could reach them. Nothing in the folding logic used them.
- **`[Signal] TempModifierAdded` / `TempModifierRemoved` → `Tick`'s return value.**
  A non-`Node` cannot emit Godot signals; returning what expired lets the caller
  emit its own, and carries the stat name so it can refresh precisely.
- **`_Process` → `Tick(delta)`.** The caller owns the frame loop.
- **The `PlayerStatType` overload was dropped.** `AddStatModifier(id, PlayerStatType, …)`
  existed for backward compatibility and called `.ToString()` on the enum. Stat
  names are strings here; call `.ToString()` yourself if you have an enum.
- **`ComputeStat` was `protected virtual`; `Compute` is public.** It was the most
  valuable thing in the file and could not be tested without a subclass.
- **`RemoveStatModifier` on an unknown id silently did nothing; `Remove` returns
  a bool.** Same for `RemoveAllFromSource`, which now returns a count.

## Provenance

Extracted from `Astracide/Scripts/Components/StatManager/`. The catalog rated this
B4 and flagged the player/entity inheritance split as "the interesting decision",
suggesting composition and a supplied stat schema instead. That is what this is:
the split existed because the base class could not know the vocabulary, and
handing base values in at fold time removes the reason for it.
