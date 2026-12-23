using System;
using System.Collections.Generic;
using NUnit.Framework;
using dyvoid.FeatherTween;
using dyvoid.FeatherTween.Internal;

namespace dyvoid.FeatherTween.Tests
{
	// Handle calls and engine entry points used from inside callbacks and
	// setters, mostly outside a tick, where the op itself is the outermost frame.
	[TestFixture]
	public class ReentrancyTests
	{
		[SetUp]
		public void SetUp()
		{
			TweenStore.Reset();
			FeatherTweenRunner.Reset();
			Interpolators.Reset();
		}

		private static TweenBuilder<float> Manual(float duration = 1f)
		{
			return FT.FromTo<float>(_ => { }, 0f, 1f, duration).SetUpdate(UpdatePhase.Manual);
		}

		[Test]
		public void KillTargetFromOwnOnKill_FiresOnKillOnce()
		{
			var target = new object();
			var kills = 0;
			var t = Manual().SetTarget(target).OnKill(() => { kills++; FT.Kill(target); }).Start();

			t.Kill();

			Assert.That(kills, Is.EqualTo(1));
			Assert.That(FT.IsTweening(target), Is.False);
		}

		[Test]
		public void KillTargetFromSetter_AfterDestroyedTargetWasCollected_FiresOnKillOnce()
		{
			var go = new UnityEngine.GameObject("target");
			var kills = 0;
			Manual().SetTarget(go).OnKill(() => kills++).Start();
			var armed = false; // FromTo already writes once inside Start()
			FT.FromTo<float>(_ => { if (armed) FT.Kill(go); }, 0f, 1f, 1f).SetUpdate(UpdatePhase.Manual).Start();

			UnityEngine.Object.DestroyImmediate(go);
			armed = true;
			FT.ManualTick(0.1);

			Assert.That(kills, Is.EqualTo(1));
		}

		[Test]
		public void CompleteFromOwnStepCallback_DuringComplete_CompletesOnce()
		{
			var steps = 0;
			var completes = 0;
			Tween t = default;
			t = Manual().SetLoops(3)
				.OnStepComplete(() => { steps++; t.Complete(); })
				.OnComplete(() => completes++)
				.Start();

			t.Complete();

			Assert.That(steps, Is.EqualTo(3));
			Assert.That(completes, Is.EqualTo(1));
		}

		[Test]
		public void TweenStartedDuringCascade_SurvivesTheOuterFree([Values] bool complete)
		{
			// The replacement must not land in a slot the outer op frees by index.
			var target = new object();
			Tween replacement = default;
			var a = Manual().SetTarget(target)
				.OnComplete(() => FT.Kill(target))
				.OnKill(() => FT.Kill(target))
				.Start();
			Manual().SetTarget(target).OnKill(() => replacement = Manual().Start()).Start();

			if (complete)
			{
				a.Complete();
			}
			else
			{
				a.Kill();
			}

			Assert.That(a.IsAlive, Is.False);
			Assert.That(replacement.IsAlive, Is.True);
		}

		[Test, Category("RequiresSafeMode")]
		public void SetterKillsItselfStartsAnotherAndThrows_OtherSurvives()
		{
			UnityEngine.TestTools.LogAssert.Expect(
				UnityEngine.LogType.Exception, new System.Text.RegularExpressions.Regex("setter boom"));
			var armed = false;
			Tween t = default;
			Tween other = default;
			t = FT.FromTo<float>(_ =>
				{
					if (armed)
					{
						t.Kill();
						other = Manual().Start();
						throw new InvalidOperationException("setter boom");
					}
				}, 0f, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual).SetSafeMode(true).Start();

			armed = true;
			t.Seek(0.5f);

			Assert.That(t.IsAlive, Is.False);
			Assert.That(other.IsAlive, Is.True);
		}

