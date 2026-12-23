using System;
using System.Collections.Generic;
using NUnit.Framework;
using dyvoid.FeatherTween;
using dyvoid.FeatherTween.Internal;

namespace dyvoid.FeatherTween.Tests
{
	[TestFixture]
	public class LoopTests
	{
		[SetUp]
		public void SetUp()
		{
			TweenStore.Reset();
			FeatherTweenRunner.Reset();
			Interpolators.Reset();
		}

		[Test]
		public void Yoyo_PingPongs_AcrossTwoCycles()
		{
			var v = 0f;
			FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(2, LoopType.Yoyo)
				.Start();

			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(v, Is.EqualTo(0.5f).Within(1e-3f), "cycle 0, mid");

			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(v, Is.EqualTo(1f).Within(1e-3f), "boundary at end of cycle 0 / start of cycle 1");

			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(v, Is.EqualTo(0.5f).Within(1e-3f), "cycle 1 (yoyo) mid");

			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(v, Is.EqualTo(0f).Within(1e-3f), "yoyo finishes back at start");
		}


		[Test]
		public void Rewind_ReturnLeg_IsTimeReversed_UnlikeYoyo()
		{
			// InQuad is asymmetric, so the two return legs differ: Yoyo applies
			// the ease forward from end to start, Rewind replays cycle 0 backward.
			var yoyo = 0f;
			var rewind = 0f;
			FT.To(() => yoyo, x => yoyo = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetEase(Easing.InQuad())
				.SetLoops(2, LoopType.Yoyo)
				.Start();
			FT.To(() => rewind, x => rewind = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetEase(Easing.InQuad())
				.SetLoops(2, LoopType.Rewind)
				.Start();

			FeatherTweenRunner.ManualTick(0.25);
			Assert.That(rewind, Is.EqualTo(0.0625f).Within(1e-4f), "cycle 0 plays forward like any loop type");
			Assert.That(yoyo, Is.EqualTo(0.0625f).Within(1e-4f));

			FeatherTweenRunner.ManualTick(1.5);    // t = 1.75: cycle 1, 0.75 in
			Assert.That(rewind, Is.EqualTo(0.0625f).Within(1e-4f),
				"Rewind at 0.75 into the return leg shows cycle 0 at 0.25: InQuad(0.25)");
			Assert.That(yoyo, Is.EqualTo(0.4375f).Within(1e-4f),
				"Yoyo eases forward from the end: 1 - InQuad(0.75)");

			FeatherTweenRunner.ManualTick(0.25);
			Assert.That(rewind, Is.EqualTo(0f).Within(1e-4f), "Rewind ends back at the start value");
			Assert.That(yoyo, Is.EqualTo(0f).Within(1e-4f));
		}

		[Test]
		public void Rewind_SeekAndComplete_AgreeWithPlayback()
		{
			var v = 0f;
			var t = FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetEase(Easing.OutCubic())
				.SetLoops(3, LoopType.Rewind)
				.SetAutoKill(false)
				.Start();

			t.Seek(1.25f);
			Assert.That(v, Is.EqualTo(1f - 0.25f * 0.25f * 0.25f).Within(1e-4f),
				"seek into the return leg samples cycle 0 at 1 - 0.25: OutCubic(0.75)");

			t.Seek(2.5f, fireCallbacks: true);
			Assert.That(v, Is.EqualTo(1f - 0.5f * 0.5f * 0.5f).Within(1e-4f), "cycle 2 plays forward again");

			t.Complete();
			Assert.That(v, Is.EqualTo(1f).Within(1e-4f), "3 cycles end on a forward cycle: the end value");


			// Two cycles end on the return leg: back at the start value, and the
			// final OnUpdate still reads 1, progress being measured toward that
			// cycle's own end value.
			var w = 0f;
			var last = -1f;
			FT.To(() => w, x => w = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetEase(Easing.OutCubic())
				.SetLoops(2, LoopType.Rewind)
				.OnUpdate(p => last = p)
				.Start();
			FeatherTweenRunner.ManualTick(2.5);
			Assert.That(w, Is.EqualTo(0f).Within(1e-4f));
			Assert.That(last, Is.EqualTo(1f).Within(1e-4f));
		}

		[Test]
		public void Incremental_AddsDeltaEachCycle()
		{
			var v = 0f;
			FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(3, LoopType.Incremental)
				.Start();

			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(v, Is.EqualTo(0.5f).Within(1e-3f));

			FeatherTweenRunner.ManualTick(1.0);
			Assert.That(v, Is.EqualTo(1.5f).Within(1e-3f), "into cycle 1, mid: 1 + 0.5");

			FeatherTweenRunner.ManualTick(1.0);
			Assert.That(v, Is.EqualTo(2.5f).Within(1e-3f), "into cycle 2, mid: 2 + 0.5");

			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(v, Is.EqualTo(3f).Within(1e-3f), "completes at 3");
		}

		[Test]
		public void Incremental_HighCycleCount_StaysCorrect()
		{
			// Guards the O(1) cycle-base cache: value must stay exact deep into
			// an incremental loop, not just for the first few cycles.
			var v = 0f;
			FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(-1, LoopType.Incremental)
				.Start();

			for (var i = 0; i < 200; i++)
			{
				FeatherTweenRunner.ManualTick(1.0);
			}
			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(v, Is.EqualTo(200.5f).Within(1e-2f));
		}

		[Test]
		public void Incremental_ReverseAcrossCycles_RecomputesBase()
		{
			// Backward jumps invalidate the incremental cache's +1 fast path;
			// the base must be recomputed, not advanced.
			var v = 0f;
			var t = FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(5, LoopType.Incremental)
				.Start();

			FeatherTweenRunner.ManualTick(3.5);
			Assert.That(v, Is.EqualTo(3.5f).Within(1e-3f), "cycle 3, mid");

			t.Reverse();
			FeatherTweenRunner.ManualTick(2.0);
			Assert.That(v, Is.EqualTo(1.5f).Within(1e-3f), "back in cycle 1, mid");

			t.Reverse();
			FeatherTweenRunner.ManualTick(1.0);
			Assert.That(v, Is.EqualTo(2.5f).Within(1e-3f), "forward again into cycle 2, mid");
		}

		[Test]
		public void Restart_RepeatsSamePattern()
		{
			var v = 0f;
			FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(2, LoopType.Restart)
				.Start();

			FeatherTweenRunner.ManualTick(1.5);
			Assert.That(v, Is.EqualTo(0.5f).Within(1e-3f), "into cycle 1 mid: pattern restarts at 0");
		}

		[Test]
		public void Reverse_RewindsPlayhead_TowardZero()
		{
			var v = 0f;
			var t = FT.To(() => v, x => v = x, 10f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.Start();

			FeatherTweenRunner.ManualTick(0.7);
			Assert.That(v, Is.EqualTo(7f).Within(1e-3f));

			t.Reverse();
			FeatherTweenRunner.ManualTick(0.4);
			Assert.That(v, Is.EqualTo(3f).Within(1e-3f));

			FeatherTweenRunner.ManualTick(1.0);
			Assert.That(v, Is.EqualTo(0f).Within(1e-3f));
		}

		[Test]
		public void Reverse_FiresOnRewind_AtCycleBoundary()
		{
			var v = 0f;
			var rewinds = 0;
			var t = FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(3, LoopType.Restart)
				.OnRewind(() => rewinds++)
				.Start();

			FeatherTweenRunner.ManualTick(2.5);
			Assert.That(rewinds, Is.Zero, "no OnRewind while moving forward");

			t.Reverse();
			FeatherTweenRunner.ManualTick(1.0);
			Assert.That(rewinds, Is.EqualTo(1), "crossed cycle 2 -> cycle 1 boundary backward");

			FeatherTweenRunner.ManualTick(1.0);
			Assert.That(rewinds, Is.EqualTo(2), "crossed cycle 1 -> cycle 0 boundary backward");
		}

		[Test]
		public void EveryLoopDelay_AppliedPerCycle()
		{
			var v = 0f;
			FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(2, LoopType.Restart)
				.SetDelay(0.5f, DelayType.EveryLoop)
				.Start();

			FeatherTweenRunner.ManualTick(0.25);
			Assert.That(v, Is.EqualTo(0f), "in cycle 0 delay");

			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(v, Is.EqualTo(0.25f).Within(1e-3f), "cycle 0 interpolating");

			FeatherTweenRunner.ManualTick(0.75);
			Assert.That(v, Is.EqualTo(1f).Within(1e-3f), "cycle 0 reached end");

			FeatherTweenRunner.ManualTick(0.25);
			Assert.That(v, Is.EqualTo(1f).Within(1e-3f), "in cycle 1 delay, holds previous value");

			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(v, Is.EqualTo(0.25f).Within(1e-3f), "cycle 1 interpolating");
		}

		[Test]
		public void FirstLoopDelay_OnlyOnce()
		{
			var v = 0f;
			FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(2, LoopType.Restart)
				.SetDelay(0.5f, DelayType.FirstLoop)
				.Start();

			FeatherTweenRunner.ManualTick(0.25);
			Assert.That(v, Is.EqualTo(0f), "in initial delay");

			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(v, Is.EqualTo(0.25f).Within(1e-3f), "cycle 0 interpolating");

			FeatherTweenRunner.ManualTick(1.0);
			Assert.That(v, Is.EqualTo(0.25f).Within(1e-3f), "cycle 1 interpolating, no second delay");
		}

		[Test]
		public void CompleteAtCycleEnd_StopAtNextEnd_Completes()
		{
			var v = 0f;
			var completed = false;
			var t = FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(-1, LoopType.Restart)
				.OnComplete(() => completed = true)
				.Start();

			FeatherTweenRunner.ManualTick(0.5);
			t.CompleteAtCycleEnd();

			FeatherTweenRunner.ManualTick(0.6);
			Assert.That(completed, Is.True);
			Assert.That(v, Is.EqualTo(1f).Within(1e-3f));
		}

		[Test]
		public void CompleteAtCycleStart_ReversedCrossing_CompletesAtStartValue()
		{
			var v = 0f;
			var completed = false;
			var t = FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(-1, LoopType.Restart)
				.OnComplete(() => completed = true)
				.Start();

			FeatherTweenRunner.ManualTick(1.5);
			t.Reverse();
			t.CompleteAtCycleStart();

			FeatherTweenRunner.ManualTick(0.6);
			Assert.That(completed, Is.True, "completes on the backward cycle crossing");
			Assert.That(v, Is.EqualTo(0f).Within(1e-3f), "settles on the start value");
		}

		[Test]
		public void SetLoops_Zero_ClampsToOne_AndCompletes()
		{
			var v = 0f;
			var completed = false;
			FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(0)
				.OnComplete(() => completed = true)
				.Start();

			FeatherTweenRunner.ManualTick(1.5);
			Assert.That(completed, Is.True, "SetLoops(0) clamps to one cycle");
			Assert.That(v, Is.EqualTo(1f).Within(1e-3f));
		}

		[Test]
		public void SetRemainingCycles_Zero_InFirstCycle_CompletesAtCycleEnd()
		{
			var v = 0f;
			var completed = false;
			var t = FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(-1)
				.OnComplete(() => completed = true)
				.Start();

			FeatherTweenRunner.ManualTick(0.5);
			t.SetRemainingCycles(0);

			FeatherTweenRunner.ManualTick(0.6);
			Assert.That(completed, Is.True, "0 counts the in-progress cycle as the last");
			Assert.That(v, Is.EqualTo(1f).Within(1e-3f));
		}

		[Test]
		public void CompleteAtCycleStart_SingleCycle_ReversedToStart_Completes()
		{
			var v = 0f;
			var completed = false;
			var rewound = false;
			var t = FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.OnComplete(() => completed = true)
				.OnRewind(() => rewound = true)
				.Start();

			FeatherTweenRunner.ManualTick(0.5);
			t.Reverse();
			t.CompleteAtCycleStart();

			FeatherTweenRunner.ManualTick(0.6);
			Assert.That(completed, Is.True, "cycle 0 has no lower boundary to cross; completes at the start");
			Assert.That(rewound, Is.True, "OnRewind fires at the start");
			Assert.That(v, Is.EqualTo(0f).Within(1e-3f), "settles on the start value");
		}

		// Cycle 1 of a 0 -> 1 tween starts at 1 for Yoyo/Rewind/Incremental and at 0
		// for Restart. It used to settle on the start of cycle 0 instead.
		[TestCase(LoopType.Restart, 4, 0f)]
		[TestCase(LoopType.Yoyo, 4, 1f)]
		[TestCase(LoopType.Rewind, 4, 1f)]
		[TestCase(LoopType.Incremental, 4, 1f)]
		[TestCase(LoopType.Yoyo, -1, 1f)]
		public void CompleteAtCycleStart_SettlesOnTheStartOfTheCurrentCycle(LoopType loopType, int loops, float expected)
		{
			var v = 0f;
			var rewinds = 0;
			var completes = 0;
			var t = FT.FromTo(x => v = x, 0f, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(loops, loopType)
				.SetAutoKill(false)
				.OnRewind(() => rewinds++)
				.OnComplete(() => completes++)
				.Start();

			FeatherTweenRunner.ManualTick(1.1);
			t.PlayBackward();
			t.CompleteAtCycleStart();
			FeatherTweenRunner.ManualTick(0.2);

			Assert.That(t.Status, Is.EqualTo(TweenStatus.Completed));
			Assert.That(v, Is.EqualTo(expected).Within(1e-4f));
			Assert.That(rewinds, Is.EqualTo(1));
			Assert.That(completes, Is.EqualTo(1));

			t.PlayBackward();
			FeatherTweenRunner.ManualTick(0.25);
			Assert.That(v, Is.EqualTo(0.75f).Within(1e-4f), "continues into the cycle below");
			Assert.That(rewinds, Is.EqualTo(1), "the boundary is not crossed twice");
		}

		[Test]
		public void CompleteAtCycleStart_LargeTick_StopsAtTheFirstBoundary()
		{
			var v = 0f;
			var t = FT.FromTo(x => v = x, 0f, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(4, LoopType.Incremental)
				.SetAutoKill(false)
				.Start();

			FeatherTweenRunner.ManualTick(3.5);
			t.PlayBackward();
			t.CompleteAtCycleStart();
			FeatherTweenRunner.ManualTick(10.0);
			Assert.That(v, Is.EqualTo(3f).Within(1e-4f));
		}

		[Test]
		public void CompleteAtCycleStart_EveryLoopDelay_SettlesBeforeTheDelay()
		{
			var v = 0f;
			var t = FT.FromTo(x => v = x, 0f, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(3, LoopType.Restart)
				.SetDelay(0.5f, DelayType.EveryLoop)
				.SetAutoKill(false)
				.Start();

			FeatherTweenRunner.ManualTick(2.25); // cycle 1, 0.25 into its content
			t.PlayBackward();
			t.CompleteAtCycleStart();
			FeatherTweenRunner.ManualTick(0.3);
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Completed));
			Assert.That(v, Is.EqualTo(0f));
		}

		// --- Reverse through delay (phase 1.15): the delay is part of the
		// timeline; a reversed tween counts it back down before playhead 0. ---

		[Test]
		public void Reverse_FromContent_BackThroughFirstLoopDelay_RestsAtZero()
		{
			var v = 0f;
			var t = FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetDelay(0.5f, DelayType.FirstLoop)
				.SetAutoKill(false)
				.Start();

			FeatherTweenRunner.ManualTick(1.0);
			Assert.That(v, Is.EqualTo(0.5f).Within(1e-3f), "0.5 into content after the delay");

			t.Reverse();
			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(v, Is.EqualTo(0f).Within(1e-3f), "rewound to the content start");

			FeatherTweenRunner.ManualTick(0.25);
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Delayed), "counting the delay back down");

			FeatherTweenRunner.ManualTick(1.0);
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Completed), "rests at playhead 0, no stall or wrap");

			t.Reverse();
			FeatherTweenRunner.ManualTick(0.75);
			Assert.That(v, Is.EqualTo(0.25f).Within(1e-3f), "forward again: delay replays, then content");
		}

		[TestCase(DelayType.FirstLoop)]
		[TestCase(DelayType.EveryLoop)]
		public void Reverse_CrossingIntoTheDelay_RendersTheExactStartValue(DelayType delayType)
		{
			// The delay writes nothing, so a tick that stepped over the content
			// start left the value at the previous tick's sample.
			var v = -1f;
			var t = FT.FromTo(x => v = x, 0f, 1f, 0.3f)
				.SetUpdate(UpdatePhase.Manual)
				.SetDelay(0.2f, delayType)
				.SetAutoKill(false)
				.Start();

			for (var i = 0; i < 5; i++)
			{
				FeatherTweenRunner.ManualTick(0.07);
			}
			Assert.That(v, Is.EqualTo(0.5f).Within(1e-3f));

			t.Reverse();
			for (var i = 0; i < 4; i++)
			{
				FeatherTweenRunner.ManualTick(0.07);
			}
			Assert.That(v, Is.EqualTo(0f));
		}

		[Test]
		public void Reverse_LargeTick_FiresOnRewindPerBoundaryCrossed()
		{
			var rewinds = 0;
			var t = FT.FromTo(_ => { }, 0f, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(4)
				.SetAutoKill(false)
				.OnRewind(() => rewinds++)
				.Start();

			FeatherTweenRunner.ManualTick(3.5);
			t.Reverse();
			FeatherTweenRunner.ManualTick(3.0);

			Assert.That(rewinds, Is.EqualTo(3), "same count as three smaller ticks");
		}

		[Test]
		public void Reverse_DuringInitialDelay_Finite_CountsDownAndRests()
		{
			var v = 0f;
			var t = FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetDelay(0.5f, DelayType.FirstLoop)
				.SetAutoKill(false)
				.Start();

			FeatherTweenRunner.ManualTick(0.25);
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Delayed));

			t.Reverse();
			FeatherTweenRunner.ManualTick(1.0);
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Completed), "rests at playhead 0");
			Assert.That(v, Is.EqualTo(0f).Within(1e-6f), "no value writes in the delay");

