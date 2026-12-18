namespace BinaryVibrance.Sirrow.iOS;

/// <summary>
/// What <see cref="RemoteIOLifecycle"/> asks of the output: the calls into the audio session and the RemoteIO unit that
/// carry out what it decides. <see cref="RemoteIODevice"/> makes them; the tests stand in for it.
/// </summary>
internal interface IRemoteIOUnit
{
	/// <summary>Makes the audio session active; "" on success, else why not (a call holds it, the app is in the background).</summary>
	string Activate();

	/// <summary>Starts the unit; "" on success, else why not.</summary>
	string Start();

	/// <summary>Stops the unit. No render callback runs once this returns.</summary>
	void Stop();

	/// <summary>After the media services reset: makes a new unit at the same rate in place of the dead one; "" or why not.</summary>
	string Rebuild();

	/// <summary>Reads the output's name and buffer again, as the route or the session's buffer may have changed.</summary>
	void Describe();

	/// <summary>Reports what happened to the output, a line at a time.</summary>
	void Log(string message);
}
