using Foundation;

using UIKit;

namespace HelloTone;

/// <summary>The app's one scene: a window holding the <see cref="ToneViewController"/>.</summary>
[Register("ToneSceneDelegate")]
internal sealed class ToneSceneDelegate : UIResponder, IUIWindowSceneDelegate
{
	// The tone outlives the scene, which iOS can take away from an app in the background and make again
	private static ToneViewController? s_controller;

	[Export("window")]
	public UIWindow? Window { get; set; }

	[Export("scene:willConnectToSession:options:")]
	public void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
	{
		if (scene is not UIWindowScene windowScene)
			return;
		s_controller ??= new ToneViewController();
		Window = new UIWindow(windowScene) { RootViewController = s_controller };
		Window.MakeKeyAndVisible();
	}
}
