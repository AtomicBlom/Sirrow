using System.Runtime.InteropServices;
using System.Text;

namespace BinaryVibrance.Sirrow.iOS;

/// <summary>
/// Objective-C blocks made by hand, for an API that takes a callback only as a block (as
/// <c>-[NSNotificationCenter addObserverForName:object:queue:usingBlock:]</c>). Each is a global block: it captures
/// nothing, lives as long as the process, and the runtime copies and releases it as the same pointer, so its invoke
/// function is all it carries. Laid out as the Blocks ABI's <c>Block_literal_1</c>, with a signature.
/// </summary>
internal static unsafe class ObjCBlock
{
	private const string SystemLibrary = "/usr/lib/libSystem.B.dylib";
	private const int IsGlobal = 1 << 28;      // BLOCK_IS_GLOBAL
	private const int HasSignature = 1 << 30;  // BLOCK_HAS_SIGNATURE

	/// <summary>
	/// A global block calling <paramref name="invoke"/>, whose first argument is the block itself and the rest the block's
	/// own; <paramref name="signature"/> is its Objective-C type encoding (<c>"v16@?0@8"</c> for a block taking one object).
	/// Never freed: make each once.
	/// </summary>
	public static nint Global(nint invoke, string signature)
	{
		var library = NativeLibrary.Load(SystemLibrary);
		var encoding = Encoding.ASCII.GetBytes(signature + "\0");
		var signatureCopy = (byte*)NativeMemory.Alloc((nuint)encoding.Length);
		encoding.CopyTo(new Span<byte>(signatureCopy, encoding.Length));

		var descriptor = (Descriptor*)NativeMemory.Alloc((nuint)sizeof(Descriptor));
		*descriptor = new Descriptor { Reserved = 0, Size = (nuint)sizeof(Literal), Signature = signatureCopy };
		var block = (Literal*)NativeMemory.Alloc((nuint)sizeof(Literal));
		*block = new Literal
		{
			Isa = NativeLibrary.GetExport(library, "_NSConcreteGlobalBlock"),
			Flags = IsGlobal | HasSignature,
			Reserved = 0,
			Invoke = invoke,
			Descriptor = descriptor,
		};
		return (nint)block;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Literal
	{
		public nint Isa;
		public int Flags;
		public int Reserved;
		public nint Invoke;
		public Descriptor* Descriptor;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Descriptor
	{
		public nuint Reserved;
		public nuint Size;
		public byte* Signature;
	}
}
