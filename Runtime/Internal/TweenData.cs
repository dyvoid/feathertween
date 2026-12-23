using System;
using System.Collections.Generic;

namespace dyvoid.FeatherTween.Internal
{
	internal class TweenData
	{
		private TweenStatus status;
		private UpdatePhase phase;
		private bool autoKill;
		private bool ignoreTimeScale;
		private object target;
		private bool isUnityObject;
		private object groupKey;
		private TimeScaleGroup group;
		private float timeScale = 1f;
		private int direction = 1;
		private int selfId = -1;
		private bool startFired;
		private bool safeMode = SafeModeDefault.Value;
		private bool cancelOnError;
		private UnityEngine.GameObject linkTarget;
		private LinkBehavior linkBehavior;
		// Last polled activeInHierarchy. Seeded true so a tween started on an
		// already-inactive object still sees a disable edge on its first tick.
		private bool linkWasActive = true;
		private bool linkPaused;

		private List<CallbackEntry> onStart;
		private List<CallbackEntry> onPlay;
		private List<CallbackEntry> onPause;
		private List<Action<float>> onUpdate;
		private List<CallbackEntry> onStepComplete;
		private List<CallbackEntry> onComplete;
		private List<CallbackEntry> onKill;
		private List<CallbackEntry> onRewind;
		// Fired by TweenStore.Free, so it reaches every death route — including the
		// ones no user-facing callback covers, like a safe-mode setter exception
		// without CancelOnError. Awaiters hang off this; see ADR 0013.
		private List<Action> onDisposed;
		// Resting at the start ends playback without firing OnComplete, so
		// awaiters need their own signal for it (ADR 0015).
		private List<CallbackEntry> onRested;

		public int Direction
		{
			get => direction;
			set => direction = value == 0 ? 1 : (value > 0 ? 1 : -1);
		}

		// Store slot index, set by TweenStore.SetData/SetDataDetached. Lets data
		// free itself (e.g. a sequence cancelling from inside its own Step).
		public int SelfId
		{
			get => selfId;
			set => selfId = value;
		}

		// Set by TweenStore.Free, cleared when the record is stored or recycled.
		// Recycling waits until nothing is running, so code that called into user
		// callbacks can still ask its own record whether it is alive.
		public bool Freed { get; set; }

		// True while ForceComplete runs. It writes the end value, so a setter that
		// completes its own tween at some threshold is re-entered from there.
		public bool Completing { get; set; }

		public bool IsTerminal => status == TweenStatus.Completed
			|| status == TweenStatus.Cancelled
			|| status == TweenStatus.Disposed;

		// True once OnStart/OnPlay fired for the current playhead lifecycle;
		// ResetPlayhead re-arms.
		protected bool StartFired
		{
			get => startFired;
			set => startFired = value;
		}

		public virtual void SetRemainingCyclesAbsolute(int cycles) { }
		public virtual void SetStopAtNextBoundary(bool stopAtEndValue) { }

		// One cycle of content in seconds, excluding delays; 0 when the record
		// has no timeline of its own.
		public virtual double CycleDuration => 0d;

		// Progress across all loops [0,1]; an infinite loop reports progress
		// within its current cycle.
		public virtual float TotalProgress => 0f;

		public virtual void ResetPlayhead()
		{
			startFired = false;
			direction = 1; // every reset replays forward (Restart, Play, RestartOnEnable)
		}

		public virtual void ForceComplete() { }

		// Whether the playhead has nowhere left to go in that direction. False at
		// both ends of an infinite tween, which wraps.
		public virtual bool IsAtStart => false;
		public virtual bool IsAtEnd => false;

		// Completed -> Playing/Delayed from the current playhead, in the given
		// direction. Returns false when a setter killed the record on the way.
		public virtual bool LeaveCompleted(int newDirection) => false;

		// A backward playhead with nowhere left to go is done, exactly like a
		// forward one at the end: Completed, so it stops ticking and auto-kill
		// can free it. OnComplete stays reserved for the end and for an explicit
		// CompleteAtCycleStart (ADR 0015).
		protected void RestAtStart(bool explicitStop)
		{
			Status = TweenStatus.Completed;
			InvokeOnRewind();
			if (explicitStop)
			{
				InvokeOnComplete();
			}
			InvokeList(onRested);
		}
		public virtual bool StartsDelayed() => false;

		// Repositions the playhead (Documentation~/api/handles.md). Silent (fireCallbacks=false) renders a
		// single sample at the target; firing walks loop boundaries in temporal
		// order (OnStepComplete forward, OnRewind backward). Never changes Status.
		public virtual void SeekTo(double seconds, bool fireCallbacks) { }

