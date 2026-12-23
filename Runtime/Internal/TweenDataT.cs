using System;
using System.Collections.Generic;

namespace dyvoid.FeatherTween.Internal
{
	internal class TweenData<T> : TweenData
	{
		private Func<T> getter;
		private Action<T> setter;
		private T startValue;
		private T endValue;
		private float duration;
		private double localTime;
		private IInterpolator<T> interpolator;
		private bool relative;
		private EaseRef ease;

		private int loopCount;
		private LoopType loopType;
		private float delay;
		private DelayType delayType;

		private SnapMode snapMode;
		private T fromValue;
		private bool snapPending;
		// A From tween reads its end from the target. When it snaps again the target
		// may still hold a value the tween wrote itself, which is not a new end.
		private bool fromEndCaptured;
		private bool keepFromEnd;

		private int lastCycleIndex;
		private bool stopAtNextBoundary;
		private bool stopAtStartBoundary;

		// Bumped whenever something repositions the playhead. A step or seek that
		// called user code compares it to notice that a Seek issued there has
		// replaced the position it was working from.
		private int moveVersion;

		// The playhead was reset but the target still shows where it was before.
		private bool valueStale;

		// Incremental-loop cycle base cache. cycleIndex advances by at most 1 per
		// step, so tracking the last base keeps GetCycleEnds O(1) amortized instead
		// of O(cycleIndex) per frame; -1 means invalid (recompute from startValue).
		private int incrementalCacheIndex = -1;
		private T incrementalCacheBase;

		public Func<T> Getter
		{
			get => getter;
			set => getter = value;
		}

		public Action<T> Setter
		{
			get => setter;
			set => setter = value;
		}

		public T StartValue
		{
			get => startValue;
			set => startValue = value;
		}

		public T EndValue
		{
			get => endValue;
			set => endValue = value;
		}

		public float Duration
		{
			get => duration;
			set => duration = value;
		}

		public double LocalTime
		{
			get => localTime;
			set => localTime = value;
		}

		public IInterpolator<T> Interpolator
		{
			get => interpolator;
			set => interpolator = value;
		}

		public bool Relative
		{
			get => relative;
			set => relative = value;
		}

		public EaseRef Ease
		{
			get => ease;
			set => ease = value;
		}

		public int LoopCount
		{
			get => loopCount;
			set => loopCount = value;
		}

		public LoopType LoopType
		{
			get => loopType;
			set => loopType = value;
		}

		public float Delay
		{
			get => delay;
			set => delay = value;
		}

		public DelayType DelayType
		{
			get => delayType;
			set => delayType = value;
		}

		public SnapMode SnapMode
		{
			get => snapMode;
			set => snapMode = value;
		}

		public T FromValue
		{
			get => fromValue;
			set => fromValue = value;
		}

		public bool SnapPending
		{
			get => snapPending;
			set => snapPending = value;
		}

		public override double WindowTime => localTime;

		public override double CycleDuration => duration;

		public override float TotalProgress
		{
			get
			{
				if (duration <= 0f)
				{
					return 1f;
				}
				// Same slot math as Step: EveryLoop delays live inside the
				// cycle slot, a FirstLoop delay sits before cycle 0.
				var everyLoop = delayType == DelayType.EveryLoop && delay > 0f;
				double cycleSlot = everyLoop ? (delay + (double)duration) : duration;
				double firstDelayOffset = everyLoop ? 0d : delay;
				var active = localTime - firstDelayOffset;
				if (active < 0d)
				{
					active = 0d;
				}
				var p = loopCount < 0
					? (active % cycleSlot) / cycleSlot
					: active / (cycleSlot * loopCount);
				return (float)(p > 1d ? 1d : (p < 0d ? 0d : p));
			}
		}

		// Samples and writes one value: the eased position in a cycle, or the
		// cycle's end value outright. The interpolator and a custom ease are user
		// code as much as the setter is, so they get the same safe-mode treatment.
		private bool Render(int cycleIndex, float t, bool atCycleEnd, out float easedT)
		{
#if !FEATHERTWEEN_RELEASE
			if (SafeMode)
			{
				T sample;
				try
				{
					sample = Sample(cycleIndex, t, atCycleEnd, out easedT);
				}
				catch (Exception e)
				{
					easedT = 0f;
					CancelFromError(e);
					return false;
				}
				return ApplySetter(sample);
			}
#endif
			return ApplySetter(Sample(cycleIndex, t, atCycleEnd, out easedT));
		}

