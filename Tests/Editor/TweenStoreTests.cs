using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using dyvoid.FeatherTween;
using dyvoid.FeatherTween.Internal;

namespace dyvoid.FeatherTween.Tests
{
	[TestFixture]
	public class TweenStoreTests
	{
		[SetUp]
		public void SetUp()
		{
			TweenStore.Reset();
		}

		[Test]
		public void Allocate_AndFree_InRandomOrder_BumpsGenerationsAndReusesIds()
		{
			const int count = 32;
			var handles = new (int id, uint gen)[count];
			for (var i = 0; i < count; i++)
			{
				handles[i] = TweenStore.Allocate();
			}

			var rng = new Random(12345);
			var order = new List<int>(count);
			for (var i = 0; i < count; i++)
			{
				order.Add(i);
			}
			for (var i = order.Count - 1; i > 0; i--)
			{
				var j = rng.Next(i + 1);
				(order[i], order[j]) = (order[j], order[i]);
			}

			var oldGenerations = new Dictionary<int, uint>();
			foreach (var idx in order)
			{
				var (id, gen) = handles[idx];
				oldGenerations[id] = gen;
				TweenStore.Free(id);
			}

			for (var i = 0; i < count; i++)
			{
				var (id, gen) = TweenStore.Allocate();
				Assert.That(oldGenerations.ContainsKey(id), Is.True, "Reused id should come from freed pool.");
				Assert.That(gen, Is.Not.EqualTo(oldGenerations[id]), "Generation should be bumped on recycle.");
			}
		}

		[Test]
		public void StaleHandle_ReportsNotAlive_AndStatusDisposed()
		{
			var (id, gen) = TweenStore.Allocate();
			TweenStore.Free(id);

			Assert.That(TweenStore.IsAlive(id, gen), Is.False);

			var staleHandle = new Tween(id, gen);
			Assert.That(staleHandle.IsAlive, Is.False);
			Assert.That(staleHandle.Status, Is.EqualTo(TweenStatus.Disposed));
		}

		[Test]
		public void DefaultHandle_IsAlwaysStale()
		{
			Tween defaultTween = default;
			Sequence defaultSequence = default;

			Assert.That(defaultTween.IsAlive, Is.False);
			Assert.That(defaultTween.Status, Is.EqualTo(TweenStatus.Disposed));
			Assert.That(defaultSequence.IsAlive, Is.False);
			Assert.That(defaultSequence.Status, Is.EqualTo(TweenStatus.Disposed));
		}

		[Test]
		public void Reset_ClearsFreeAndActiveLists_AndBumpsAllGenerations()
		{
			var capacity = TweenStore.Capacity;
			var (id, genBefore) = TweenStore.Allocate();
			var handleBefore = new Tween(id, genBefore);
			Assert.That(handleBefore.IsAlive, Is.True);

			TweenStore.Reset();

			Assert.That(handleBefore.IsAlive, Is.False, "Handle from before reset must be stale.");
			Assert.That(TweenStore.FreeCount, Is.EqualTo(capacity), "All slots returned to free list.");
			Assert.That(TweenStore.ActiveUpdate.Count, Is.Zero);
			Assert.That(TweenStore.ActiveLate.Count, Is.Zero);
			Assert.That(TweenStore.ActiveFixed.Count, Is.Zero);
			Assert.That(TweenStore.ActiveManual.Count, Is.Zero);
		}

		[Test]
		public void AllocateFreeCycle_AfterWarmup_ProducesNoManagedAlloc()
		{
			for (var i = 0; i < 1024; i++)
			{
				var (id, _) = TweenStore.Allocate();
				TweenStore.Free(id);
			}

			System.GC.Collect();
			System.GC.WaitForPendingFinalizers();
			System.GC.Collect();

			var before = System.GC.GetTotalMemory(false);
			for (var i = 0; i < 10_000; i++)
			{
				var (id, _) = TweenStore.Allocate();
				TweenStore.Free(id);
			}
			var after = System.GC.GetTotalMemory(false);

			Assert.That(after - before, Is.LessThan(64 * 1024),
				$"Steady-state alloc/free should not allocate. Delta: {after - before} bytes.");
		}

