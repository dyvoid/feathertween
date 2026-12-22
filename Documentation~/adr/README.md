# Architectural Decision Records

| ADR | Title | Status |
| --- | ----- | ------ |
| [0001](0001-static-method-api.md) | Static-method API instead of extension methods | Accepted |
| [0002](0002-builder-handle-split.md) | Builder/handle split with explicit `.Start()` | Accepted (amended 2026-10-01) |
| [0003](0003-pooled-class-storage.md) | Pooled-class internal storage in v1 | Accepted |
| [0004](0004-playerloop-runner.md) | PlayerLoop injection runner, no MonoBehaviour | Accepted |
| [0005](0005-ease-as-valuetype.md) | Ease as `EaseRef` value type | Accepted |
| [0006](0006-parent-sequence-model.md) | Parent-sequence model from M1 | Accepted |
| [0007](0007-from-snap-semantics.md) | `From` / `FromTo` snap semantics | Accepted |
| [0008](0008-interpolator-add-subtract.md) | `IInterpolator<T>` carries `Add` and `Subtract` | Accepted |
| [0009](0009-infinite-loop-reverse-wrap.md) | Infinite-loop `Reverse()` wraps instead of clamping | Accepted |
| [0010](0010-no-duration-default-cascade.md) | No duration in the `SetDefaults` cascade | Accepted |
| [0011](0011-api-consistency-pass.md) | API consistency pass (subject-first creation, getter-less `FromTo`) | Accepted |
| [0012](0012-setlink-polling.md) | `SetLink` polls `activeInHierarchy` instead of attaching a component | Accepted |
| [0013](0013-awaitables-without-dependencies.md) | Awaitables depend on neither UniTask nor `Awaitable` | Accepted |
| [0014](0014-rewind-is-time-reversed.md) | `LoopType.Rewind` replays cycles backward in time | Accepted |
| [0015](0015-resting-at-the-start.md) | A backward playhead rests at its start as `Completed` | Accepted |
| [0016](0016-group-time-scale.md) | Scoped pause is a group time scale | Accepted |
