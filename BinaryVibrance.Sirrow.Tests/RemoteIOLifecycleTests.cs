using BinaryVibrance.Sirrow.iOS;

namespace BinaryVibrance.Sirrow.Tests;

/// <summary>
/// When the iOS output's RemoteIO unit plays (<see cref="RemoteIOLifecycle"/>): the app's resumes and pauses weighed against
/// the audio session's interruptions, refusals, suspensions and resets. Driven through a stand-in for the unit, so it runs
/// without iOS.
/// </summary>
public class RemoteIOLifecycleTests
{
	[Test]
	public void Resume_makes_the_session_active_and_starts_the_unit_and_Pause_stops_it()
	{
		var unit = new FakeUnit();
		var lifecycle = new RemoteIOLifecycle(unit);

		lifecycle.Resume();

		lifecycle.IsPlaying.ShouldBeTrue();
		unit.Calls.ShouldBe(["Activate", "Start", "Describe"]);

		lifecycle.Pause();

		lifecycle.IsPlaying.ShouldBeFalse();
		unit.Running.ShouldBeFalse();
	}

	[Test]
	public void An_interruption_stops_the_unit_so_a_pause_during_it_keeps_it_stopped()
	{
		var unit = new FakeUnit();
		var lifecycle = new RemoteIOLifecycle(unit);
		lifecycle.Resume();

		lifecycle.Handle(SessionEvent.InterruptionBegan);

		unit.Running.ShouldBeFalse();
		lifecycle.IsPlaying.ShouldBeFalse();

		lifecycle.Pause();
		lifecycle.Handle(SessionEvent.InterruptionEndedShouldResume);

		unit.Running.ShouldBeFalse(); // paused while it lasted: the end of it doesn't start the unit
	}

	[Test]
	public void An_interruption_that_ends_with_ShouldResume_plays_again()
	{
		var unit = new FakeUnit();
		var lifecycle = new RemoteIOLifecycle(unit);
		lifecycle.Resume();
		lifecycle.Handle(SessionEvent.InterruptionBegan);

		lifecycle.Handle(SessionEvent.InterruptionEndedShouldResume);

		unit.Running.ShouldBeTrue();
		unit.Logs.Last().ShouldContain("plays again");
	}

	[Test]
	public void An_interruption_that_ends_without_ShouldResume_waits_for_the_app_to_become_active()
	{
		var unit = new FakeUnit();
		var lifecycle = new RemoteIOLifecycle(unit);
		lifecycle.Resume();
		lifecycle.Handle(SessionEvent.InterruptionBegan);

		lifecycle.Handle(SessionEvent.InterruptionEnded);

		unit.Running.ShouldBeFalse(); // the user turned to another app's sound: not taken back from it
		unit.Logs.Last().ShouldContain("waits to be brought back");

		lifecycle.Handle(SessionEvent.BecameActive);

		unit.Running.ShouldBeTrue();
	}

	[Test]
	public void A_late_notice_of_suspension_starts_the_unit_again_from_stopped()
	{
		var unit = new FakeUnit();
		var lifecycle = new RemoteIOLifecycle(unit);
		lifecycle.Resume();
		unit.Calls.Clear();

		lifecycle.Handle(SessionEvent.WasSuspended);

		unit.Calls.ShouldBe(["Stop", "Activate", "Start", "Describe"]);
		unit.Running.ShouldBeTrue();
	}

	[Test]
	public void A_late_notice_of_suspension_leaves_a_paused_output_paused()
	{
		var unit = new FakeUnit();
		var lifecycle = new RemoteIOLifecycle(unit);
		lifecycle.Resume();
		lifecycle.Pause();
		unit.Calls.Clear();

		lifecycle.Handle(SessionEvent.WasSuspended);

		unit.Calls.ShouldBeEmpty();
	}

	[Test]
	public void A_session_iOS_refuses_leaves_the_output_waiting_and_it_starts_at_the_next_chance()
	{
		var unit = new FakeUnit { Refusal = "a call holds the output" };
		var lifecycle = new RemoteIOLifecycle(unit);

		lifecycle.Resume(); // no throw: refusal is a state iOS puts the app in, not a fault
		lifecycle.Handle(SessionEvent.BecameActive);
		lifecycle.Handle(SessionEvent.BecameActive);

		lifecycle.IsPlaying.ShouldBeFalse();
		unit.Calls.ShouldNotContain("Start");
		unit.Logs.Count(l => l.Contains("a call holds the output")).ShouldBe(1); // said once, not at every chance

		unit.Refusal = "";
		lifecycle.Handle(SessionEvent.BecameActive);

		lifecycle.IsPlaying.ShouldBeTrue();
		unit.Running.ShouldBeTrue();
	}

