using System;
using System.Collections.Generic;

namespace dyvoid.FeatherTween.Internal
{
	internal sealed class SequenceData : TweenData
	{
		private SequenceChildEntry[] entries;
		private readonly List<Action> callbacks;
		private double duration;
		private readonly float delay;
		private readonly SequenceCancelBehavior cancelBehavior;
		private int loopCount; // mutable: SetRemainingCyclesAbsolute rewrites it
		private readonly LoopType loopType;

		// Post-delay position spanning all cycles: [0, duration * loopCount].
		private double playheadTotal;
		private double delayRemaining;
		private int orderCounter;

		// SetRemainingCycles(bool): stop at the next cycle boundary in the
		// travel direction (mirrors TweenData<T>).
		private bool stopAtNextBoundary;
		private bool stopAtStartBoundary;

		// The cycle the entries are currently armed for. Crossing a cycle
		// boundary (boundary callback + re-arm) happens when the walk leaves the
		// boundary, not when it arrives: arriving cannot know which way the
		// playhead goes next. Comparing against this on departure is what makes
		// a tick that lands exactly on a boundary still cross it afterwards.
		private int entriesCycle;

		// Bumped by everything that repositions the playhead. A walk that called
		// user code compares it, so a Seek or Restart issued there replaces the
		// walk instead of being overwritten by the rest of it.
		private int walkVersion;
		private int walkDepth;

		// CompleteAtCycleEnd() from a callback of the step in progress: the step
		// clamped its target before the walk, so the walk has to clamp itself.
		private bool inStep;
		private bool stopMidStep;

		// Killed by its cancel policy, which an enclosing sequence may share.
		private bool cancelledByPolicy;

		// Set by a parent that is force-completing: an AddPause in here must not
		// halt a walk whose whole point is to reach the end.
		private bool crossPauses;

		// True while the entry array is being walked and must not be spliced.
		public bool IsWalking => walkDepth > 0;

		// Set by DisposeUnstarted so OnFree cascades without OnKill.
		private bool unstarted;

		public override double CycleDuration => duration;

		// Progress across all loops [0,1]; an infinite loop reports progress
		// within its current cycle.
		public override float TotalProgress
		{
			get
			{
				var total = loopCount < 0 ? duration : TotalDuration;
				if (total <= 0d)
				{
					return 1f;
				}
				var p = loopCount < 0
					? (playheadTotal % duration) / duration
					: playheadTotal / total;
				return (float)(p > 1d ? 1d : (p < 0d ? 0d : p));
			}
		}

		private double TotalDuration => loopCount < 0 ? double.PositiveInfinity : duration * loopCount;

		public SequenceData(
			SequenceChildEntry[] entries,
			List<Action> callbacks,
			double duration,
			float delay,
			SequenceCancelBehavior cancelBehavior,
			int loopCount = 1,
			LoopType loopType = LoopType.Restart)
		{
			this.entries = entries;
			this.callbacks = callbacks;
			this.duration = duration;
			this.delay = delay;
			this.cancelBehavior = cancelBehavior;
			this.loopCount = loopCount == 0 ? 1 : loopCount;
			// Incremental has no sequence-level meaning (children re-snap from
			// current values on each cycle, so relative children shift naturally);
			// treat it as Restart. A sequence's Yoyo already walks odd cycles
			// backward in time, so every child replays time-reversed: that is
			// exactly Rewind, and the two share one code path here.
			this.loopType = loopType == LoopType.Yoyo || loopType == LoopType.Rewind
				? LoopType.Yoyo
				: LoopType.Restart;
			delayRemaining = delay;
			for (var i = 0; i < entries.Length; i++)
			{
				if (entries[i].Order >= orderCounter)
				{
					orderCounter = entries[i].Order + 1;
				}
			}
		}

		public override bool StartsDelayed() => delay > 0f;

		public override void SetRemainingCyclesAbsolute(int cycles)
		{
			if (cycles < 0)
			{
				loopCount = -1;
				return;
			}
			// Mirrors TweenData<T>: the in-progress cycle counts as the first
			// of the remaining ones, so 0 clamps to 1 (loopCount 0 would never
			// satisfy any completion check).
			// Mid-walk the playhead already stands where the walk is heading; the
			// cycle being played is the one the entries are armed for.
			var current = IsWalking ? entriesCycle : CurrentCycle(forward: true);
			loopCount = current + (cycles == 0 ? 1 : cycles);
		}

		public override void SetStopAtNextBoundary(bool stopAtEndValue)
		{
			stopAtNextBoundary = stopAtEndValue;
			stopAtStartBoundary = !stopAtEndValue;
			stopMidStep = inStep && stopAtEndValue;
		}

