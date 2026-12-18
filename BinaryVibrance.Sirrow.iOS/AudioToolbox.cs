using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;

namespace BinaryVibrance.Sirrow.iOS;

/// <summary>
/// The few AudioToolbox functions the output uses, reached through the framework's exports as function pointers: every
/// signature is blittable (units and components as <see cref="nint"/>, statuses as <see cref="int"/>), so nothing is
/// marshalled, and the framework is loaded only when an iOS app opens its output. Values follow the SDK's
/// <c>AudioUnit/AUComponent.h</c>, <c>AudioUnit/AudioUnitProperties.h</c> and <c>CoreAudioTypes/CoreAudioBaseTypes.h</c>.
/// </summary>
internal static unsafe class AudioToolbox
{
	internal const string Framework = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox";

	private static readonly nint Library = NativeLibrary.Load(Framework);

	public const int NoErr = 0;
	public const uint TypeOutput = 0x61756F75;              // kAudioUnitType_Output, 'auou'
	public const uint SubTypeRemoteIO = 0x72696F63;         // kAudioUnitSubType_RemoteIO, 'rioc'
	public const uint ManufacturerApple = 0x6170706C;       // kAudioUnitManufacturer_Apple, 'appl'
	public const uint PropertyStreamFormat = 8;             // kAudioUnitProperty_StreamFormat
	public const uint PropertyMaximumFramesPerSlice = 14;   // kAudioUnitProperty_MaximumFramesPerSlice
	public const uint PropertySetRenderCallback = 23;       // kAudioUnitProperty_SetRenderCallback
	public const uint ScopeGlobal = 0;                      // kAudioUnitScope_Global
	public const uint ScopeInput = 1;                       // kAudioUnitScope_Input: what the app hands the output
	public const uint FormatLinearPcm = 0x6C70636D;         // kAudioFormatLinearPCM, 'lpcm'
	public const uint FormatFlagIsFloat = 1;                // kAudioFormatFlagIsFloat
	public const uint FormatFlagIsPacked = 8;               // kAudioFormatFlagIsPacked

	public static readonly delegate* unmanaged<nint, ComponentDescription*, nint> AudioComponentFindNext =
		(delegate* unmanaged<nint, ComponentDescription*, nint>)NativeLibrary.GetExport(Library, "AudioComponentFindNext");

	public static readonly delegate* unmanaged<nint, nint*, int> AudioComponentInstanceNew =
		(delegate* unmanaged<nint, nint*, int>)NativeLibrary.GetExport(Library, "AudioComponentInstanceNew");

	public static readonly delegate* unmanaged<nint, int> AudioComponentInstanceDispose =
		(delegate* unmanaged<nint, int>)NativeLibrary.GetExport(Library, "AudioComponentInstanceDispose");

	public static readonly delegate* unmanaged<nint, uint, uint, uint, void*, uint, int> AudioUnitSetProperty =
		(delegate* unmanaged<nint, uint, uint, uint, void*, uint, int>)NativeLibrary.GetExport(Library, "AudioUnitSetProperty");

	public static readonly delegate* unmanaged<nint, uint, uint, uint, void*, uint*, int> AudioUnitGetProperty =
		(delegate* unmanaged<nint, uint, uint, uint, void*, uint*, int>)NativeLibrary.GetExport(Library, "AudioUnitGetProperty");

	public static readonly delegate* unmanaged<nint, int> AudioUnitInitialize =
		(delegate* unmanaged<nint, int>)NativeLibrary.GetExport(Library, "AudioUnitInitialize");

	public static readonly delegate* unmanaged<nint, int> AudioUnitUninitialize =
		(delegate* unmanaged<nint, int>)NativeLibrary.GetExport(Library, "AudioUnitUninitialize");

	public static readonly delegate* unmanaged<nint, int> AudioOutputUnitStart =
		(delegate* unmanaged<nint, int>)NativeLibrary.GetExport(Library, "AudioOutputUnitStart");

	public static readonly delegate* unmanaged<nint, int> AudioOutputUnitStop =
		(delegate* unmanaged<nint, int>)NativeLibrary.GetExport(Library, "AudioOutputUnitStop");

	/// <summary>
	/// An <c>OSStatus</c> as Apple's tools print it: its four characters where it is a four-character code (as 'fmt?'), with
	/// the number beside them.
	/// </summary>
	public static string Text(int status)
	{
		Span<byte> code = stackalloc byte[4];
		BinaryPrimitives.WriteInt32BigEndian(code, status);
		foreach (var b in code)
		{
			if (b is < 0x20 or > 0x7E)
				return status.ToString(CultureInfo.InvariantCulture);
		}
		return $"'{(char)code[0]}{(char)code[1]}{(char)code[2]}{(char)code[3]}' ({status.ToString(CultureInfo.InvariantCulture)})";
	}

	/// <summary><c>AudioComponentDescription</c>: which audio unit to find.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct ComponentDescription
	{
		public uint Type;
		public uint SubType;
		public uint Manufacturer;
		public uint Flags;
		public uint FlagsMask;
	}

	/// <summary><c>AudioStreamBasicDescription</c>: the layout of the samples the app hands the unit.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct StreamDescription
	{
		public double SampleRate;
		public uint FormatId;
		public uint FormatFlags;
		public uint BytesPerPacket;
		public uint FramesPerPacket;
		public uint BytesPerFrame;
		public uint ChannelsPerFrame;
		public uint BitsPerChannel;
		public uint Reserved;
	}

	/// <summary>
	/// <c>AURenderCallbackStruct</c>: the function the unit calls on its audio thread for each buffer, with
	/// <see cref="RefCon"/>. Its arguments: the ref con, the action flags, the time stamp, the bus, the frame count and the
	/// <see cref="BufferList"/> to fill.
	/// </summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct RenderCallback
	{
		public delegate* unmanaged<nint, uint*, void*, uint, uint, BufferList*, int> Proc;
		public nint RefCon;
	}

	/// <summary><c>AudioBufferList</c> as an interleaved stream hands it over: one buffer, all channels in it.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct BufferList
	{
		public uint NumberBuffers;
		public Buffer First;
	}

	/// <summary><c>AudioBuffer</c>: one buffer of a <see cref="BufferList"/>.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct Buffer
	{
		public uint NumberChannels;
		public uint DataByteSize;
		public void* Data;
	}
}
