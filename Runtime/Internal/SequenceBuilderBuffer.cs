using System;
using System.Collections.Generic;

namespace dyvoid.FeatherTween.Internal
{
	internal sealed class SequenceBuilderBuffer
	{
		private struct PendingLabelRef
		{
			public int EntryIndex;
			public string Label;
			public double Offset;
		}

		private readonly int leakId;
		private uint generation;
		private bool released;

		private UpdatePhase phase;
		private bool phaseExplicit;
		private bool ignoreTimeScale;
		private bool autoKill;
		private object target;
		private object group;
		private UnityEngine.GameObject linkTarget;
		private LinkBehavior linkBehavior;
		private float delay;
		private SequenceCancelBehavior cancelBehavior;
		private int loops;
		private LoopType loopType;
		private bool safeMode;
		private bool cancelOnError;

		private EaseRef defaultEase;
		private bool hasDefaultEase;
		private int defaultLoops;
		private LoopType defaultLoopType;
		private bool hasDefaultLoops;
		private float defaultDelay;
		private bool hasDefaultDelay;

		private readonly List<SequenceChildEntry> entries = new List<SequenceChildEntry>();
		private readonly List<Action> callbacks = new List<Action>();
		private readonly Dictionary<string, double> labels = new Dictionary<string, double>();
		private readonly List<PendingLabelRef> pendingLabels = new List<PendingLabelRef>();
		private readonly BuilderCallbacks lifecycle = new BuilderCallbacks();

		private double cursor;
		private double maxEnd;
		private double joinAnchor;
		private double lastAddedStart;
		private double lastAddedEnd;
		private int orderCounter;

		private static readonly Comparison<SequenceChildEntry> startOrderComparison = CompareEntries;

		public uint Generation => generation;
		public bool Released => released;
		public BuilderCallbacks Lifecycle => lifecycle;

		public UpdatePhase Phase
		{
			get => phase;
			set
			{
				phase = value;
				phaseExplicit = true;
			}
		}

		public bool PhaseExplicit => phaseExplicit;

		// Inheritance from a parent sequence; bypasses the explicit flag.
		public void ApplyInheritedPhase(UpdatePhase value, bool inheritedIgnoreTimeScale)
		{
			phase = value;
			ignoreTimeScale = inheritedIgnoreTimeScale;
		}

		public bool IgnoreTimeScale
		{
			get => ignoreTimeScale;
			set => ignoreTimeScale = value;
		}

		public bool AutoKill
		{
			get => autoKill;
			set => autoKill = value;
		}

		public object Target
		{
			get => target;
			set => target = value;
		}

		public object Group
		{
			get => group;
			set => group = value;
		}

		public UnityEngine.GameObject LinkTarget
		{
			get => linkTarget;
			set => linkTarget = value;
		}

		public LinkBehavior LinkMode
		{
			get => linkBehavior;
			set => linkBehavior = value;
		}

		// Reference comparison, not Unity's fake-null: a link set to an already
		// destroyed object is still a link the nested-sequence path must reject.
		public bool HasLink => !ReferenceEquals(linkTarget, null);

		public float Delay
		{
			get => delay;
			set => delay = value;
		}

		public SequenceCancelBehavior CancelBehavior
		{
			get => cancelBehavior;
			set => cancelBehavior = value;
		}

		public bool SafeMode
		{
			get => safeMode;
			set => safeMode = value;
		}

		public bool CancelOnError
		{
			get => cancelOnError;
			set => cancelOnError = value;
		}

		public void SetLoops(int count, LoopType type)
		{
			loops = count < 0 ? -1 : (count == 0 ? 1 : count);
			loopType = type;
		}

		public int Loops => loops;

		public double Cursor => cursor;
		public double JoinAnchor => joinAnchor;
		public double LastAddedStart => lastAddedStart;
		public double LastAddedEnd => lastAddedEnd;
		public int EntryCount => entries.Count;
		public double Duration => Math.Max(cursor, maxEnd);

		public bool HasPause
		{
			get
			{
				for (var i = 0; i < entries.Count; i++)
				{
					if (entries[i].Kind == SequenceChildKind.Pause)
					{
						return true;
					}
				}
				return false;
			}
		}

