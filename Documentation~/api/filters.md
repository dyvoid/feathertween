# Filters and Bulk Operations

Static methods on `FT` for finding or terminating groups of tweens.

```csharp
FT.Kill(target);                    // by target (object); complete: true jumps to end values first
FT.Kill(target, complete: true);
FT.KillAll();                       // also takes complete
FT.PauseAll();
FT.ResumeAll();
FT.IsTweening(target);
```

`Kill(target)` resolves through a target-indexed multimap maintained on `Start` / `Kill` / `Recycle`. It is O(k) where k is the number of tweens owned by that target. `Free()` is an O(1) swap-remove from the active list via a slot→index map.

Targets are matched by reference. Strings, enums and other value types match by value, so `SetTarget("ui")` works as a tag; a class that overrides `Equals` (any `record`) still matches only as the same instance, because tweening its fields changes its hash.

`KillAll`/`PauseAll`/`ResumeAll` operate on root tweens only; children follow their parent sequence's state.

`ResumeAll` resumes every paused root, including ones you paused individually. To pause part of the game and leave the rest alone, use a [group](builders.md#setgroup--pausing-part-of-the-game).
