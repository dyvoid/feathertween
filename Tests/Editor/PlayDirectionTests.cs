using System.Collections.Generic;
using NUnit.Framework;
using dyvoid.FeatherTween.Internal;

namespace dyvoid.FeatherTween.Tests
{
	// PlayForward / PlayBackward / Reverse and resting at the start (ADR 0015).
	public class PlayDirectionTests
	{
		private const double Tick = 0.07;

		private float value;
		private int writes;
		private int completes;
		private int rewinds;
		private int plays;

		[SetUp]
		public void SetUp()
		{
			TweenStore.Reset();
			FeatherTweenRunner.Reset();
			Interpolators.Reset();
			value = -1f;
			writes = 0;
			completes = 0;
			rewinds = 0;
			plays = 0;
		}

		private TweenBuilder<float> Slide(float duration = 0.3f)
		{
			return FT.FromTo(Write, 0f, 1f, duration)
				.SetUpdate(UpdatePhase.Manual)
				.SetAutoKill(false)
				.OnPlay(() => plays++)
				.OnRewind(() => rewinds++)
				.OnComplete(() => completes++);
		}

		private SequenceBuilder ManualSequence()
		{
			return FT.Sequence()
				.SetUpdate(UpdatePhase.Manual)
				.SetAutoKill(false)
				.OnRewind(() => rewinds++)
				.OnComplete(() => completes++);
		}

		private void Write(float x)
		{
			value = x;
			writes++;
		}

		private static void Run(int ticks, double delta = Tick)
		{
			for (var i = 0; i < ticks; i++)
			{
				FeatherTweenRunner.ManualTick(delta);
			}
		}

		// --- Tween ---

		[Test]
		public void PlayBackward_AfterCompletion_PlaysFromTheEnd_WithoutAJump()
		{
			var t = Slide().Start();
			Run(6); // completes with overshoot
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Completed));