		private T Sample(int cycleIndex, float t, bool atCycleEnd, out float easedT)
		{
			GetCycleEnds(cycleIndex, out var cycleFrom, out var cycleTo);
			if (atCycleEnd)
			{
				easedT = 1f;
				return cycleTo;
			}
			easedT = EaseInCycle(cycleIndex, t);
			return interpolator.Lerp(cycleFrom, cycleTo, easedT);
		}

		// All value writes funnel through here. Safe mode wraps the setter in a
		// try/catch; a throw kills the tween (CancelFromError) and the caller
		// must stop touching it. Returns false when the tween is dead afterwards:
		// killed by the error path, or killed or completed by the setter itself - a setter runs
		// outside any callback scope, so a Kill() it issues (on this tween, its
		// target, or its parent sequence) applies immediately, and nothing else
		// may fire on the record after its OnKill.
		// FEATHERTWEEN_RELEASE compiles the wrapper out to a bare call.
		private bool ApplySetter(T value)
		{
			var before = Status;
			valueStale = false;
#if !FEATHERTWEEN_RELEASE
			if (SafeMode)
			{
				try
				{
					setter(value);
				}
				catch (Exception e)
				{
					CancelFromError(e);
					return false;
				}
				return SurvivedSetter(before);
			}
#endif
			setter(value);
			return SurvivedSetter(before);
		}

		// Seeking a completed record writes values too, so Completed only means
		// "done" when it was not the status going in.
		private bool SurvivedSetter(TweenStatus before)
		{
			return !Freed && Status != TweenStatus.Cancelled
				&& (Status != TweenStatus.Completed || before == TweenStatus.Completed);
		}

		public override bool ResolveStartValues()
		{
			if (!snapPending)
			{
				return true;
			}
			var previousEnd = endValue;
			if (!TryCapture(previousEnd, afterSnap: false))
			{
				return false;
			}
			snapPending = false;
			incrementalCacheIndex = -1;
			if (snapMode == SnapMode.None || setter == null)
			{
				return !Freed && Status != TweenStatus.Cancelled; // a getter can kill too
			}
			if (!ApplySetter(startValue))
			{
				return false;
			}
			if (snapMode == SnapMode.From)
			{
				if (fromEndCaptured && !TryCapture(previousEnd, afterSnap: true))
				{
					return false;
				}
				if (Freed || Status == TweenStatus.Cancelled)
				{
					return false;
				}
				fromEndCaptured = true;
				keepFromEnd = false;
			}
			return true;
		}

		private bool TryCapture(T previousEnd, bool afterSnap)
		{
#if !FEATHERTWEEN_RELEASE
			// A sequence child resolves in the middle of a tick, where a throwing
			// getter or interpolator would take every other tween down with it. A
			// root tween resolves inside Start() (no slot yet): its caller gets the
			// exception.
			if (SafeMode && SelfId >= 0)
			{
				try
				{
					Capture(previousEnd, afterSnap);
				}
				catch (Exception e)
				{
					CancelFromError(e);
					return false;
				}
				return true;
			}
#endif
			Capture(previousEnd, afterSnap);
			return true;
		}

		private void Capture(T previousEnd, bool afterSnap)
		{
			if (!afterSnap)
			{
				CaptureEndpoints();
				return;
			}
			// The start value was just written. If the target reads the same as
			// before, it was still resting there after a backward pass. Comparing two
			// reads instead of a read with startValue survives lossy properties, such
			// as a world position under a parent.
			if (keepFromEnd
				|| (getter != null && EqualityComparer<T>.Default.Equals(getter(), endValue)))
			{
				endValue = previousEnd;
			}
		}

