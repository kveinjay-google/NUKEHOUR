using System;
using OpenRA.Primitives;

namespace OpenRA.Platforms.Default
{
	sealed class MetalFrameBuffer : IFrameBuffer
	{
		readonly MetalGraphicsContext context;
		readonly MetalTexture texture;
		readonly float[] clear;
		bool scissor;
		bool disposed;
		public ITexture Texture => texture;

		internal MetalFrameBuffer(MetalGraphicsContext context, Size size, Color clearColor)
		{
			this.context = context;
			clear = new[] { (float)clearColor.R, clearColor.G, clearColor.B, clearColor.A };
			texture = new MetalTexture(context);
			try { texture.Allocate(size); }
			catch { texture.Dispose(); throw; }
		}

		void VerifyUsable()
		{
			context.VerifyUsable();
			if (disposed)
				throw new ObjectDisposedException(nameof(MetalFrameBuffer));
		}

		public void Bind()
		{
			VerifyUsable();
			context.SetTarget(texture.Token, 3, clear);
		}

		public void Unbind()
		{
			VerifyUsable();
			if (scissor)
				throw new InvalidOperationException("Cannot unbind a framebuffer with an active scissor.");
			context.SetTarget(0, 0, clear);
		}

		public void EnableScissor(Rectangle rect)
		{
			VerifyUsable();
			scissor = true;
			context.SetRawScissor(rect);
		}

		public void DisableScissor()
		{
			VerifyUsable();
			scissor = false;
			context.DisableScissor();
		}

		public void Dispose()
		{
			if (disposed)
				return;
			texture.Dispose();
			disposed = true;
		}
	}
}
