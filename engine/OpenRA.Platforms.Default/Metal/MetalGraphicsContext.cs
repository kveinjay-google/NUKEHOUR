using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Diagnostics;
using OpenRA.Primitives;

namespace OpenRA.Platforms.Default
{
	// Direct native Metal context. Automatic remains on the validated GL path.
	sealed class MetalGraphicsContext : ThreadAffine, IGraphicsContext
	{
		IntPtr renderer;
		readonly object ownershipLock = new object();
		readonly Sdl2PlatformWindow window;
		readonly float[] clearColor = { 0.08f, 0.16f, 0.32f, 1f };
		Size drawableSize;
		bool disposed, detached;
		readonly bool presentationProbe = Environment.GetEnvironmentVariable("OPENRA_METAL_PRESENTATION_PROBE") == "1";
		readonly bool uploadDiagnostics = Environment.GetEnvironmentVariable("OPENRA_METAL_UPLOAD_DIAGNOSTICS") == "1";
		ulong bufferUploadCalls, bufferUploadBytes, vertexWriteBytes, textureUploadCalls, textureUploadBytes;
		long bufferUploadTicks, textureUploadTicks;
		ulong targetToken;
		int vertexStride;
		IMetalVertexBuffer boundVertices;
		MetalIndexBuffer boundIndices;
		MetalShader shader;
		BlendMode blend;
		bool depthEnabled, scissorEnabled;
		Rectangle scissor;

		public string GLVersion => "Native Metal (ABI 1)";

		internal MetalGraphicsContext(Sdl2PlatformWindow window, IntPtr layer)
		{
			this.window = window;
			if (!presentationProbe && Environment.GetEnvironmentVariable("OPENRA_METAL_GAME_CANDIDATE") != "1")
				throw new InvalidOperationException("Native Metal game rendering is an opt-in candidate pending pixel and gameplay acceptance. Set OPENRA_METAL_GAME_CANDIDATE=1 to validate this backend.");
			if (!presentationProbe)
				MetalShaderPrograms.ValidateAssets(Platform.EngineDir);
			var path = Encoding.UTF8.GetBytes(Path.Combine(Platform.EngineDir, "metal", "openra.metallib"));
			try
			{
				MetalNative.Check(MetalNative.Create(MetalNative.AbiVersion, layer, path, checked((uint)path.Length), ref renderer, out var error), error, "initialization");
				PrepareExternalFrame();
				Log.Write("graphics", $"Native Metal initialized ABI={MetalNative.AbiVersion}, OS={Environment.OSVersion}, metallibSHA256={Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(Platform.EngineDir, "metal", "openra.metallib"))))}");
			}
			catch
			{
				if (renderer != IntPtr.Zero)
					MetalNative.Destroy(ref renderer, out _);
				throw;
			}
		}

		internal void DetachForRenderThread()
		{
			VerifyUsable();
			MetalNative.Check(MetalNative.Detach(renderer, out var error), error, "ownership detach");
			detached = true;
		}

		internal IGraphicsContext AdoptOnRenderThread()
		{
			lock (ownershipLock)
			{
				if (!detached || disposed)
					throw new InvalidOperationException("Metal context must be detached before adoption.");
				MetalNative.Check(MetalNative.Adopt(renderer, out var error), error, "ownership adoption");
				SetThreadAffinity();
				detached = false;
				return this;
			}
		}

		internal void DisposeIfUnadopted()
		{
			lock (ownershipLock)
			{
				if (detached && !disposed)
					Dispose();
			}
		}

		internal void VerifyUsable()
		{
			VerifyThreadAffinity();
			if (disposed)
				throw new ObjectDisposedException(nameof(MetalGraphicsContext));
			if (detached)
				throw new InvalidOperationException("Metal context is detached pending render-thread adoption.");
		}

