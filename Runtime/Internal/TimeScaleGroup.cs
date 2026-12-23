using System.Collections.Generic;

namespace dyvoid.FeatherTween.Internal
{
	// Shared playback rate for every root record started with the same SetGroup
	// key. Records hold the instance, so the tick reads a field instead of
	// hashing the key once per record per frame (ADR 0016).
	internal sealed class TimeScaleGroup
	{
		private static readonly Dictionary<object, TimeScaleGroup> byKey =
			new Dictionary<object, TimeScaleGroup>(TargetComparer.Instance);

		public static int Count => byKey.Count;

		public float Scale => scale;

		private readonly object key;
		private float scale = 1f;
		private int members;

		private TimeScaleGroup(object key)
		{
			this.key = key;
		}

		public static TimeScaleGroup Join(object key)
		{
			var group = GetOrCreate(key);
			group.members++;
			return group;
		}

		public void Leave()
		{
			members--;
			DropIfUnused();
		}

		public static void SetScale(object key, float value)
		{
			var group = GetOrCreate(key);
			group.scale = value;
			group.DropIfUnused();
		}

		public static float GetScale(object key)
		{
			return byKey.TryGetValue(key, out var group) ? group.scale : 1f;
		}

		public static void Reset()
		{
			byKey.Clear();
		}

		// Back to scale 1 for every group, keeping the ones that still have members.
		public static void ResetScales()
		{
			foreach (var group in new List<TimeScaleGroup>(byKey.Values))
			{
				group.scale = 1f;
				group.DropIfUnused();
			}
		}

		private static TimeScaleGroup GetOrCreate(object key)
		{
			if (!byKey.TryGetValue(key, out var group))
			{
				group = new TimeScaleGroup(key);
				byKey.Add(key, group);
			}
			return group;
		}

		// A group without members still matters while it is scaled: tweens
		// started into it later must pick the scale up. At scale 1 it carries no
		// information, so drop it rather than pin the user's key. The instance
		// check covers a record outliving a Reset.
		private void DropIfUnused()
		{
			if (members <= 0 && scale == 1f
				&& byKey.TryGetValue(key, out var current) && ReferenceEquals(current, this))
			{
				byKey.Remove(key);
			}
		}
	}
}
