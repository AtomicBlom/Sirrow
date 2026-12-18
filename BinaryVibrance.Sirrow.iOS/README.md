# BinaryVibrance.Sirrow.iOS

The iPhone's and iPad's audio output for Sirrow, through a RemoteIO audio unit: 32-bit float stereo at the audio
session's own rate, with a 256-frame buffer asked for. It needs no engine. Any iOS app with an `AudioEngine` can play
through it.

```csharp
// The app's iOS entry point, before anything opens audio
IOSAudio.Register();                           // a game: the Ring/Silent switch silences it, and other apps play on
IOSAudio.Register(IOSAudioCategory.Playback);  // a music app: plays with the Ring/Silent switch at silent

// Anywhere after
var options = new AudioOptions();
var audio = new AudioEngine(AudioOutput.Open(options), options);
// ... once a frame:
audio.Update();
```

- **No bindings:** it calls AudioToolbox through its exports and `AVAudioSession` through the Objective-C runtime
  (`objc_msgSend` cast to each method's signature), as Kaldra's Metal backend calls Metal. So it is a plain `net11.0`
  library, built anywhere without the `ios` workload, and it loads nothing of Apple's until an iOS app opens its output.
  Elsewhere, or where a framework is missing, it declines to open, and the next registered output is tried.
- **The session:** its category is the one registered: `Ambient` by default, for a game, or `Playback` for an app
  whose sound is what it is for. An `Ambient` app falls silent as the screen locks or the app leaves it. A `Playback`
  one plays on only with `audio` in the app's `Info.plist` `UIBackgroundModes`. The session is
  made active as the output opens; outputs share it, and the last to close gives it back, telling the apps it
  interrupted that they may play again. The rate and buffer the options ask for are preferences iOS may decline:
  `Device.SampleRate` and `Device.BufferFrames` say what it chose, and the name and buffer are read again as the route
  changes.
- **Interruptions:** a call or an alarm stops the output. When it ends with iOS saying the app may play on, the output
  starts again if it was playing; when it ends without, the output waits for the app to become active or resume.
- **A session iOS refuses** (during a call, or `Playback` from the background) leaves the output silent, waiting for
  the next chance, rather than failing: `Audio.Resume()` doesn't throw for it.
- **A reset of the media services** sets the session up again and makes the unit again at the same rate.
- What happens is written to the standard error, each line starting `[Sirrow]`.
- **Underruns:** RemoteIO doesn't count them, so `IAudioDevice.Underruns` is -1.

`samples/HelloTone.iOS` plays a tone through it and puts it through an interruption, and the `iOS` workflow runs that
in an iPad simulator.
