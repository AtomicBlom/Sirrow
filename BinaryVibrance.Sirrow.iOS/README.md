# BinaryVibrance.Sirrow.iOS

The iPhone's and iPad's audio output for Sirrow, through a RemoteIO audio unit: 32-bit float stereo at the audio
session's own rate, with a 256-frame buffer asked for. It needs no engine. Any iOS app with an `AudioEngine` can play
through it.

```csharp
// The app's iOS entry point, before anything opens audio
IOSAudio.Register();                          // a music app: plays with the Ring/Silent switch at silent
IOSAudio.Register(IOSAudioCategory.Ambient);  // most games: the switch silences it, and other apps' audio plays on

// Anywhere after
var options = new AudioOptions();
var audio = new AudioEngine(AudioOutput.Open(options), options);
// ... once a frame:
audio.Update();
```

- **No bindings:** it calls AudioToolbox through its exports and `AVAudioSession` through the Objective-C runtime
  (`objc_msgSend` cast to each method's signature), as Kaldra's Metal backend calls Metal. So it is a plain `net11.0`
  library, built anywhere without the `ios` workload, and it loads nothing of Apple's until an iOS app opens its output.
  Elsewhere it declines to open, and the next registered output is tried.
- **The session:** its category is the one registered (`Playback` by default), and it is made active as the output opens
  and given back as it closes. The rate and buffer the options ask for are preferences iOS may decline: `Device.SampleRate`
  and `Device.BufferFrames` say what it chose.
- **Interruptions:** a call or an alarm stops the output. When it ends, the session is made active again and the output
  starts again if it was playing. What happens is written to the standard error, each line starting `[Sirrow]`.
- **Underruns:** RemoteIO doesn't count them, so `IAudioDevice.Underruns` is -1.

`samples/HelloTone.iOS` plays a tone through it, and the `iOS` workflow runs that in an iPad simulator.
