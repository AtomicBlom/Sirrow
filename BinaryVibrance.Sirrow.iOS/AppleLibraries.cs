using System.Runtime.InteropServices;

namespace BinaryVibrance.Sirrow.iOS;

/// <summary>
/// Whether the libraries the output calls are there, asked before any of its interop types first runs. Those load their
/// libraries in static initializers, where one missing would arrive as a <see cref="TypeInitializationException"/>
/// rather than a reason the next output can be tried for.
/// </summary>
internal static class AppleLibraries
{
	private static readonly (string Path, string What)[] Libraries =
	[
		(ObjC.ObjCLibrary, "the Objective-C runtime"),
		(AudioToolbox.Framework, "AudioToolbox"),
		(AudioSession.Framework, "AVFAudio, which has AVAudioSession from iOS 14.5"),
	];

	/// <summary>Whether every library loads, with the reason when one doesn't.</summary>
	public static bool TryLoad(out string reason)
	{
		foreach (var (path, what) in Libraries)
		{
			if (!NativeLibrary.TryLoad(path, out var handle))
			{
				reason = $"{what} is not there ({path})";
				return false;
			}
			NativeLibrary.Free(handle);
		}
		reason = "";
		return true;
	}
}