		internal void PrepareExternalFrame()
		{
			VerifyUsable();
			var size = window.SurfaceSize;
			if (size.Width <= 0 || size.Height <= 0 || size == drawableSize)
				return;
			MetalNative.Check(MetalNative.Resize(renderer, size.Width, size.Height, out var error), error, "drawable resize");
			drawableSize = size;
		}

		internal bool FrameReady
		{
			get
			{
				VerifyUsable();
				var result = MetalNative.FrameReady(renderer, out var error);
				MetalNative.Check(result, error, "frame readiness");
				return result == 0;
			}
		}

		internal MetalNative.Stats Statistics
		{
			get
			{
				VerifyUsable();
				MetalNative.Check(MetalNative.GetStats(renderer, out var stats, out var error), error, "statistics");
				return stats;
			}
		}

		internal MetalNative.ResourceSnapshot ResourceStatistics
		{
			get
			{
				VerifyUsable();
				MetalNative.Check(MetalNative.ResourceStats(renderer, out var bytes, out var allocations,
					out var handles, out var error), error, "resource statistics");
				MetalNative.Check(MetalNative.GetTimingStats(renderer, 88, out var timing, out error), error, "timing statistics");
				return new MetalNative.ResourceSnapshot
				{
					LiveBytes = bytes, LiveAllocations = allocations, LiveHandles = handles,
					UploadDiagnosticsEnabled = uploadDiagnostics,
					BufferUploadCalls = bufferUploadCalls, BufferUploadBytes = bufferUploadBytes,
					VertexWriteBytes = vertexWriteBytes,
					TextureUploadCalls = textureUploadCalls, TextureUploadBytes = textureUploadBytes,
					BufferUploadMilliseconds = bufferUploadTicks * 1000.0 / Stopwatch.Frequency,
					TextureUploadMilliseconds = textureUploadTicks * 1000.0 / Stopwatch.Frequency,
					TimingDiagnosticsEnabled = timing.Enabled != 0, LayerPropertiesValid = timing.LayerPropertiesValid != 0,
					LayerRequestedVSync = timing.RequestedVSync, LayerDisplaySyncEnabled = timing.DisplaySyncEnabled,
					LayerPresentsWithTransaction = timing.PresentsWithTransaction, LayerMaximumDrawableCount = timing.MaximumDrawableCount,
					DrawableAcquisitionCalls = timing.DrawableCalls, DrawableUnavailable = timing.DrawableUnavailable,
					GpuCompletedCommands = timing.GpuCompletedCommands, GpuTimedCommands = timing.GpuTimedCommands,
					DrawableWaitMilliseconds = timing.DrawableWaitSeconds * 1000,
					DrawableLifetimePeakWaitMilliseconds = timing.DrawablePeakWaitSeconds * 1000,
					GpuExecutionMilliseconds = timing.GpuSeconds * 1000,
					GpuLifetimePeakExecutionMilliseconds = timing.GpuPeakSeconds * 1000
				};
			}
		}

		public void Present()
		{
			VerifyUsable();
			PrepareExternalFrame();
			MetalNative.Error error;
			if (presentationProbe && shader == null)
				MetalNative.Check(MetalNative.Present(renderer, clearColor, 4,
					Environment.GetEnvironmentVariable("OPENRA_METAL_PROBE_TEXTURE") == "1" ? 1 : 0, out error), error, "probe presentation");
			else
				MetalNative.Check(MetalNative.Submit(renderer, out error), error, "game submission");
		}

		public void Clear() { VerifyUsable(); SetTarget(targetToken, 3, new[] { 0f, 0f, 0f, 1f }); }
		public void SetVSyncEnabled(bool enabled)
		{
			VerifyUsable();
			MetalNative.Check(MetalNative.SetVSync(renderer, enabled ? 1 : 0, out var error), error, "vsync");
		}

		public IVertexBuffer<T> CreateVertexBuffer<T>(int size) where T : struct
		{
			VerifyUsable();
			return new MetalVertexBuffer<T>(this, size);
		}