		[Test]
		public void CompleteFromSetter_EndsTheStep()
		{
			var log = new List<string>();
			Tween t = default;
			// Complete() writes the end value, which re-enters the setter; a real
			// one needs a guard against recursing just like this.
			var depth = 0;
			t = FT.FromTo<float>(x =>
				{
					if (x >= 1f && depth++ == 0)
					{
						t.Complete();
					}
				}, 0f, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.OnUpdate(_ => log.Add("update"))
				.OnStepComplete(() => log.Add("step"))
				.OnComplete(() => log.Add("complete"))
				.Start();
			FT.ManualTick(1);

			Assert.That(log, Is.EqualTo(new[] { "step", "complete" }));
			Assert.That(t.IsAlive, Is.False);
		}

		[Test]
		public void ManualTick_FromCallbackOutsideATick_Throws()
		{
			var second = false;
			Exception thrown = null;
			Tween started = default;
			var t = Manual()
				.OnComplete(() =>
				{
					try
					{
						FT.ManualTick(0.1);
					}
					catch (InvalidOperationException e)
					{
						thrown = e;
					}
					started = Manual().Start();
				})
				.OnComplete(() => second = true)
				.Start();

			t.Complete();

			Assert.That(thrown, Is.Not.Null);
			Assert.That(second, Is.True, "the record was not recycled under its own callbacks");
			Assert.That(started.IsAlive, Is.True);
		}

		[Test]
		public void KillAllFromSetterDuringComplete_DoesNotRecycleTheRecord()
		{
			var armed = false;
			var otherCompleted = false;
			Tween other = default;
			var t = FT.FromTo<float>(_ =>
				{
					if (armed)
					{
						armed = false;
						FT.KillAll();
						other = Manual().OnComplete(() => otherCompleted = true).Start();
					}
				}, 0f, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual).Start();

			armed = true;
			t.Complete();

			Assert.That(other.IsAlive, Is.True);
			Assert.That(otherCompleted, Is.False);
		}

		[Test]
		public void PauseFromOnRewind_Sticks()
		{
			Tween t = default;
			t = Manual().SetLoops(3).SetAutoKill(false).OnRewind(() => t.Pause()).Start();
			FT.ManualTick(1.5);
			t.Reverse();

			FT.ManualTick(0.75);

			Assert.That(t.Status, Is.EqualTo(TweenStatus.Paused));
		}

		[Test]
		public void SeekFromOnUpdate_OnTheFinalTick_KeepsPlayingFromThere()
		{
			var value = 0f;
			var seeked = false;
			Tween t = default;
			t = FT.FromTo(x => value = x, 0f, 1f, 1f).SetUpdate(UpdatePhase.Manual)
				.OnUpdate(p =>
				{
					if (p >= 1f && !seeked)
					{
						seeked = true;
						t.Seek(0.25f);
					}
				})
				.Start();

			FT.ManualTick(1);
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Playing));
			FT.ManualTick(0.25);

			Assert.That(value, Is.EqualTo(0.5f).Within(1e-4f));
		}

		[Test]
		public void SeekFromAppendCallback_ReplacesTheWalk()
		{
			var value = 0f;
			var jumped = false;
			Sequence s = default;
			s = FT.Sequence().SetUpdate(UpdatePhase.Manual)
				.Append(FT.FromTo(x => value = x, 0f, 1f, 1f))
				.AppendCallback(() =>
				{
					if (!jumped)
					{
						jumped = true;
						s.Seek(0f);
					}
				})
				.AppendInterval(1f)
				.Start();

			FT.ManualTick(1.5);
			Assert.That(value, Is.EqualTo(0f).Within(1e-4f), "rendered at the sought position");
			FT.ManualTick(0.5);

			Assert.That(value, Is.EqualTo(0.5f).Within(1e-4f));
			Assert.That(s.Status, Is.EqualTo(TweenStatus.Playing));
		}

		[Test]
		public void InsertFromCallback_DuringComplete_DoesNotSkipLaterChildren()
		{
			var last = -1f;
			Sequence s = default;
			s = FT.Sequence().SetUpdate(UpdatePhase.Manual)
				.Append(Manual().OnComplete(() => s.Insert(0f, Manual(0.5f))))
				.Append(FT.FromTo(x => last = x, 0f, 1f, 1f))
				.Start();

			s.Complete();

			Assert.That(last, Is.EqualTo(1f));
		}