		public override void Step(double scaledDelta, double unscaledDelta)
		{
			if (Status != TweenStatus.Playing && Status != TweenStatus.Delayed)
			{
				return;
			}

			var dt = (IgnoreTimeScale ? unscaledDelta : scaledDelta) * TimeScale * Direction;

			if (delayRemaining > 0d)
			{
				if (dt < 0d)
				{
					// Reversed inside the delay: the delay is part of the timeline
					// (phase 1.15), so it counts back toward playhead 0 (a fully
					// restored delay) instead of stalling.
					delayRemaining -= dt;
					if (delayRemaining > delay)
					{
						delayRemaining = delay;
					}
					if (delayRemaining >= delay)
					{
						RestAtStart(explicitStop: false);
						return;
					}
					Status = TweenStatus.Delayed;
					return;
				}
				if (dt <= delayRemaining)
				{
					delayRemaining -= dt;
					Status = TweenStatus.Delayed;
					return;
				}
				dt -= delayRemaining;
				delayRemaining = 0d;
			}

			Status = TweenStatus.Playing;
			FireStartIfPending();

			var target = playheadTotal + dt;

			// SetRemainingCycles(bool): clamp the walk at the next cycle
			// boundary in the travel direction and complete there.
			var stoppedAtBoundary = false;
			var stoppedForward = false;
			if (duration > 0d)
			{
				if (dt > 0d && stopAtNextBoundary)
				{
					var boundary = (CurrentCycle(forward: true) + 1) * duration;
					if (target >= boundary)
					{
						target = boundary;
						stoppedAtBoundary = true;
						stoppedForward = true;
					}
				}
				else if (dt < 0d && stopAtStartBoundary)
				{
					var boundary = CurrentCycle(forward: false) * duration;
					if (target <= boundary)
					{
						target = boundary;
						stoppedAtBoundary = true;
					}
				}
			}

			inStep = true;
			bool paused;
			bool stopRequested;
			try
			{
				if (!AdvanceTo(target, fire: true, haltOnPause: !crossPauses, out paused))
				{
					return; // killed itself mid-walk, or a Seek/Restart took over
				}
			}
			finally
			{
				inStep = false;
				stopRequested = stopMidStep;
				stopMidStep = false;
			}
			if (stopRequested && Direction > 0 && duration > 0d && playheadTotal >= (entriesCycle + 1) * duration)
			{
				stoppedAtBoundary = true;
				stoppedForward = true;
			}

			// Reversed past playhead 0: the walk clamps there and the overshoot
			// re-enters the initial delay, counting it back up (phase 1.15).
			if (target < 0d && delay > 0f && !paused)
			{
				delayRemaining = Math.Min(delay, -target);
			}

			var version = walkVersion;
			InvokeOnUpdate(CycleProgress());
			if (walkVersion != version)
			{
				return;
			}

			if (delayRemaining > 0d && delayRemaining < delay)
			{
				if (Status == TweenStatus.Paused)
				{
					return; // paused from a callback; the delay resumes with it
				}
				Status = TweenStatus.Delayed;
				return;
			}

			if (paused)
			{
				Status = TweenStatus.Paused;
				InvokeOnPause();
				return;
			}

			if (stoppedAtBoundary)
			{
				// The clamp targets the nearest boundary, so the walk crossed
				// no intermediate ones; fire this boundary's callback here.
				if (!stoppedForward)
				{
					RestAtStart(explicitStop: true);
					return;
				}
				FinishLastCycle(version);
				return;
			}

			// Nothing left to walk back through. With a delay, playhead 0 is only
			// the content start: the delay has to be counted back up first.
			if (Direction < 0 && playheadTotal <= 0d && delayRemaining >= delay)
			{
				if (duration <= 0d)
				{
					// No extent to walk, so no walk rewound the entries.
					if (!AdvanceLocalBackward(-1d, fire: true, version))
					{
						return;
					}
				}
				RestAtStart(explicitStop: false);
				return;
			}

			if (Direction > 0 && loopCount > 0 && playheadTotal >= TotalDuration)
			{
				// The final cycle boundary is a loop end like any other (Documentation~/api/handles.md).
				FinishLastCycle(version);
			}
		}

		private void FinishLastCycle(int version)
		{
			InvokeOnStepComplete();
			if (walkVersion != version)
			{
				return; // it sought elsewhere, so this is not the end after all
			}
			Status = TweenStatus.Completed;
			InvokeOnComplete();
			// No OnKill: natural completion never fires OnKill (Documentation~/api/handles.md).
		}

