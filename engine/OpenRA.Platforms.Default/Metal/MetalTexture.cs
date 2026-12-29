using System;
using OpenRA.Primitives;

namespace OpenRA.Platforms.Default
{
	sealed class MetalTexture : ITexture
	{
		internal readonly MetalGraphicsContext Context;
		internal bool IsDisposed => disposed;
		ulong token;
		bool disposed;
		TextureScaleFilter filter;
		public Size Size { get; private set; }
		internal ulong Token
		{
			get { VerifyUsable(); return token; }
		}

		internal MetalTexture(MetalGraphicsContext context) { Context = context; }

		void VerifyUsable()
		{
			Context.VerifyUsable();
			if (disposed)
				throw new ObjectDisposedException(nameof(MetalTexture));
		}

		public TextureScaleFilter ScaleFilter
		{
			get { VerifyUsable(); return filter; }
			set
			{
				VerifyUsable();
				if (value != TextureScaleFilter.Nearest && value != TextureScaleFilter.Linear)
					throw new ArgumentOutOfRangeException(nameof(value));
				filter = value;
			}
		}

		internal void Allocate(Size size)
		{
			VerifyUsable();
			MetalResourceLimits.TextureBytes(size.Width, size.Height, 4);
			Context.UploadTexture(ref token, size, 4, null);
			Size = size;
		}

		public void SetData(byte[] colors, int width, int height)
		{
			VerifyUsable();
			var bytes = MetalResourceLimits.TextureBytes(width, height, 4);
			if (colors == null || colors.Length < bytes)
				throw new ArgumentException("Texture data is shorter than its dimensions.", nameof(colors));
			Context.UploadTexture(ref token, new Size(width, height), 4, colors, bytes);
			Size = new Size(width, height);
		}

		public void SetFloatData(float[] data, int width, int height)
		{
			VerifyUsable();
			var byteCount = MetalResourceLimits.TextureBytes(width, height, 8);
			if (data == null || data.Length < byteCount / 2)
				throw new ArgumentException("Float texture data is shorter than its dimensions.", nameof(data));
			var bytes = new byte[byteCount];
			for (var i = 0; i < byteCount / 2; i++)
			{
				var bits = BitConverter.HalfToInt16Bits((Half)data[i]);
				bytes[i * 2] = (byte)bits;
				bytes[i * 2 + 1] = (byte)(bits >> 8);
			}

			Context.UploadTexture(ref token, new Size(width, height), 8, bytes);
			Size = new Size(width, height);
		}

		public void SetDataFromReadBuffer(Rectangle rect)
		{
			VerifyUsable();
			MetalResourceLimits.TextureBytes(rect.Width, rect.Height, 4);
			Context.CopyTexture(ref token, rect);
			Size = rect.Size;
		}

		public byte[] GetData()
		{
			VerifyUsable();
			if (token == 0)
				return Array.Empty<byte>();
			var bytes = new byte[MetalResourceLimits.TextureBytes(Size.Width, Size.Height, 4)];
			Context.ReadTexture(token, bytes);
			return bytes;
		}

		public void Dispose()
		{
			if (disposed)
				return;
			Context.ReleaseResource(ref token);
			disposed = true;
		}
	}
}