		private void CaptureEndpoints()
		{
			// fromValue holds the pristine user-supplied value (the relative delta
			// for None, the 'from' argument otherwise) so re-resolving after a
			// Restart re-arm cannot compound mutated state.
			switch (snapMode)
			{
				case SnapMode.None:
					startValue = getter != null ? getter() : default;
					if (relative)
					{
						endValue = interpolator.Add(startValue, fromValue);
					}
					break;
				case SnapMode.From:
					startValue = fromValue;
					endValue = getter != null ? getter() : default;
					break;
				case SnapMode.FromTo:
					startValue = fromValue;
					break;
			}
		}

		public override void RearmStartValues(bool midWindow)
		{
			snapPending = true;
			keepFromEnd |= midWindow;
		}

		public override void SetRemainingCyclesAbsolute(int cycles)
		{
			if (cycles < 0)
			{
				// Same rule as Build(): with no duration the cycle index diverges
				// (millions of loop boundaries per tick).
				if (duration <= 0f)
				{
					throw new InvalidOperationException(
						"[FeatherTween] duration must be > 0 when looping forever (SetRemainingCycles(-1)).");
				}
				loopCount = -1;
			}
			else
			{
				// The in-progress cycle counts as the first remaining one, so 0
				// clamps to 1; a loopCount of 0 would never satisfy any completion
				// check and loop forever.
				loopCount = lastCycleIndex + (cycles == 0 ? 1 : cycles);
			}
		}

		public override void SetStopAtNextBoundary(bool stopAtEndValue)
		{
			stopAtNextBoundary = stopAtEndValue;
			stopAtStartBoundary = !stopAtEndValue;
		}

		public override void ResetPlayhead()
		{
			var wasRendered = StartFired;
			base.ResetPlayhead();
			moveVersion++;
			valueStale |= wasRendered;
			localTime = 0d;
			lastCycleIndex = 0;
			stopAtNextBoundary = false;
			stopAtStartBoundary = false;
			incrementalCacheIndex = -1;
		}

		public override bool StartsDelayed()
		{
			return delay > 0f && delayType == DelayType.FirstLoop;
		}

		// At or before cycle 0's content start; the value is the start value
		// anywhere in the leading delay.
		// A zero-duration tween has both ends there; the direction it completed in
		// tells them apart.
		public override bool IsAtStart => loopCount > 0 && localTime <= delay && (duration > 0f || Direction < 0);

		public override bool IsAtEnd
		{
			get
			{
				var everyLoop = delayType == DelayType.EveryLoop && delay > 0f;
				double cycleSlot = everyLoop ? (delay + (double)duration) : Math.Max(duration, 1e-9);
				double firstDelayOffset = everyLoop ? 0d : delay;
				return loopCount > 0 && localTime >= firstDelayOffset + cycleSlot * loopCount;
			}
		}

		public override bool LeaveCompleted(int newDirection)
		{
			stopAtNextBoundary = false;
			stopAtStartBoundary = false;
			Direction = newDirection;

			// Completion can leave lastCycleIndex one past the cycle the playhead
			// is about to travel through. Its boundary callback already fired, so
			// re-derive the index instead of letting the next step cross again.
			// The tolerance absorbs the rounding in (offset + n * slot) - offset.
			var everyLoop = delayType == DelayType.EveryLoop && delay > 0f;
			double cycleSlot = everyLoop ? (delay + (double)duration) : Math.Max(duration, 1e-9);
			double firstDelayOffset = everyLoop ? 0d : delay;
			var cycles = (localTime - firstDelayOffset) / cycleSlot;
			var index = newDirection > 0
				? (int)Math.Floor(cycles + 1e-6)
				: (int)Math.Ceiling(cycles - 1e-6) - 1;
			if (loopCount > 0 && index >= loopCount)
			{
				index = loopCount - 1;
			}
			lastCycleIndex = index < 0 ? 0 : index;

			Status = delayType == DelayType.FirstLoop && localTime < delay
				? TweenStatus.Delayed
				: TweenStatus.Playing;
			return true;
		}

