using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace dyvoid.FeatherTween.Internal
{
	// Identity for SetTarget / SetGroup keys. A class that overrides Equals (every
	// C# record does) hashes its fields, and those are what a tween changes: the
	// entry would be filed under a hash that no longer exists. Such objects compare
	// by reference. Strings, enums and other values cannot change while they are a
	// key and compare by value; Unity objects hash their instance id.
	internal sealed class TargetComparer : IEqualityComparer<object>
	{
		public static readonly TargetComparer Instance = new TargetComparer();

		bool IEqualityComparer<object>.Equals(object a, object b)
		{
			return ReferenceEquals(a, b) || (a != null && HasStableEquality(a) && a.Equals(b));
		}

		int IEqualityComparer<object>.GetHashCode(object key)
		{
			return HasStableEquality(key) ? key.GetHashCode() : RuntimeHelpers.GetHashCode(key);
		}

		private static bool HasStableEquality(object key)
		{
			return key is UnityEngine.Object || key is string || key is ValueType;
		}
	}
}