		// A zero-duration timeline has both ends at playhead 0; the direction it
		// completed in tells them apart.
		public override bool IsAtStart => duration > 0d ? playheadTotal <= 0d : Direction < 0;
		public override bool IsAtEnd => duration > 0d ? playheadTotal >= TotalDuration : Direction > 0;

		public override bool LeaveCompleted(int newDirection)
		{
			stopAtNextBoundary = false;
			stopAtStartBoundary = false;
			Direction = newDirection;
			Status = delayRemaining > 0d ? TweenStatus.Delayed : TweenStatus.Playing;

			// Completing on a cycle boundary already fired its callback; enter the
			// next cycle silently so departing does not fire it again.
			var c = CurrentCycle(forward: newDirection > 0);
			return c == entriesCycle || EnterCycle(c, fire: false, walkVersion);
		}

		// Repositions the playhead in post-delay total time. Preserves Status,
		// except a pause entry crossed while firing halts and pauses (Documentation~/api/handles.md).
		public override void SeekTo(double seconds, bool fireCallbacks)
		{
			delayRemaining = 0d;
			stopMidStep = false; // clamps the step it was requested in, not this
			if (!AdvanceTo(seconds, fireCallbacks, haltOnPause: fireCallbacks, out var paused))
			{
				return;
			}
			if (fireCallbacks)
			{
				InvokeOnUpdate(CycleProgress());
			}
			if (paused && Status != TweenStatus.Paused)
			{
				Status = TweenStatus.Paused;
				InvokeOnPause();
			}
		}

		// SeekTo works in post-delay time, but a parent's window for this sequence
		// starts before the delay (SequenceBuilder.ConsumeSequence folds the
		// delay into the window length). Without this offset a parent seek
		// rendered a nested delayed sequence 'delay' seconds ahead of what forward
		// playback shows at the same parent time.
		public override void SeekWindow(double windowTime, bool fireCallbacks)
		{
			if (windowTime >= delay)
			{
				SeekTo(windowTime - delay, fireCallbacks);
				return;
			}
			if (duration <= 0d)
			{
				RewindWindow(fireCallbacks);
				delayRemaining = delay - windowTime;
				return;
			}
			// Inside the delay: rest at playhead 0, as a reversed sequence does
			// when it re-enters its delay, with the unelapsed part still to run.
			var version = walkVersion;
			SeekTo(0d, fireCallbacks);
			if (walkVersion == version + 1) // else a callback sought elsewhere
			{
				delayRemaining = delay - windowTime;
			}
		}

		// A zero-length timeline has no backward walk, its entries are undone here.
		public override void RewindWindow(bool fireCallbacks)
		{
			if (duration > 0d)
			{
				base.RewindWindow(fireCallbacks);
				return;
			}
			AdvanceLocalBackward(-1d, fireCallbacks, ++walkVersion);
			delayRemaining = delay;
		}

		public override double WindowTime => delayRemaining > 0d ? delay - delayRemaining : delay + playheadTotal;

		private float CycleProgress()
		{
			if (duration <= 0d)
			{
				return 1f;
			}
			var local = playheadTotal - CurrentCycle(forward: true) * duration;
			var p = local / duration;
			return (float)(p > 1d ? 1d : (p < 0d ? 0d : p));
		}

		// Boundary-aware cycle index for the current playhead. At an exact cycle
		// boundary the forward walker treats it as the start of the next cycle,
		// the backward walker as the end of the previous one.
		private int CurrentCycle(bool forward)
		{
			if (duration <= 0d)
			{
				return 0;
			}
			var c = (int)Math.Floor(playheadTotal / duration);
			if (!forward && playheadTotal == c * duration)
			{
				c--;
			}
			if (c < 0)
			{
				c = 0;
			}
			if (loopCount > 0 && c >= loopCount)
			{
				c = loopCount - 1;
			}
			return c;
		}

		// Walks the playhead to target, cycle by cycle. Yoyo cycles map to
		// backward local walks, so one local walker serves all four
		// direction/loop combinations. Returns false when the walk was cut short,
		// because the sequence was killed or repositioned from inside it; sets
		// paused when a pause entry halted the walk.
		private bool AdvanceTo(double target, bool fire, bool haltOnPause, out bool paused)
		{
			walkDepth++;
			try
			{
				return Walk(target, fire, haltOnPause, ++walkVersion, out paused);
			}
			finally
			{
				walkDepth--;
			}
		}

		private bool Interrupted(int version)
		{
			return Status == TweenStatus.Cancelled || Freed || walkVersion != version;
		}

