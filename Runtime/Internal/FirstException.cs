using System;
using System.Runtime.ExceptionServices;

namespace dyvoid.FeatherTween.Internal
{
	// Lets a cleanup loop finish before a user exception leaves it: with safe
	// mode off, one throwing callback must not strand the records, commands or
	// children queued behind it. The first exception is rethrown with its stack
	// trace, any later one is logged.
	internal struct FirstException
	{
		private Exception first;

		public void Capture(Exception e)
		{
			if (first == null)
			{
				first = e;
				return;
			}
			UnityEngine.Debug.LogException(e);
		}

		public void Rethrow()
		{
			if (first != null)
			{
				ExceptionDispatchInfo.Capture(first).Throw();
			}
		}
	}
}
