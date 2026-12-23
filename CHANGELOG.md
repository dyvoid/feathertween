# Changelog

All notable changes to this package are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

**Pre-1.0, minor versions may contain breaking changes** — what `0.x` means in semver. Every break
is listed here under `### Changed` or `### Removed` with a migration note. `1.0.0` is where the
stability promise gets made.

## [Unreleased]

## [0.2.0] - 2026-12-23

### Changed

- **Versioning policy**: the stronger-than-semver stability promise made at 0.1.0 is withdrawn. It
  was stricter than the version number implied, it is redundant with the ADR process that actually
  governs API changes here, and it would bind exactly the M2-M5 work most likely to need a break.
  Nothing in the API changed; only the promise about future ones did. Full policy in
  [`Documentation~/git-strategy.md`](Documentation~/git-strategy.md#versioning).
- **`FT.ManualTick` throws `InvalidOperationException` when a tick is already in progress**, i.e.
  when called from inside a FeatherTween callback, setter or getter. It used to run a nested tick
  that overwrote the outer tick's snapshot: manual tweens were stepped twice and later tweens of
  the outer phase skipped. *Migration*: call `FT.ManualTick` from your own update loop.
- **`SequenceBuilder.SetDefaults(delay:)` throws on a negative value** instead of clamping it to 0,
  like every other time input. *Migration*: pass 0 or a positive delay.
- **`LoopType.Rewind` is implemented** ([ADR 0014](Documentation~/adr/0014-rewind-is-time-reversed.md)).
  It shipped in 0.1.0 as an enum value with no implementation, behaving exactly like `Restart`. It
  now replays odd cycles backward in time, mirroring the ease (`Yoyo` applies the ease forward on
  the return leg); on a sequence it is the same as `Yoyo`. *Migration*: code that used `Rewind`
  and relied on the `Restart` behavior should use `Restart`.
- **`Kill` / `Complete` / `Restart` / `Reverse` / `Insert` from an `AppendCallback` or `AddPause` callback are deferred**,
  like from every other callback. They used to apply immediately, in the middle of the sequence's
  own walk. *Migration*: none needed unless code relied on the handle being dead on the next line.
- **`Tween.SetRemainingCycles(-1)` throws `InvalidOperationException` on a zero-duration tween**,
  matching `SetLoops(-1)` at `Start()`. It used to walk millions of loop boundaries per tick.
- **Time inputs reject `NaN`** (`duration`, delays, intervals, insert/label/pause times, time
  scales) with `ArgumentOutOfRangeException`, as they already did negative values.
- **Outside a tick, structural calls from a callback now wait for the outermost `Kill`, `Complete` or
  `Seek` to finish.** They used to run as soon as the callback returned, in the middle of that call.
  *Migration*: `seq.Kill()` from an `AppendCallback` no longer cuts a running `seq.Complete()` short;
  the sequence completes first, exactly as it already did inside a tick.
- **Class targets and group keys that override `Equals` (every C# `record`) match by reference.** Their
  hash changes while their own fields are tweened, so `FT.Kill(target)` missed them and could later kill
  an unrelated tween. Strings, enums and other value types still match by value. *Migration*: pass the
  same instance to `SetTarget`/`SetGroup` and to the `FT` call.
- **`FT.ManualTick` also throws from a callback or setter that fires outside a tick**, as documented.
- **`Quaternion` interpolator: `Subtract(a, b)` is `Inverse(b) * a`** (ADR 0008 amendment).
  *Migration*: only code calling the interpolator directly is affected; `SetRelative` is unchanged.
- **Mid-play `Sequence.Insert` throws on a child carrying `SetLink`**, matching build-time
  composition. The link used to be dropped silently. *Migration*: link the sequence itself.
- **A finite tween, or any sequence, reversed to its start is now `Completed`**
  ([ADR 0015](Documentation~/adr/0015-resting-at-the-start.md)): auto-kill frees it and
  awaits resume. `OnRewind` fires, `OnComplete` does not. It used to stay `Playing` at 0 forever.
  `Reverse()` on a completed one now turns it around instead of doing nothing. *Migration*: call
  `SetAutoKill(false)` on anything meant to go back and forth.
- **Nesting a sequence that contains an `AddPause` throws `InvalidOperationException`.** The pause used to
  freeze only the nested sequence, with no way to resume it, while the parent played on. *Migration*: put
  the `AddPause` on the outermost sequence at the matching time.

### Added

- **`PlayForward()` / `PlayBackward()`** on `Tween` and `Sequence`: set an absolute direction and
  continue from the current playhead, including after completion, so one tween can drive motion that
  turns around at any moment. Zero-alloc.
- **`SetGroup(object)`** on `TweenBuilder<T>` and `SequenceBuilder`, with **`FT.SetTimeScale(group, scale)`**
  and `FT.GetTimeScale(group)`: a playback rate for part of the game
  ([ADR 0016](Documentation~/adr/0016-group-time-scale.md)). Scale 0 freezes the group, including
  tweens started into it later, without touching tweens paused separately. Root-level, like `SetLink`.
- **`await tween` / `await sequence`**, with no dependency on UniTask *or* `UnityEngine.Awaitable`:
  `GetAwaiter()` on `Tween`, `Sequence`, `TweenBuilder<T>` and `SequenceBuilder` returns FeatherTween's
  own `TweenAwaiter` struct, so the same code compiles with or without UniTask in the project
  (ADR 0013). Awaiting a builder starts it. Resumes on any terminal status, exactly once, and a dead
  handle resumes immediately instead of hanging. `WaitForCompletion()` returns a `UnityEngine.Awaitable`
  for composing with Unity's async APIs or converting via `AsUniTask()`; `ToYieldInstruction()` covers
  coroutines. The awaiter struct allocates nothing — the surrounding async state machine does, as it
  does for every `await` in C#.
- **`SetLink(GameObject, LinkBehavior)`** on `TweenBuilder<T>` and `SequenceBuilder`: ties an
  animation's lifetime to a `GameObject`'s active state, which is what object pooling needs —
  `SetTarget` auto-kill only fires for *destroyed* objects. Behaviors: `KillOnDestroy` (default),
  `KillOnDisable`, `PauseOnDisable`, `PauseOnDisableResumeOnEnable`, `RestartOnEnable`. The runner
  reads `activeInHierarchy` once per tick per linked record; no component is attached to your
  objects (ADR 0012). Links are root-level — appending a linked builder into a sequence throws, so
  link the sequence instead.
- **The Showcase sample ships a scene**: import it, open `FeatherTweenShowcase.unity`, press Play. No empty
  GameObject to set up first.
- **Showcase playground** demonstrates both: a `SetLink(PauseOnDisableResumeOnEnable)` cube with an
  enable/disable toggle and a live `Status` readout, and a three-step chain written once with
  `await` and once as a coroutine.

### Fixed

- With safe mode off, an exception from a deferred command (`other.Kill()` in a callback, whose
  `OnKill` throws) stopped every phase from ever ticking again, and commands that had already run were
  replayed later. A throwing getter could do the same with safe mode on.
- With safe mode off, a throwing `OnKill` left its record in the store: on a destroyed target or link it
  fired again every tick and blocked every tween after it, and awaits on it never resumed.
- `Kill()` / `Complete()` could free an unrelated tween that a callback had started into the same slot.
- `OnKill` / `OnComplete` fired twice when a tween's own callback killed or completed it again, e.g.
  `OnKill(() => FT.Kill(target))`, and when a setter completed its own tween.
- `FT.KillAll()` or `FT.ManualTick` from user code running inside a `Complete()` or `Seek()` recycled
  the record still in use.
- A tween with an `EveryLoop` delay ended on the wrong value (a `Yoyo` on the far end, a single cycle on
  its last mid-flight sample) unless the last tick landed exactly on the end.
- An infinite `Yoyo` / `Rewind` tween played backward jumped from start to end every cycle, and any
  infinite tween played backward froze after a tick longer than its cycle (ADR 0009 addendum).
- `Incremental` loops on a `Quaternion` missed their end value unless start and end shared an axis.
- `int` tweens missed end values above 2^24 and overflowed near `int.MaxValue`.
- A zero-duration tween never completed when one tick carried it more than about 2 s past its start.
- `Pause()` from `OnRewind` or while entering a delay backward was undone in the same step.
- `Seek()` from a tween's or sequence's own callback was overwritten by the rest of that step.
- An exception from an interpolator, a custom ease, or a sequence child's getter escaped safe mode and
  blocked the rest of the phase every tick.
- `Restart()`, `Play()` and `RestartOnEnable` on a reversed sequence kept travelling backward, so it came
  straight back to rest instead of playing.
- A nested sequence could miss the end of its window by a rounding error: its last callback and
  `OnComplete` never fired and `OnKill` did.
- Mid-play `Insert` that extended a looping sequence teleported the playhead to another cycle.
- Destroyed targets were not noticed on a backward or yoyo leg, where the setter kept being called.
- `Insert` on a sequence from one of its children's callbacks during `Complete()` skipped later children.
- An `FT.From` / `.From()` child of a sequence stood still at its start value from the third cycle of a `Yoyo`
  loop, and after `PlayBackward()` then `PlayForward()`; after a `Restart()` midway it stopped short of its end.
  It took its own value for the new end (ADR 0007 addendum).
- `FT.Kill(target, complete: true)` wrote wrong end values to sequence children not reached yet.
- In a looping sequence, entries behind an `AddPause` at the very end of a cycle never fired after
  `Resume()`, except in the last cycle.
- `Restart()` followed by `PlayBackward()` before the tween rendered left it at its old value; so did
  `PlayBackward()` on some completed zero-duration tweens.
- `CompleteAtCycleEnd()` fired `OnStepComplete` for every remaining cycle when one tick covered them all.
- `Seek` into an `EveryLoop` delay showed the next cycle's start instead of the held end value.
- `Complete()` or `Kill(true)` from a tween's own setter recursed until the stack overflowed.
- `CompleteAtCycleEnd()` from an `AppendCallback` at the end of a sequence cycle played one more cycle, and
  `SetRemainingCycles()` from a callback could spin the walk a million times in one tick.
- `KillSequenceOnChildAutoKill` did not reach past a nested sequence that uses it too.
- With safe mode off, one throwing `OnKill` made `FT.Kill(target)` / `FT.KillAll()` skip the rest.
- `float` tweens land exactly on their end value.
- A zero-duration child crossed backward stayed applied; a callback or pause at time 0 fired only on the
  first pass of a `Yoyo` sequence.
- `Pause()` on a tween its link had already paused did not stop `PauseOnDisableResumeOnEnable` from
  resuming it.
- Tweens and time scales from play mode carried on in edit mode after pressing Stop.
- `SequenceBuilder.Insert` with a position resolving to a negative time leaked the child's store slot.
- `Seek`, `FT.ManualTick` and `Position` offsets reject `NaN` like every other time input.
- `CompleteAtCycleStart()` on a looping tween settled on the start of the cycle *below* the boundary
  it reached, so a `Yoyo`, `Rewind` or `Incremental` tween jumped. It now settles on the start of the
  current cycle, as sequences do; with an `EveryLoop` delay it stops before re-entering that delay.
- A finite tween reversed out of its content into its delay (`FirstLoop` or `EveryLoop`) never wrote
  its start value: it rested on the last sample before the crossing.
- A backward tick that crossed several cycle boundaries of a tween fired `OnRewind` once instead of
  once per boundary, as sequences and `Seek(fireCallbacks: true)` already did.
- A `SetAutoKill(false)` tween that had completed fired `OnKill` when its target was destroyed. A
  completed record now disposes without callbacks, as `Kill()` and `SetLink` already did.
- `Complete()` / `Kill(true)` on a sequence that killed itself during the walk (a destroyed child
  under `KillSequenceOnChildAutoKill`, or an entry-callback error with `SetCancelOnError`) fired
  `OnStepComplete` after `OnKill`.
- Seeking or reversing a sequence that contains a nested sequence with its own `SetDelay` rendered
  the nested one `delay` seconds ahead of forward playback.
- `SetDefaults(loops: 0)` cascaded a loop count of 0, and the child looped for as long as its parent
  ran. It now means one cycle, like `SetLoops(0)`.
- `FT.KillAll()` called from a setter or getter mid-tick recycled the record still being stepped, so
  the next `Start()` could re-rent it.
- A record freed mid-tick whose slot was re-rented in the same tick could take the new tween down
  with it at the end-of-tick free.
- `FT.SetCapacity` with a value above 2^30 never returned.
- A looping sequence whose tick landed exactly on a cycle boundary (a fixed timestep dividing the
  duration, or a `Seek` to it) skipped that boundary's `OnStepComplete`/`OnRewind` and never
  re-armed its children, so later cycles played nothing.
- A zero-duration tween at the very end of a sequence was never applied, and a zero-duration
  sequence completed without firing its callbacks or applying its children.
- With safe mode off (the player default), an exception thrown from a callback or setter leaked
  every tween that had completed earlier in the same tick, plus the one that threw: they stayed
  `Completed` in their store slots forever.
- A setter that killed its own tween still got `OnUpdate`, `OnStepComplete` and `OnComplete` fired
  after `OnKill`; a child setter or entry callback that killed the parent sequence let the rest of
  the timeline and `OnComplete` fire on the dead sequence.
- Mid-play `Sequence.Insert` behind the playhead started the child late and ran it out of step with
  its window. It now waits for a `Restart`, loop wrap or backward pass, as documented.
- `SequenceBuilder.Clear()` (and a rejected nested builder) fired `OnKill` on the children of nested
  sequences, which had never started.
- Pooled builder buffers kept the last tween's target, link object and getter/setter closures alive
  until their next use.
- Installing the PlayerLoop hooks strips any already present first, so a phase can never be hooked
  twice.
- Showcase: the play/pause button keeps its place and meaning after the timeline is scrubbed to its end,
  and Replay works once the timeline has completed.

## [0.1.0] - 2026-07-18

Initial release. The public API is declared stable at this version; breaking
changes from here on follow semantic versioning.

### Added

- **Core tween engine**: `FT.To<T>(getter, setter, to, duration)` lambda tweens
  for `float`, `Vector2/3/4`, `Color`, `Quaternion`, and `int` (extensible via
  `Interpolators.Register`), driven by a `MonoBehaviour`-free PlayerLoop runner
  with `Update`, `LateUpdate`, `FixedUpdate`, and `Manual`
  (`FT.ManualTick(dt)`) phases, plus Editor-mode ticking.
- **Builder/handle split**: mutable `TweenBuilder<T>` / `SequenceBuilder`
  structs configure an animation; `.Start()` returns immutable, generation-safe
  `Tween` / `Sequence` struct handles. Stale handles no-op.
- **Creation semantics**: `To`, `From()` deferred snap, `From(value)`, and
  `FromTo(setter, from, to, duration)` — start values captured at creation or
  sampled lazily per the documented snap rules.
- **Ease system**: full standard ease set as `Easing.X()` value-type factories
  (`EaseRef`), parametric `OutBack(overshoot)` / `Elastic(amplitude, period)` /
  `BounceExact(amplitude)`, `Easing.Curve(AnimationCurve)`, and
  `Easing.Custom(Func<float, float>)`.
- **Loops, delays, direction**: `SetLoops(count | -1, loopType)` with
  `Restart` / `Yoyo` / `Rewind` / `Incremental`; `SetDelay(seconds, delayType)`
  with `FirstLoop` / `EveryLoop`; `Reverse()` through delays and loop
  boundaries — state is a pure function of the playhead.
- **Sequences**: `FT.Sequence()` with `Append` / `Join` / `Insert` / `Prepend` /
  `AppendInterval` / `AppendCallback` / `AddLabel` / `AddPause`, `Position`
  time/label addressing, nested sequences (first-class in all composition
  methods), `SetDefaults` cascade, and `SequenceCancelBehavior`.
- **Callbacks**: `OnStart` / `OnPlay` / `OnPause` / `OnUpdate` / `OnComplete` /
  `OnStepComplete` / `OnRewind` / `OnKill`, target-capture zero-alloc
  `OnComplete` / `OnKill` overloads, reentrancy-safe deferred mutation.
- **Control surface**: `Pause` / `Resume` / `Kill(complete)` / `Restart` /
  `Reverse` / `Seek(time)` / `Complete`, `CompleteAtCycleEnd()` /
  `CompleteAtCycleStart()`, `SetRemainingCycles(int)`, per-tween
  `SetTimeScale`, per-phase `FT.SetTimeScale(phase, scale)`, and
  `FT.GlobalTimeScale`.
- **Typed shortcuts**: `FT.Move` / `LocalMove` / `Scale` / `Rotate` /
  `LocalRotate` (Transform), `Fade` (CanvasGroup), `Color` / `Fade` /
  `FillAmount` (Image).
- **Filters and bulk ops**: `Kill(target)`, `IsTweening(target)`, `KillAll`,
  `PauseAll`, `ResumeAll` over a target-indexed multimap.
- **Safe mode**: try/catch around setters and callbacks (default on in Editor,
  compiled out under `FEATHERTWEEN_RELEASE`), `SetSafeMode`,
  `SetCancelOnError`, main-thread assertions.
- **Performance posture**: pooled storage, zero per-frame managed allocation in
  steady-state ticking (guarded by allocation tests).
- **Samples**: Showcase — a guided tour of the whole feature set as one
  scrubbable, captioned timeline with a player panel.

### Known limitations

- A composed sequence that is never started leaks tween capacity until the
  next domain reload. Always end a `SequenceBuilder` in `Start()` or
  `Clear()`; see "Known limitation" in `Documentation~/api/builders.md` for details.
- Performance tests require the consuming project to install
  `com.unity.test-framework.performance`.
