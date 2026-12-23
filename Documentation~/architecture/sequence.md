# Sequence Design

## Primitives

M1 ships all of these.

All signatures accept builders, never started handles.

- `Append(TweenBuilder<T>)` — at the append cursor, which `Insert` does not move (see [api/sequences.md](../api/sequences.md))
- `Append(SequenceBuilder)` — nested
- `AppendInterval(seconds)`
- `AppendCallback(Action)`
- `Insert(float time, child)` / `Insert(Position, child)` — child is a `TweenBuilder<T>` or `SequenceBuilder`
- `Join(child)` — parallel with most-recently-appended child: child `_start` = previous child's `_start` (same start time, not same end time). If the previous child was itself a `Join`'d child, both share the original appended child's `_start`. Accepts `TweenBuilder<T>` or `SequenceBuilder`.
- `Prepend(child)` / `PrependInterval` / `PrependCallback` — `Prepend` accepts `TweenBuilder<T>` or `SequenceBuilder`
- `AddLabel(string, float)` / `AddLabel(string, Position)`
- `AddPause(float time | Position, Action? onPause = null)` — zero-duration child with `isPause` flag, halts playhead when reached; outermost sequence only
- `Clear(bool labels = false)`
- `SetLoops(int count, LoopType loopType)` — sequence-level looping (ships in phase 1.10 with the `AdvanceTo` boundary walk; loop wrap is a boundary crossing)

There are no alias names (former `Chain`/`Group` were removed in the ADR 0011 consistency pass): one operation, one name.

## Sequence invariants

- A `SequenceBuilder` accepts only unstarted builders. Passing the same builder to two `Append/Insert/Join` calls throws (builder was already consumed by the first).
- `Insert(Position.AtLabel("x"))` where `"x"` is not yet defined: deferred until `Start()`; if still undefined at start, throws.
- `Insert(time: t)` with `t < 0`: throws. The sequence's own delay is the only way to defer.
- `Insert(time: t)` with `t > current duration`: extends the sequence's duration to `t + child.duration`.
- `Start()` on an empty sequence: produces a zero-duration `Sequence` that completes on its first tick (callbacks fire normally). A zero-duration timeline gets one zero-length firing pass over its entries instead of a walk.
- A zero-length child fires when the playhead reaches its position (`next >= Start`), like a callback entry; a child with extent is entered once the playhead is past its start.
- Cycle boundaries are crossed on departure, not on arrival: `SequenceData` remembers which cycle its entries are armed for (`entriesCycle`) and runs the crossing (`OnStepComplete`/`OnRewind`, re-arm or end-state) when a walk starts in a different cycle. Arrival cannot know which way the playhead goes next, and a tick can stop exactly on a boundary.
- Mid-play insertion: a `Sequence` handle's `Insert(...)` accepts new children at any position. If the position is before the playhead, the entry is inserted as finished and will not tick until `Restart`, a loop wrap or a backward pass revisits that range.
- **Cascading auto-kill policy** (`SequenceCancelBehavior`, set via `SequenceBuilder.SetCancelBehavior`):
  - `ContinueOnChildAutoKill` (default): if a child auto-kills, the parent treats it as completed at the current parent-local time and continues. Other children are unaffected.
  - `KillSequenceOnChildAutoKill`: any child auto-kill propagates `Kill(false)` to the parent. The parent's `OnKill` fires; remaining children are killed in turn.
  - The parent does not auto-kill from its own target unless `SetTarget` was called and that target is destroyed.
- **Frozen child duration**: a child's duration (and ease, loops, delay) is captured at append time and frozen. Subsequent changes to the source builder (already invalidated) or to `SetDefaults` cascade do not retroactively update the sequence. Live duration recomputation is out of scope for v1.
- **Storage of heterogeneous children**: `Append/Insert/Join` consume the builder's backing record into a typed `TweenData<T>` slot in `TweenStore`; the sequence stores the slot id and generation plus the child's window in a `SequenceChildEntry`. No boxing of generic structs; the child list is a `SequenceChildEntry[]` sorted by start time.
- Sequence reverse and yoyo follow the rules in [overview.md](overview.md).

## Nesting rules

- A sequence can contain tweens, sequences, callbacks, intervals, labels, and, when it is the outermost one, pauses.
- `AddPause` in a nested sequence throws at `Append/Insert/Join/Prepend`, like `SetLink` and `SetGroup`: a child has no status of its own for a handle to resume. Halting the root instead was considered and left out: the parent would have to stop at the exact pause time through nested loops and backward walks. It can be added later without breaking anyone.
- Children keep one set of captured endpoints, not one per cycle, so a `Restart` loop played backward does not retrace `To`/relative children ([sequences.md](../api/sequences.md#reverse-and-yoyo)). Storing them per cycle would grow with the loop count, without bound on an infinite loop.
- Inserted children get `autoKill = false`. A tween child's `FirstLoop` delay is absorbed into its start time; a nested sequence keeps its delay at the front of its window, and the parent's seeks and backward walks offset into the nested timeline by it.
- A finite looping child's window spans **all** of its cycles: `[start, start + duration × loops]` for a tween (plus `delay × loops` with an `EveryLoop` delay), `[start, start + delay + duration × loops]` for a nested sequence.
- Infinite-loop children (`SetLoops(-1)`) keep the `-1` sentinel internally; sequence duration math treats them as `∞`. The sequence's own duration is the max of finite children's window ends; an infinite child does not extend the sequence's reported `Duration`.
- A child can only have one parent (enforced by single-use builder).
- **Manual phase**: children inherit `UpdatePhase` from their parent sequence. A `Manual` sequence cannot contain `Update`-phase children, and vice versa. Phase mismatch at `Append/Insert` throws.

## Defaults cascade

`SetDefaults(ease, loops, delay)` on a `SequenceBuilder` (no duration — every creation method requires an explicit duration, see ADR 0010) pushes those values into every **subsequently** appended builder that has not explicitly overridden them. Captured at append time, then frozen on the child. Calling `SetDefaults` after `Append/Insert/Join` does **not** retroactively affect already-appended children.

## Label resolution timing

- `SequenceBuilder.Insert(Position.AtLabel("x"))`: resolved at `.Start()`. Unresolved labels at start throw.
- There is no handle-side `AddLabel`: labels live on the builder only, and the handle's mid-play `Insert(time, child)` takes an absolute time.

## String position DSL

Deferred to M4: `Position.Parse("<+0.3")` etc. A single static method, ~30 lines, hooked into existing `Position` shape. Adding it later does not change any other code.