		public T[] CreateVertices<T>(int size) where T : struct
		{
			VerifyUsable();
			MetalResourceLimits.BufferBytes(size, System.Runtime.InteropServices.Marshal.SizeOf<T>());
			return new T[size];
		}

		public IIndexBuffer CreateIndexBuffer(uint[] indices) { VerifyUsable(); return new MetalIndexBuffer(this, indices); }
		public ITexture CreateTexture() { VerifyUsable(); return new MetalTexture(this); }
		public IFrameBuffer CreateFrameBuffer(Size size) => CreateFrameBuffer(size, Color.Transparent);
		public IFrameBuffer CreateFrameBuffer(Size size, Color color) { VerifyUsable(); return new MetalFrameBuffer(this, size, color); }
		public IShader CreateShader(IShaderBindings bindings) { VerifyUsable(); return new MetalShader(this, bindings); }

		internal void RecordVertexWrite(int bytes)
		{
			if (uploadDiagnostics) vertexWriteBytes += (ulong)bytes;
		}

		internal void UploadBuffer(ref ulong token, byte[] bytes, int length = -1)
		{
			VerifyUsable();
			var count = length >= 0 ? length : bytes.Length;
			MetalResourceLimits.ValidateRange(bytes.Length, bytes.Length, 0, 0, count);
			var start = uploadDiagnostics ? Stopwatch.GetTimestamp() : 0;
			try
			{
				MetalNative.Check(MetalNative.BufferSet(renderer, ref token, bytes, (ulong)count, out var error), error, "buffer upload");
			}
			finally
			{
				if (uploadDiagnostics)
				{
					bufferUploadCalls++;
					bufferUploadBytes += (ulong)count;
					bufferUploadTicks += Stopwatch.GetTimestamp() - start;
				}
			}
		}

		internal void UploadTexture(ref ulong token, Size size, int format, byte[] bytes, int length = -1)
		{
			VerifyUsable();
			var count = length >= 0 ? length : bytes?.Length ?? 0;
			var start = uploadDiagnostics ? Stopwatch.GetTimestamp() : 0;
			try
			{
				var result = MetalNative.TextureSet(renderer, ref token, size.Width, size.Height, format, bytes,
					(ulong)count, out var error);
				if (result < 0 && OperatingSystem.IsIOS())
				{
					try
					{
						var status = MetalNative.ResourceStats(renderer, out var live, out var allocations, out var handles, out _);
						var detail = status == 0 ? $"liveBytes={live} allocations={allocations} handles={handles}" : $"statsError={status}";
						Log.Write("graphics", $"Metal texture {size.Width}x{size.Height} format={format} uploadBytes={count} {detail}");
					}
					catch (Exception) { /* Preserve the original native upload error. */ }
				}

				MetalNative.Check(result, error, "texture upload");
			}
			finally
			{
				if (uploadDiagnostics)
				{
					textureUploadCalls++;
					textureUploadBytes += (ulong)count;
					textureUploadTicks += Stopwatch.GetTimestamp() - start;
				}
			}
		}

		internal void CopyTexture(ref ulong token, Rectangle rect)
		{
			VerifyUsable();
			MetalNative.Check(MetalNative.TextureCopy(renderer, ref token, rect.X, rect.Y, rect.Width, rect.Height, out var error), error, "framebuffer copy");
		}

		internal void ReadTexture(ulong token, byte[] bytes)
		{
			VerifyUsable();
			MetalNative.Check(MetalNative.TextureRead(renderer, token, bytes, (ulong)bytes.Length, out var error), error, "texture readback");
		}

		internal void ReleaseResource(ref ulong token)
		{
			VerifyThreadAffinity();
			if (disposed) { token = 0; return; }
			MetalNative.Check(MetalNative.ResourceRelease(renderer, ref token, out var error), error, "resource release");
		}