		private bool Walk(double target, bool fire, bool haltOnPause, int version, out bool paused)
		{
			paused = false;
			var total = TotalDuration;
			var requested = target;
			if (target < 0d)
			{
				target = 0d;
			}
			if (target > total)
			{
				target = total;
			}

			if (duration <= 0d)
			{
				// No timeline to walk, but entries still sit at local 0: a
				// callbacks-only sequence, or one made of zero-duration tweens.
				// Give them a zero-length firing pass; fired entries are marked
				// finished, so repeated ticks do not refire them.
				playheadTotal = target;
				if (requested >= 0d)
				{
					var pauseAt = FindPause(0d, haltOnPause);
					if (!AdvanceLocalForward(0d, fire, haltOnPause, pauseAt, version))
					{
						return false;
					}
					paused = pauseAt >= 0;
				}
				return true;
			}

			if (playheadTotal == target
				&& (requested > target || (!fire && requested == target && target >= total)))
			{
				// Forward push against the end: entries sitting exactly at the
				// playhead (e.g. a callback right after a pause at the sequence
				// end) still need a zero-length firing pass. A silent seek to the end
				// from inside a walk already heading there finishes what it cut off.
				var c = CurrentCycle(forward: true);
				if (loopType != LoopType.Yoyo || (c & 1) == 0)
				{
					var local = playheadTotal - c * duration;
					var pauseAt = FindPause(local, haltOnPause);
					if (!AdvanceLocalForward(local, fire, haltOnPause, pauseAt, version))
					{
						return false;
					}
					paused = pauseAt >= 0;
				}
				return true;
			}

			var guard = 0;
			while (true)
			{
				// Callbacks can shorten what is left to play while it is walked.
				if (stopMidStep && Direction > 0)
				{
					target = Math.Min(target, (entriesCycle + 1) * duration);
				}
				target = Math.Min(target, TotalDuration);
				if (playheadTotal == target)
				{
					break;
				}
				if (++guard > 1_000_000)
				{
					UnityEngine.Debug.LogError("[FeatherTween] Sequence advance walk failed to converge; aborting.");
					break;
				}

				var forward = target > playheadTotal;
				var c = CurrentCycle(forward);
				if (c != entriesCycle && (c > entriesCycle) != IsReversedCycle(entriesCycle))
				{
					// Entries behind a pause at the very end of the cycle were held
					// until resume; let them fire before the cycle is left. (A
					// reversed cycle has its local end where backward play leaves.)
					var held = FindPause(duration, haltOnPause);
					if (!AdvanceLocalForward(duration, fire, haltOnPause, held, version))
					{
						return false;
					}
					if (held >= 0)
					{
						paused = true;
						return true;
					}
				}
				if (c != entriesCycle && !EnterCycle(c, fire, version))
				{
					return false;
				}
				var cycleStart = c * duration;
				var cycleEnd = cycleStart + duration;
				var segTarget = forward ? Math.Min(target, cycleEnd) : Math.Max(target, cycleStart);

				var reversedCycle = IsReversedCycle(c);
				var localFrom = reversedCycle ? cycleEnd - playheadTotal : playheadTotal - cycleStart;
				var localTo = reversedCycle ? cycleEnd - segTarget : segTarget - cycleStart;

				var pauseIndex = -1;
				if (localTo > localFrom)
				{
					pauseIndex = FindPause(localTo, haltOnPause);
					if (pauseIndex >= 0)
					{
						localTo = entries[pauseIndex].Start;
						segTarget = reversedCycle ? cycleEnd - localTo : cycleStart + localTo;
					}
				}

				// Committed before any entry runs: a callback that reads or seeks
				// the playhead has to see where this walk is going, not where it
				// came from, and an exception must not make it walk twice.
				playheadTotal = segTarget;
				var finished = localTo > localFrom || pauseIndex >= 0
					? AdvanceLocalForward(localTo, fire, haltOnPause, pauseIndex, version)
					: AdvanceLocalBackward(localTo, fire, version);
				if (!finished)
				{
					return false;
				}
				if (pauseIndex >= 0)
				{
					paused = true;
					return true;
				}
			}
			return true;
		}

		// Crosses the boundary between the armed cycle and cycle c. Returns false
		// when the boundary callback killed or repositioned the sequence.
		// The entries are placed before the callback runs: a Seek from it walks them.
		private bool EnterCycle(int c, bool fire, int version)
		{
			var forward = c > entriesCycle;
			entriesCycle = c;
			if (forward)
			{
				// Restart replays from armed entries; a Yoyo odd cycle starts from
				// the end state the even cycle just left, and its backward local
				// walk re-arms as it goes.
				if (loopType != LoopType.Yoyo)
				{
					RearmEntries();
				}
				if (fire)
				{
					InvokeOnStepComplete();
				}
			}
			else
			{
				// Entering the previous cycle at its local end. Restart cycles
				// need entries repositioned to their end state; a Yoyo even->odd
				// backward crossing lands at local 0 with entries already
				// re-armed by the walk that got here.
				if (loopType != LoopType.Yoyo)
				{
					SetEntriesToEndState(version);
				}
				if (fire && !Interrupted(version))
				{
					InvokeOnRewind();
				}
			}
			return !Interrupted(version);
		}