		public SequenceBuilderBuffer()
		{
			leakId = LeakDetector.Register();
			generation = 1;
			ResetConfig();
		}

		~SequenceBuilderBuffer()
		{
			if (!released)
			{
				LeakDetector.EnqueueLeak(leakId);
			}
		}

		public void SetDefaults(
			EaseRef? ease,
			int? loops,
			LoopType loopType,
			float? childDelay)
		{
			if (ease.HasValue)
			{
				defaultEase = ease.Value;
				hasDefaultEase = true;
			}
			if (loops.HasValue)
			{
				// Same normalization as TweenBuilder.SetLoops: a cascaded loop
				// count of 0 would never satisfy a completion check, and the
				// child would loop for as long as its parent kept stepping it.
				defaultLoops = loops.Value < 0 ? -1 : (loops.Value == 0 ? 1 : loops.Value);
				defaultLoopType = loopType;
				hasDefaultLoops = true;
			}
			if (childDelay.HasValue)
			{
				// Negative values are rejected by SequenceBuilder.SetDefaults.
				defaultDelay = childDelay.Value;
				hasDefaultDelay = true;
			}
		}

		public void ApplyDefaults<T>(TweenBuilderBuffer<T> child)
		{
			if (hasDefaultEase && !child.EaseExplicit)
			{
				child.ApplyDefaultEase(defaultEase);
			}
			if (hasDefaultLoops && !child.LoopsExplicit)
			{
				child.ApplyDefaultLoops(defaultLoops, defaultLoopType);
			}
			if (hasDefaultDelay && !child.DelayExplicit)
			{
				child.ApplyDefaultDelay(defaultDelay);
			}
		}

		public int AddCallbackSlot(Action cb)
		{
			if (cb == null)
			{
				return -1;
			}
			callbacks.Add(cb);
			return callbacks.Count - 1;
		}

		public int AddEntry(
			int id, uint gen, double start, double length, bool infinite,
			SequenceChildKind kind, int callbackIndex)
		{
			var entry = new SequenceChildEntry
			{
				Id = id,
				Gen = gen,
				Start = start,
				Length = infinite ? 0d : length,
				Infinite = infinite,
				Kind = kind,
				CallbackIndex = callbackIndex,
				Order = orderCounter++,
			};
			entries.Add(entry);

			if (!double.IsNaN(start))
			{
				TrackAdded(entry.Start, entry.End);
			}
			return entries.Count - 1;
		}

		public void DeferEntryToLabel(int entryIndex, string label, double offset)
		{
			pendingLabels.Add(new PendingLabelRef
			{
				EntryIndex = entryIndex,
				Label = label,
				Offset = offset,
			});
		}

		public void SetAppendAnchors(double start, double end)
		{
			joinAnchor = start;
			cursor = end;
		}

		public void AdvanceCursor(double seconds)
		{
			cursor += seconds;
		}

		public bool TryResolveLabel(string label, out double time)
		{
			return labels.TryGetValue(label, out time);
		}

		public void DefineLabel(string label, double time)
		{
			labels[label] = time;
		}

		public void ShiftAll(double shift)
		{
			if (shift <= 0d)
			{
				return;
			}
			for (var i = 0; i < entries.Count; i++)
			{
				var e = entries[i];
				if (!double.IsNaN(e.Start))
				{
					e.Start += shift;
					entries[i] = e;
				}
			}
			if (labels.Count > 0)
			{
				// Small builder-side dictionary; rebuild is fine at build time.
				var keys = new List<string>(labels.Keys);
				for (var i = 0; i < keys.Count; i++)
				{
					labels[keys[i]] += shift;
				}
			}
			cursor += shift;
			maxEnd += shift;
			joinAnchor += shift;
			lastAddedStart += shift;
			lastAddedEnd += shift;
		}

