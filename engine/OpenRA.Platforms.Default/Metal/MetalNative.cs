using System;
using System.Runtime.InteropServices;
using System.Text;

namespace OpenRA.Platforms.Default
{
	internal static unsafe class MetalNative
	{
		internal const uint AbiVersion = 1;
#if IOS
		const string Library = "__Internal";
		const string SdlLibrary = "__Internal";
#else
		const string Library = "OpenRAMetal";
		const string SdlLibrary = "SDL2";
#endif
		[StructLayout(LayoutKind.Sequential)]
		internal struct Error
		{
			public int Stage;
			public fixed byte Message[508];

			public string Description
			{
				get
				{
					fixed (byte* message = Message)
					{
						var length = 0;
						while (length < 508 && message[length] != 0)
							length++;
						return Encoding.UTF8.GetString(message, length);
					}
				}
			}
		}

		[StructLayout(LayoutKind.Sequential)]
		internal struct Stats
		{
			public ulong Submitted;
			public ulong Completed;
			public ulong Presented;
			public ulong Skipped;
			public uint InFlight;
			public uint PeakInFlight;
		}

		[StructLayout(LayoutKind.Sequential)]
		internal struct TimingStats
		{
			public ulong DrawableCalls, DrawableUnavailable, GpuCompletedCommands, GpuTimedCommands;
			public double DrawableWaitSeconds, DrawablePeakWaitSeconds, GpuSeconds, GpuPeakSeconds;
			public int Enabled, RequestedVSync, DisplaySyncEnabled, PresentsWithTransaction;
			public int MaximumDrawableCount, LayerPropertiesValid;
		}

		[StructLayout(LayoutKind.Sequential)]
		internal struct DrawPacket
		{
			public ulong Vertices, Indices;
			public fixed ulong Textures[10];
			public fixed float Constants[128];
			public int Program, Blend, Primitive, First, Count, IndexOffset;
			public int DepthEnabled, ScissorEnabled, ScissorX, ScissorY, ScissorWidth, ScissorHeight;
			public uint LinearSamplers;
		}

		[DllImport(Library, EntryPoint = "nh_metal_texture_set", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int TextureSet(IntPtr renderer, ref ulong token, int width, int height, int format, byte[] data, ulong length, out Error error);
		[DllImport(Library, EntryPoint = "nh_metal_buffer_set", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int BufferSet(IntPtr renderer, ref ulong token, byte[] data, ulong length, out Error error);
		internal struct ResourceSnapshot
		{
			public ulong LiveBytes;
			public uint LiveAllocations;
			public uint LiveHandles;
			public bool UploadDiagnosticsEnabled;
			public ulong BufferUploadCalls, BufferUploadBytes, VertexWriteBytes;
			public ulong TextureUploadCalls, TextureUploadBytes;
			public double BufferUploadMilliseconds, TextureUploadMilliseconds;
			public bool TimingDiagnosticsEnabled, LayerPropertiesValid;
			public int LayerRequestedVSync, LayerDisplaySyncEnabled, LayerPresentsWithTransaction, LayerMaximumDrawableCount;
			public ulong DrawableAcquisitionCalls, DrawableUnavailable, GpuCompletedCommands, GpuTimedCommands;
			public double DrawableWaitMilliseconds, DrawableLifetimePeakWaitMilliseconds;
			public double GpuExecutionMilliseconds, GpuLifetimePeakExecutionMilliseconds;
		}

		[DllImport(Library, EntryPoint = "nh_metal_get_timing_stats", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int GetTimingStats(IntPtr renderer, uint statsSize, out TimingStats stats, out Error error);

		[DllImport(Library, EntryPoint = "nh_metal_resource_stats", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int ResourceStats(IntPtr renderer, out ulong bytes, out uint allocations, out uint handles, out Error error);
		[DllImport(Library, EntryPoint = "nh_metal_resource_release", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int ResourceRelease(IntPtr renderer, ref ulong token, out Error error);
		[DllImport(Library, EntryPoint = "nh_metal_target", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int Target(IntPtr renderer, ulong target, uint clearFlags, float[] clearRgba, uint floatCount, out Error error);
		[DllImport(Library, EntryPoint = "nh_metal_draw_batch", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int Draw(IntPtr renderer, ref DrawPacket packet, uint packetSize, out Error error);
		[DllImport(Library, EntryPoint = "nh_metal_submit", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int Submit(IntPtr renderer, out Error error);
		[DllImport(Library, EntryPoint = "nh_metal_texture_copy", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int TextureCopy(IntPtr renderer, ref ulong token, int x, int y, int width, int height, out Error error);
		[DllImport(Library, EntryPoint = "nh_metal_texture_read", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int TextureRead(IntPtr renderer, ulong token, byte[] data, ulong length, out Error error);

		internal static void Check(int result, Error error, string operation)
		{
			if (result < 0)
			{
				var message = $"Native Metal {operation} failed at stage {error.Stage} ({result}): {error.Description}";
				Log.Write("graphics", message);
				throw new InvalidOperationException(message);
			}
		}

		internal static bool IsAvailable()
		{
			if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsIOS())
				return false;
			var result = Available(AbiVersion, out var error);
			if (result == -2)
				return false;
			Check(result, error, "capability query");
			return true;
		}

		[DllImport(Library, EntryPoint = "nh_metal_available", CallingConvention = CallingConvention.Cdecl)]
		static extern int Available(uint abiVersion, out Error error);
		[DllImport(Library, EntryPoint = "nh_metal_create", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int Create(uint abiVersion, IntPtr layer, byte[] metallibPath, uint pathLength, ref IntPtr renderer, out Error error);
		[DllImport(Library, EntryPoint = "nh_metal_detach", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int Detach(IntPtr renderer, out Error error);
		[DllImport(Library, EntryPoint = "nh_metal_adopt", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int Adopt(IntPtr renderer, out Error error);
		[DllImport(Library, EntryPoint = "nh_metal_resize", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int Resize(IntPtr renderer, int width, int height, out Error error);
		[DllImport(Library, EntryPoint = "nh_metal_frame_ready", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int FrameReady(IntPtr renderer, out Error error);
		[DllImport(Library, EntryPoint = "nh_metal_present", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int Present(IntPtr renderer, float[] clearRgba, uint floatCount, int textureTest, out Error error);
		[DllImport(Library, EntryPoint = "nh_metal_get_stats", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int GetStats(IntPtr renderer, out Stats stats, out Error error);
		[DllImport(Library, EntryPoint = "nh_metal_destroy", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int Destroy(ref IntPtr renderer, out Error error);
		[DllImport(Library, EntryPoint = "nh_metal_set_vsync", CallingConvention = CallingConvention.Cdecl)]
		internal static extern int SetVSync(IntPtr renderer, int enabled, out Error error);

		[DllImport(SdlLibrary, EntryPoint = "SDL_Metal_CreateView", CallingConvention = CallingConvention.Cdecl)]
		internal static extern IntPtr CreateView(IntPtr window);
		[DllImport(SdlLibrary, EntryPoint = "SDL_Metal_GetLayer", CallingConvention = CallingConvention.Cdecl)]
		internal static extern IntPtr GetLayer(IntPtr view);
		[DllImport(SdlLibrary, EntryPoint = "SDL_Metal_DestroyView", CallingConvention = CallingConvention.Cdecl)]
		internal static extern void DestroyView(IntPtr view);
		[DllImport(SdlLibrary, EntryPoint = "SDL_Metal_GetDrawableSize", CallingConvention = CallingConvention.Cdecl)]
		internal static extern void GetDrawableSize(IntPtr window, out int width, out int height);
	}
}
