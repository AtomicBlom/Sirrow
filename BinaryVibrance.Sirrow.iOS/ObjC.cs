using System.Runtime.InteropServices;
using System.Text;

namespace BinaryVibrance.Sirrow.iOS;

/// <summary>
/// The Objective-C runtime, reached through its C entry points, for the audio session. Every call is a message:
/// <see cref="MsgSend"/> is <c>objc_msgSend</c>'s address, which a caller casts to a function pointer of the method's own
/// C signature (receiver, selector, then the arguments). On arm64 that one entry point serves every signature, so there is
/// no <c>_fpret</c> or <c>_stret</c> variant to choose. Nothing here is loaded until an iOS app opens its output.
/// </summary>
internal static unsafe class ObjC
{
	internal const string ObjCLibrary = "/usr/lib/libobjc.A.dylib";

	private static readonly nint Library = NativeLibrary.Load(ObjCLibrary);

	/// <summary><c>objc_msgSend</c>, to cast to the signature of the method sent.</summary>
	public static readonly nint MsgSend = NativeLibrary.GetExport(Library, "objc_msgSend");

	private static readonly delegate* unmanaged<byte*, nint> GetClassFn = (delegate* unmanaged<byte*, nint>)NativeLibrary.GetExport(Library, "objc_getClass");
	private static readonly delegate* unmanaged<byte*, nint> RegisterNameFn = (delegate* unmanaged<byte*, nint>)NativeLibrary.GetExport(Library, "sel_registerName");

	private static readonly nint SelUtf8String = Selector("UTF8String");
	private static readonly nint SelLocalizedDescription = Selector("localizedDescription");

	/// <summary>A class by name, or throw when the runtime has none (its framework is not loaded).</summary>
	public static nint Class(string name)
	{
		var bytes = Utf8Z(name);
		fixed (byte* p = bytes)
		{
			var cls = GetClassFn(p);
			return cls != 0 ? cls : throw new InvalidOperationException($"The Objective-C runtime has no class '{name}'.");
		}
	}

	/// <summary>A selector by name. Registered once per name by the runtime, so callers keep it in a static.</summary>
	public static nint Selector(string name)
	{
		var bytes = Utf8Z(name);
		fixed (byte* p = bytes)
			return RegisterNameFn(p);
	}

	public static nint Send(nint receiver, nint selector) =>
		((delegate* unmanaged<nint, nint, nint>)MsgSend)(receiver, selector);

	public static nint Send(nint receiver, nint selector, nint a) =>
		((delegate* unmanaged<nint, nint, nint, nint>)MsgSend)(receiver, selector, a);

	public static nuint SendUInt(nint receiver, nint selector) =>
		((delegate* unmanaged<nint, nint, nuint>)MsgSend)(receiver, selector);

	public static double SendDouble(nint receiver, nint selector) =>
		((delegate* unmanaged<nint, nint, double>)MsgSend)(receiver, selector);

	/// <summary>
	/// A setter that reports failure, <c>- (BOOL)setX:(id)value error:(NSError **)error</c>: "" when it took, else the
	/// error's description.
	/// </summary>
	public static string SendWithError(nint receiver, nint selector, nint a)
	{
		nint error = 0;
		var ok = ((delegate* unmanaged<nint, nint, nint, nint*, byte>)MsgSend)(receiver, selector, a, &error);
		return ok != 0 ? "" : Describe(error);
	}

	/// <summary>As <see cref="SendWithError(nint, nint, nint)"/>, for a <c>double</c> value.</summary>
	public static string SendWithError(nint receiver, nint selector, double a)
	{
		nint error = 0;
		var ok = ((delegate* unmanaged<nint, nint, double, nint*, byte>)MsgSend)(receiver, selector, a, &error);
		return ok != 0 ? "" : Describe(error);
	}

	/// <summary>As <see cref="SendWithError(nint, nint, nint)"/>, for a <c>BOOL</c> value.</summary>
	public static string SendWithError(nint receiver, nint selector, bool a)
	{
		nint error = 0;
		var ok = ((delegate* unmanaged<nint, nint, byte, nint*, byte>)MsgSend)(receiver, selector, a ? (byte)1 : (byte)0, &error);
		return ok != 0 ? "" : Describe(error);
	}

	/// <summary>
	/// As <see cref="SendWithError(nint, nint, nint)"/>, for a <c>BOOL</c> value with options,
	/// <c>- (BOOL)setX:(BOOL)value withOptions:(NSUInteger)options error:(NSError **)error</c>.
	/// </summary>
	public static string SendWithError(nint receiver, nint selector, bool a, nuint options)
	{
		nint error = 0;
		var ok = ((delegate* unmanaged<nint, nint, byte, nuint, nint*, byte>)MsgSend)(receiver, selector, a ? (byte)1 : (byte)0, options, &error);
		return ok != 0 ? "" : Describe(error);
	}

	/// <summary>
	/// The value of an exported <c>NSString *const</c> (a framework's named constant, as
	/// <c>AVAudioSessionCategoryPlayback</c>), or throw when the library has no such export.
	/// </summary>
	public static nint Constant(nint library, string name) => *(nint*)NativeLibrary.GetExport(library, name);

	/// <summary>
	/// As <see cref="Constant"/>, or 0 where the library has no such export: a key that only some versions of iOS have, or
	/// one a later version dropped.
	/// </summary>
	public static nint TryConstant(nint library, string name) =>
		NativeLibrary.TryGetExport(library, name, out var address) ? *(nint*)address : 0;

	/// <summary>The text of an <c>NSString</c>, or null for a null one.</summary>
	public static string? ToManaged(nint nsString)
	{
		if (nsString == 0)
			return null;
		var utf8 = ((delegate* unmanaged<nint, nint, byte*>)MsgSend)(nsString, SelUtf8String);
		return Marshal.PtrToStringUTF8((nint)utf8);
	}

	/// <summary>An <c>NSError</c>'s localized description, or a placeholder when there is no error object.</summary>
	public static string Describe(nint nsError) =>
		nsError == 0 ? "(no error object)" : ToManaged(Send(nsError, SelLocalizedDescription)) ?? "(no description)";

	private static byte[] Utf8Z(string text)
	{
		var bytes = new byte[Encoding.UTF8.GetByteCount(text) + 1];
		Encoding.UTF8.GetBytes(text, bytes);
		return bytes;
	}
}