		// Seek in the time of the window a parent sequence gives this record,
		// which starts at window time 0. A tween's SeekTo already counts from
		// there (its FirstLoop delay was absorbed into the window start, an
		// EveryLoop delay lives inside the cycle slot); a nested sequence keeps
		// its own delay inside the window and overrides this.
		public virtual void SeekWindow(double windowTime, bool fireCallbacks)
		{
			SeekTo(windowTime, fireCallbacks);
		}

		// Where the playhead is, in SeekWindow time.
		public virtual double WindowTime => 0d;

		// Renders window time 0 for a playhead that crossed it backward. Unlike
		// SeekWindow(0) this also undoes a zero-length record, whose only seek
		// position is its end.
		public virtual void RewindWindow(bool fireCallbacks)
		{
			SeekWindow(0d, fireCallbacks);
		}

		// Deferred start-value capture: root tweens resolve at Start(), sequenced
		// children resolve when the parent playhead first crosses their window.
		// Returns false when a getter or setter error killed the record.
		public virtual bool ResolveStartValues() => true;
		// midWindow: re-armed while the playhead was inside the window, so the target
		// holds one of this tween's own in-between values.
		public virtual void RearmStartValues(bool midWindow) { }

		// Called by TweenStore.Free after the slot is released; sequences use it
		// to cascade-free their child slots.
		public virtual void OnFree() { }

		// Recycles the record into its per-type pool (deferred to end of tick by
		// TweenStore). SequenceData is not pooled: its entry array is unique per
		// build, so recycling would only save the small header object.
		public virtual void ReturnToPool() { }

		public TweenStatus Status
		{
			get => status;
			set => status = value;
		}

		public UpdatePhase Phase
		{
			get => phase;
			set => phase = value;
		}

		public bool AutoKill
		{
			get => autoKill;
			set => autoKill = value;
		}

		public bool IgnoreTimeScale
		{
			get => ignoreTimeScale;
			set => ignoreTimeScale = value;
		}

		public object Target
		{
			get => target;
			set
			{
				target = value;
				isUnityObject = value is UnityEngine.Object;
			}
		}

		public bool IsUnityObject => isUnityObject;

		// SetGroup key, resolved to the shared group by TweenStore when the
		// record becomes a ticking root; null for ungrouped records.
		public object GroupKey
		{
			get => groupKey;
			set => groupKey = value;
		}

		public TimeScaleGroup Group => group;

		public void JoinGroup()
		{
			if (groupKey != null)
			{
				group = TimeScaleGroup.Join(groupKey);
			}
		}

		public void LeaveGroup()
		{
			group?.Leave();
			group = null;
		}

		// SetLink state. The runner polls linked records once per tick rather
		// than injecting a helper MonoBehaviour into the user's scene
		// (Documentation~/adr/0012-setlink-polling.md).
		public void SetLink(UnityEngine.GameObject go, LinkBehavior behavior)
		{
			linkTarget = go;
			linkBehavior = behavior;
			linkWasActive = true;
			linkPaused = false;
		}

		// Reference comparison, not Unity's fake-null: a destroyed link target
		// still has to be polled, precisely so the record can be killed.
		public bool HasLink => !ReferenceEquals(linkTarget, null);

		// An explicit Play/Pause/Resume while the object is inactive takes control
		// away from the link, so enabling the object no longer resumes.
		public void ReleaseLinkPause()
		{
			linkPaused = false;
		}

		// Returns true when the link requires this record to be killed now. The
		// runner owns the free so the kill path matches destroyed-target handling.
		public bool PollLink()
		{
			if (linkTarget == null)
			{
				return true;
			}

			var active = linkTarget.activeInHierarchy;
			if (active == linkWasActive)
			{
				return false;
			}
			linkWasActive = active;

			if (!active)
			{
				return OnLinkDisabled();
			}
			OnLinkEnabled();
			return false;
		}

		private bool OnLinkDisabled()
		{
			if (linkBehavior == LinkBehavior.KillOnDisable)
			{
				return true;
			}
			if (linkBehavior == LinkBehavior.KillOnDestroy)
			{
				return false;
			}
			if (status == TweenStatus.Playing || status == TweenStatus.Delayed)
			{
				status = TweenStatus.Paused;
				linkPaused = true;
				InvokeOnPause();
			}
			return false;
		}

