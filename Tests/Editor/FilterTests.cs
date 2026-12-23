using System;
using System.Collections.Generic;
using NUnit.Framework;
using dyvoid.FeatherTween;
using dyvoid.FeatherTween.Internal;

namespace dyvoid.FeatherTween.Tests
{
	// Phase 1.12: target-indexed multimap (Kill(target)/IsTweening), bulk ops
	// (KillAll/PauseAll/ResumeAll), and the storage surgery around them
	// (swap-remove active lists, pooled TweenData records).
	[TestFixture]
	public class FilterTests
	{
		[SetUp]
		public void SetUp()
		{
			TweenStore.Reset();
			FeatherTweenRunner.Reset();
			Interpolators.Reset();
		}

		private static Tween ManualTween(object target, Action<float> setter = null, float duration = 10f)
		{
			return FT.To(() => 0f, setter ?? (_ => { }), 1f, duration)
				.SetUpdate(UpdatePhase.Manual)
				.SetTarget(target)
				.Start();
		}

		[Test]
		public void KillTarget_RemovesOnlyThatTargetsTweens()
		{
			var targets = new object[20];
			var handles = new List<Tween>();
			for (var i = 0; i < targets.Length; i++)
			{
				targets[i] = new object();
				for (var j = 0; j < 10; j++)
				{
					handles.Add(ManualTween(targets[i]));
				}
			}

			FT.Kill(targets[7]);

			for (var i = 0; i < handles.Count; i++)
			{
				var expectAlive = i / 10 != 7;
				Assert.That(handles[i].IsAlive, Is.EqualTo(expectAlive), $"handle {i}");
			}
			Assert.That(FT.IsTweening(targets[7]), Is.False);
			Assert.That(FT.IsTweening(targets[8]), Is.True);
		}

		[Test]
		public void KillTarget_NestedBulkKillFromOnKillCallback_DoesNotCorruptOuterSnapshot()
		{
			var targetA = new object();
			var targetB = new object();

			var a1 = ManualTween(targetA);
			// a2's OnKill issues a nested bulk op mid-iteration of the outer one.
			var a2 = FT.To(() => 0f, _ => { }, 1f, 10f)
				.SetUpdate(UpdatePhase.Manual)
				.SetTarget(targetA)
				.OnKill(() => FT.Kill(targetB))
				.Start();
			var a3 = ManualTween(targetA);
			var b1 = ManualTween(targetB);

			FT.Kill(targetA);

			Assert.That(a1.IsAlive, Is.False, "a1");
			Assert.That(a2.IsAlive, Is.False, "a2");
			Assert.That(a3.IsAlive, Is.False, "a3 must still be reached after the nested bulk op");
			Assert.That(b1.IsAlive, Is.False, "nested kill executes after the callback unwinds");
			Assert.That(FT.IsTweening(targetA), Is.False);
			Assert.That(FT.IsTweening(targetB), Is.False);
		}

		[Test]
		public void KillTarget_Complete_SnapsToEndAndFiresOnComplete()
		{
			var target = new object();
			var v = 0f;
			var completed = false;
			FT.To(() => v, x => v = x, 1f, 10f)
				.SetUpdate(UpdatePhase.Manual)
				.SetTarget(target)
				.OnComplete(() => completed = true)
				.Start();

			FeatherTweenRunner.ManualTick(1.0);
			FT.Kill(target, complete: true);

			Assert.That(v, Is.EqualTo(1f).Within(1e-3f));
			Assert.That(completed, Is.True);
		}

		[Test]
		public void IsTweening_TrueIffLiveTweenExists()
		{
			var target = new object();
			Assert.That(FT.IsTweening(target), Is.False, "nothing started");

			var t = ManualTween(target);
			Assert.That(FT.IsTweening(target), Is.True);

			t.Kill();
			Assert.That(FT.IsTweening(target), Is.False, "multimap entry removed with last tween");
		}

		[Test]
		public void MultimapEntry_SurvivesUntilLastTweenDies()
		{
			var target = new object();
			var a = ManualTween(target);
			var b = ManualTween(target);

			a.Kill();
			Assert.That(FT.IsTweening(target), Is.True, "one of two still live");
			b.Kill();
			Assert.That(FT.IsTweening(target), Is.False);
		}

		[Test]
		public void SequenceWithSetTarget_ParticipatesInMultimap()
		{
			var target = new object();
			var v = 0f;
			var sb = FT.Sequence().SetUpdate(UpdatePhase.Manual).SetTarget(target);
			sb.Append(FT.To(() => v, x => v = x, 1f, 10f));
			var seq = sb.Start();

			Assert.That(FT.IsTweening(target), Is.True);

			FT.Kill(target);
			Assert.That(seq.IsAlive, Is.False, "Kill(target) reached the sequence");
			Assert.That(FT.IsTweening(target), Is.False);
		}