		public override void ForceComplete()
		{
			// A sequence child the parent has not reached yet has no endpoints.
			if (!ResolveStartValues())
			{
				return;
			}

			// Sync the playhead to the completed position so a later Seek on a
			// non-autokill tween starts from where Complete() left it (phase 1.15).
			var everyLoop = delayType == DelayType.EveryLoop && delay > 0f;
			double cycleSlot = everyLoop ? (delay + (double)duration) : Math.Max(duration, 1e-9);
			double firstDelayOffset = everyLoop ? 0d : delay;
			var completedCycles = loopCount > 0 ? loopCount : lastCycleIndex + 1;
			var endTime = firstDelayOffset + cycleSlot * completedCycles;
			localTime = endTime;

			var finalIndex = loopCount > 0 ? loopCount - 1 : lastCycleIndex;
			if (setter != null && !Render(finalIndex, 1f, atCycleEnd: true, out _))
			{
				return;
			}

			// Complete()/Kill(true) fire OnStepComplete for the remaining loop
			// boundaries; an infinite loop completes its current iteration (Documentation~/api/handles.md).
			var remaining = loopCount < 0 ? 1 : loopCount - lastCycleIndex;
			var version = moveVersion;
			for (var i = 0; i < remaining; i++)
			{
				InvokeOnStepComplete();
			}
			if (moveVersion != version)
			{
				// A Seek from one of those callbacks: completing wins.
				localTime = endTime;
				if (setter != null && !Render(finalIndex, 1f, atCycleEnd: true, out _))
				{
					return;
				}
			}
			if (loopCount > 0)
			{
				lastCycleIndex = loopCount;
			}
			else if (loopCount < 0)
			{
				lastCycleIndex++;
			}
		}