			t.Reverse();
			FeatherTweenRunner.ManualTick(0.75);
			Assert.That(v, Is.EqualTo(0.25f).Within(1e-3f), "recovers forward through the full delay");
		}

		// --- ADR 0009 x reverse-through-delay composition: infinite loops wrap
		// backward instead of clamping, and the wrap floor depends on where the
		// delay lives (phase 1.15). ---

		[Test]
		public void InfiniteFirstLoopDelay_BackwardWrap_SkipsInitialDelay()
		{
			var v = 0f;
			var rewinds = 0;
			var t = FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(-1, LoopType.Restart)
				.SetDelay(0.5f, DelayType.FirstLoop)
				.OnRewind(() => rewinds++)
				.Start();

			FeatherTweenRunner.ManualTick(0.75);
			Assert.That(v, Is.EqualTo(0.25f).Within(1e-3f), "cycle 0 after the initial delay");

			t.Reverse();
			FeatherTweenRunner.ManualTick(0.5);
			// Backward past the cycle-0 start wraps within cycle content; the
			// FirstLoop delay sits before cycle 0 only and is never re-entered.
			Assert.That(v, Is.EqualTo(0.75f).Within(1e-3f), "wrapped into the previous iteration's content");
			Assert.That(rewinds, Is.EqualTo(1), "the wrap is a cycle-boundary crossing");
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Playing), "never stalls in the delay");
		}

		[Test]
		public void InfiniteEveryLoopDelay_BackwardWrap_ReentersDelaySlot()
		{
			var v = 0f;
			var t = FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(-1, LoopType.Restart)
				.SetDelay(0.5f, DelayType.EveryLoop)
				.Start();

			FeatherTweenRunner.ManualTick(0.75);
			Assert.That(v, Is.EqualTo(0.25f).Within(1e-3f), "cycle 0 content, past the in-slot delay");

			t.Reverse();
			FeatherTweenRunner.ManualTick(0.5);
			// Back inside cycle 0's delay portion: EveryLoop delays live in the
			// cycle slot, so the playhead passes through them going backward.
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Delayed), "re-entered the in-slot delay backward");
			Assert.That(v, Is.EqualTo(0.25f).Within(1e-3f), "delay holds the last written value");

			FeatherTweenRunner.ManualTick(0.5);
			// Crossing below 0 wraps a full slot (delay + duration) into the
			// previous iteration's content.
			Assert.That(v, Is.EqualTo(0.75f).Within(1e-3f), "wrapped into the previous slot's content");
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Playing));
		}

		[Test]
		public void InfiniteFirstLoopDelay_ReverseDuringInitialDelay_WrapsIntoContent()
		{
			var v = 0f;
			var t = FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(-1, LoopType.Restart)
				.SetDelay(0.5f, DelayType.FirstLoop)
				.Start();

			FeatherTweenRunner.ManualTick(0.25);
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Delayed), "in the initial delay");

			t.Reverse();
			FeatherTweenRunner.ManualTick(0.25);
			// Infinite means infinite in either direction (ADR 0009): reversing
			// inside the initial delay wraps into cycle content instead of
			// stalling at playhead 0.
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Playing));
			Assert.That(v, Is.GreaterThan(0f), "playing backward through wrapped content");
		}

		[Test]
		public void InfiniteEveryLoopDelay_ReverseDuringInitialDelay_WrapsIntoContent()
		{
			var v = 0f;
			var t = FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(-1, LoopType.Restart)
				.SetDelay(0.5f, DelayType.EveryLoop)
				.Start();

			FeatherTweenRunner.ManualTick(0.25);
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Delayed), "in cycle 0's in-slot delay");

			t.Reverse();
			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Playing), "wrapped below 0 into the previous slot");
			Assert.That(v, Is.EqualTo(0.75f).Within(1e-3f), "landed in the previous iteration's content");
		}

		[Test]
		public void From_WithDelay_SnapsAtStart_InterpolationStartsAfterDelay()
		{
			var v = 5f;
			FT.From(() => v, x => v = x, 0f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetDelay(0.5f, DelayType.FirstLoop)
				.Start();

			Assert.That(v, Is.EqualTo(0f).Within(1e-6f), "From snaps at Start regardless of delay");

			FeatherTweenRunner.ManualTick(0.25);
			Assert.That(v, Is.EqualTo(0f).Within(1e-6f), "still in delay, value unchanged");

			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(v, Is.EqualTo(1.25f).Within(1e-3f), "interpolating: 0 + (5-0)*0.25 = 1.25");

			FeatherTweenRunner.ManualTick(0.75);
			Assert.That(v, Is.EqualTo(5f).Within(1e-3f), "completed");
		}

		[Test]
		public void SetRemainingCycles_Infinite_OnZeroDurationTween_Throws()
		{
			// SetLoops(-1) with duration 0 throws at Start(); the handle-side
			// route to the same state used to slip through and walk millions of
			// loop boundaries per tick.
			var v = 0f;
			var tween = FT.To(() => v, x => v = x, 1f, 0f).SetUpdate(UpdatePhase.Manual).Start();

			Assert.Throws<System.InvalidOperationException>(() => tween.SetRemainingCycles(-1));

			FeatherTweenRunner.ManualTick(0.016);
			Assert.That(tween.IsAlive, Is.False, "still a one-cycle tween: completed on its first tick");
		}

		[TestCase(1, LoopType.Restart, 1f)]
		[TestCase(2, LoopType.Yoyo, 0f)]
		[TestCase(2, LoopType.Rewind, 0f)]
		[TestCase(3, LoopType.Incremental, 3f)]
		public void EveryLoopDelay_NaturalEnd_WritesTheEndValue(int loops, LoopType type, float expected)
		{
			// The final tick overshoots into what would be the next cycle's delay.
			var v = 0f;
			var lastUpdate = -1f;
			var t = FT.FromTo(x => v = x, 0f, 1f, 0.3f)
				.SetUpdate(UpdatePhase.Manual)
				.SetDelay(0.5f, DelayType.EveryLoop)
				.SetLoops(loops, type)
				.OnUpdate(p => lastUpdate = p)
				.Start();

			for (var i = 0; i < 400 && t.IsAlive; i++)
			{
				FeatherTweenRunner.ManualTick(0.016);
			}

			Assert.That(t.IsAlive, Is.False);
			Assert.That(v, Is.EqualTo(expected).Within(1e-4f));
			Assert.That(lastUpdate, Is.EqualTo(1f));
		}

		[Test]
		public void ZeroDuration_CompletesOnAVeryLongTick()
		{
			var completed = 0;
			var t = FT.FromTo<float>(_ => { }, 0f, 1f, 0f)
				.SetUpdate(UpdatePhase.Manual)
				.OnComplete(() => completed++)
				.Start();

			FeatherTweenRunner.ManualTick(60);

			Assert.That(completed, Is.EqualTo(1));
			Assert.That(t.IsAlive, Is.False);
		}

		[TestCase(LoopType.Yoyo)]
		[TestCase(LoopType.Rewind)]
		public void InfinitePingPong_PlayedBackward_KeepsOscillating(LoopType type)
		{
			var v = 0f;
			var rewinds = 0;
			var t = FT.FromTo(x => v = x, 0f, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(-1, type)
				.OnRewind(() => rewinds++)
				.Start();
			FeatherTweenRunner.ManualTick(0.35);
			t.Reverse();

			var previous = v;
			for (var i = 0; i < 60; i++)
			{
				FeatherTweenRunner.ManualTick(0.1);
				Assert.That(Math.Abs(v - previous), Is.LessThan(0.11f), $"tick {i} jumped from {previous} to {v}");
				previous = v;
			}
			Assert.That(rewinds, Is.EqualTo(6), "one per boundary: 6 s backward from 0.35");
		}

		[Test]
		public void InfiniteLoop_PlayedBackward_SurvivesATickLongerThanTheCycle()
		{
			var v = 0f;
			var t = FT.FromTo(x => v = x, 0f, 1f, 0.3f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(-1)
				.Start();
			FeatherTweenRunner.ManualTick(0.15);
			t.Reverse();

			FeatherTweenRunner.ManualTick(5);
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Playing));
			var before = v;
			FeatherTweenRunner.ManualTick(0.03);

			Assert.That(v, Is.EqualTo(before - 0.1f).Within(1e-3f));
		}

		[Test]
		public void Incremental_Quaternion_FirstCycleLandsOnTheEndValue()
		{
			var from = UnityEngine.Quaternion.Euler(90f, 0f, 0f);
			var to = UnityEngine.Quaternion.Euler(0f, 90f, 0f);
			var v = from;
			FT.FromTo(x => v = x, from, to, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(1, LoopType.Incremental)
				.Start();

			FeatherTweenRunner.ManualTick(1);

			Assert.That(Math.Abs(UnityEngine.Quaternion.Dot(v, to)), Is.EqualTo(1f).Within(1e-4f));
		}

		[TestCase(0, 123456789)]
		[TestCase(0, int.MaxValue)]
		[TestCase(int.MaxValue, int.MinValue)]
		public void IntTween_LandsExactlyOnLargeValues(int from, int to)
		{
			var v = 0;
			FT.FromTo(x => v = x, from, to, 1f).SetUpdate(UpdatePhase.Manual).Start();

			FeatherTweenRunner.ManualTick(1);

			Assert.That(v, Is.EqualTo(to));
		}
	}
}