		// Index of the unfired pause a forward walk to local time 'to' halts at, or
		// -1. Entries are sorted, so the first match is the earliest.
		private int FindPause(double to, bool haltOnPause)
		{
			if (haltOnPause)
			{
				for (var i = 0; i < entries.Length; i++)
				{
					ref var e = ref entries[i];
					if (e.Kind == SequenceChildKind.Pause && !e.Finished && e.Start <= to)
					{
						return i;
					}
				}
			}
			return -1;
		}

		// Brings the entries forward to cycle-local time 'next'. Returns false when
		// the walk was interrupted (see AdvanceTo).
		private bool AdvanceLocalForward(double next, bool fire, bool haltOnPause, int pauseIndex, int version)
		{
			// Entries after the pause in (start, order) ordering are held until
			// resume, even at the exact same timestamp.
			var limit = pauseIndex >= 0 ? pauseIndex : entries.Length - 1;
			for (var i = 0; i <= limit; i++)
			{
				// A child setter runs outside any callback scope, so it can kill
				// this sequence while it is being walked; the kill already fired
				// OnKill, so nothing else on the timeline may fire. Seek is
				// synchronous even from callbacks and leaves the entries placed
				// for its own target, so the rest of this walk no longer applies.
				if (Interrupted(version))
				{
					return false;
				}

				ref var e = ref entries[i];
				if (e.Finished)
				{
					UndoIfAhead(ref e, next, version);
					continue;
				}

				switch (e.Kind)
				{
					case SequenceChildKind.Callback:
						if (e.Start <= next)
						{
							e.Finished = true;
							if (fire && !InvokeEntryCallback(e.CallbackIndex))
							{
								return false;
							}
						}
						break;
					case SequenceChildKind.Pause:
						if (i == pauseIndex)
						{
							e.Finished = true;
							if (fire && !InvokeEntryCallback(e.CallbackIndex))
							{
								return false;
							}
						}
						else if (!haltOnPause && e.Start <= next)
						{
							// Force-complete / silent walks blow through pauses.
							e.Finished = true;
							if (fire && !InvokeEntryCallback(e.CallbackIndex))
							{
								return false;
							}
						}
						break;
					case SequenceChildKind.Tween:
						StepChildForward(ref e, next, fire, haltOnPause, version);
						break;
				}
			}

			return !Interrupted(version);
		}

		// A backward walk cut short by a Seek leaves entries it had not reached yet
		// finished, although the playhead is in front of their end now. An entry
		// that never entered was inserted behind the playhead and stays put.
		private void UndoIfAhead(ref SequenceChildEntry e, double next, int version)
		{
			if (e.Kind != SequenceChildKind.Tween)
			{
				if (e.Start > next)
				{
					e.Finished = false;
				}
				return;
			}
			// The tolerance keeps a child that completed a rounding error early.
			if (e.Entered && next < e.End - 1e-6 * (1d + e.Length))
			{
				StepChildBackward(ref e, next, fire: false, version);
			}
		}

		// Null for a child that is gone or being killed further up the stack.
		private static TweenData LiveChild(ref SequenceChildEntry e)
		{
			var child = TweenStore.Get(e.Id, e.Gen);
			return child == null || child.Status == TweenStatus.Cancelled ? null : child;
		}

		// Kills a child whose UnityEngine.Object target is gone, in either travel
		// direction, and the sequence with it when the cancel policy says so.
		private bool CollectDestroyed(ref SequenceChildEntry e, TweenData child)
		{
			if (!child.IsUnityObject || (UnityEngine.Object)child.Target != null)
			{
				return false;
			}
			e.Finished = true;
			try
			{
				// A completed record disposes without callbacks (handles.md).
				if (!child.IsTerminal)
				{
					child.Status = TweenStatus.Cancelled;
					child.InvokeOnKill();
				}
			}
			finally
			{
				TweenStore.Free(child);
			}
			ApplyCancelPolicy();
			return true;
		}

		private void ApplyCancelPolicy()
		{
			if (cancelBehavior == SequenceCancelBehavior.KillSequenceOnChildAutoKill)
			{
				cancelledByPolicy = true;
				CancelSelf();
			}
		}