		[Test]
		public void ShortcutTarget_ReachableThroughKillTarget()
		{
			var go = new UnityEngine.GameObject("filter-test");
			var t = FT.Move(go.transform, UnityEngine.Vector3.one, 10f)
				.SetUpdate(UpdatePhase.Manual)
				.Start();

			Assert.That(FT.IsTweening(go.transform), Is.True);
			FT.Kill(go.transform);
			Assert.That(t.IsAlive, Is.False);
			UnityEngine.Object.DestroyImmediate(go);
		}

		[Test]
		public void KillAll_KillsEveryPhase()
		{
			var a = ManualTween(null);
			var b = FT.To(() => 0f, _ => { }, 1f, 10f).Start(); // Update phase

			FT.KillAll();
			Assert.That(a.IsAlive, Is.False);
			Assert.That(b.IsAlive, Is.False);
		}

		[Test]
		public void PauseAll_ResumeAll_RoundTrip()
		{
			var v = 0f;
			var t = FT.To(() => v, x => v = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.Start();

			FeatherTweenRunner.ManualTick(0.25);
			FT.PauseAll();
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Paused));

			FeatherTweenRunner.ManualTick(0.25);
			Assert.That(v, Is.EqualTo(0.25f).Within(1e-3f), "paused: no advance");

			FT.ResumeAll();
			FeatherTweenRunner.ManualTick(0.25);
			Assert.That(v, Is.EqualTo(0.5f).Within(1e-3f), "resumed");
		}

		[Test]
		public void BatchKill_SwapRemove_KeepsRemainingTweensTicking()
		{
			// Kills a large slice mid-list; the swap-removed survivors must keep
			// ticking correctly (regression guard for the O(1) removal).
			var values = new float[30];
			var handles = new Tween[30];
			for (var i = 0; i < 30; i++)
			{
				var idx = i;
				handles[i] = FT.To(() => values[idx], x => values[idx] = x, 1f, 1f)
					.SetUpdate(UpdatePhase.Manual)
					.Start();
			}

			for (var i = 5; i < 25; i++)
			{
				handles[i].Kill();
			}

			FeatherTweenRunner.ManualTick(0.5);
			for (var i = 0; i < 30; i++)
			{
				var expected = (i >= 5 && i < 25) ? 0f : 0.5f;
				Assert.That(values[i], Is.EqualTo(expected).Within(1e-3f), $"tween {i}");
			}
		}

