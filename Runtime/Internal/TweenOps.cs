namespace dyvoid.FeatherTween.Internal
{
	// Shared control-surface cores used by both the Tween and Sequence handles
	// and by the deferred-command queue. Callback firing follows the matrix in
	// Documentation~/api/handles.md: OnKill fires only on Kill(false), auto-kill, or error —
	// never on completion (natural, Complete(), or Kill(true)).
	internal static class TweenOps
	{
		public static void Play(int id, uint gen)
		{
			var data = TweenStore.Get(id, gen);
			if (data == null)
			{
				return;
			}
			data.ReleaseLinkPause();
			if (data.Status == TweenStatus.Paused)
			{
				data.Status = TweenStatus.Playing;
				data.InvokeOnPlay();
				return;
			}
			if (data.Status == TweenStatus.Completed)
			{
				data.ResetPlayhead();
				data.Status = data.StartsDelayed() ? TweenStatus.Delayed : TweenStatus.Playing;
			}
		}

		public static void Pause(int id, uint gen)
		{
			var data = TweenStore.Get(id, gen);
			if (data == null)
			{
				return;
			}
			data.ReleaseLinkPause();
			if (data.Status == TweenStatus.Playing || data.Status == TweenStatus.Delayed)
			{
				data.Status = TweenStatus.Paused;
				data.InvokeOnPause();
			}
		}

		public static void Resume(int id, uint gen)
		{
			var data = TweenStore.Get(id, gen);
			if (data == null)
			{
				return;
			}
			data.ReleaseLinkPause();
			if (data.Status == TweenStatus.Paused)
			{
				data.Status = TweenStatus.Playing;
				data.InvokeOnPlay();
			}
		}

		public static void Restart(int id, uint gen, bool allowDefer = true)
		{
			if (allowDefer && TweenCommandQueue.TryDefer(TweenCommandQueue.Op.Restart, id, gen))
			{
				return;
			}
			var data = TweenStore.Get(id, gen);
			if (data == null || data.Status == TweenStatus.Disposed)
			{
				return;
			}
			data.ResetPlayhead();
			data.Status = data.StartsDelayed() ? TweenStatus.Delayed : TweenStatus.Playing;
		}

		public static void Reverse(int id, uint gen, bool allowDefer = true)
		{
			if (allowDefer && TweenCommandQueue.TryDefer(TweenCommandQueue.Op.Reverse, id, gen))
			{
				return;
			}
			var data = TweenStore.Get(id, gen);
			if (data == null)
			{
				return;
			}
			if (data.Status == TweenStatus.Completed)
			{
				// Turn around at whichever end it rests on; stopped or scrubbed
				// somewhere in between, flip like mid-flight.
				var direction = data.IsAtEnd ? -1 : data.IsAtStart ? 1 : -data.Direction;
				PlayToward(data, direction);
				return;
			}
			data.Direction = -data.Direction;
		}

		public static void PlayForward(int id, uint gen, bool allowDefer = true)
		{
			if (allowDefer && TweenCommandQueue.TryDefer(TweenCommandQueue.Op.PlayForward, id, gen))
			{
				return;
			}
			PlayToward(TweenStore.Get(id, gen), 1);
		}

		public static void PlayBackward(int id, uint gen, bool allowDefer = true)
		{
			if (allowDefer && TweenCommandQueue.TryDefer(TweenCommandQueue.Op.PlayBackward, id, gen))
			{
				return;
			}
			PlayToward(TweenStore.Get(id, gen), -1);
		}

		// Absolute direction from the current playhead (ADR 0015).
		private static void PlayToward(TweenData data, int direction)
		{
			if (data == null)
			{
				return;
			}
			data.ReleaseLinkPause();
			switch (data.Status)
			{
				case TweenStatus.Completed:
					if (direction > 0 ? data.IsAtEnd : data.IsAtStart)
					{
						data.Direction = direction;
						return; // already resting there
					}
					if (data.LeaveCompleted(direction))
					{
						data.InvokeOnPlay();
					}
					break;
				case TweenStatus.Paused:
					data.Direction = direction;
					data.Status = TweenStatus.Playing;
					data.InvokeOnPlay();
					break;
				case TweenStatus.Playing:
				case TweenStatus.Delayed:
					data.Direction = direction;
					break;
			}
		}

		public static void Complete(int id, uint gen, bool allowDefer = true)
		{
			if (allowDefer && TweenCommandQueue.TryDefer(TweenCommandQueue.Op.Complete, id, gen))
			{
				return;
			}
			var data = TweenStore.Get(id, gen);
			if (data == null)
			{
				return;
			}
			if (data.Status == TweenStatus.Disposed || data.Status == TweenStatus.Cancelled)
			{
				return;
			}
			if (data.Completing)
			{
				return; // from its own setter or getter; the outer call finishes the job
			}
			TweenCommandQueue.EnterOperation();
			try
			{
				try
				{
					if (data.Status == TweenStatus.Completed)
					{
						return;
					}
					ForceComplete(data);
					if (data.IsTerminal)
					{
						return; // killed or completed by its own setter or callback
					}
					// It lands on the end whichever way it was travelling.
					data.Direction = 1;
					data.Status = TweenStatus.Completed;
					data.InvokeOnComplete();
				}
				finally
				{
					// Not when a setter threw on the way: it never completed.
					if (data.AutoKill && data.Status == TweenStatus.Completed)
					{
						TweenStore.Free(data);
					}
				}
			}
			finally
			{
				TweenCommandQueue.ExitOperation();
			}
		}

		private static void ForceComplete(TweenData data)
		{
			data.Completing = true;
			try
			{
				data.ForceComplete();
			}
			finally
			{
				data.Completing = false;
			}
		}

		// Seek repositions the playhead without changing Status (Documentation~/api/handles.md); it is a
		// value write, not a structural mutation, so it runs synchronously even
		// from inside callbacks.
		public static void Seek(int id, uint gen, double seconds, bool fireCallbacks)
		{
			if (double.IsNaN(seconds))
			{
				throw new System.ArgumentOutOfRangeException(nameof(seconds), "[FeatherTween] Seek time cannot be NaN.");
			}
			var data = TweenStore.Get(id, gen);
			if (data == null || data.Status == TweenStatus.Disposed)
			{
				return;
			}
			TweenCommandQueue.EnterOperation();
			try
			{
				data.SeekTo(seconds, fireCallbacks);
			}
			finally
			{
				TweenCommandQueue.ExitOperation();
			}
		}

		// Negative scale rejected: direction is owned by PlayForward/PlayBackward/Reverse
		// (Documentation~/api/handles.md). Throws in every build, like every
		// other invalid time input (Documentation~/guides/conventions.md).
		public static void SetTimeScale(int id, uint gen, float scale)
		{
			if (!(scale >= 0f))
			{
				throw new System.ArgumentOutOfRangeException(
					nameof(scale), "[FeatherTween] SetTimeScale rejects negative and NaN values; use PlayBackward() or Reverse().");
			}
			var data = TweenStore.Get(id, gen);
			if (data != null)
			{
				data.TimeScale = scale;
			}
		}

		public static void Kill(int id, uint gen, bool complete, bool allowDefer = true)
		{
			if (allowDefer && TweenCommandQueue.TryDefer(
				complete ? TweenCommandQueue.Op.KillComplete : TweenCommandQueue.Op.Kill, id, gen))
			{
				return;
			}
			var data = TweenStore.Get(id, gen);
			if (data == null)
			{
				return;
			}

			// Whoever cancelled it is still on the stack, has fired OnKill and owns
			// the free (e.g. FT.Kill(target) from the tween's own OnKill).
			if (data.Status == TweenStatus.Cancelled)
			{
				return;
			}

			if (complete && data.Completing)
			{
				// Same as in Complete, but this caller also wants the record gone.
				data.AutoKill = true;
				return;
			}

			TweenCommandQueue.EnterOperation();
			try
			{
				// Kill on an already-Completed tween: transition to Disposed, no
				// callbacks — the tween is at its terminal value (Documentation~/api/handles.md).
				if (data.Status == TweenStatus.Completed)
				{
					return;
				}
				if (!complete)
				{
					data.Status = TweenStatus.Cancelled;
					data.InvokeOnKill();
					return;
				}
				ForceComplete(data);
				if (!data.IsTerminal)
				{
					data.Status = TweenStatus.Completed;
					data.InvokeOnComplete();
				}
			}
			finally
			{
				// Also when a callback threw: a killed record must never outlive the call.
				try
				{
					TweenStore.Free(data);
				}
				finally
				{
					TweenCommandQueue.ExitOperation();
				}
			}
		}
	}
}