		// A nested sequence that its own policy killed counts as an auto-killed child.
		private void PropagateCancel(TweenData child)
		{
			if (child is SequenceData nested && nested.cancelledByPolicy)
			{
				ApplyCancelPolicy();
			}
		}

		private void CancelSelf()
		{
			if (Freed || Status == TweenStatus.Cancelled)
			{
				return;
			}
			Status = TweenStatus.Cancelled;
			try
			{
				InvokeOnKill();
			}
			finally
			{
				TweenStore.Free(this);
			}
		}

		// Callers check Interrupted afterwards.
		private void StepChildForward(ref SequenceChildEntry e, double next, bool fire, bool haltOnPause, int version)
		{
			// A zero-length window (a zero-duration tween, an empty nested
			// sequence) has no interior to be "inside of": it fires when the
			// playhead reaches it, like a callback entry. Requiring next > Start
			// dropped such a child whenever it sat at the very end of the
			// timeline, which the playhead reaches but never passes.
			var zeroLength = !e.Infinite && e.Length <= 0d;
			if (zeroLength ? next < e.Start : next <= e.Start)
			{
				if (e.Entered)
				{
					// Left ahead of the playhead by an interrupted backward walk.
					StepChildBackward(ref e, next, fire: false, version);
				}
				return;
			}

			var child = LiveChild(ref e);
			if (child == null)
			{
				e.Finished = true;
				return;
			}
			if (CollectDestroyed(ref e, child) || !EnterChild(ref e, child) || Interrupted(version))
			{
				return;
			}

			// Any positive delta completes a zero-length child; its own timeline
			// has no extent for the amount to matter. Otherwise the delta is taken
			// from where the child really is, so one that an earlier walk was cut
			// short in front of (a Seek from a callback, an exception) catches up.
			var windowTime = next - e.Start;
			var childDelta = zeroLength ? 1d : windowTime - child.WindowTime;
			var atEnd = !e.Infinite && next >= e.End;
			if (childDelta < -1e-6 * (1d + e.Length))
			{
				StepChildBackward(ref e, next, fire: false, version); // likewise
				return;
			}
			if (childDelta <= 0d)
			{
				if (!atEnd || child.IsTerminal)
				{
					return;
				}
				childDelta = 0d; // there already, but its last step was cut off
			}

			if (fire)
			{
				if (atEnd)
				{
					// Summed deltas can leave the child a rounding error short of
					// its end, and no later step would come. It drops overshoot.
					childDelta += 1e-6 * (1d + e.Length);
				}
				if (child is SequenceData nested)
				{
					nested.crossPauses = !haltOnPause;
					if (!haltOnPause && nested.Status == TweenStatus.Paused)
					{
						nested.Status = TweenStatus.Playing;
					}
				}
				var status = child.Status;
				if (status == TweenStatus.Playing || status == TweenStatus.Delayed)
				{
					child.Step(childDelta, childDelta);
				}
			}
			else
			{
				child.SeekWindow(windowTime, fireCallbacks: false);
				if (atEnd && !child.Freed)
				{
					child.Status = TweenStatus.Completed;
				}
			}
			if (child.Status == TweenStatus.Completed)
			{
				e.Finished = true;
			}
			PropagateCancel(child);
		}

		// Captures the child's endpoints the first time the playhead is inside its
		// window. Returns false when a getter error killed the child.
		private static bool EnterChild(ref SequenceChildEntry e, TweenData child)
		{
			if (e.Entered)
			{
				return true;
			}
			e.Entered = true;
			if (child.ResolveStartValues() && !child.Freed)
			{
				return true;
			}
			e.Finished = true;
			return false;
		}

		private bool AdvanceLocalBackward(double to, bool fire, int version)
		{
			for (var i = entries.Length - 1; i >= 0; i--)
			{
				if (Interrupted(version))
				{
					return false;
				}
				ref var e = ref entries[i];
				switch (e.Kind)
				{
					case SequenceChildKind.Callback:
					case SequenceChildKind.Pause:
						// Crossed backward: re-arm so a forward replay fires again.
						// Nothing is invoked on the way back. Local 0 counts as
						// crossed, there is nothing before it to go back to.
						if ((e.Start > to || to <= 0d) && e.Finished)
						{
							e.Finished = false;
						}
						break;
					case SequenceChildKind.Tween:
						StepChildBackward(ref e, to, fire, version);
						break;
				}
			}

			return !Interrupted(version);
		}

