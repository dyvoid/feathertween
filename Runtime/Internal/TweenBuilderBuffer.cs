using System;

namespace dyvoid.FeatherTween.Internal
{
	internal sealed class TweenBuilderBuffer<T>
	{
		private readonly int leakId;
		private uint generation;
		private bool released;

		private UpdatePhase phase;
		private bool ignoreTimeScale;
		private bool autoKill;
		private bool relative;
		private object target;
		private object group;
		private UnityEngine.GameObject linkTarget;
		private LinkBehavior linkBehavior;
		private Func<T> getter;
		private Action<T> setter;
		private T endValue;
		private T fromValue;
		private float duration;
		private EaseRef ease;
		private SnapMode snapMode;
		private int loopCount;
		private LoopType loopType;
		private float delay;
		private DelayType delayType;
		private bool safeMode;
		private bool cancelOnError;
		private readonly BuilderCallbacks lifecycle = new BuilderCallbacks();

		// Explicit-set flags: SetDefaults on a SequenceBuilder only cascades into
		// values the user did not set on the child builder.
		private bool phaseExplicit;
		private bool easeExplicit;
		private bool loopsExplicit;
		private bool delayExplicit;

		public uint Generation => generation;
		public bool Released => released;
		public BuilderCallbacks Lifecycle => lifecycle;

		public bool PhaseExplicit => phaseExplicit;
		public bool EaseExplicit => easeExplicit;
		public bool LoopsExplicit => loopsExplicit;
		public bool DelayExplicit => delayExplicit;

		public UpdatePhase Phase
		{
			get => phase;
			set
			{
				phase = value;
				phaseExplicit = true;
			}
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

		public bool Relative
		{
			get => relative;
			set => relative = value;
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
		// destroyed object is still a link the sequence path must reject.
		public bool HasLink => !ReferenceEquals(linkTarget, null);

		public Func<T> Getter
		{
			get => getter;
			set => getter = value;
		}

		public Action<T> Setter
		{
			get => setter;
			set => setter = value;
		}

		public T EndValue
		{
			get => endValue;
			set => endValue = value;
		}

		public float Duration
		{
			get => duration;
			set => duration = value;
		}

		public EaseRef Ease
		{
			get => ease;
			set
			{
				ease = value;
				easeExplicit = true;
			}
		}

		public T FromValue
		{
			get => fromValue;
			set => fromValue = value;
		}

		public SnapMode SnapMode
		{
			get => snapMode;
			set => snapMode = value;
		}

		public int LoopCount
		{
			get => loopCount;
			set
			{
				loopCount = value;
				loopsExplicit = true;
			}
		}

		public LoopType LoopType
		{
			get => loopType;
			set => loopType = value;
		}

		public float Delay
		{
			get => delay;
			set
			{
				delay = value;
				delayExplicit = true;
			}
		}

		public DelayType DelayType
		{
			get => delayType;
			set => delayType = value;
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

		public TweenBuilderBuffer()
		{
			leakId = LeakDetector.Register();
			generation = 1;
			ResetConfig();
		}

		~TweenBuilderBuffer()
		{
			if (!released)
			{
				LeakDetector.EnqueueLeak(leakId);
			}
		}

		// Cascade writes from SequenceBuilder.SetDefaults; bypass the explicit flags.
		public void ApplyDefaultEase(EaseRef value) => ease = value;

		public void ApplyDefaultLoops(int count, LoopType type)
		{
			loopCount = count;
			loopType = type;
		}

		public void ApplyDefaultDelay(float value) => delay = value;
		public void ApplyInheritedPhase(UpdatePhase value, bool inheritedIgnoreTimeScale)
		{
			phase = value;
			ignoreTimeScale = inheritedIgnoreTimeScale;
		}

		// Constructs the runtime data record without resolving start values.
		// Root tweens resolve immediately in TweenBuilder.Start(); sequenced
		// children resolve on parent-window entry.
		public TweenData<T> Build()
		{
			// Zero duration with infinite loops has no meaningful playhead (the
			// cycle index diverges); throw instead of clamping (phase 1.15).
			if (loopCount < 0 && duration <= 0f)
			{
				throw new InvalidOperationException(
					"[FeatherTween] duration must be > 0 when looping forever (SetLoops(-1)).");
			}

			var data = TweenDataPool<T>.Rent();
			data.Phase = phase;
			data.AutoKill = autoKill;
			data.IgnoreTimeScale = ignoreTimeScale;
			data.Target = target;
			data.GroupKey = group;
			if (!ReferenceEquals(linkTarget, null))
			{
				data.SetLink(linkTarget, linkBehavior);
			}
			data.Getter = getter;
			data.Setter = setter;
			data.EndValue = endValue;
			data.Duration = duration;
			data.Relative = relative;
			data.Ease = ease;
			data.LoopCount = loopCount;
			data.LoopType = loopType;
			data.Delay = delay;
			data.DelayType = delayType;
			data.Direction = 1;
			data.SafeMode = safeMode;
			data.CancelOnError = cancelOnError;
			data.Interpolator = Interpolators.Get<T>();
			data.SnapMode = snapMode;
			// Pristine value for (re-)resolution: FromTo carries the explicit
			// 'from'; From and relative-None carry the user-supplied end/delta.
			data.FromValue = snapMode == SnapMode.FromTo ? fromValue : endValue;
			data.SnapPending = true;

			lifecycle.TransferTo(data);

			data.Status = delay > 0f && delayType == DelayType.FirstLoop
				? TweenStatus.Delayed
				: TweenStatus.Playing;

			return data;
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
			// pool must not pin the last tween's target, link object and
			// getter/setter closures (and whatever those capture).
			ResetConfig();
		}

		private void ResetConfig()
		{
			phase = UpdatePhase.Update;
			ignoreTimeScale = false;
			autoKill = true;
			relative = false;
			target = null;
			group = null;
			linkTarget = null;
			linkBehavior = LinkBehavior.KillOnDestroy;
			getter = null;
			setter = null;
			endValue = default;
			fromValue = default;
			duration = 0f;
			ease = Easing.Linear();
			snapMode = SnapMode.None;
			loopCount = 1;
			loopType = LoopType.Restart;
			delay = 0f;
			delayType = DelayType.FirstLoop;
			safeMode = SafeModeDefault.Value;
			cancelOnError = false;
			phaseExplicit = false;
			easeExplicit = false;
			loopsExplicit = false;
			delayExplicit = false;
			lifecycle.Clear();
		}
	}
}
