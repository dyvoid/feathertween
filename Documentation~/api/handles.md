# Handles and Control Surface

`.Start()` returns an immutable struct handle: `Tween` or `Sequence`. Handles carry an `id` and a `generation`. Operations on a stale handle (generation mismatch) no-op safely, so a forgotten handle never mutates a recycled tween.

## `Tween` handle

```csharp
public readonly struct Tween : IEquatable<Tween>
{
    public TweenStatus Status { get; }
    public bool IsAlive { get; }
    public float TotalProgress { get; }   // across all loops [0,1]; infinite: within current cycle
    public float Duration { get; }        // one cycle in seconds, excluding delays

    public void Play();    // unpause if paused; restart from 0 if completed; no-op if playing
    public void Pause();
    public void Resume();
    public void PlayForward();   // absolute direction, from the current playhead
    public void PlayBackward();  // ditto; also turns a completed one around
    public void Reverse();       // flips the current direction
    public void Restart();
    public void Seek(float time, bool fireCallbacks = false);  // preserves play/pause state
    public void SetTimeScale(float scale);
    public void SetRemainingCycles(int cycles);  // in-progress cycle counts as the first; 0 clamps to 1, negative = forever (throws on a zero-duration tween)
    public void CompleteAtCycleEnd();     // stop at the next forward cycle boundary, on the end value
    public void CompleteAtCycleStart();   // stop on a backward/reversed crossing (the cycle-0 start counts), on the start value
    public void Kill(bool complete = false);
    public void Complete();

    // Late-subscription callbacks (completion-shaped only); no-ops on a dead handle
    public Tween OnComplete(Action cb);          // multicast (appends)
    public Tween OnKill(Action cb);              // multicast
    public Tween OnStepComplete(Action cb);      // multicast

    public TweenAwaiter GetAwaiter();               // await tween
    public Awaitable WaitForCompletion();           // compose / AsUniTask()
    public TweenYieldInstruction ToYieldInstruction(); // coroutines
}
```

For the full callback model, including builder-side callbacks and capture discipline, see [callbacks.md](callbacks.md).

## `Sequence` handle

```csharp
public readonly struct Sequence : IEquatable<Sequence>
{
    public TweenStatus Status { get; }
    public bool IsAlive { get; }
    public float TotalProgress { get; }   // across all loops [0,1]; infinite: within current cycle
    public float Duration { get; }        // one cycle in seconds, excluding the initial delay

    public void Play();
    public void Pause();
    public void Resume();
    public void PlayForward();   // absolute direction, from the current playhead
    public void PlayBackward();  // ditto; also turns a completed one around
    public void Reverse();       // flips the current direction
    public void Restart();
    public void Seek(float time, bool fireCallbacks = false);
    public void SetTimeScale(float scale);
    public void SetRemainingCycles(int cycles);  // in-progress cycle counts as the first; 0 clamps to 1, negative = forever
    public void CompleteAtCycleEnd();     // stop at the next forward cycle boundary, on the end state
    public void CompleteAtCycleStart();   // stop on a backward/reversed crossing (the cycle-0 start counts), on the start state
    public void Kill(bool complete = false);
    public void Complete();

    // Mid-play modification
    public void Insert<T>(float time, TweenBuilder<T> child);

    // Late-subscription callbacks; no-ops on a dead handle
    public Sequence OnComplete(Action cb);       // multicast
    public Sequence OnKill(Action cb);           // multicast
    public Sequence OnStepComplete(Action cb);   // multicast

    public TweenAwaiter GetAwaiter();               // await sequence
    public Awaitable WaitForCompletion();           // compose / AsUniTask()
    public TweenYieldInstruction ToYieldInstruction(); // coroutines
}
```

## Status enum

```csharp
public enum TweenStatus
{
    Delayed,      // in delay phase, no value updates yet
    Playing,      // actively interpolating
    Paused,       // mid-flight, paused
    Completed,    // finished: at the end, or at the start when playing backward (if !autoKill, stays here)
    Cancelled,    // killed before completion
    Disposed,     // recycled, handle is stale
}
```

There is no `Scheduled` state. A tween only exists as a `Tween` handle after `.Start()`, at which point it is either `Delayed` or `Playing` on the next tick.

## Control surface notes

- `Play()` on a completed tween restarts from 0.
- **`PlayForward()` / `PlayBackward()`** set an absolute direction and continue from the current playhead, so calling one twice changes nothing. They resume a paused tween, turn a completed one around (both fire `OnPlay`), and do nothing when it already rests at that end. For a panel that can turn around at any moment:

  ```csharp
  var slide = FT.FromTo(v => SetOffset(v), 0f, 1f, 0.3f)
      .SetAutoKill(false)            // or it is freed at the first end it reaches
      .OnComplete(OnOpened)
      .OnRewind(OnClosed)
      .Start();

  slide.PlayBackward();              // close, from wherever it is
  slide.PlayForward();               // open again
  ```