		[Test]
		public void RestartFromEntryCallback_DuringComplete_AppliesAfterwards()
		{
			var restarted = false;
			Sequence s = default;
			s = FT.Sequence().SetUpdate(UpdatePhase.Manual).SetAutoKill(false)
				.Append(Manual())
				.AppendCallback(() =>
				{
					if (!restarted)
					{
						restarted = true;
						s.Restart();
					}
				})
				.Append(Manual())
				.Start();

			s.Complete();

			Assert.That(s.Status, Is.EqualTo(TweenStatus.Playing));
			Assert.That(s.TotalProgress, Is.EqualTo(0f));
		}

		[TestCase(1f)]
		[TestCase(1.5f)]
		public void SeekFromOnStepComplete_IntoTheNextCycle_KeepsThatCycleAlive(float to)
		{
			var value = 0f;
			var fired = 0;
			var seeked = false;
			Sequence s = default;
			s = FT.Sequence().SetUpdate(UpdatePhase.Manual).SetLoops(3)
				.Append(FT.FromTo(x => value = x, 0f, 1f, 1f))
				.AppendCallback(() => fired++)
				.OnStepComplete(() =>
				{
					if (!seeked)
					{
						seeked = true;
						s.Seek(to);
					}
				})
				.Start();

			FT.ManualTick(0.9);
			FT.ManualTick(0.2);
			FT.ManualTick(0.25);
			Assert.That(value, Is.EqualTo(to - 1f + 0.25f).Within(1e-4f));
			for (var i = 0; i < 30; i++)
			{
				FT.ManualTick(0.1);
			}

			Assert.That(fired, Is.EqualTo(3));
			Assert.That(s.IsAlive, Is.False);
		}

		[Test]
		public void SeekFromChildCallback_WhileItIsRewound_PlacesTheChild()
		{
			var value = 0f;
			var completes = 0;
			var armed = false;
			Sequence s = default;
			s = FT.Sequence().SetUpdate(UpdatePhase.Manual).SetAutoKill(false)
				.AppendInterval(0.5f)
				.Append(FT.FromTo(x => value = x, 0f, 1f, 1f)
					.OnUpdate(p =>
					{
						if (armed && p <= 0f)
						{
							armed = false;
							s.Seek(1f);
						}
					})
					.OnComplete(() => completes++))
				.Start();
			FT.ManualTick(0.8);
			armed = true;
			s.PlayBackward();
			FT.ManualTick(0.5);
			Assert.That(armed, Is.False);
			s.PlayForward();

			FT.ManualTick(0.3);
			Assert.That(value, Is.EqualTo(0.8f).Within(1e-4f));
			FT.ManualTick(1);

			Assert.That(value, Is.EqualTo(1f));
			Assert.That(completes, Is.EqualTo(1));
		}