		private void OnLinkEnabled()
		{
			var wasLinkPaused = linkPaused;
			linkPaused = false;

			// RestartOnEnable replays on every enable edge, not only one this
			// link paused: a pooled object whose tween already completed is the
			// case the behavior exists for.
			if (linkBehavior == LinkBehavior.RestartOnEnable)
			{
				if (status == TweenStatus.Disposed || status == TweenStatus.Cancelled)
				{
					return;
				}
				// Deliberately identical to Restart(): replay what the user
				// started, from its original start value. Re-reading the start
				// value here would fix a pool that repositions on acquire and
				// break a pooled fade, whose property the pool does not reset -
				// the tween would then run from 1 to 1. "RestartOnEnable is
				// Restart() on the enable edge" is the semantic that holds for both.
				ResetPlayhead();
				status = StartsDelayed() ? TweenStatus.Delayed : TweenStatus.Playing;
				return;
			}

			// Resume only what this link paused, and only if the user did not
			// take control of the tween while the object was inactive.
			if (linkBehavior == LinkBehavior.PauseOnDisableResumeOnEnable
				&& wasLinkPaused
				&& status == TweenStatus.Paused)
			{
				status = TweenStatus.Playing;
				InvokeOnPlay();
			}
		}

		// Per-tween try/catch around setter and callback invocations. Compiled
		// out entirely under FEATHERTWEEN_RELEASE (Documentation~/architecture/overview.md).
		public bool SafeMode
		{
			get => safeMode;
			set => safeMode = value;
		}

		// With safe mode: a setter exception kills the tween silently and fires
		// OnKill; a callback exception cancels the tween (deferred) after logging.
		// Without it, safe mode logs the setter exception and kills without OnKill.
		public bool CancelOnError
		{
			get => cancelOnError;
			set => cancelOnError = value;
		}

		// Per-tween playback rate. Engine-side: applies to scaled and unscaled
		// time alike (IgnoreTimeScale only opts out of Unity's Time.timeScale).
		// Negative values are rejected in TweenOps; direction is owned by
		// PlayForward / PlayBackward / Reverse.
		public float TimeScale
		{
			get => timeScale;
			set => timeScale = value;
		}

		public virtual void Step(double scaledDelta, double unscaledDelta)
		{
		}

		public void AddOnStart(Action cb) => Add(ref onStart, CallbackEntry.FromAction(cb), cb != null);
		public void AddOnPlay(Action cb) => Add(ref onPlay, CallbackEntry.FromAction(cb), cb != null);
		public void AddOnPause(Action cb) => Add(ref onPause, CallbackEntry.FromAction(cb), cb != null);
		public void AddOnStepComplete(Action cb) => Add(ref onStepComplete, CallbackEntry.FromAction(cb), cb != null);
		public void AddOnComplete(Action cb) => Add(ref onComplete, CallbackEntry.FromAction(cb), cb != null);
		public void AddOnKill(Action cb) => Add(ref onKill, CallbackEntry.FromAction(cb), cb != null);
		public void AddOnRewind(Action cb) => Add(ref onRewind, CallbackEntry.FromAction(cb), cb != null);

		public void AddOnComplete(CallbackEntry entry) => Add(ref onComplete, entry, true);
		public void AddOnKill(CallbackEntry entry) => Add(ref onKill, entry, true);

		public void AddOnRested(Action cb) => Add(ref onRested, CallbackEntry.FromAction(cb), cb != null);

		public void AddOnUpdate(Action<float> cb)
		{
			if (cb == null)
			{
				return;
			}
			onUpdate ??= new List<Action<float>>();
			onUpdate.Add(cb);
		}

		public void AddOnDisposed(Action cb)
		{
			if (cb == null)
			{
				return;
			}
			onDisposed ??= new List<Action>();
			onDisposed.Add(cb);
		}

		// Opens a callback scope like InvokeList does, and for the same reason: what
		// runs here is the user's resumed async method body, not our own code. An
		// earlier version skipped it on the theory that "the awaiter machinery owns
		// what it runs" - it does not, and the omission split the deferral contract
		// by how the animation ended. Anything that ends by COMPLETING (natural end,
		// Complete(), Kill(true)) resumes from InvokeOnComplete, inside its scope;
		// OneShotSignal spends the resume there, so this hook then no-ops. Anything
		// that ends by being KILLED (Kill(false), destroyed target, SetLink kill,
		// safe-mode setter throw) has no OnComplete to fire and resumes from here -
		// at depth 0 without this scope, which applied Kill/Complete/Restart/Reverse
		// inline instead of deferring. Documentation~/api/handles.md states one
		// deferral contract for the whole package; this keeps it true.
		public void InvokeOnDisposed()
		{
			if (onDisposed == null)
			{
				return;
			}
			TweenCommandQueue.EnterCallback();
			try
			{
				for (var i = 0; i < onDisposed.Count; i++)
				{
					var cb = onDisposed[i];
					if (cb == null)
					{
						continue;
					}
#if !FEATHERTWEEN_RELEASE
					if (safeMode)
					{
						try
						{
							cb();
						}
						catch (Exception e)
						{
							// Logged, not routed through HandleCallbackError: the
							// record is already freed, so there is nothing left to
							// cancel. Swallowing here keeps a throwing continuation
							// from unwinding out of TweenStore.Free and stranding
							// the rest of the tick's pendingKills, which would leak
							// their store slots for good.
							UnityEngine.Debug.LogException(e);
						}
						continue;
					}
#endif
					cb();
				}
			}
			finally
			{
				TweenCommandQueue.ExitCallback();
			}
		}