		public override void Step(double scaledDelta, double unscaledDelta)
		{
			if (Status != TweenStatus.Playing && Status != TweenStatus.Delayed)
			{
				return;
			}

			var dir = Direction;
			var dt = (IgnoreTimeScale ? unscaledDelta : scaledDelta) * TimeScale;

			var everyLoop = delayType == DelayType.EveryLoop && delay > 0f;
			// Double addition, matching ForceComplete/TotalProgress: a float-summed
			// slot can land localTime on the other side of a cycle boundary.
			double cycleSlot = everyLoop ? (delay + (double)duration) : Math.Max(duration, 1e-9);
			double firstDelayOffset = everyLoop ? 0d : delay;

			var version = ++moveVersion;
			var rewinds = 0;
			var previousTime = localTime;
			localTime += dt * dir;

			// CompleteAtCycleStart: settle where the current cycle's content
			// starts, before an EveryLoop delay or the cycle below is entered.
			if (dir < 0 && stopAtStartBoundary)
			{
				var cycleStart = cycleSlot * lastCycleIndex + delay;
				if (localTime <= cycleStart)
				{
					localTime = cycleStart;
					if (RenderCycleStart(lastCycleIndex) && moveVersion == version)
					{
						RestAtStart(explicitStop: true);
					}
					return;
				}
			}

			// Both delay types put cycle 0's content start at localTime == delay.
			// A finite tween counts that delay back down and rests at playhead 0
			// (ADR 0015). An infinite tween wraps instead, below.
			if (dir < 0 && loopCount > 0 && localTime <= delay)
			{
				StepIntoStart(previousTime);
				return;
			}

			if (loopCount < 0)
			{
				// ADR 0009: infinite loops wrap on a backward crossing instead of
				// clamping. A FirstLoop delay sits before cycle 0 only, so the wrap
				// floor is the delay offset — the initial delay is never re-entered
				// backward (it still plays out forward). An EveryLoop delay lives
				// inside the cycle slot, so the wrap re-enters the previous cycle's
				// delay region (phase 1.15).
				if (dir < 0 && localTime < firstDelayOffset)
				{
					var slots = Math.Ceiling((firstDelayOffset - localTime) / cycleSlot);
					// Still inside the initial delay, only its edge was crossed.
					var crossed = previousTime < firstDelayOffset ? 1d : lastCycleIndex + slots;
					rewinds = crossed < int.MaxValue ? (int)crossed : int.MaxValue;
					// Yoyo and Rewind alternate legs: land in a cycle of the same
					// parity as the one walked back into, or the value jumps.
					var odd = (loopType == LoopType.Yoyo || loopType == LoopType.Rewind) && slots % 2d != 0d;
					localTime += cycleSlot * (odd ? slots + 1d : slots);
					lastCycleIndex = odd ? 1 : 0;
				}
			}

			if (!everyLoop && localTime < delay)
			{
				Status = TweenStatus.Delayed;
				return;
			}

			var activeLocalTime = localTime - firstDelayOffset;
			if (activeLocalTime < 0d)
			{
				activeLocalTime = 0d;
			}

			var cycleIndex = CycleAt(activeLocalTime, cycleSlot);
			// Sitting exactly on a boundary, the floor above names the cycle after
			// it, but a backward playhead is still at the end of the one before.
			// Only visible on a zero-delta tick, e.g. PlayBackward() on a
			// completed tween while Time.timeScale is 0.
			if (dir < 0 && cycleIndex > lastCycleIndex)
			{
				cycleIndex = lastCycleIndex;
			}

			var inSlot = activeLocalTime - cycleIndex * cycleSlot;

			var inDelay = false;
			float tInCycle;
			if (everyLoop && inSlot < delay)
			{
				inDelay = true;
				tInCycle = 0f;
			}
			else
			{
				var cycleStartOffset = everyLoop ? delay : 0d;
				var cycleElapsed = inSlot - cycleStartOffset;
				if (duration <= 0f)
				{
					tInCycle = 1f;
				}
				else
				{
					tInCycle = (float)(cycleElapsed / duration);
					if (tInCycle > 1f) tInCycle = 1f;
					if (tInCycle < 0f) tInCycle = 0f;
				}
			}

			var entryCycleIndex = lastCycleIndex;
			var completed = false;
			var completedByExhaustion = false;
			if (dir > 0 && loopCount > 0 && cycleIndex >= loopCount)
			{
				completed = true;
				completedByExhaustion = true;
				cycleIndex = loopCount - 1;
				tInCycle = 1f;
				// Drop the overshoot, so PlayBackward() leaves from the end.
				localTime = firstDelayOffset + cycleSlot * loopCount;
			}

			var stoppedAtBoundary = false;
			if (dir > 0 && cycleIndex > lastCycleIndex)
			{
				if (stopAtNextBoundary)
				{
					completed = true;
					completedByExhaustion = false;
					stoppedAtBoundary = true;
					tInCycle = 1f;
					cycleIndex = lastCycleIndex;
					localTime = firstDelayOffset + cycleSlot * (lastCycleIndex + 1);
				}
				else
				{
					lastCycleIndex = cycleIndex;
				}
			}
			else if (dir < 0 && cycleIndex < lastCycleIndex)
			{
				rewinds = lastCycleIndex - cycleIndex;
				lastCycleIndex = cycleIndex;
			}
			if (completed)
			{
				// The overshoot reads as the delay of a cycle that will not play.
				inDelay = false;
			}

			// Before any callback, so a Pause() issued from one is not overwritten.
			Status = inDelay ? TweenStatus.Delayed : TweenStatus.Playing;
			FireRewinds(rewinds);
			if (moveVersion != version)
			{
				return; // a callback moved the playhead; this step's sample is stale
			}

			if (inDelay)
			{
				if (cycleIndex > 0 && !Render(cycleIndex - 1, 1f, atCycleEnd: true, out _))
				{
					return;
				}
			}
			else
			{
				FireStartIfPending();
				if (moveVersion != version || !Render(cycleIndex, tInCycle, atCycleEnd: false, out var easedT))
				{
					return;
				}
				InvokeOnUpdate(easedT);
				if (moveVersion != version)
				{
					return;
				}
			}

			// Forward boundary crossings, including the final one on natural
			// completion (Documentation~/api/handles.md: "per loop end").
			if (dir > 0)
			{
				var boundaries = 0;
				if (completedByExhaustion)
				{
					boundaries = loopCount - entryCycleIndex;
				}
				else if (stoppedAtBoundary)
				{
					boundaries = 1;
				}
				else if (cycleIndex > entryCycleIndex)
				{
					boundaries = cycleIndex - entryCycleIndex;
				}
				for (var i = 0; i < boundaries; i++)
				{
					InvokeOnStepComplete();
				}
			}

			if (completed && moveVersion == version)
			{
				if (completedByExhaustion)
				{
					lastCycleIndex = loopCount; // ForceComplete must not refire boundaries
				}
				Status = TweenStatus.Completed;
				InvokeOnComplete();
				// No OnKill here: natural completion never fires OnKill (Documentation~/api/handles.md).
			}
		}