			t.PlayBackward();
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Playing));

			Run(1);
			Assert.That(value, Is.EqualTo(1f - 0.07f / 0.3f).Within(1e-4f), "a full tick back from the end, no overshoot kept");
			Assert.That(rewinds, Is.Zero, "leaving the end is not a boundary crossing");

			Run(6);
			Assert.That(value, Is.EqualTo(0f));
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Completed));
			Assert.That(rewinds, Is.EqualTo(1));
			Assert.That(completes, Is.EqualTo(1), "OnComplete belongs to the end");
		}

		[Test]
		public void PlayBackward_AfterComplete_PlaysFromTheEnd()
		{
			var t = Slide().Start();
			Run(1);
			t.Complete();
			t.PlayBackward();
			Run(1);
			Assert.That(value, Is.EqualTo(1f - 0.07f / 0.3f).Within(1e-4f));
			Assert.That(rewinds, Is.Zero);
		}

		[Test]
		public void PlayBackward_MidFlight_TurnsAroundFromTheCurrentValue_AndIsIdempotent()
		{
			var t = Slide(1f).Start();
			Run(1, 0.6);
			t.PlayBackward();
			t.PlayBackward();
			Run(1, 0.2);
			Assert.That(value, Is.EqualTo(0.4f).Within(1e-4f));

			t.PlayForward();
			t.PlayForward();
			Run(1, 0.1);
			Assert.That(value, Is.EqualTo(0.5f).Within(1e-4f));
		}

		[Test]
		public void RestingAtTheStart_StopsWriting()
		{
			var t = Slide().Start();
			Run(2);
			t.PlayBackward();
			Run(4);
			Assert.That(value, Is.EqualTo(0f));

			writes = 0;
			Run(5);
			Assert.That(writes, Is.Zero);
			Assert.That(rewinds, Is.EqualTo(1));
		}

		[Test]
		public void PlayForward_AfterRestingAtTheStart_CompletesAgain()
		{
			var t = Slide().Start();
			Run(6);
			t.PlayBackward();
			Run(6);
			t.PlayForward();
			Run(1);
			Assert.That(value, Is.EqualTo(0.07f / 0.3f).Within(1e-4f));
			Run(5);
			Assert.That(value, Is.EqualTo(1f));
			Assert.That(completes, Is.EqualTo(2));
		}

		[Test]
		public void AlreadyThere_IsANoOp()
		{
			var t = Slide().Start();
			Run(6);
			plays = 0;
			t.PlayForward();
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Completed));

			t.PlayBackward();
			Assert.That(plays, Is.EqualTo(1), "waking up fires OnPlay");
			Run(6);
			plays = 0;
			t.PlayBackward();
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Completed));
			Run(2);
			Assert.That(plays, Is.Zero);
			Assert.That(rewinds, Is.EqualTo(1));
			Assert.That(completes, Is.EqualTo(1));
		}

		[TestCase(true)]
		[TestCase(false)]
		public void OnAPausedTween_Resumes(bool forward)
		{
			var t = Slide(1f).Start();
			Run(1, 0.5);
			t.Pause();
			plays = 0;
			if (forward)
			{
				t.PlayForward();
			}
			else
			{
				t.PlayBackward();
			}
			Assert.That(plays, Is.EqualTo(1));
			Run(1, 0.1);
			Assert.That(value, Is.EqualTo(forward ? 0.6f : 0.4f).Within(1e-4f));
		}

		[Test]
		public void Reverse_OnACompletedTween_TurnsAround_AtBothEnds()
		{
			var t = Slide(1f).Start();
			Run(1, 1.5);
			t.Reverse();
			Run(1, 0.25);
			Assert.That(value, Is.EqualTo(0.75f).Within(1e-4f));
			Run(1, 1.0);
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Completed));

			t.Reverse();
			Run(1, 0.25);
			Assert.That(value, Is.EqualTo(0.25f).Within(1e-4f));
		}

		[TestCase(DelayType.FirstLoop)]
		[TestCase(DelayType.EveryLoop)]
		public void WithADelay_RestsOnTheStartValue_AfterCountingTheDelayBack(DelayType delayType)
		{
			var t = Slide().SetDelay(0.2f, delayType).Start();
			Run(8);
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Completed));

			t.PlayBackward();
			Run(5); // 0.35s back: through the content, into the delay
			Assert.That(value, Is.EqualTo(0f));
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Delayed));
			Assert.That(rewinds, Is.Zero);

			Run(3);
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Completed));
			Assert.That(rewinds, Is.EqualTo(1));

			t.PlayForward();
			Run(2); // 0.14s: the delay replays
			Assert.That(value, Is.EqualTo(0f));
			Run(1); // 0.21s
			Assert.That(value, Is.EqualTo(0.01f / 0.3f).Within(1e-3f));
		}

		[Test]
		public void Loops_FireOnRewindPerCycle_IncludingTheStart()
		{
			var t = Slide(1f).SetLoops(3).Start();
			Run(1, 3.5);
			t.PlayBackward();
			for (var i = 0; i < 7; i++)
			{
				Run(1, 0.5);
			}
			Assert.That(rewinds, Is.EqualTo(3), "mirrors OnStepComplete going forward");
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Completed));
		}

		[Test]
		public void Loops_OneLargeTick_FiresTheSameOnRewindCount()
		{
			var t = Slide(1f).SetLoops(3).SetDelay(0.5f).Start();
			Run(1, 5.0);
			t.PlayBackward();
			Run(1, 5.0);
			Assert.That(rewinds, Is.EqualTo(3));
			Assert.That(value, Is.EqualTo(0f));
		}

		[Test]
		public void PlayBackward_AfterCompletion_ZeroDeltaTick_KeepsTheEndValue()
		{
			// Time.timeScale == 0 ticks with a zero delta. The playhead sits
			// exactly on the final boundary, which must not read as the start of
			// a cycle that does not exist.
			var t = Slide(1f).SetLoops(2).Start();
			Run(1, 2.5);
			t.PlayBackward();
			Run(1, 0.0);
			Assert.That(value, Is.EqualTo(1f));
			Assert.That(rewinds, Is.Zero);
		}

		[Test]
		public void AfterCompleteAtCycleEnd_LeavesFromThatBoundary_BothWays()
		{
			var steps = 0;
			var t = Slide(1f).SetLoops(-1).OnStepComplete(() => steps++).Start();
			Run(1, 1.5);
			t.CompleteAtCycleEnd();
			Run(1, 0.75); // stops at 2.0, overshoot dropped
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Completed));
			Assert.That(steps, Is.EqualTo(2));

			t.PlayBackward();
			Run(1, 0.25);
			Assert.That(value, Is.EqualTo(0.75f).Within(1e-4f));
			Assert.That(rewinds, Is.Zero);

			t.PlayForward();
			Run(1, 0.5);
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Playing), "the stop request was consumed");
			Assert.That(value, Is.EqualTo(0.25f).Within(1e-4f));
		}

		[Test]
		public void InfiniteTween_PlayedBackward_NeverRests()
		{
			var t = Slide(1f).SetLoops(-1).Start();
			Run(1, 0.5);
			t.PlayBackward();
			Run(20, 0.3);
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Playing));
		}

		[Test]
		public void CompleteAtCycleStart_StillFiresOnComplete()
		{
			var t = Slide(1f).Start();
			Run(1, 0.5);
			t.PlayBackward();
			t.CompleteAtCycleStart();
			Run(1, 0.6);
			Assert.That(completes, Is.EqualTo(1));
			Assert.That(rewinds, Is.EqualTo(1));
		}

		[Test]
		public void ZeroDuration_GoesBothWays()
		{
			var t = Slide(0f).Start();
			Run(1);
			Assert.That(value, Is.EqualTo(1f));
			t.PlayBackward();
			Run(1);
			Assert.That(value, Is.EqualTo(0f));
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Completed));
			t.PlayForward();
			Run(1);
			Assert.That(value, Is.EqualTo(1f));
		}

		[Test]
		public void AutoKill_FreesATweenThatRestsAtTheStart()
		{
			var killed = false;
			var t = Slide().SetAutoKill(true).OnKill(() => killed = true).Start();
			Run(2);
			t.PlayBackward();
			Run(4);
			Assert.That(t.IsAlive, Is.False);
			Assert.That(value, Is.EqualTo(0f));
			Assert.That(rewinds, Is.EqualTo(1));
			Assert.That(killed, Is.False);
		}

		[Test]
		public void Await_ResumesWhenTheTweenRestsAtTheStart()
		{
			var t = Slide().Start();
			Run(2);
			t.PlayBackward();
			var resumed = 0;
			t.GetAwaiter().OnCompleted(() => resumed++);
			Run(4);
			Assert.That(resumed, Is.EqualTo(1));

			t.PlayForward();
			Run(6);
			Assert.That(resumed, Is.EqualTo(1), "exactly once");
		}

		[Test]
		public void DeadHandle_IsANoOp()
		{
			var t = Slide().Start();
			t.Kill();
			Assert.DoesNotThrow(() => t.PlayBackward());
			Assert.DoesNotThrow(() => t.PlayForward());
			Assert.DoesNotThrow(() => default(Tween).PlayBackward());
			Assert.DoesNotThrow(() => default(Sequence).PlayForward());
			Assert.That(t.IsAlive, Is.False);
		}

		[Test]
		public void FromACallback_IsDeferred_AndPingPongs()
		{
			Tween t = default;
			var statusInside = TweenStatus.Disposed;
			t = Slide().OnComplete(() =>
			{
				t.PlayBackward();
				statusInside = t.Status;
			}).OnRewind(() => t.PlayForward()).Start();

			Run(5);
			Assert.That(statusInside, Is.EqualTo(TweenStatus.Completed), "not applied until the tick ends");
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Playing));
			Run(100);
			Assert.That(completes, Is.GreaterThan(5));
			Assert.That(rewinds, Is.GreaterThan(5));
		}

		[Test]
		public void ScrubbedAwayFromTheEnd_ContinuesFromThePlayhead()
		{
			var t = Slide(1f).Start();
			Run(1, 1.5);
			t.Seek(0.5f);
			t.PlayForward();
			Run(1, 0.1);
			Assert.That(value, Is.EqualTo(0.6f).Within(1e-4f));
		}

		// --- Sequence ---

		[Test]
		public void Sequence_PlayBackward_AfterCompletion_RewindsChildrenInReverseOrder()
		{
			var log = new List<string>();
			var a = 0f;
			var b = 0f;
			var seq = ManualSequence()
				.Append(FT.FromTo(x => { a = x; log.Add("a"); }, 0f, 1f, 1f))
				.Append(FT.FromTo(x => { b = x; log.Add("b"); }, 0f, 1f, 1f))
				.Start();
			Run(1, 2.5);
			Assert.That(seq.Status, Is.EqualTo(TweenStatus.Completed));

			log.Clear();
			seq.PlayBackward();
			Run(1, 0.5);
			Assert.That(b, Is.EqualTo(0.5f).Within(1e-4f));
			Assert.That(a, Is.EqualTo(1f));
			Run(1, 2.0);
			Assert.That(a, Is.EqualTo(0f));
			Assert.That(b, Is.EqualTo(0f));
			Assert.That(log.LastIndexOf("b"), Is.LessThan(log.IndexOf("a")));
			Assert.That(seq.Status, Is.EqualTo(TweenStatus.Completed));
			Assert.That(rewinds, Is.EqualTo(1));
			Assert.That(completes, Is.EqualTo(1));

			seq.PlayForward();
			Run(1, 0.5);
			Assert.That(a, Is.EqualTo(0.5f).Within(1e-4f));
			Run(1, 2.0);
			Assert.That(completes, Is.EqualTo(2));
		}

		[Test]
		public void Sequence_RestingAtTheStart_StopsFiringOnUpdate()
		{
			var updates = 0;
			var seq = ManualSequence()
				.Append(FT.FromTo(Write, 0f, 1f, 1f))
				.OnUpdate(_ => updates++)
				.Start();
			Run(1, 0.5);
			seq.PlayBackward();
			Run(2, 0.5);
			updates = 0;
			Run(5);
			Assert.That(updates, Is.Zero);
		}

		[Test]
		public void Sequence_WithADelay_CountsItBackBeforeResting()
		{
			var seq = ManualSequence()
				.SetDelay(0.5f)
				.Append(FT.FromTo(Write, 0f, 1f, 1f))
				.Start();
			Run(1, 2.0);
			seq.PlayBackward();
			Run(1, 1.25);
			Assert.That(value, Is.EqualTo(0f));
			Assert.That(seq.Status, Is.EqualTo(TweenStatus.Delayed));
			Run(1, 0.25);
			Assert.That(seq.Status, Is.EqualTo(TweenStatus.Completed));
			Assert.That(rewinds, Is.EqualTo(1));

			seq.PlayForward();
			Assert.That(seq.Status, Is.EqualTo(TweenStatus.Delayed));
			Run(1, 0.75);
			Assert.That(value, Is.EqualTo(0.25f).Within(1e-4f));
		}

		[Test]
		public void Sequence_AfterCompleteAtCycleEnd_DoesNotRefireTheBoundary()
		{
			var steps = 0;
			var seq = ManualSequence()
				.Append(FT.FromTo(Write, 0f, 1f, 1f))
				.SetLoops(-1)
				.OnStepComplete(() => steps++)
				.Start();
			Run(1, 0.5);
			seq.CompleteAtCycleEnd();
			Run(1, 0.75);
			Assert.That(steps, Is.EqualTo(1));

			seq.PlayForward();
			Run(1, 0.25);
			Assert.That(steps, Is.EqualTo(1));
			Assert.That(value, Is.EqualTo(0.25f).Within(1e-4f), "the next cycle plays from its start");
		}

		[Test]
		public void Sequence_Loops_FireOnRewindPerCycle()
		{
			var seq = ManualSequence()
				.Append(FT.FromTo(Write, 0f, 1f, 1f))
				.SetLoops(3)
				.Start();
			Run(1, 3.5);
			seq.PlayBackward();
			Run(1, 5.0);
			Assert.That(rewinds, Is.EqualTo(3));
			Assert.That(value, Is.EqualTo(0f));
		}

		[Test]
		public void Sequence_ZeroDuration_RewindsAndReplays()
		{
			var fired = 0;
			var seq = ManualSequence().AppendCallback(() => fired++).Start();
			Run(1);
			Assert.That(fired, Is.EqualTo(1));
			seq.PlayForward();
			Run(1);
			Assert.That(fired, Is.EqualTo(1), "already at the end");
			seq.PlayBackward();
			Run(1);
			Assert.That(seq.Status, Is.EqualTo(TweenStatus.Completed));
			seq.PlayForward();
			Run(1);
			Assert.That(fired, Is.EqualTo(2));
		}

		[Test]
		public void InfiniteSequence_RestsAtItsStart()
		{
			var seq = ManualSequence()
				.Append(FT.FromTo(Write, 0f, 1f, 1f))
				.SetLoops(-1)
				.Start();
			Run(1, 1.5);
			seq.PlayBackward();
			Run(2, 1.0);
			Assert.That(seq.Status, Is.EqualTo(TweenStatus.Completed));
			seq.PlayForward();
			Run(1, 0.5);
			Assert.That(value, Is.EqualTo(0.5f).Within(1e-4f));
		}

		[TestCase(0f)]
		[TestCase(1f)]
		public void RestartThenPlayBackward_BeforeAnythingRendered_WritesTheStartValue(float delay)
		{
			var v = 0f;
			var t = FT.FromTo(x => v = x, 0f, 1f, 1f).SetUpdate(UpdatePhase.Manual)
				.SetDelay(delay).SetAutoKill(false).Start();
			FeatherTweenRunner.ManualTick(3);
			Assert.That(v, Is.EqualTo(1f));

			t.Restart();
			t.PlayBackward();
			FeatherTweenRunner.ManualTick(0.1);

			Assert.That(v, Is.EqualTo(0f));
		}

		[Test]
		public void CompleteAtCycleEnd_WithATickPastTheWholeTween_FiresOneStep()
		{
			var steps = 0;
			var t = FT.FromTo<float>(_ => { }, 0f, 1f, 1f).SetUpdate(UpdatePhase.Manual)
				.SetLoops(5).OnStepComplete(() => steps++).Start();
			FeatherTweenRunner.ManualTick(0.5);
			t.CompleteAtCycleEnd();

			FeatherTweenRunner.ManualTick(10);

			Assert.That(steps, Is.EqualTo(1));
		}

		[Test]
		public void SeekIntoAnEveryLoopDelay_HoldsThePreviousEnd()
		{
			var v = 0f;
			var t = FT.FromTo(x => v = x, 0f, 1f, 1f).SetUpdate(UpdatePhase.Manual)
				.SetDelay(1f, DelayType.EveryLoop).SetLoops(2).Start();

			t.Seek(2.5f);

			Assert.That(v, Is.EqualTo(1f));
		}
	}
}