		public void InvokeOnStart() => InvokeList(onStart);
		public void InvokeOnPlay() => InvokeList(onPlay);
		public void InvokeOnPause() => InvokeList(onPause);
		public void InvokeOnStepComplete() => InvokeList(onStepComplete);
		public void InvokeOnComplete() => InvokeList(onComplete);
		public void InvokeOnKill() => InvokeList(onKill);
		public void InvokeOnRewind() => InvokeList(onRewind);

		public void InvokeOnUpdate(float easedT)
		{
			if (onUpdate == null)
			{
				return;
			}
			TweenCommandQueue.EnterCallback();
			try
			{
				for (var i = 0; i < onUpdate.Count; i++)
				{
#if !FEATHERTWEEN_RELEASE
					if (safeMode)
					{
						try
						{
							onUpdate[i]?.Invoke(easedT);
						}
						catch (Exception e)
						{
							HandleCallbackError(e);
						}
						continue;
					}
#endif
					onUpdate[i]?.Invoke(easedT);
				}
			}
			finally
			{
				TweenCommandQueue.ExitCallback();
			}
		}

		// Fires OnStart + the initial OnPlay exactly once per playhead lifecycle,
		// on the first tick that actually renders (matches the no-first-frame-pop
		// snap timing). Subsequent Resume/Play fire OnPlay via TweenOps.
		public void FireStartIfPending()
		{
			if (startFired)
			{
				return;
			}
			startFired = true;
			InvokeOnStart();
			InvokeOnPlay();
		}

		private static void Add(ref List<CallbackEntry> list, CallbackEntry entry, bool valid)
		{
			if (!valid)
			{
				return;
			}
			list ??= new List<CallbackEntry>();
			list.Add(entry);
		}

		private void InvokeList(List<CallbackEntry> list)
		{
			if (list == null)
			{
				return;
			}
			TweenCommandQueue.EnterCallback();
			try
			{
				for (var i = 0; i < list.Count; i++)
				{
#if !FEATHERTWEEN_RELEASE
					if (safeMode)
					{
						try
						{
							list[i].Invoke();
						}
						catch (Exception e)
						{
							HandleCallbackError(e);
						}
						continue;
					}
#endif
					list[i].Invoke();
				}
			}
			finally
			{
				TweenCommandQueue.ExitCallback();
			}
		}

#if !FEATHERTWEEN_RELEASE
		// Safe-mode setter exception: the value write failed mid-step, so the
		// animation contract is broken — kill the tween. CancelOnError kills
		// silently and fires OnKill; without it, log and dispose without OnKill
		// (Documentation~/api/handles.md firing matrix).
		protected void CancelFromError(Exception e)
		{
			if (!cancelOnError)
			{
				UnityEngine.Debug.LogException(e);
			}
			if (Freed || status == TweenStatus.Cancelled)
			{
				return; // it killed itself before throwing
			}
			Status = TweenStatus.Cancelled;
			try
			{
				if (cancelOnError)
				{
					InvokeOnKill();
				}
			}
			finally
			{
				TweenStore.Free(this);
			}
		}

		// Safe-mode callback exception: user-code side effect, always logged.
		// Remaining callbacks in the list still run; CancelOnError additionally
		// cancels the tween (deferred — we are inside a callback scope).
		protected void HandleCallbackError(Exception e)
		{
			UnityEngine.Debug.LogException(e);
			if (cancelOnError && selfId >= 0
				&& (status == TweenStatus.Playing
					|| status == TweenStatus.Delayed
					|| status == TweenStatus.Paused))
			{
				TweenOps.Kill(selfId, TweenStore.GetGeneration(selfId), complete: false);
			}
		}
#endif

		public virtual void Reset()
		{
			status = TweenStatus.Disposed;
			phase = UpdatePhase.Update;
			autoKill = true;
			ignoreTimeScale = false;
			target = null;
			isUnityObject = false;
			groupKey = null;
			group = null;
			timeScale = 1f;
			direction = 1;
			selfId = -1;
			Freed = false;
			Completing = false;
			startFired = false;
			safeMode = SafeModeDefault.Value;
			cancelOnError = false;
			linkTarget = null;
			linkBehavior = LinkBehavior.KillOnDestroy;
			linkWasActive = true;
			linkPaused = false;
			onStart?.Clear();
			onPlay?.Clear();
			onPause?.Clear();
			onUpdate?.Clear();
			onStepComplete?.Clear();
			onComplete?.Clear();
			onKill?.Clear();
			onRewind?.Clear();
			onDisposed?.Clear();
			onRested?.Clear();
		}
	}
}
