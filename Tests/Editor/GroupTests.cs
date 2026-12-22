using System;
using NUnit.Framework;
using dyvoid.FeatherTween.Internal;

namespace dyvoid.FeatherTween.Tests
{
	// SetGroup + FT.SetTimeScale(group, scale) (ADR 0016).
	public class GroupTests
	{
		private enum Layer
		{
			Gameplay,
			Menu,
		}

		private float value;
		private int writes;

		[SetUp]
		public void SetUp()
		{
			TweenStore.Reset();
			FeatherTweenRunner.Reset();
			Interpolators.Reset();
			value = 0f;
			writes = 0;
		}

		private TweenBuilder<float> Tween()
		{
			return FT.FromTo(x => { value = x; writes++; }, 0f, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual)
				.SetAutoKill(false);
		}

		[Test]
		public void ZeroScale_FreezesOnlyThatGroup_WithoutWriting()
		{
			var other = 0f;
			var updates = 0;
			var t = Tween().SetGroup("gameplay").OnUpdate(_ => updates++).Start();
			FT.FromTo(x => other = x, 0f, 1f, 1f).SetUpdate(UpdatePhase.Manual).SetGroup("menu").Start();
			FeatherTweenRunner.ManualTick(0.25);

			FT.SetTimeScale("gameplay", 0f);
			writes = 0;
			updates = 0;
			FeatherTweenRunner.ManualTick(0.25);
			Assert.That(writes, Is.Zero);
			Assert.That(updates, Is.Zero);
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Playing));
			Assert.That(other, Is.EqualTo(0.5f).Within(1e-4f));

			FT.SetTimeScale("gameplay", 1f);
			FeatherTweenRunner.ManualTick(0.25);
			Assert.That(value, Is.EqualTo(0.5f).Within(1e-4f));
		}

		[Test]
		public void TweensStartedWhileFrozen_AreFrozenToo()
		{
			FT.SetTimeScale("gameplay", 0f);
			Tween().SetGroup("gameplay").Start();
			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(value, Is.Zero);

			FT.SetTimeScale("gameplay", 1f);
			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(value, Is.EqualTo(0.5f).Within(1e-4f));
		}

		[Test]
		public void SeparatelyPausedTween_StaysPaused()
		{
			var t = Tween().SetGroup("gameplay").Start();
			t.Pause();
			FT.SetTimeScale("gameplay", 0f);
			FT.SetTimeScale("gameplay", 1f);
			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(t.Status, Is.EqualTo(TweenStatus.Paused));
		}

		[Test]
		public void Composes_WithTheOtherScales()
		{
			var t = Tween().SetGroup("gameplay").Start();
			t.SetTimeScale(0.5f);
			FT.SetTimeScale(UpdatePhase.Manual, 2f);
			FT.SetTimeScale("gameplay", 0.5f);
			FeatherTweenRunner.ManualTick(1.0);
			Assert.That(value, Is.EqualTo(0.5f).Within(1e-4f));
		}

		[Test]
		public void Sequence_FreezesWithItsChildren()
		{
			FT.Sequence()
				.SetUpdate(UpdatePhase.Manual)
				.SetGroup("gameplay")
				.Append(FT.FromTo(x => value = x, 0f, 1f, 1f))
				.Start();
			FeatherTweenRunner.ManualTick(0.25);
			FT.SetTimeScale("gameplay", 0f);
			FeatherTweenRunner.ManualTick(0.25);
			Assert.That(value, Is.EqualTo(0.25f).Within(1e-4f));
		}

		[Test]
		public void EnumKeys_MatchByValue()
		{
			Tween().SetGroup(Layer.Gameplay).Start();
			FT.SetTimeScale(Layer.Menu, 2f);
			FT.SetTimeScale(Layer.Gameplay, 0f);
			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(value, Is.Zero);
			Assert.That(FT.GetTimeScale(Layer.Gameplay), Is.Zero);
			Assert.That(FT.GetTimeScale(Layer.Menu), Is.EqualTo(2f));
			Assert.That(FT.GetTimeScale("unknown"), Is.EqualTo(1f));
		}

		[Test]
		public void FrozenTween_StillRespondsToItsHandle()
		{
			var t = Tween().SetGroup("gameplay").Start();
			FT.SetTimeScale("gameplay", 0f);
			t.Seek(0.5f);
			Assert.That(value, Is.EqualTo(0.5f).Within(1e-4f));
			t.Complete();
			Assert.That(value, Is.EqualTo(1f));
			t.Kill();
			Assert.That(t.IsAlive, Is.False);
		}

		[Test]
		public void UnusedGroups_AreDropped_ScaledOnesAreKept()
		{
			var t = Tween().SetGroup("gameplay").Start();
			Assert.That(TimeScaleGroup.Count, Is.EqualTo(1));
			FT.SetTimeScale("gameplay", 0.5f);
			t.Kill();
			Assert.That(TimeScaleGroup.Count, Is.EqualTo(1), "later members must still see 0.5");
			FT.SetTimeScale("gameplay", 1f);
			Assert.That(TimeScaleGroup.Count, Is.Zero, "nothing pins the key");

			Tween().SetGroup("gameplay").Start().Kill();
			Assert.That(TimeScaleGroup.Count, Is.Zero);
		}

		[Test]
		public void RecycledRecord_DoesNotInheritTheGroup()
		{
			Tween().SetGroup("gameplay").Start().Kill();
			FeatherTweenRunner.ManualTick(0.0); // drains the pool returns
			FT.SetTimeScale("gameplay", 0f);
			Tween().Start();
			FeatherTweenRunner.ManualTick(0.5);
			Assert.That(value, Is.EqualTo(0.5f).Within(1e-4f));
		}

		[Test]
		public void OnASequenceChild_Throws()
		{
			Assert.Throws<InvalidOperationException>(() => FT.Sequence().Append(Tween().SetGroup("g")));
			Assert.Throws<InvalidOperationException>(() => FT.Sequence().Append(FT.Sequence().SetGroup("g")));
			var seq = FT.Sequence().SetUpdate(UpdatePhase.Manual).Append(Tween()).Start();
			Assert.Throws<InvalidOperationException>(() => seq.Insert(0f, Tween().SetGroup("g")));
		}

		[Test]
		public void InvalidInput_Throws()
		{
			Assert.Throws<ArgumentNullException>(() => FT.SetTimeScale(null, 1f));
			Assert.Throws<ArgumentNullException>(() => FT.GetTimeScale(null));
			Assert.Throws<ArgumentOutOfRangeException>(() => FT.SetTimeScale("g", -1f));
			Assert.Throws<ArgumentOutOfRangeException>(() => FT.SetTimeScale("g", float.NaN));
			Assert.Throws<ArgumentNullException>(() => Tween().SetGroup(null));
		}
	}
}
