using Foundation;

using UIKit;

namespace HelloTone;

/// <summary>The application delegate, which only says that its scenes are <see cref="ToneSceneDelegate"/>'s.</summary>
[Register("ToneAppDelegate")]
internal sealed class ToneAppDelegate : UIApplicationDelegate
{
	public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions) => true;

	public override UISceneConfiguration GetConfiguration(UIApplication application, UISceneSession connectingSceneSession, UISceneConnectionOptions options) =>
		new("Tone", connectingSceneSession.Role) { DelegateType = typeof(ToneSceneDelegate) };
}
