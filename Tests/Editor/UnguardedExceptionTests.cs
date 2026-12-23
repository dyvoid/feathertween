using System;
using System.Collections.Generic;
using NUnit.Framework;
using dyvoid.FeatherTween;
using dyvoid.FeatherTween.Internal;

namespace dyvoid.FeatherTween.Tests
{
	// Safe mode off (the player-build default): the exception reaches the caller
	// of the tick, but it must not take the engine or unrelated tweens with it.
	[TestFixture]
	public class UnguardedExceptionTests
	{
		[SetUp]
		public void SetUp()
		{
			TweenStore.Reset();
			FeatherTweenRunner.Reset();
			Interpolators.Reset();
		}

		private static TweenBuilder<float> Manual(Action<float> setter = null, float duration = 1f)
		{
			return FT.FromTo<float>(setter ?? (_ => { }), 0f, 1f, duration)
				.SetUpdate(UpdatePhase.Manual).SetSafeMode(false);
		}

		private static void Boom() => throw new InvalidOperationException("boom");

		[Test]
		public void ThrowDuringTheDrain_DoesNotStopTicking()
		{
			var value = 0f;
			var b = Manual(null, 10f).OnKill(Boom).Start();
			Manual(null, 0.1f).OnComplete(() => b.Kill()).Start();
			Manual(x => value = x, 1f).Start();

			Assert.Throws<InvalidOperationException>(() => FT.ManualTick(0.25));
			Assert.DoesNotThrow(() => FT.ManualTick(0.25));

			Assert.That(value, Is.EqualTo(0.5f).Within(1e-4f));
			Assert.That(b.IsAlive, Is.False);
		}

		[Test]
		public void ThrowDuringTheDrain_RunsTheRest_AndReplaysNothing()
		{
			var kills = 0;
			var a = Manual(null, 10f).Start();
			var b = Manual(null, 10f).OnKill(() => { kills++; Boom(); }).Start();
			var c = Manual(null, 10f).Start();
			Manual(null, 0.1f).OnComplete(() => { a.Reverse(); b.Kill(); c.Kill(); }).Start();
			FT.ManualTick(0.05);
			Assert.Throws<InvalidOperationException>(() => FT.ManualTick(1));

			Assert.That(c.IsAlive, Is.False, "commands behind the throwing one still ran");
			Assert.That(TweenCommandQueue.PendingCount, Is.EqualTo(0));

			var before = a.TotalProgress;
			Manual().OnComplete(() => { }).Start().Complete();
			FT.ManualTick(0.5);
			Assert.That(kills, Is.EqualTo(1));
			Assert.That(a.TotalProgress, Is.LessThan(before), "still reversed, not flipped a second time");
		}

		[Test]
		public void ThrowingOnKill_OnDestroyedTarget_FiresOnceAndIsCollected()
		{
			var go = new UnityEngine.GameObject("target");
			var kills = 0;
			var value = 0f;
			var t = Manual().SetTarget(go).OnKill(() => { kills++; Boom(); }).Start();
			Manual(x => value = x).Start();
			UnityEngine.Object.DestroyImmediate(go);

			Assert.Throws<InvalidOperationException>(() => FT.ManualTick(0.25));
			Assert.DoesNotThrow(() => FT.ManualTick(0.25));

			Assert.That(kills, Is.EqualTo(1));
			Assert.That(t.IsAlive, Is.False);
			Assert.That(value, Is.EqualTo(0.25f).Within(1e-4f));
		}

		[Test]
		public void ThrowingOnKill_StillFreesTheRecord_AndResumesAwaits()
		{
			var t = Manual().OnKill(Boom).Start();
			var resumed = false;
			t.GetAwaiter().OnCompleted(() => resumed = true);

			Assert.Throws<InvalidOperationException>(() => t.Kill());

			Assert.That(t.IsAlive, Is.False);
			Assert.That(resumed, Is.True);
		}

		[Test]
		public void ThrowingChildOnKill_StillFreesEveryChild()
		{
			var target = new object();
			var free = TweenStore.FreeCount;
			var s = FT.Sequence().SetUpdate(UpdatePhase.Manual).SetSafeMode(false)
				.Append(FT.FromTo<float>(_ => { }, 0f, 1f, 1f).SetSafeMode(false).OnKill(Boom))
				.Append(FT.FromTo<float>(_ => { }, 0f, 1f, 1f).SetTarget(target))
				.Start();

			Assert.Throws<InvalidOperationException>(() => s.Kill());

			Assert.That(FT.IsTweening(target), Is.False);
			Assert.That(TweenStore.FreeCount, Is.EqualTo(TweenStore.Capacity));
			Assert.That(free, Is.LessThanOrEqualTo(TweenStore.FreeCount));
		}

		[Test]
		public void KillAll_WithAThrowingOnKill_KillsTheRest()
		{
			var a = Manual().OnKill(Boom).Start();
			var b = Manual().OnKill(Boom).Start();
			var c = Manual().Start();
			UnityEngine.TestTools.LogAssert.Expect(
				UnityEngine.LogType.Exception, new System.Text.RegularExpressions.Regex("boom"));

			Assert.Throws<InvalidOperationException>(() => FT.KillAll());

			Assert.That(a.IsAlive || b.IsAlive || c.IsAlive, Is.False);
		}
	}
}
