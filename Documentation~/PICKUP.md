# PICKUP

Where the last session left off. Update this when you stop, so the next session starts with context instead of archaeology.
Keep this file short and current, prune stale detail. Git history is the archive.

Last updated: 2026-12-23 (0.2.0 release commit on `task/release-0.2.0`)

## Current position

- **Milestone**: M1 **closed**. v0.1.0 tagged on `main` 2026-07-18.
- **Versioning** (decided 2026-09-20, policy in `git-strategy.md`): pre-1.0, **minor versions may
  break**; the 0.1.0 stability promise is withdrawn. Release per coherent chunk — `v0.2.0` is
  `SetLink` + awaitables together.
- **Release 0.2.0 is prepared, not yet tagged**: `package.json` reads `0.2.0` and the changelog section
  is dated. Left: CI green on that commit, fast-forward `main`, tag `v0.2.0`. Then set `develop` to
  `0.3.0-dev` and open a new `[Unreleased]` section.
- **Branching**: `main` tracks the last release and stays the default/landing branch; `develop` is the integration branch and the base for task branches. See `Documentation~/git-strategy.md`.
- **M2 in flight**. `SetLink` (PR #4) and awaitables (PR #5) merged to `develop`. After the v0.2.0
  release: zero-alloc fast paths. See `Documentation~/ROADMAP.md`.

## This session (2026-12-23, fourth review pass)

On `fix/review-pass-4`. Four rounds of whole-codebase review by fresh agents, fixing after each, until a
round found nothing major. What changed and what to migrate: CHANGELOG `[0.2.0]`. How it works
now, where a future session could undo it by accident:

- **Handle ops hold the command drain** (`TweenCommandQueue.EnterOperation`). Outside a tick, commands
  deferred by a callback run after the outermost `Kill`/`Complete`/`Seek`, not in the middle of it.
  `KillFromAppendCallback_DuringComplete` pinned the old timing and was rewritten for this.
- **Free through the record** (`TweenStore.Free(TweenData)`, `Freed`) after user code ran, never by
  slot id: the slot can have a new tenant.
- **A step or walk can be replaced from inside** (`moveVersion`, `walkVersion`). After any callback or
  setter, check before touching the playhead again. The sequence playhead is committed before entries
  run, and children take their delta from their own `WindowTime`.
- **A re-snapped `From` child compares two reads of its target** (`TweenDataT.Capture`) to tell its own
  resting start value from a target someone moved (ADR 0007 addendum).
- **Cleanup loops finish before rethrowing** (`FirstException`); safe mode off is the player default.

**"Unconsumed TweenBuilder leaked" in the EditMode log is expected**: 17 warnings, all from tests that never
start a builder on purpose (16 from tests asserting a throw, 1 from the leak-warning test). GC timing decides
which later test the log shows them under. Traced per test with a forced GC on 2026-12-23.

**Unity pass done** (6000.3.26f1, 2026-12-23). All suites green at `af5261a`: EditMode 418, Performance 14,
PlayMode 5. The Showcase looked right to Pieter at `b5012d4`. Pressing Stop drops play-mode tweens, including ones
started in `OnDisable`/`OnDestroy` during teardown, and keeps tweens that `[ExecuteAlways]` objects start in their
edit-mode `OnEnable`. That `OnEnable` runs before `EnteredEditMode`, so never reset the whole store there; use
`TweenStore.DropPlayMode()`.

Decided by Pieter on 2026-12-23: `AddPause` in a nested sequence is rejected at build time, and a `Restart` loop
played backward not retracing `To`/relative children is a documented limit (`api/sequences.md`).

Found but not changed, all niche:

- `PrependCallback` runs after what already sits at time 0; `Prepend(a).Join(b)` puts `b` after `a`.
- With safe mode off, an `await` on a `SetAutoKill(false)` tween parks if the tween's own `OnComplete` throws.
- `SetLoops(-1)` on a zero-duration sequence never ends; durations and time scales accept infinity;
  `FromTo(...).From()` animates to `default`; ease parameter 0 means "default", not 0.
- `FT.ResumeAll()` also resumes tweens whose linked object is inactive.
- A `SetGroup` tween that is the only member of an unscaled group allocates 32 bytes per start.

## Also 2026-12-23 (Showcase scene)

Same branch. The Showcase now ships `FeatherTweenShowcase.unity` plus `.meta` files, so it runs by
opening the scene. The scene was written outside the editor. It opens and runs in Unity.

## Previous session (2026-12-22, reversible tweens and scoped pause)

On `claude/trusting-dirac-pigh8m`, cut from `develop`; from the "reversible tweens and scoped pause"
proposal, PR #12 against `develop`. Each change has tests:

- **Fix**: reversing a finite tween into its delay never wrote the start value.
- **`PlayForward()` / `PlayBackward()`**, and a backward playhead rests at its start as `Completed`
  (ADR 0015). Settles the old open question about infinite sequences: they rest, they do not wrap.
- **`SetGroup` + `FT.SetTimeScale(group, scale)`** (ADR 0016).
- **Fix**: `CompleteAtCycleStart()` on a looping tween settled one cycle too low and jumped.

Not built, notes in ROADMAP: retargeting (needs an ADR on what `PlayBackward()` returns to) and UI
Toolkit shortcuts.

**Needs a Unity pass before merge**: EditMode + PlayMode + Performance (new guard
`PlayForwardBackward_RoundTrips_ZeroManagedAlloc`), and the Showcase transport: Reverse, let it reach
the start, then Play and Reverse again.

## Previous session (2026-12-14, CI hardening)

On `task/pin-ci-actions`. CI-only, no package change. `ci.yml` now pins `actions/checkout` and
`actions/setup-dotnet` to full commit SHAs (version kept as a trailing comment), sets workflow
`permissions: contents: read`, and checks out with `persist-credentials: false`. Bumping an action
now means updating the SHA by hand; no Dependabot/Renovate (owner's call).

## Previous session (2026-11-23, docs consistency pass)

PR #9, docs only; no Runtime, test or sample changes, so no Unity pass. Fixed places where a doc
contradicted the code, CI or the package name: README install is a git URL (no scoped registry
exists); `tools~/compile-check/README.md` CI triggers (pushes to `main`/`develop` and PRs) and the
`DocCheck` build; `guides/testing.md` manifest folder name; the pre-rebrand `PAMove` name in
`ROADMAP.md` and `planning/phases.md`; `architecture/overview.md` `TweenStore` field names and
`[InitializeOnLoadMethod]`; `architecture/performance.md` now lists all 7 allocation guards and 6
benchmarks. Left alone on purpose: ADRs, CHANGELOG history, comparison/influences docs.

## Previous session (2026-11-16, third review pass)

On `fix/sequence-walk-and-tick-leaks` (PR against `develop`). Each fix has a regression test that
fails on the old code. Details and migration notes in CHANGELOG `[0.2.0]`.

- **Sequence walk**: a tick landing exactly on a cycle boundary skipped the crossing, so later
  cycles played nothing (now crossed on departure, tracked by `SequenceData.entriesCycle`); a
  zero-duration child at the end of the timeline and a whole zero-duration sequence never fired;
  mid-play `Insert` behind the playhead ran the child out of step.
- **Kill re-entrancy**: `AppendCallback`/`AddPause` callbacks were not a callback scope (structural
  ops applied mid-walk; now deferred); a setter killing its own tween or its parent sequence let
  callbacks fire after `OnKill` (the step and the walk now stop on `Cancelled`).
- **Tick**: with safe mode off, an exception out of a callback leaked every tween completed in that
  tick. End-of-tick frees now run in a `finally`, and the tick collects any `Completed` + auto-kill
  record it finds.
- **Smaller**: `SetRemainingCycles(-1)` on a zero-duration tween throws; time inputs reject `NaN`;
  `Clear()` no longer fires `OnKill` in nested builders; pooled builder buffers drop their
  references on release; PlayerLoop install is idempotent.
- **Debt paid**: builder-side callback staging is one class (`BuilderCallbacks`) instead of two
  copies; `Interpolators.Get<T>()` reads a static generic cache instead of a dictionary.

**Needs a Unity pass before merge**: EditMode + PlayMode + Performance (the allocation guards cover
`Build()` and the sequence walk, both touched), and a Showcase run-through — its timeline loops and
scrubs, which is exactly the code that changed.

## Previous session (2026-10-01, full review)

Code + doc review of the whole package, on `fix/review-findings` (PR against `develop`). Fixed,
each with a regression test that fails on the old code: re-entrant `FT.ManualTick` corrupting the
outer tick (now throws), `KillAll` from a setter recycling the stepping record, end-of-tick frees now
generation-checked, destroyed target on a completed tween firing `OnKill`, `Complete()` on a
self-killing sequence firing `OnStepComplete` after `OnKill`, seek/reverse into a nested sequence
with its own delay rendering `delay` seconds ahead, `SetDefaults(loops: 0)` looping a child forever
and clamping a negative delay, mid-play `Insert` dropping a `SetLink`, `SetCapacity` hanging above
2^30. **`LoopType.Rewind` was never implemented** (it was `Restart`); it now replays odd cycles
backward in time, PrimeTween's meaning (user decision, ADR 0014). Docs reconciled across `api/`,
`architecture/`, planning, ADRs 0002/0005/0013 (amendment/addenda). Three behavior changes are in
CHANGELOG `### Changed` with migration notes.

**Needs a Unity pass before merge** (git-strategy CI gate): EditMode + PlayMode + Performance on the
Runtime changes, and the Showcase loops chapter (Yoyo/Rewind lanes now `OutCubic`, caption longer —
check it fits the 110 px caption box).

## Previous session (2026-09-30, Showcase catch-up)

The Showcase still advertised the v0.1.0 feature set. Its playground (chapter 8, the only
off-timeline chapter) now has P3 (`SetLink` pause/resume with a toggle and `Status` readout) and P4
(the same rise/punch/settle chain as `await` and as a coroutine). Spec and test-protocol step 7 in
`design/showcase-sample.md`. **Needs a visual pass in the editor** — layout and readability were not
checked in Unity; the GUI panel grew from 330 to 400 px tall.

## Previous session (2026-09-21, M2.2 awaitables)

`await tween` / `await sequence` / `await FT.Move(...)`, plus `WaitForCompletion()` → `Awaitable` and
`ToYieldInstruction()` for coroutines. Semantics: `api/awaiters.md`. Rationale: ADR 0013.

Three things a future session should not silently reverse:

- **No UniTask and no `Awaitable` dependency.** `await` binds to any `GetAwaiter()`, so `TweenAwaiter`
  is ours. `WaitForCompletion()` returns `Awaitable` only so consumers can `AsUniTask()` it for `WhenAll`.
- **`await` is not zero-alloc and cannot be** — the async state machine allocates per call; only the
  struct is free. Do not re-add the "zero-alloc await" claim `phases.md` used to carry.
- **The awaiter hangs off `OnComplete` + an internal disposal hook fired by `TweenStore.Free`, not
  `OnKill`.** `Free` is the one chokepoint every death route passes; `OnKill` is not — a safe-mode
  setter exception without `CancelOnError` (the Editor default) cancels and frees without firing it,
  which parked `await` forever in the first cut. Do not "simplify" this back to `OnKill`.

**Deliberately not built**: `WaitForKill`, `WaitForPosition`, `WaitForElapsedLoops`. The disposal
hook now exists, so `WaitForKill` is buildable on it; the two playhead waits still need a per-tick
pending-wait registry the engine lacks.

## Test status

- Compile-check harness, run locally 2026-12-23 on `fix/review-pass-4`: 417 EditMode tests
  green, release leg (`FEATHERTWEEN_RELEASE`) 401 green, doc check and compile check green.
  Awaitables have **not** been exercised in real Unity — the stub `Awaitable` is a no-op, so
  `WaitForCompletion()`'s real completion is untested.
- The harness **can** run in this container: `apt-get update && apt-get install -y dotnet-sdk-8.0`
  works (the dotnet-install script host is blocked; apt and nuget.org are not). CI runs only on
  pushes to `main`/`develop` and on PRs.
- Doc-check leg (CS1591 as error on Runtime): green; wired into CI.
- Unity: Showcase manual protocol + zero-alloc profiler check passed 2026-07-18. `SetLink` verified
  2026-09-20 — 244 EditMode green, play-mode pause/resume confirmed, and the ADR 0012 same-frame
  blind spot reproduced. **The 5 PlayMode tests have not been run in either pass.**

## Known issues / tech debt

- **Open API question — `Seek` past the end leaves `Status == Completed`.** `Seek` is deliberately
  status-neutral, so a timeline scrubbed to its end stays `Completed`; scrubbing back renders the
  frame but never resumes, and `Play()` from there replays from 0 (`LifecycleTests
  .Play_AfterCompletion_ReplaysFromZero` pins that). Found via the Showcase scrubber 2026-09-20; the
  sample's transport now makes it legible rather than hiding it. Fixing it properly means deciding
  whether `Completed` is a state or a position — if seeking backwards cleared it, `OnComplete`
  re-firing needs an answer. Wants an ADR; do not patch it in the sample.
- **Open API question — `Append` uses a cursor, not `Position.End`.** `Append` places a child after
  the last `Append`/`AppendInterval`; an `Insert` past that point does not move it. DOTween and GSAP
  append after everything. Now documented as-is (`api/sequences.md`); switching to `Position.End`
  semantics would be a breaking change and wants a decision, plus a Showcase check.
- **Open API question — an ease that does not end at 1.** Natural completion writes
  `Lerp(start, end, ease(1))`, so a `Curve`/`Custom` "punch" ease that returns to 0 rests on the
  start value; `Complete()` / `Kill(true)` and an `EveryLoop` delay hold write the end value
  outright. The two disagree only for such eases. Pick one (DOTween rests on `ease(1)`); wants a
  decision, not a patch.
- Performance tests require the consuming project to install `com.unity.test-framework.performance` (test-only dependency).
- Abandoned (never-started) `SequenceBuilder` pins child store slots until `TweenStore.Reset()` — documented behavior (builders.md, CHANGELOG known limitations), LeakDetector warning is the mitigation.
- **Branch protection not set**: `develop` exists (created from `main` 2026-09-20). `main` stays the default branch by design — it is the consumer-facing landing page. Still needs, via GitHub settings: no direct push to either branch, PRs targeted at `develop`, CI required to merge. Until then the model is convention, not enforcement.

## Consumer setup reminders

- Tests require consumer-project setup (`testables` + `com.unity.test-framework.performance`). Full steps: `Documentation~/guides/testing.md`.
