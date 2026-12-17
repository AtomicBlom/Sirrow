using BinaryVibrance.Sirrow.iOS;

using HelloTone;

using UIKit;

// The tone's entry point: RemoteIO registered as the output, then UIKit takes the process and never gives it back.
IOSAudio.Register();
UIApplication.Main(args, null, typeof(ToneAppDelegate));