- **Resting at the start** ([ADR 0015](../adr/0015-resting-at-the-start.md)): a tween or sequence that plays back to its start becomes `Completed` there. It fires `OnRewind`, not `OnComplete`; auto-kill frees it and an `await` resumes. `TotalProgress` tells the two ends apart. An infinite tween wraps instead (ADR 0009); an infinite sequence rests.
- **`Reverse()`** flips the direction mid-flight and leaves a paused tween paused. On a completed one it turns around from the end it rests on.
- `Seek` preserves the current `Status`; a paused tween stays paused.
- **Late subscriptions on a dead handle are no-ops**: `OnComplete`/`OnKill`/`OnStepComplete` on a dead `Tween`/`Sequence` do nothing. A dead handle cannot know whether its record completed or was killed, so firing either callback would be a guess; "OnComplete fires only on actual completion" and "OnKill fires only on actual kills" hold unconditionally.
- **`Complete()` syncs the playhead**: on a non-autokill tween, a later `Seek` starts from the completed position (`TotalProgress` reads 1 after `Complete()`).
- **Reverse through delay**: the initial delay is part of the timeline. A reversed tween/sequence writes its start value on leaving the content, counts the delay back down (`Delayed`), then rests at playhead 0. `PlayForward()` from there replays the delay. Infinite tweens never rest: they wrap backward per ADR 0009 — a `FirstLoop` delay sits before cycle 0 and is not re-entered by the wrap, while an `EveryLoop` delay lives inside the cycle slot and is passed through backward.
- `SetTimeScale` rejects negative values with `ArgumentOutOfRangeException`, in every build — nothing silently clamps ([conventions](../guides/conventions.md)). Direction is owned by `PlayForward()`, `PlayBackward()` and `Reverse()`.
- Engine-wide time control lives on the static class:

```csharp
FT.GlobalTimeScale = 0.5f;                       // all phases (property; setter throws on negative)
FT.SetTimeScale(UpdatePhase phase, float scale); // one phase (e.g. slow gameplay, keep UI)
FT.SetTimeScale(object group, float scale);      // everything started with SetGroup(group); 0 freezes it
FT.ManualTick(double deltaTime);                 // advances the Manual phase only; scales apply
```

The `Manual` phase ticks only through `FT.ManualTick` (global — there is no per-tween `Tick`). Tweens on destroyed targets in a stopped manual phase are not auto-killed: keep ticking, or kill explicitly.

Root scale is engine-side and distinct from Unity `Time.timeScale`; `ignoreTimeScale` opts a tween out of Unity's scale only.

## Lifecycle and firing matrix

Valid status transitions:

| From → To  | Trigger                                          |
|------------|--------------------------------------------------|
| Created → Delayed   | `.Start()` with non-zero delay         |
| Created → Playing   | `.Start()` with no delay               |
| Delayed → Playing   | delay elapses                          |
| Playing → Paused    | `Pause()`                              |
| Paused  → Playing   | `Resume()` / `Play()` / `PlayForward()` / `PlayBackward()` |
| Playing → Completed | natural end (forward) reached, no remaining loops |
| Playing/Delayed → Completed | start reached playing backward (finite tweens, all sequences) |
| Completed → Playing/Delayed | `PlayForward()` / `PlayBackward()` / `Reverse()`, from the current playhead |
| Completed → Playing | `Restart()` / `Play()` after complete (resets `_localTime` to 0, resumes playing) |
| Paused → Playing    | `Restart()` — resets `_localTime` to 0 and begins playing |
| Playing/Delayed → Paused | linked object disabled, under a `PauseOn…`/`RestartOnEnable` `LinkBehavior` (fires `OnPause`) |
| Paused → Playing    | linked object re-enabled, under `PauseOnDisableResumeOnEnable` (fires `OnPlay`) |
| any non-terminal → Playing | linked object re-enabled, under `RestartOnEnable` — same reset as `Restart()` |
| Delayed → Playing   | `Restart()` — reapplies the full delay, then plays |
| any non-terminal → Cancelled | `Kill(false)`                 |
| any non-terminal → Completed | `Kill(true)` / `Complete()`   |
| Completed → Disposed | `Kill(any)` — tween is at its terminal value; `complete` arg is ignored |
| Completed or Cancelled → Disposed | `autoKill` triggers, or pool recycles |

`Seek` and `SetTimeScale` do not transition status, and neither does `Reverse` unless the record is `Completed`; they mutate `_localTime` / direction / scale within the current status.

A zero-duration tween completes on the first tick after `.Start()`. `OnStart`, `OnUpdate(1f)`, `OnComplete` fire in order. A negative duration throws at the creation call (`FT.To`/`From`/`FromTo`).