		private void StepChildBackward(ref SequenceChildEntry e, double to, bool fire, int version)
		{
			var child = LiveChild(ref e);
			if (child == null)
			{
				return;
			}

			if (to <= e.Start)
			{
				// Crossed the child's start: render it at its start value (the
				// walk passes through local 0), then re-arm the snap so a forward
				// replay snaps again (Documentation~/api/handles.md).
				if (e.Entered || e.Finished)
				{
					if (CollectDestroyed(ref e, child))
					{
						return;
					}
					// All set before the render: its callbacks may seek this
					// sequence, which places the child anew.
					e.Entered = false;
					e.Finished = false;
					if (child.Status == TweenStatus.Completed)
					{
						child.Status = TweenStatus.Playing;
					}
					child.RewindWindow(fire);
					if (child.Freed)
					{
						e.Finished = true;
						PropagateCancel(child);
						return;
					}
					if (Interrupted(version))
					{
						return;
					}
					child.ResetPlayhead();
					child.RearmStartValues(midWindow: false);
					child.Status = child.StartsDelayed() ? TweenStatus.Delayed : TweenStatus.Playing;
				}
				return;
			}

			if (!e.Infinite && to >= e.End)
			{
				return; // window entirely before the target; untouched
			}

			// Target lands inside the child's window: reposition it there.
			if (CollectDestroyed(ref e, child) || !EnterChild(ref e, child) || Interrupted(version))
			{
				return;
			}
			e.Finished = false;
			if (child.Status == TweenStatus.Completed)
			{
				child.Status = TweenStatus.Playing;
			}
			child.SeekWindow(to - e.Start, fire);
			PropagateCancel(child);
		}

		// Re-arms every entry for a fresh forward pass (loop wrap, Restart).
		private void RearmEntries()
		{
			for (var i = 0; i < entries.Length; i++)
			{
				ref var e = ref entries[i];
				if (e.Kind != SequenceChildKind.Tween)
				{
					e.Finished = false;
					continue;
				}
				var child = LiveChild(ref e);
				if (child == null)
				{
					continue; // cancelled/freed child stays finished
				}
				var midWindow = e.Entered && !e.Finished;
				e.Entered = false;
				e.Finished = false;
				child.ResetPlayhead();
				child.RearmStartValues(midWindow);
				child.Status = child.StartsDelayed() ? TweenStatus.Delayed : TweenStatus.Playing;
			}
		}

		// Positions every entry at its end state (backward crossing into a
		// completed Restart cycle). Silent: boundary callbacks belong to the
		// walker, not to this repositioning.
		private void SetEntriesToEndState(int version)
		{
			for (var i = 0; i < entries.Length; i++)
			{
				if (Interrupted(version))
				{
					return;
				}
				ref var e = ref entries[i];
				if (e.Kind != SequenceChildKind.Tween)
				{
					e.Finished = true;
					continue;
				}
				var child = LiveChild(ref e);
				if (child == null)
				{
					e.Finished = true;
					continue;
				}
				if (CollectDestroyed(ref e, child) || !EnterChild(ref e, child))
				{
					continue;
				}
				if (!e.Infinite)
				{
					child.SeekWindow(e.Length, fireCallbacks: false);
					PropagateCancel(child);
					if (!child.Freed)
					{
						child.Status = TweenStatus.Completed;
					}
					e.Finished = true;
				}
				else if (duration > e.Start)
				{
					child.SeekWindow(duration - e.Start, fireCallbacks: false);
				}
			}
		}

		// Returns false when a safe-mode callback error with CancelOnError
		// killed the sequence mid-walk (same unwind contract as child auto-kill).
		private bool InvokeEntryCallback(int index)
		{
			if (index < 0 || callbacks == null || index >= callbacks.Count)
			{
				return true;
			}
			// A callback scope like every other user callback, so Kill / Complete /
			// Restart / Reverse / Insert issued from an AppendCallback or AddPause
			// callback are deferred (Documentation~/api/handles.md) instead of
			// mutating the sequence in the middle of its own walk.
			TweenCommandQueue.EnterCallback();
			try
			{
#if !FEATHERTWEEN_RELEASE
				if (SafeMode)
				{
					try
					{
						callbacks[index]?.Invoke();
					}
					catch (Exception e)
					{
						UnityEngine.Debug.LogException(e);
						if (CancelOnError)
						{
							CancelSelf();
							return false;
						}
					}
					return true;
				}
#endif
				callbacks[index]?.Invoke();
				return true;
			}
			finally
			{
				TweenCommandQueue.ExitCallback();
			}
		}

