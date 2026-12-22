# ADR 0015 — A backward playhead rests at its start as `Completed`

**Status**: Accepted
**Date**: 2026-12-22
**Milestone**: M2

## Context

`PlayForward()` / `PlayBackward()` make a tween reversible at any moment, including after it has
finished. That needs an answer to what a tween *is* once it has played back to its start. Until now
it had none: a finite reversed tween stayed `Playing` (or `Delayed`) at playhead 0 forever. It kept
calling its setter every tick, auto-kill never freed it, and an `await` on it never resumed.

`Reverse()` had the mirror problem. The runner skips completed records, so reversing a finished
tween flipped a flag nobody read.

## Decision

A backward playhead with nowhere left to go is finished, exactly like a forward one at the end.

- **Status is `Completed`.** No new enum value. `CompleteAtCycleStart()` already ended there.
- **It rests at playhead 0**, after counting a leading delay back down. The start value is written
  when the playhead leaves the content, so the delay holds it.
- **`OnRewind` fires on arrival; `OnComplete` does not.** `OnRewind` thereby fires once per cycle,
  as `OnStepComplete` does going forward.
- **Auto-kill frees it**, without `OnKill`, as at the end.
- **Awaits resume**, through an internal hook of their own since `OnComplete` stays silent.
- **`PlayForward()` / `PlayBackward()` set an absolute direction** and continue from the current
  playhead. They wake a `Completed` record, resume a `Paused` one (firing `OnPlay` in both cases),
  and do nothing when it already rests at that end.
- **`Reverse()` wakes a `Completed` record too**, turning it around at whichever end it rests on.
- **`Play()` is unchanged**: on a `Completed` record it replays from 0.

An infinite *tween* wraps backward and never rests (ADR 0009). An infinite *sequence* does rest: it
has always clamped at playhead 0 instead of wrapping, and holding there while `Playing` was the same
defect described above.

## Rationale

- **Why not `OnComplete` at the start?** The motivating case is a panel that slides open and shut on
  one tween. Its `OnComplete` means "opened"; firing that when it closes is wrong. `OnRewind` is the
  "closed" event. `CompleteAtCycleStart()` keeps firing both, because there the caller asked for
  completion by name.
- **Why not `Paused`?** `Resume()` would then run a tween that has nowhere to go, `OnPause` would be
  expected, and auto-kill and `await` would still need a special case.
- **Why change `Reverse()`?** Once the start is `Completed`, leaving `Reverse()` alone would have
  broken the second of two `Reverse()` calls, which plays forward again today.

## Consequences

- **Breaking**: a reversed tween or sequence with auto-kill on (the default) is freed at its start,
  where it used to stay alive. Anything meant to go back and forth needs `SetAutoKill(false)`.
- `Completed` no longer implies "at the end values". `TotalProgress` tells the two apart.
- `Complete()` on a record resting at its start is a no-op, as on any `Completed` record; call
  `PlayForward()` first.
- Both new operations are structural, so inside a callback they are deferred to the end of the tick,
  like `Reverse()` and `Restart()`.