		public override void SeekTo(double seconds, bool fireCallbacks)
		{
			var everyLoop = delayType == DelayType.EveryLoop && delay > 0f;
			double cycleSlot = everyLoop ? (delay + (double)duration) : Math.Max(duration, 1e-9);
			double firstDelayOffset = everyLoop ? 0d : delay;

			if (seconds < 0d)
			{
				seconds = 0d;
			}
			if (loopCount > 0)
			{
				var total = firstDelayOffset + cycleSlot * loopCount;
				if (seconds > total)
				{
					seconds = total;
				}
			}

			// A seek before the first tick still needs start-value capture; the
			// snapPending guard makes this a no-op when already resolved.
			if (!ResolveStartValues())
			{
				return;
			}

			var version = ++moveVersion;
			localTime = seconds;

			var activeLocalTime = seconds - firstDelayOffset;
			if (activeLocalTime < 0d)
			{
				activeLocalTime = 0d;
			}
			var cycleIndex = CycleAt(activeLocalTime, cycleSlot);
			if (loopCount > 0 && cycleIndex >= loopCount)
			{
				cycleIndex = loopCount - 1;
			}
			var inSlot = activeLocalTime - cycleIndex * cycleSlot;

			float tInCycle;
			var cycleStartOffset = everyLoop ? delay : 0d;
			var cycleElapsed = inSlot - cycleStartOffset;
			if (duration <= 0f)
			{
				tInCycle = 1f;
			}
			else
			{
				tInCycle = (float)(cycleElapsed / duration);
				if (tInCycle > 1f) tInCycle = 1f;
				if (tInCycle < 0f) tInCycle = 0f;
			}

			var previousCycle = lastCycleIndex;
			lastCycleIndex = cycleIndex;
			if (fireCallbacks)
			{
				for (var i = previousCycle; i < cycleIndex; i++)
				{
					InvokeOnStepComplete();
				}
				for (var i = previousCycle; i > cycleIndex; i--)
				{
					InvokeOnRewind();
				}
				if (moveVersion != version)
				{
					return; // a nested Seek from a boundary callback wins
				}
			}

			if (setter == null)
			{
				return;
			}
			if (everyLoop && inSlot < delay && cycleIndex > 0)
			{
				// Between cycles the previous one's end value holds, as in Step.
				Render(cycleIndex - 1, 1f, atCycleEnd: true, out _);
				return;
			}
			if (Render(cycleIndex, tInCycle, atCycleEnd: false, out var easedT) && fireCallbacks)
			{
				InvokeOnUpdate(easedT);
			}
		}

		// Every seek position of a zero-duration tween samples its end.
		public override void RewindWindow(bool fireCallbacks)
		{
			if (duration > 0f)
			{
				base.RewindWindow(fireCallbacks);
				return;
			}
			if (ResolveStartValues() && setter != null
				&& Render(0, 0f, atCycleEnd: false, out var easedT) && fireCallbacks)
			{
				InvokeOnUpdate(easedT);
			}
		}

		// Whole cycles in an active time. Clamped before the cast: past
		// int.MaxValue slots (a zero-duration tween's slot is a nanosecond) the
		// cast is undefined and used to come out negative.
		private int CycleAt(double activeTime, double cycleSlot)
		{
			var cycles = Math.Floor(activeTime / cycleSlot);
			var limit = loopCount > 0 ? loopCount : int.MaxValue;
			if (cycles >= limit)
			{
				return limit;
			}
			return cycles > 0d ? (int)cycles : 0;
		}