		public void ClearEntries(bool clearLabels)
		{
			for (var i = 0; i < entries.Count; i++)
			{
				var e = entries[i];
				if (e.Kind != SequenceChildKind.Tween)
				{
					continue;
				}
				var child = TweenStore.Get(e.Id, e.Gen);
				if (child is SequenceData nested)
				{
					// Silent all the way down: a plain Free would cascade through
					// OnFree and fire OnKill on grandchildren that never started.
					nested.DisposeUnstarted();
				}
				else if (child != null)
				{
					TweenStore.Free(e.Id);
				}
			}
			entries.Clear();
			callbacks.Clear();
			pendingLabels.Clear();
			if (clearLabels)
			{
				labels.Clear();
			}
			cursor = 0d;
			maxEnd = 0d;
			joinAnchor = 0d;
			lastAddedStart = 0d;
			lastAddedEnd = 0d;
			orderCounter = 0;
		}

		public SequenceData Build()
		{
			for (var i = 0; i < pendingLabels.Count; i++)
			{
				var pending = pendingLabels[i];
				if (!labels.TryGetValue(pending.Label, out var labelTime))
				{
					throw new InvalidOperationException(
						$"[FeatherTween] Sequence label '{pending.Label}' is undefined at Start().");
				}
				var e = entries[pending.EntryIndex];
				e.Start = labelTime + pending.Offset;
				if (e.Start < 0d)
				{
					throw new ArgumentOutOfRangeException(
						nameof(pending.Offset),
						$"[FeatherTween] Label '{pending.Label}' with offset resolves to a negative time.");
				}
				entries[pending.EntryIndex] = e;
				TrackAdded(e.Start, e.Infinite ? e.Start : e.End);
			}
			pendingLabels.Clear();

			var sorted = entries.ToArray();
			Array.Sort(sorted, startOrderComparison);

			var data = new SequenceData(
				sorted,
				new List<Action>(callbacks),
				Duration,
				delay,
				cancelBehavior,
				loops,
				loopType);
			data.Phase = phase;
			data.IgnoreTimeScale = ignoreTimeScale;
			data.AutoKill = autoKill;
			data.Target = target;
			data.GroupKey = group;
			if (!ReferenceEquals(linkTarget, null))
			{
				data.SetLink(linkTarget, linkBehavior);
			}
			data.SafeMode = safeMode;
			data.CancelOnError = cancelOnError;
			lifecycle.TransferTo(data);
			data.Status = delay > 0f ? TweenStatus.Delayed : TweenStatus.Playing;
			return data;
		}

		public void TrackAdded(double start, double end)
		{
			lastAddedStart = start;
			lastAddedEnd = end;
			if (end > maxEnd)
			{
				maxEnd = end;
			}
		}

		public void Rent()
		{
			released = false;
		}

		public void Release()
		{
			released = true;
			generation = unchecked(generation + 1);
			if (generation == 0)
			{
				generation = 1;
			}
			// Reset on the way in, not on the way out: a buffer idling in the
			// pool must not pin the last sequence's target, link object and
			// callbacks.
			ResetConfig();
		}

		private static int CompareEntries(SequenceChildEntry a, SequenceChildEntry b)
		{
			var byStart = a.Start.CompareTo(b.Start);
			return byStart != 0 ? byStart : a.Order.CompareTo(b.Order);
		}

		private void ResetConfig()
		{
			phase = UpdatePhase.Update;
			phaseExplicit = false;
			ignoreTimeScale = false;
			autoKill = true;
			target = null;
			group = null;
			linkTarget = null;
			linkBehavior = LinkBehavior.KillOnDestroy;
			delay = 0f;
			cancelBehavior = SequenceCancelBehavior.ContinueOnChildAutoKill;
			loops = 1;
			loopType = LoopType.Restart;
			safeMode = SafeModeDefault.Value;
			cancelOnError = false;
			hasDefaultEase = false;
			hasDefaultLoops = false;
			hasDefaultDelay = false;
			entries.Clear();
			callbacks.Clear();
			labels.Clear();
			pendingLabels.Clear();
			lifecycle.Clear();
			cursor = 0d;
			maxEnd = 0d;
			joinAnchor = 0d;
			lastAddedStart = 0d;
			lastAddedEnd = 0d;
			orderCounter = 0;
		}
	}
}
