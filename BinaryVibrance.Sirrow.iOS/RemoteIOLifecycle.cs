namespace BinaryVibrance.Sirrow.iOS;

/// <summary>
/// When the RemoteIO unit plays: the app's requests (<see cref="Resume"/>, <see cref="Pause"/>) weighed against what the
/// audio session allows as its events arrive (<see cref="Handle"/>). iOS can refuse the session at any time: a call holds
/// it, or a session that doesn't mix can't start from the background. So a refusal is never an error. The output waits,
/// silent, and tries again at the next chance iOS gives: an interruption ending with ShouldResume, the app becoming active,
/// or the app's next resume. The calls that carry it out are an <see cref="IRemoteIOUnit"/>'s, so these rules run in the
/// tests without iOS.
/// </summary>
/// <remarks>
/// Thread-safe. The app's thread and the session's notifications share one lock; the audio thread never takes it.
/// </remarks>
internal sealed class RemoteIOLifecycle(IRemoteIOUnit unit)
{
	private readonly Lock _gate = new();
	private bool _wanted;  // asked to play, by Resume, until Pause
	private bool _playing; // the unit is started
	private bool _broken;  // the media services reset, and the unit hasn't been made again yet
	private bool _closed;
	private string _waiting = ""; // why the unit last couldn't start, so each new reason is reported once

	/// <summary>Whether the unit is playing.</summary>
	public bool IsPlaying
	{
		get
		{
			lock (_gate)
				return _playing;
		}
	}

	/// <summary>Whether <see cref="Close"/> has run.</summary>
	public bool IsClosed
	{
		get
		{
			lock (_gate)
				return _closed;
		}
	}

	/// <summary>The app wants sound: starts the unit, or, where iOS refuses the session, waits for the next chance.</summary>
	public void Resume()
	{
		lock (_gate)
		{
			if (_closed)
				return;
			_wanted = true;
			TryStart();
		}
	}

	/// <summary>The app wants silence: stops the unit, and nothing starts it again until <see cref="Resume"/>.</summary>
	public void Pause()
	{
		lock (_gate)
		{
			if (_closed)
				return;
			_wanted = false;
			_waiting = "";
			Stop();
		}
	}

	/// <summary>Acts on one of the session's events, on the thread iOS posts it from.</summary>
	public void Handle(SessionEvent sessionEvent)
	{
		lock (_gate)
		{
			if (_closed)
				return;
			switch (sessionEvent)
			{
				case SessionEvent.InterruptionBegan:
					// iOS has stopped the output. Stopping the unit as well keeps Pause and Resume true to it
					Stop();
					unit.Log("the audio session was interrupted, so the app is silent until it ends");
					break;
				case SessionEvent.InterruptionEndedShouldResume:
					if (_wanted)
						TryStart("the audio session's interruption ended, so the app plays again");
					break;
				case SessionEvent.InterruptionEnded:
					if (_wanted && !_playing)
						unit.Log("the audio session's interruption ended without iOS asking the app to play on, so it waits to be brought back");
					break;
				case SessionEvent.WasSuspended:
					// Not an interruption that will end: the session went while the app was suspended. Whatever the unit
					// did meanwhile, it starts again from stopped
					Stop();
					if (_wanted)
						TryStart("the audio session was taken while the app was suspended, so it starts again");
					break;
				case SessionEvent.BecameActive:
					if (_wanted)
						TryStart("the app became active, so the output plays again");
					break;
				case SessionEvent.MediaServicesReset:
					// The unit died with the media services: nothing to stop, and it is made again before it next starts
					_playing = false;
					_broken = true;
					unit.Log("the media services were reset, so the output is made again");
					if (_wanted)
						TryStart("the output was made again and plays");
					break;
				case SessionEvent.RouteChanged:
					unit.Describe();
					break;
			}
		}
	}

	/// <summary>
	/// Stops the unit for good. Once this returns nothing calls the unit again, so its owner can dispose of it. False when
	/// it was already closed.
	/// </summary>
	public bool Close()
	{
		lock (_gate)
		{
			if (_closed)
				return false;
			_closed = true;
			_wanted = false;
			Stop();
			return true;
		}
	}

	// Starts the unit unless it plays already. Where it can't, reports why (once for each new reason) and waits for the
	// next chance; `started`, when given, is reported once it plays
	private void TryStart(string? started = null)
	{
		if (_playing)
			return;
		var failure = "";
		if (_broken)
		{
			failure = unit.Rebuild();
			_broken = failure.Length != 0;
		}
		if (failure.Length == 0)
			failure = unit.Activate();
		if (failure.Length == 0)
			failure = unit.Start();
		if (failure.Length != 0)
		{
			if (failure != _waiting)
				unit.Log($"the output can't start yet, so the app is silent until iOS allows it: {failure}");
			_waiting = failure;
			return;
		}
		_playing = true;
		unit.Describe();
		if (started is not null)
			unit.Log(started);
		else if (_waiting.Length != 0)
			unit.Log("the audio session became active, so the app plays");
		_waiting = "";
	}

	private void Stop()
	{
		if (!_playing)
			return;
		unit.Stop();
		_playing = false;
	}
}