		internal void SetTarget(ulong token, uint clearFlags, float[] color)
		{
			VerifyUsable();
			MetalNative.Check(MetalNative.Target(renderer, token, clearFlags, color, 4, out var error), error, "render target");
			targetToken = token;
		}

		internal void BindVertices(IMetalVertexBuffer buffer, int stride) { boundVertices = buffer; vertexStride = stride; }
		internal void BindIndices(MetalIndexBuffer buffer) { boundIndices = buffer; }
		internal void BindShader(MetalShader value) { shader = value; }
		internal void SetRawScissor(Rectangle rect) { VerifyUsable(); scissor = rect; scissorEnabled = true; }

		public void EnableScissor(int x, int y, int width, int height)
		{
			VerifyUsable();
			width = Math.Max(0, width);
			height = Math.Max(0, height);
			if (window.EffectiveWindowSize != window.SurfaceSize)
			{
				var scale = window.EffectiveWindowScale;
				var scaled = ScissorBounds.Scale(x, y, width, height, scale);
				x = scaled.X;
				y = scaled.Y;
				width = scaled.Width;
				height = scaled.Height;
			}

			SetRawScissor(new Rectangle(x, y, width, height));
		}

		public void DisableScissor() { VerifyUsable(); scissorEnabled = false; }
		public void EnableDepthBuffer() { VerifyUsable(); ClearDepthBuffer(); depthEnabled = true; }
		public void DisableDepthBuffer() { VerifyUsable(); depthEnabled = false; }
		public void ClearDepthBuffer() { VerifyUsable(); SetTarget(targetToken, 2, clearColor); }
		public void SetBlendMode(BlendMode mode)
		{
			VerifyUsable();
			if (mode < BlendMode.None || mode > BlendMode.Translucent)
				throw new ArgumentOutOfRangeException(nameof(mode));
			blend = mode;
		}

		public void DrawPrimitives(PrimitiveType type, int firstVertex, int numVertices) => Draw(type, firstVertex, numVertices, 0, false);
		public void DrawElements(int numIndices, int offset) => Draw(PrimitiveType.TriangleList, 0, numIndices, offset, true);

		unsafe void Draw(PrimitiveType type, int first, int count, int offset, bool indexed)
		{
			VerifyUsable();
			if (count < 0 || first < 0 || offset < 0 || (indexed && offset % 4 != 0))
				throw new ArgumentOutOfRangeException(nameof(count));
			if (count == 0)
				return;
			if (indexed && boundIndices == null)
				throw new InvalidOperationException("Indexed drawing requires a bound index buffer.");
			if (boundVertices == null || shader == null || shader.Stride != vertexStride)
				throw new InvalidOperationException("Native Metal draw requires a shader and a matching bound vertex buffer.");
			var requiredVertices = indexed ? boundIndices.RequiredVertexCount(offset, count, boundVertices.Count) :
				MetalResourceLimits.DrawVertexCount(first, count, boundVertices.Count);
			var vertexToken = boundVertices.EnsureUploaded(requiredVertices);
			var packet = new MetalNative.DrawPacket
			{
				Vertices = vertexToken, Indices = indexed ? boundIndices.Token : 0, Blend = (int)blend,
				Primitive = (int)type, First = first, Count = count, IndexOffset = offset,
				DepthEnabled = depthEnabled ? 1 : 0, ScissorEnabled = scissorEnabled ? 1 : 0,
				ScissorX = scissor.X, ScissorY = scissor.Y,
				ScissorWidth = Math.Max(0, scissor.Width), ScissorHeight = Math.Max(0, scissor.Height)
			};
			shader.CopyTo(ref packet);
			MetalNative.Check(MetalNative.Draw(renderer, ref packet, (uint)sizeof(MetalNative.DrawPacket), out var error), error, "draw batch");
		}

		public void Dispose()
		{
			VerifyThreadAffinity();
			if (disposed)
				return;
			MetalNative.Check(MetalNative.Destroy(ref renderer, out var error), error, "disposal");
			disposed = true;
		}
	}
}
