using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using BinaryVibrance.Sirrow.iOS;

namespace BinaryVibrance.Sirrow.Tests;

/// <summary>
/// What of the iOS output runs without iOS: it declines to open elsewhere, an interruption notice reads as the event it
/// means, outputs share the one session, and its structs are laid out as Apple's headers lay them out.
/// </summary>
public class RemoteIOInteropTests
{
	[Test]
	public void Elsewhere_than_iOS_it_declines_to_open_and_says_why()
	{
		using var device = RemoteIODevice.TryOpen(new AudioOptions(), IOSAudioCategory.Playback, out var reason);

		device.ShouldBeNull();
		reason.ShouldContain("iOS");
	}

	[Test]
	[Arguments(1, 0, 0, false, nameof(SessionEvent.InterruptionBegan))]
	[Arguments(1, 0, 2, false, nameof(SessionEvent.InterruptionBegan))] // the built-in microphone muted: an interruption still
	[Arguments(1, 0, 1, false, nameof(SessionEvent.WasSuspended))]      // iOS 14.5 to 15's reason
	[Arguments(1, 0, 0, true, nameof(SessionEvent.WasSuspended))]       // its forerunner, before 14.5
	[Arguments(0, 1, 0, false, nameof(SessionEvent.InterruptionEndedShouldResume))]
	[Arguments(0, 0, 0, false, nameof(SessionEvent.InterruptionEnded))]
	public void An_interruption_notice_reads_as_the_event_it_means(int type, int options, int reason, bool wasSuspended, string expected)
	{
		InterruptionNotice.Interpret((nuint)type, (nuint)options, (nuint)reason, wasSuspended).ShouldBe(Enum.Parse<SessionEvent>(expected));
	}

	[Test]
	public void Every_output_hears_the_session_and_only_the_last_to_leave_gives_it_back()
	{
		var clients = new SessionClients();
		var heardByFirst = new List<SessionEvent>();
		var heardBySecond = new List<SessionEvent>();
		var failures = new List<Exception>();
		Action<SessionEvent> first = heardByFirst.Add, second = heardBySecond.Add;
		clients.Join(first);
		clients.Join(second);

		clients.Raise(SessionEvent.InterruptionBegan, failures.Add);
		clients.Leave(first).ShouldBeFalse();
		clients.Raise(SessionEvent.InterruptionEndedShouldResume, failures.Add);

		failures.ShouldBeEmpty();
		heardByFirst.ShouldBe([SessionEvent.InterruptionBegan]);
		heardBySecond.ShouldBe([SessionEvent.InterruptionBegan, SessionEvent.InterruptionEndedShouldResume]);
		clients.Leave(first).ShouldBeFalse(); // gone already
		clients.Leave(second).ShouldBeTrue();
		clients.Count.ShouldBe(0);
	}

	[Test]
	public void An_output_that_throws_is_reported_and_the_rest_still_hear()
	{
		var clients = new SessionClients();
		var heard = new List<SessionEvent>();
		var failures = new List<Exception>();
		clients.Join(_ => throw new InvalidOperationException("a broken output"));
		clients.Join(heard.Add);

		clients.Raise(SessionEvent.MediaServicesReset, failures.Add);

		heard.ShouldBe([SessionEvent.MediaServicesReset]);
		failures.Single().Message.ShouldBe("a broken output");
	}

	[Test]
	public void An_OSStatus_reads_as_its_four_characters_or_as_a_number()
	{
		AudioToolbox.Text(0x666D743F).ShouldBe("'fmt?' (1718449215)"); // kAudioUnitErr_FormatNotSupported's code
		AudioToolbox.Text(-50).ShouldBe("-50");                        // paramErr: no characters to show
	}

	[Test]
	public void The_structs_are_laid_out_as_the_SDK_lays_them_out()
	{
		Unsafe.SizeOf<AudioToolbox.ComponentDescription>().ShouldBe(20); // AudioComponentDescription
		Unsafe.SizeOf<AudioToolbox.StreamDescription>().ShouldBe(40);    // AudioStreamBasicDescription
		Unsafe.SizeOf<AudioToolbox.RenderCallback>().ShouldBe(16);       // AURenderCallbackStruct
		Unsafe.SizeOf<AudioToolbox.Buffer>().ShouldBe(16);               // AudioBuffer
		Unsafe.SizeOf<AudioToolbox.BufferList>().ShouldBe(24);           // AudioBufferList with its one buffer
		Marshal.OffsetOf<AudioToolbox.BufferList>(nameof(AudioToolbox.BufferList.First)).ShouldBe(8);
	}
}
