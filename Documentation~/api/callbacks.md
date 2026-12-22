# Callbacks

## Setting callbacks

Set on the builder:

```csharp
.OnStart(Action)
.OnPlay(Action)
.OnPause(Action)
.OnUpdate(Action<float>)
.OnStepComplete(Action)
.OnComplete(Action)
.OnKill(Action)
.OnRewind(Action)
```

`OnComplete`/`OnKill` additionally have zero-alloc target-capture overloads (see below). Each slot is a list of delegates, allocated on its first subscription and iterated by index, so invocation allocates zero managed bytes.

## Late subscription

On the `Tween`/`Sequence` handle, only completion-shaped events can be subscribed after `.Start()`:

```csharp
public Tween OnComplete(Action cb);     // multicast
public Tween OnKill(Action cb);         // multicast
public Tween OnStepComplete(Action cb); // multicast
```

Other callbacks (`OnUpdate`, `OnStart`, `OnPlay`, `OnPause`, `OnRewind`) must be set during build.

Both builder-side and handle-side subscriptions for the completion-shaped events are **multicast**: each call appends to one invocation list per slot. Multiple builder-side `OnComplete` calls on the same builder append in call order; the second does not overwrite the first. Handlers fire in registration order. The list is allocated on first subscription and stays with the pooled record, cleared rather than freed when the tween recycles.

## Capture discipline

Target-capture overloads only avoid allocation when the lambda body does not capture any outer variables:

```csharp
// Zero alloc: static lambda, only the supplied state parameter is used.
FT.To(() => x.value, v => x.value = v, 10f, 1f)
    .OnComplete(this, s => s.HandleDone())
    .Start();
```

Target-capture applies to `OnComplete`/`OnKill` today; creation-side state passing (a getter/setter pair that receives the state) is an M2 candidate.

If you reference `this`, a local, or any field outside the supplied state parameter, the C# compiler emits a closure-allocating delegate and the zero-alloc benefit is lost. Use `static` lambdas where possible. An optional Roslyn analyzer could enforce this; it is an M2 candidate (see `Documentation~/ROADMAP.md`), not a shipped tool.

## Timing details

- `OnStart` and the initial `OnPlay` fire on the first tick that actually renders (after any delay), once per playhead lifecycle; `Restart` re-arms them.
- Subsequent `Resume`/`Play` fire `OnPlay` each time, as do `PlayForward`/`PlayBackward`/`Reverse` when they wake a completed tween, and `PlayForward`/`PlayBackward` when they resume a paused one.
- `OnRewind` fires for every cycle boundary crossed backward and once more on coming to rest at the start (after any delay has been counted back down), mirroring `OnStepComplete` going forward. `OnComplete` does not fire there (ADR 0015).
- `OnUpdate(float)` receives the eased in-cycle progress on a tween (the ease evaluated at the write, so `1f` at a cycle end for every built-in ease; a `Curve`/`Custom` ease that does not end at 1 reports its own end value) and the normalized playhead (`0..1`) on a sequence.
- Target-capture overloads exist on `OnComplete`/`OnKill` only; all other slots take plain delegates.

See [handles.md](handles.md) for the lifecycle state machine and the `OnComplete` vs `OnKill` firing matrix.