		[Test]
		public void PoolExhaustion_DoublesBackingArrays_TwiceInSuccession()
		{
			var initial = TweenStore.Capacity;
			for (var i = 0; i < initial; i++)
			{
				TweenStore.Allocate();
			}
			Assert.That(TweenStore.FreeCount, Is.Zero);

			TweenStore.Allocate();
			Assert.That(TweenStore.Capacity, Is.EqualTo(initial * 2));

			while (TweenStore.FreeCount > 0)
			{
				TweenStore.Allocate();
			}

			TweenStore.Allocate();
			Assert.That(TweenStore.Capacity, Is.EqualTo(initial * 4));
		}

		[Test]
		[Category("RequiresSafeMode")] // the off-thread assert is compiled out under FEATHERTWEEN_RELEASE
		public void OffThreadAllocate_ThrowsInSafeMode()
		{
			Exception caught = null;
			var task = Task.Run(() =>
			{
				try
				{
					TweenStore.Allocate();
				}
				catch (Exception e)
				{
					caught = e;
				}
			});
			task.Wait();

			Assert.That(caught, Is.Not.Null);
			Assert.That(caught, Is.InstanceOf<InvalidOperationException>());
		}

		[Test]
		public void SetCapacity_Grows_ButDoesNotShrink()
		{
			var initial = TweenStore.Capacity;
			FT.SetCapacity(initial * 4);
			Assert.That(TweenStore.Capacity, Is.GreaterThanOrEqualTo(initial * 4));

			var grown = TweenStore.Capacity;
			FT.SetCapacity(8);
			Assert.That(TweenStore.Capacity, Is.EqualTo(grown), "SetCapacity must not shrink.");
		}


		[Test]
		public void NextCapacity_DoublesUntilCovered_AndNeverOverflows()
		{
			Assert.That(TweenStore.NextCapacity(128, 129), Is.EqualTo(256));
			Assert.That(TweenStore.NextCapacity(128, 1000), Is.EqualTo(1024));
			Assert.That(TweenStore.NextCapacity(128, 128), Is.EqualTo(128));
			// Doubling 128 past 2^30 used to overflow to a negative, then to 0,
			// and spin forever.
			Assert.That(TweenStore.NextCapacity(128, int.MaxValue), Is.EqualTo(int.MaxValue));
			Assert.That(TweenStore.NextCapacity(1 << 30, (1 << 30) + 1), Is.EqualTo((1 << 30) + 1));
		}

		[Test]
		public void DropPlayMode_DropsOnlyTweensStartedInPlayMode()
		{
			var playValue = 0f;
			var editValue = 0f;
			var killed = false;
			var key = new object();

			var play = FT.To(() => playValue, v => playValue = v, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual).SetLoops(-1).SetGroup(key).OnKill(() => killed = true).Start();
			TweenStore.MarkPlayMode(0);
			FT.SetTimeScale(key, 0f);
			var edit = FT.To(() => editValue, v => editValue = v, 1f, 1f)
				.SetUpdate(UpdatePhase.Manual).SetLoops(-1).SetGroup(key).Start();

			TweenStore.DropPlayMode();
			FeatherTweenRunner.Reset();
			FT.ManualTick(0.5f);

			Assert.That(play.IsAlive, Is.False);
			Assert.That(playValue, Is.EqualTo(0f));
			Assert.That(killed, Is.False, "Dropped silently, like Reset.");
			Assert.That(edit.IsAlive, Is.True);
			Assert.That(FT.GetTimeScale(key), Is.EqualTo(1f), "Play mode's group scale must not freeze edit-mode tweens.");
			Assert.That(editValue, Is.EqualTo(0.5f).Within(1e-4f));
		}

		[Test]
		public void DropPlayMode_ReusedSlotIsNotMarkedAnymore()
		{
			var (id, _) = TweenStore.Allocate();
			TweenStore.MarkPlayMode(id);
			TweenStore.DropPlayMode();

			var (reusedId, gen) = TweenStore.Allocate();
			Assert.That(reusedId, Is.EqualTo(id));
			TweenStore.DropPlayMode();
			Assert.That(TweenStore.IsAlive(reusedId, gen), Is.True);
		}
	}
}
