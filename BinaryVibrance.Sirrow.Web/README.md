# BinaryVibrance.Sirrow.Web

The browser's audio output for Sirrow: an AudioWorklet playing what the mixer renders a lead ahead of it. It needs no engine. Any
browser app (WebAssembly) with an `AudioEngine` can play through it.

```csharp
// The app's browser Main, before anything opens audio
await WebAudio.RegisterAsync();

// Anywhere after
var options = new AudioOptions();
var audio = new AudioEngine(AudioOutput.Open(options), options);
// ... once a frame, after the frame has started what it plays:
audio.Update();
```

`RegisterAsync` loads the package's page module, `_content/BinaryVibrance.Sirrow.Web/sirrow-audio.js`, which loads its worklet,
`sirrow-audio-worklet.js`, beside it. Nothing has to be added to the page.

- **Where the mix runs:** the .NET runtime can't run on the browser's audio thread. Where the runtime is threaded (a
  cross-origin isolated page), the output mixes on a thread of its own into a ring in the runtime's memory, 40 ms ahead,
  which the worklet reads in place; the page must boot enough workers for that thread, as for any. Otherwise the mix
  runs on the frame's thread, in `AudioEngine.Update`, and is posted to the worklet 100 ms ahead; an app that doesn't
  call `Update` once a frame plays nothing there. Sirrow's `docs/audio.md`, "The browser", has why.
- **The first gesture:** a browser lets a page make sound only after the player's first click, tap or key. Until then
  the mix keeps its time (voices advance and end) and sends nothing.
- **Debugging:** `__sirrowAudio()` at the console says what the output is doing: its state, its rate, which way it plays,
  what is queued, and the times it ran dry, which `IAudioDevice.Underruns` counts too.