		// Walks the playhead to the end with callbacks (Complete / Kill(true)
		// semantics); pauses are crossed, not halted at. An infinite loop
		// completes its current cycle (Documentation~/api/handles.md).
		public override void ForceComplete()
		{
			delayRemaining = 0d;
			double target;
			if (loopCount > 0)
			{
				target = TotalDuration;
			}
			else
			{
				var c = CurrentCycle(forward: true);
				target = (c + 1) * duration;
			}
			if (!AdvanceTo(target, fire: true, haltOnPause: false, out _))
			{
				// Killed itself mid-walk (child auto-kill policy or an entry
				// callback error): it already fired OnKill and was freed, so no
				// completion-shaped callback may follow. Callers see a terminal status.
				if (Freed || IsTerminal)
				{
					return;
				}
				// A callback moved the playhead. Completing wins, silently from
				// here: firing again would reach that same callback again.
				if (!AdvanceTo(target, fire: false, haltOnPause: false, out _))
				{
					return;
				}
			}
			// The final cycle boundary is a loop end like any other (Documentation~/api/handles.md);
			// intermediate boundaries fired inside the walk.
			InvokeOnStepComplete();
		}

		public override void ResetPlayhead()
		{
			base.ResetPlayhead();
			walkVersion++;
			playheadTotal = 0d;
			entriesCycle = 0;
			delayRemaining = delay;
			stopAtNextBoundary = false;
			stopAtStartBoundary = false;
			RearmEntries();
		}

		// Mid-play insertion (phase 1.10): rebuilds the sorted entry array.
		// Allocates; mid-play Insert is a structural edit, not a hot-path op.
		public void InsertChild(int id, uint gen, double start, double length, bool infinite)
		{
			var entry = new SequenceChildEntry
			{
				Id = id,
				Gen = gen,
				Start = start,
				Length = infinite ? 0d : length,
				Infinite = infinite,
				Kind = SequenceChildKind.Tween,
				CallbackIndex = -1,
				Order = orderCounter++,
				// A window that opens behind the playhead has been passed: the
				// child stays put until a Restart, a loop wrap or a backward walk
				// revisits it. Left unfinished, the forward walker would start it
				// late and run it out of step with its own window.
				Finished = start < LocalPlayhead(),
			};

			var newEntries = new SequenceChildEntry[entries.Length + 1];
			var insertAt = entries.Length;
			for (var i = 0; i < entries.Length; i++)
			{
				if (entries[i].Start > start)
				{
					insertAt = i;
					break;
				}
			}
			Array.Copy(entries, 0, newEntries, 0, insertAt);
			newEntries[insertAt] = entry;
			Array.Copy(entries, insertAt, newEntries, insertAt + 1, entries.Length - insertAt);
			entries = newEntries;

			var end = entry.Infinite ? start : entry.End;
			if (end > duration)
			{
				// Every cycle gets longer, so the playhead total has to move to stay
				// at the same point of the same cycle.
				var local = LocalPlayhead();
				duration = end;
				playheadTotal = entriesCycle * duration + (IsReversedCycle(entriesCycle) ? duration - local : local);
			}
		}

		private bool IsReversedCycle(int cycle) => loopType == LoopType.Yoyo && (cycle & 1) == 1;

		// Cycle-local playhead in [0, duration]; a Yoyo odd cycle counts down.
		private double LocalPlayhead()
		{
			if (duration <= 0d)
			{
				return 0d;
			}
			var local = playheadTotal - entriesCycle * duration;
			return IsReversedCycle(entriesCycle) ? duration - local : local;
		}

		// A builder that is cleared or rejected frees children that never ran.
		// That is disposal, not a kill: no OnKill, for the nested sequence or
		// for anything inside it.
		public void DisposeUnstarted()
		{
			unstarted = true;
			TweenStore.Free(SelfId);
		}

		public override void OnFree()
		{
			var error = default(FirstException);
			for (var i = 0; i < entries.Length; i++)
			{
				ref var e = ref entries[i];
				if (e.Kind != SequenceChildKind.Tween)
				{
					continue;
				}
				var child = TweenStore.Get(e.Id, e.Gen);
				if (child == null)
				{
					continue;
				}
				// Completed children are at their terminal value; freeing them is
				// disposal, not a kill — no OnKill (Documentation~/api/handles.md). Children cut short by
				// a parent Kill(false) are cancelled and get OnKill.
				if (unstarted && child is SequenceData nested)
				{
					nested.DisposeUnstarted();
					continue;
				}
				try
				{
					if (!unstarted && !child.IsTerminal)
					{
						child.Status = TweenStatus.Cancelled;
						child.InvokeOnKill();
					}
				}
				catch (Exception ex)
				{
					error.Capture(ex);
				}
				try
				{
					TweenStore.Free(child);
				}
				catch (Exception ex)
				{
					error.Capture(ex);
				}
			}
			error.Rethrow();
		}
	}
}
