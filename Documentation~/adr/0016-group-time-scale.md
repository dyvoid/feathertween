# ADR 0016 — Scoped pause is a group time scale

**Status**: Accepted
**Date**: 2026-12-22
**Milestone**: M2

## Context

A pause screen has to stop gameplay tweens, including those on unscaled time, while music fades and
menu animations continue. `PauseAll()` stops everything, `SetTimeScale(phase, 0)` only works if
update phases double as groups, and pausing handle by handle means tracking every handle.

The obvious shape is `FT.PauseGroup(group)` / `FT.ResumeGroup(group)` acting on `Status`.

## Decision

`SetGroup(object)` on both builders, and `FT.SetTimeScale(group, scale)` / `FT.GetTimeScale(group)`.
Scale 0 is the pause.

- The rate composes with the global, phase and per-record scales, and applies to scaled and unscaled
  delta alike.
- At exactly 0 the runner skips the step. A zero-delta step would keep writing values and firing
  `OnUpdate`.
- Groups are for root records. A grouped builder appended into a sequence throws, like `SetLink`
  (ADR 0012): a child is a function of the parent playhead and has no clock of its own.

## Rationale

- **No ownership to track.** Status-based pausing has to remember who paused what, so that resuming
  a group does not resume a tween the user or a `SetLink` paused. `ResumeAll()` gets this wrong today.
  A rate never touches `Status`, so the question does not come up.
- **Late starters are covered.** A tween started while the group is frozen is frozen. A one-off
  pause over the current members would miss it.
- **It extends an existing concept.** Phases already have a rate, and slow motion comes free.
- **Not the target.** Typed shortcuts set `SetTarget` to the animated object, so a target cannot also
  name a group.

## Consequences

- `OnPause` / `OnPlay` do not fire and `Status` keeps reading `Playing` while a group is frozen.
- An `await` on a frozen tween waits until the group runs again.
- Destroyed-target and `SetLink` checks keep running, and handle calls (`Seek`, `Complete`, `Kill`)
  still apply.
- Records hold the resolved group object, so a tick costs one field read and no hashing; that also
  keeps boxed enum keys allocation-free after `Start()`. An unscaled group is dropped with its last
  member; a scaled one is kept, and pins its key, until its scale returns to 1.
- `FT.SetTimeScale(0, …)` with a literal `0` binds to the `UpdatePhase` overload, because C# converts
  a literal zero to any enum. Do not use bare integers as group keys.