`Kill(complete: true)` on a sequence walks the playhead to the end, ticking children with callbacks firing normally, then disposes. `Kill(false)` disposes immediately; only `OnKill` fires (per child, in registration order).

`Kill(complete: true)` on an infinite loop completes the current iteration (advances to the next loop boundary) then disposes. Callbacks fire as if the loop had ended naturally at that boundary.

`Kill` on an already-`Completed` tween (autoKill = false) transitions to `Disposed` regardless of the `complete` argument. The tween is already at a terminal value; no callbacks fire.

### OnComplete vs OnKill firing matrix

| Event                                  | OnStepComplete | OnComplete | OnKill |
|----------------------------------------|:--------------:|:----------:|:------:|
| Natural completion, autoKill on        | per loop end   | yes        | no     |
| Natural completion, autoKill off       | per loop end   | yes        | no     |
| Resting at the start, autoKill on or off (`OnRewind` fires) | no | no | no  |
| `CompleteAtCycleStart()` reached (`OnRewind` fires) | no | yes | no     |
| `Complete()`                           | remaining loops| yes        | no     |
| `Kill(true)`                           | remaining loops| yes        | no     |
| `Kill(false)`                          | no             | no         | yes    |
| Auto-kill (`UnityEngine.Object` dies)  | no             | no         | yes    |
| `SetLink` kill (linked object destroyed, or disabled under `KillOnDisable`) | no | no | yes |
| Auto-kill or `SetLink` kill on an already-completed record | no | no   | no     |
| Setter exception + `CancelOnError`     | no             | no         | yes    |
| Setter exception, safe mode, no `CancelOnError` (logged) | no | no    | no     |

An `await` on the handle resumes on **every** row above, including the last one. It is registered on
`OnComplete` and on an internal disposal hook fired by the store when a record is freed, rather than
on `OnKill` — which is exactly why the no/no/no row still resumes it. See
[`awaiters.md`](awaiters.md) and [ADR 0013](../adr/0013-awaitables-without-dependencies.md).

### Reentrancy

Structural mutation invoked from inside a callback (`Kill`, `Complete`, sequence `Insert`, `Restart`, `Reverse`, `PlayForward`, `PlayBackward` on another tween or self) is **deferred** to a per-tick command buffer drained at the end of the tick. Outside a tick (your own code calls `Complete()`, `Kill()` or `Seek(…, true)` and a callback fires from it) the buffer drains when that outermost call is done, never in the middle of it. Setter calls remain synchronous so values written in callbacks land in the same frame. `Pause`, `Resume`, `Play`, `Seek` and `SetTimeScale` are not structural and also run synchronously. Reading state (`Status`, `TotalProgress`, etc.) inside a callback is allowed and reflects current state.

Starting a new tween from a callback is immediate and safe: the runner steps a snapshot of the active list taken before the tick, so the new tween first steps on the next tick. Ticking itself is not reentrant: `FT.ManualTick` called from inside a callback, setter or getter throws `InvalidOperationException` instead of corrupting the tick or handle call in progress.

`Seek` from a callback of the tween or sequence being stepped replaces that step: nothing else of it is rendered or fired, and playback continues from the sought position.

`AppendCallback` and `AddPause` callbacks are callbacks like any other: the same deferral applies.

Setters and getters are not callbacks: they run outside the deferral scope, so a structural call made from one applies immediately. Keep them to value reads and writes. A setter that kills or completes its own tween, or the sequence the tween plays in, ends the step there: `OnKill` or `OnComplete` is the last thing that fires. The one exception is `Sequence.Insert` into the sequence being walked, which waits like it does from a callback.

With safe mode off, an exception leaves through the call that ran the tick. It costs that tick, not the engine: records already killed or completed are still freed, deferred commands still run once, and the next tick proceeds.

## Seek

`Seek(time, fireCallbacks = false)`:

- **`fireCallbacks = false` (default)**: jumps the playhead to the target time and renders a single sample at that position. Intermediate loops are not simulated. `AppendCallback` and `AddPause` between current and target time do not fire.
- **`fireCallbacks = true`**: walks loop boundaries between current and target time, in temporal order (forward seek issues `OnStepComplete` per crossed boundary; backward seek issues `OnRewind`). `AppendCallback` and `AddPause` are crossed in order; `AddPause` halts the seek at the pause and leaves the playhead there.
- **From-snap**: backward seek past `child._start` re-arms `_snapPending`, so a subsequent forward crossing snaps again. A `From` child reads its end value again too, unless the target still holds what the child wrote itself; then it keeps the end it had.
- **Loop math**: a finite tween or sequence clamps the target to `[0, total]`, where total spans every loop. An infinite loop accepts any non-negative time and lands in the cycle that time falls in.