	[Test]
	public void A_session_refused_as_the_app_resumes_starts_when_an_interruption_ends_with_ShouldResume()
	{
		var unit = new FakeUnit { Refusal = "a call holds the output" };
		var lifecycle = new RemoteIOLifecycle(unit);
		lifecycle.Resume();

		unit.Refusal = "";
		lifecycle.Handle(SessionEvent.InterruptionEndedShouldResume);

		unit.Running.ShouldBeTrue();
	}

	[Test]
	public void A_reset_of_the_media_services_makes_the_unit_again_and_plays_on()
	{
		var unit = new FakeUnit();
		var lifecycle = new RemoteIOLifecycle(unit);
		lifecycle.Resume();
		unit.Calls.Clear();

		lifecycle.Handle(SessionEvent.MediaServicesReset);

		unit.Calls.ShouldBe(["Rebuild", "Activate", "Start", "Describe"]); // no Stop: the old unit died with the services
		unit.Running.ShouldBeTrue();
	}

	[Test]
	public void A_unit_that_cannot_be_made_again_is_tried_again_at_the_next_chance()
	{
		var unit = new FakeUnit { RebuildFailure = "no RemoteIO unit yet" };
		var lifecycle = new RemoteIOLifecycle(unit);
		lifecycle.Resume();

		lifecycle.Handle(SessionEvent.MediaServicesReset);

		lifecycle.IsPlaying.ShouldBeFalse();

		unit.RebuildFailure = "";
		lifecycle.Handle(SessionEvent.BecameActive);

		unit.Rebuilds.ShouldBe(2);
		unit.Running.ShouldBeTrue();
	}

	[Test]
	public void A_reset_while_paused_makes_the_unit_again_only_as_it_next_plays()
	{
		var unit = new FakeUnit();
		var lifecycle = new RemoteIOLifecycle(unit);
		lifecycle.Resume();
		lifecycle.Pause();

		lifecycle.Handle(SessionEvent.MediaServicesReset);

		unit.Rebuilds.ShouldBe(0);

		lifecycle.Resume();

		unit.Rebuilds.ShouldBe(1);
		unit.Running.ShouldBeTrue();
	}

	[Test]
	public void A_route_change_reads_the_output_again()
	{
		var unit = new FakeUnit();
		var lifecycle = new RemoteIOLifecycle(unit);

		lifecycle.Handle(SessionEvent.RouteChanged);

		unit.Calls.ShouldBe(["Describe"]);
	}

	[Test]
	public void Once_closed_nothing_reaches_the_unit()
	{
		var unit = new FakeUnit();
		var lifecycle = new RemoteIOLifecycle(unit);
		lifecycle.Resume();

		lifecycle.Close().ShouldBeTrue();
		unit.Calls.Clear();
		lifecycle.Resume();
		lifecycle.Handle(SessionEvent.InterruptionEndedShouldResume);
		lifecycle.Handle(SessionEvent.MediaServicesReset);
		lifecycle.Handle(SessionEvent.BecameActive);

		unit.Running.ShouldBeFalse();
		unit.Calls.ShouldBeEmpty();
		lifecycle.Close().ShouldBeFalse();
		lifecycle.IsClosed.ShouldBeTrue();
	}

	// The unit and session as the lifecycle sees them: what was asked of them, and what iOS would answer
	private sealed class FakeUnit : IRemoteIOUnit
	{
		public List<string> Calls { get; } = [];
		public List<string> Logs { get; } = [];
		public bool Running { get; private set; }
		public int Rebuilds { get; private set; }
		public string Refusal { get; set; } = "";
		public string RebuildFailure { get; set; } = "";

		public string Activate()
		{
			Calls.Add("Activate");
			return Refusal;
		}

		public string Start()
		{
			Calls.Add("Start");
			Running = true;
			return "";
		}

		public void Stop()
		{
			Calls.Add("Stop");
			Running = false;
		}

		public string Rebuild()
		{
			Calls.Add("Rebuild");
			Rebuilds++;
			Running = false;
			return RebuildFailure;
		}

		public void Describe() => Calls.Add("Describe");

		public void Log(string message) => Logs.Add(message);
	}
}