		[Test]
		public void SeekFromOnStepComplete_DuringComplete_StillCompletesAtTheEnd()
		{
			var value = 0f;
			Tween t = default;
			t = FT.FromTo(x => value = x, 0f, 1f, 1f).SetUpdate(UpdatePhase.Manual).SetAutoKill(false)
				.OnStepComplete(() => t.Seek(0.25f)).Start();

			t.Complete();

			Assert.That(value, Is.EqualTo(1f));
			Assert.That(t.TotalProgress, Is.EqualTo(1f));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void SetterThatEndsItsOwnTween_DoesNotRecurse(bool kill)
		{
			var completes = 0;
			var value = 0f;
			Tween t = default;
			t = FT.FromTo<float>(x =>
				{
					value = x;
					if (x >= 0.5f)
					{
						if (kill)
						{
							t.Kill(complete: true);
						}
						else
						{
							t.Complete();
						}
					}
				}, 0f, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual).OnComplete(() => completes++).Start();

			FT.ManualTick(0.6);

			Assert.That(value, Is.EqualTo(1f));
			Assert.That(completes, Is.EqualTo(1));
			Assert.That(t.IsAlive, Is.False);
		}

		[TestCase(false, 0.016)]
		[TestCase(true, 0.016)]
		[TestCase(false, 3.5)]
		[TestCase(true, 3.5)]
		public void StoppingALoopFromItsLastCallback_EndsAfterThatCycle(bool completeAtCycleEnd, double dt)
		{
			var plays = 0;
			var steps = 0;
			var writes = 0;
			Sequence s = default;
			s = FT.Sequence().SetUpdate(UpdatePhase.Manual).SetLoops(-1)
				.Append(FT.FromTo<float>(_ => writes++, 0f, 1f, 1f))
				.AppendCallback(() =>
				{
					plays++;
					if (completeAtCycleEnd)
					{
						s.CompleteAtCycleEnd();
					}
					else
					{
						s.SetRemainingCycles(1);
					}
				})
				.OnStepComplete(() => steps++)
				.Start();

			for (var i = 0; i < 200 && s.IsAlive; i++)
			{
				FT.ManualTick(dt);
			}

			Assert.That(s.IsAlive, Is.False);
			Assert.That(plays, Is.EqualTo(1));
			Assert.That(steps, Is.EqualTo(1));
			Assert.That(writes, Is.LessThan(100));
		}

		[Test]
		public void SeekForwardFromACallback_OnABackwardWalk_PlacesEarlierChildren()
		{
			var x = 0f;
			var armed = false;
			Sequence s = default;
			s = FT.Sequence().SetUpdate(UpdatePhase.Manual).SetAutoKill(false)
				.Append(FT.FromTo(v => x = v, 0f, 1f, 1f))
				.Append(Manual().OnUpdate(_ =>
				{
					if (armed)
					{
						armed = false;
						s.Seek(0.5f);
					}
				}))
				.Start();
			FT.ManualTick(1.5);
			s.PlayBackward();
			armed = true;

			FT.ManualTick(1.4);
			Assert.That(x, Is.EqualTo(0.5f).Within(1e-4f));
			s.PlayForward();
			FT.ManualTick(0.1);

			Assert.That(x, Is.EqualTo(0.6f).Within(1e-4f));
		}

		[Test]
		public void SeekToTheEndFromAChildCallback_DuringComplete_FinishesTheSiblings()
		{
			var b = 0f;
			Sequence s = default;
			s = FT.Sequence().SetUpdate(UpdatePhase.Manual)
				.Append(Manual(0.5f).OnComplete(() => s.Seek(s.Duration)))
				.Join(FT.FromTo(x => b = x, 0f, 1f, 0.5f))
				.Start();
			FT.ManualTick(0.1);

			s.Complete();

			Assert.That(b, Is.EqualTo(1f));
		}

		[Test]
		public void SeekFromACallback_LeavingOverlappingChildrenBackward_RewindsBoth()
		{
			var a = 0f;
			var armed = false;
			Sequence s = default;
			s = FT.Sequence().SetUpdate(UpdatePhase.Manual).SetAutoKill(false)
				.AppendInterval(0.5f)
				.Append(FT.FromTo(x => a = x, 0f, 1f, 1f))
				.Join(Manual().OnUpdate(_ =>
				{
					if (armed)
					{
						armed = false;
						s.Seek(0.4f);
					}
				}))
				.Start();
			FT.ManualTick(1.2);
			s.PlayBackward();
			armed = true;

			FT.ManualTick(1);

			Assert.That(a, Is.EqualTo(0f));
		}

		[Test]
		public void CompleteAtCycleEndThenSeek_FromOneCallback_LandsWhereItSought()
		{
			Sequence s = default;
			var done = false;
			s = FT.Sequence().SetUpdate(UpdatePhase.Manual).SetLoops(8)
				.AppendInterval(0.5f)
				.AppendCallback(() =>
				{
					if (!done)
					{
						done = true;
						s.CompleteAtCycleEnd();
						s.Seek(3.25f);
					}
				})
				.AppendInterval(0.5f)
				.Start();

			FT.ManualTick(0.6);

			Assert.That(s.TotalProgress * 8f, Is.EqualTo(3.25f).Within(1e-4f));
		}
	}
}