		// Backward arrival at or before cycle 0's content start.
		private void StepIntoStart(double previousTime)
		{
			var version = moveVersion;
			var rewinds = lastCycleIndex;
			lastCycleIndex = 0;
			var inDelay = localTime > 0d;
			if (!inDelay)
			{
				localTime = 0d;
			}
			// Before any callback, so a Pause() issued from one is not overwritten.
			Status = inDelay ? TweenStatus.Delayed : TweenStatus.Playing;

			// Only on the way in: the delay itself writes nothing.
			if (previousTime > delay || (duration <= 0f && previousTime >= delay))
			{
				if (!RenderCycleStart(0))
				{
					return;
				}
			}
			else if (!inDelay && valueStale && setter != null
				&& !Render(0, 0f, atCycleEnd: false, out _))
			{
				// Restarted and turned around before anything was rendered: the
				// target still held its old value.
				return;
			}
			if (moveVersion == version)
			{
				FireRewinds(rewinds);
			}
			if (inDelay || moveVersion != version)
			{
				return;
			}
			RestAtStart(explicitStop: false);
		}

		// Renders the first sample of a cycle. Returns false when the write
		// killed the tween.
		private bool RenderCycleStart(int cycleIndex)
		{
			FireStartIfPending();
			if (!Render(cycleIndex, 0f, atCycleEnd: false, out var easedT))
			{
				return false;
			}
			InvokeOnUpdate(easedT);
			return true;
		}

		private void FireRewinds(int count)
		{
			for (var i = 0; i < count; i++)
			{
				InvokeOnRewind();
			}
		}

		// Eased progress from cycleFrom toward cycleTo. Rewind shares Yoyo's
		// swapped endpoints on odd cycles but replays the forward cycle backward
		// in time, so its progress is the mirrored ease: Lerp(end, start,
		// 1 - ease(1 - t)) equals Lerp(start, end, ease(1 - t)), the forward
		// sample at 1 - t. Yoyo applies the ease forward on the return leg too.
		private float EaseInCycle(int cycleIndex, float t)
		{
			if (loopType == LoopType.Rewind && (cycleIndex & 1) == 1)
			{
				return 1f - ease.Evaluate(1f - t);
			}
			return ease.Evaluate(t);
		}

		private void GetCycleEnds(int cycleIndex, out T cycleFrom, out T cycleTo)
		{
			switch (loopType)
			{
				case LoopType.Yoyo:
				case LoopType.Rewind:
					if ((cycleIndex & 1) == 1)
					{
						cycleFrom = endValue;
						cycleTo = startValue;
					}
					else
					{
						cycleFrom = startValue;
						cycleTo = endValue;
					}
					break;
				case LoopType.Incremental:
				{
					var delta = interpolator.Subtract(endValue, startValue);
					if (cycleIndex == 0)
					{
						incrementalCacheBase = startValue;
					}
					else if (incrementalCacheIndex == cycleIndex - 1)
					{
						incrementalCacheBase = interpolator.Add(incrementalCacheBase, delta);
					}
					else if (incrementalCacheIndex != cycleIndex)
					{
						// Backward jump or cold cache: recompute once from scratch.
						var shifted = startValue;
						for (var i = 0; i < cycleIndex; i++)
						{
							shifted = interpolator.Add(shifted, delta);
						}
						incrementalCacheBase = shifted;
					}
					incrementalCacheIndex = cycleIndex;
					cycleFrom = incrementalCacheBase;
					cycleTo = interpolator.Add(incrementalCacheBase, delta);
					break;
				}
				default:
					cycleFrom = startValue;
					cycleTo = endValue;
					break;
			}
		}

		public override void ReturnToPool()
		{
			TweenDataPool<T>.Return(this);
		}

		public override void Reset()
		{
			base.Reset();
			getter = null;
			setter = null;
			startValue = default;
			endValue = default;
			duration = 0f;
			localTime = 0d;
			interpolator = null;
			relative = false;
			ease = Easing.Linear();
			loopCount = 1;
			loopType = LoopType.Restart;
			delay = 0f;
			delayType = DelayType.FirstLoop;
			snapMode = SnapMode.None;
			fromEndCaptured = false;
			keepFromEnd = false;
			fromValue = default;
			snapPending = false;
			valueStale = false;
			lastCycleIndex = 0;
			stopAtNextBoundary = false;
			stopAtStartBoundary = false;
			incrementalCacheIndex = -1;
			incrementalCacheBase = default;
		}
	}
}
