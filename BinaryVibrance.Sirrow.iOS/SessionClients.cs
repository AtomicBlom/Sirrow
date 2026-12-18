namespace BinaryVibrance.Sirrow.iOS;

/// <summary>
/// The outputs sharing the app's one audio session: who hears its events, and so who holds it. The session and its
/// notifications are the process's, so every output joins this list rather than keeping a slot of its own, and the session
/// is given back only as the last one leaves.
/// </summary>
internal sealed class SessionClients
{
	private readonly Lock _gate = new();
	private Action<SessionEvent>[] _listeners = [];

	/// <summary>How many outputs hold the session.</summary>
	public int Count => Volatile.Read(ref _listeners).Length;

	/// <summary>Adds an output, which holds the session until it leaves.</summary>
	public void Join(Action<SessionEvent> listener)
	{
		ArgumentNullException.ThrowIfNull(listener);
		lock (_gate)
			Volatile.Write(ref _listeners, [.. _listeners, listener]);
	}

	/// <summary>Takes an output away. True when it was the last, so the session can be given back.</summary>
	public bool Leave(Action<SessionEvent> listener)
	{
		lock (_gate)
		{
			var index = Array.IndexOf(_listeners, listener);
			if (index < 0)
				return false;
			Volatile.Write(ref _listeners, [.. _listeners[..index], .. _listeners[(index + 1)..]]);
			return _listeners.Length == 0;
		}
	}

	/// <summary>
	/// Tells every output of <paramref name="sessionEvent"/>, on the calling thread. One that throws is reported to
	/// <paramref name="failed"/>, and the rest still hear: a notification's thread is iOS's, where an exception ends the app.
	/// </summary>
	public void Raise(SessionEvent sessionEvent, Action<Exception> failed)
	{
		foreach (var listener in Volatile.Read(ref _listeners))
		{
			try
			{
				listener(sessionEvent);
			}
			catch (Exception ex)
			{
				failed(ex);
			}
		}
	}
}