		[Test]
		public void PooledRecord_ReuseDoesNotLeakStateAcrossTweens()
		{
			// Configure a heavily-customized tween, kill it, then start a plain
			// one: the recycled record must behave like a fresh default.
			var v1 = 0f;
			var loops = 0;
			var t1 = FT.To(() => v1, x => v1 = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetLoops(-1, LoopType.Yoyo)
				.SetDelay(0.5f, DelayType.EveryLoop)
				.SetEase(Easing.OutBounce())
				.OnStepComplete(() => loops++)
				.Start();
			FeatherTweenRunner.ManualTick(2.0);
			t1.Kill();
			FeatherTweenRunner.ManualTick(0.016); // flush pool returns

			var v2 = 0f;
			FT.To(() => v2, x => v2 = x, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.Start();
			var loopsBefore = loops;
			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(v2, Is.EqualTo(0.5f).Within(1e-3f), "linear, no delay, no yoyo residue");
			FeatherTweenRunner.ManualTick(0.6);
			Assert.That(v2, Is.EqualTo(1f).Within(1e-3f), "completed once, no loop residue");
			Assert.That(loops, Is.EqualTo(loopsBefore), "no callback residue on the recycled record");
		}

		private static readonly Func<float> zeroGetter = () => 0f;
		private static readonly Action<float> noopSetter = _ => { };

		[Test]
		public void CreateKillCycle_AfterWarmup_ZeroManagedAlloc()
		{
			// Documentation~/architecture/performance.md: with cached delegates, a create/kill cycle is alloc-free once
			// pools are warm (TweenData records, builder buffers, store lists).
			for (var round = 0; round < 3; round++)
			{
				SpawnKillBatch(64);
			}

			var before = GC.GetAllocatedBytesForCurrentThread();
			SpawnKillBatch(64);
			var delta = GC.GetAllocatedBytesForCurrentThread() - before;

			Assert.That(delta, Is.Zero,
				$"Create/kill cycle allocated {delta} bytes after warmup; TweenData pooling must make Start() alloc-free.");
		}

		private static void SpawnKillBatch(int count)
		{
			for (var i = 0; i < count; i++)
			{
				FT.To(zeroGetter, noopSetter, 1f, 100f)
					.SetUpdate(UpdatePhase.Manual)
					.SetAutoKill(false)
					.Start();
			}
			FeatherTweenRunner.ManualTick(0.016);
			FT.KillAll();
			FeatherTweenRunner.ManualTick(0.016); // flush pool returns
		}

		[Test]
		public void KillFromCallback_Defers_NoCorruption()
		{
			var target = new object();
			var killedInCallback = false;
			FT.To(() => 0f, _ => { }, 1f, 0.1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetTarget(target)
				.OnComplete(() =>
				{
					FT.Kill(target);
					killedInCallback = true;
				})
				.Start();
			ManualTween(target, duration: 10f);

			FeatherTweenRunner.ManualTick(0.2);
			Assert.That(killedInCallback, Is.True);
			Assert.That(FT.IsTweening(target), Is.False, "bulk kill from callback drained at end of tick");
		}

		[Test]
		public void KillAll_FromSetterMidTick_DoesNotRecycleTheSteppingRecord()
		{
			// A setter runs outside any callback scope, so it is the one place user
			// code can free records synchronously mid-tick. Recycling them there
			// handed the stepping record to the next Start(), whose OnComplete then
			// fired from the old tween's completion.
			var completions = 0;
			var startedFromSetter = false;
			FT.To(() => 0f, _ =>
				{
					if (startedFromSetter)
					{
						return;
					}
					startedFromSetter = true;
					FT.KillAll();
					FT.To(() => 0f, x => { }, 1f, 10f)
						.SetUpdate(UpdatePhase.Manual)
						.OnComplete(() => completions++)
						.Start();
				}, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.Start();

			FeatherTweenRunner.ManualTick(1.0);   // completes the first tween; its setter runs once

			Assert.That(completions, Is.Zero, "the 10s tween started from the setter has not completed");
			Assert.That(TweenStore.ActiveManual.Count, Is.EqualTo(1), "and it is still alive");
		}

		[Test]
		public void KilledAfterCompleting_ThenSlotReused_EndOfTickFreeSparesTheNewTenant()
		{
			// The runner queues a completing tween for an end-of-tick free. If
			// something frees it before then - here a later tween's setter, which
			// runs outside any callback scope so its Kill applies immediately -
			// and the slot is re-rented, the queued free must not land on the
			// new tenant.
			Tween first = default;
			Tween tenant = default;
			first = FT.To(() => 0f, v => { }, 1f, 1f).SetUpdate(UpdatePhase.Manual).Start();
			FT.To(() => 0f, v =>
				{
					if (first.IsAlive)
					{
						first.Kill();
						tenant = FT.To(() => 0f, x => { }, 1f, 10f).SetUpdate(UpdatePhase.Manual).Start();
					}
				}, 1f, 5f)
				.SetUpdate(UpdatePhase.Manual)
				.Start();

			FeatherTweenRunner.ManualTick(1.0);

			Assert.That(tenant.Id, Is.EqualTo(first.Id), "precondition: the freed slot was re-rented (LIFO free list)");
			Assert.That(tenant.IsAlive, Is.True, "the generation-checked end-of-tick free spared the new tenant");
		}

		[Test]
		public void SelfKillFromSetter_FiresNothingAfterOnKill()
		{
			// A setter runs outside any callback scope, so the Kill applies at
			// once. The step used to carry on regardless and fire OnUpdate,
			// OnStepComplete and OnComplete on the record it had just killed.
			Tween self = default;
			var log = new System.Collections.Generic.List<string>();
			self = FT.To(() => 0f, v =>
				{
					if (v >= 1f)
					{
						self.Kill();
					}
				}, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.OnUpdate(_ => log.Add("update"))
				.OnStepComplete(() => log.Add("step"))
				.OnComplete(() => log.Add("complete"))
				.OnKill(() => log.Add("kill"))
				.Start();

			FeatherTweenRunner.ManualTick(1.0);

			Assert.That(log, Is.EqualTo(new[] { "kill" }));
			Assert.That(self.IsAlive, Is.False);
		}

		private sealed class ValueEqual
		{
			public float X;
			public override bool Equals(object obj) => obj is ValueEqual other && other.X == X;
			public override int GetHashCode() => X.GetHashCode();
		}

		[Test]
		public void TargetWithValueEquality_IsTrackedByReference()
		{
			// What a C# record does: the tween changes the target's own hash.
			var a = new ValueEqual();
			var b = new ValueEqual();
			var ta = FT.To(() => a.X, x => a.X = x, 1f, 1f).SetUpdate(UpdatePhase.Manual).SetTarget(a).Start();
			var tb = FT.To(() => b.X, x => b.X = x, 1f, 1f).SetUpdate(UpdatePhase.Manual).SetTarget(b).Start();
			FeatherTweenRunner.ManualTick(0.5);

			FT.Kill(a);

			Assert.That(ta.IsAlive, Is.False);
			Assert.That(tb.IsAlive, Is.True, "an equal but different object is another target");
			a.X = 0f;
			Assert.That(FT.IsTweening(a), Is.False);
		}

		[Test]
		public void StringAndEnumTargets_StillMatchByValue()
		{
			var t = FT.FromTo<float>(_ => { }, 0f, 1f, 1f).SetUpdate(UpdatePhase.Manual).SetTarget("ui").Start();
			var e = FT.FromTo<float>(_ => { }, 0f, 1f, 1f).SetUpdate(UpdatePhase.Manual).SetTarget(LoopType.Yoyo).Start();

			FT.Kill(new string(new[] { 'u', 'i' }));
			FT.Kill(LoopType.Yoyo);

			Assert.That(t.IsAlive, Is.False);
			Assert.That(e.IsAlive, Is.False);
		}
	}
}
