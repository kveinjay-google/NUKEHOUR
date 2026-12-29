using System;

namespace OpenRA.Platforms.Default
{
	static class MetalResourceLimits
	{
		internal const int MaximumBufferBytes = 128 * 1024 * 1024;

		internal static int TextureBytes(int width, int height, int bytesPerPixel)
		{
			if (width <= 0 || height <= 0 || width > 16384 || height > 16384 ||
				(bytesPerPixel != 4 && bytesPerPixel != 8))
				throw new ArgumentOutOfRangeException(nameof(width), "Invalid Metal texture size or format.");
			var bytes = (long)width * height * bytesPerPixel;
			if (bytes > 256 * 1024 * 1024)
				throw new ArgumentOutOfRangeException(nameof(width), "Metal texture exceeds the allocation budget.");
			return (int)bytes;
		}

		internal static int BufferBytes(int count, int stride)
		{
			if (count < 0 || stride <= 0 || (long)count * stride > MaximumBufferBytes)
				throw new ArgumentOutOfRangeException(nameof(count));
			return count * stride;
		}

		internal static int DrawVertexCount(int first, int count, int capacity)
		{
			if (first < 0 || count < 0 || first > capacity || count > capacity - first)
				throw new ArgumentOutOfRangeException(nameof(count));
			return first + count;
		}

		internal static int IndexedVertexCount(uint[] indices, uint[] prefixMax, int byteOffset, int count, int vertexCapacity)
		{
			if (byteOffset < 0 || byteOffset % sizeof(uint) != 0)
				throw new ArgumentOutOfRangeException(nameof(byteOffset));
			var start = byteOffset / sizeof(uint);
			DrawVertexCount(start, count, indices.Length);
			if (count == 0)
				return 0;
			var maximum = prefixMax[count - 1];
			if (start != 0)
			{
				maximum = 0;
				for (var i = start; i < start + count; i++)
					maximum = Math.Max(maximum, indices[i]);
			}

			if (vertexCapacity <= 0 || maximum >= (uint)vertexCapacity)
				throw new ArgumentOutOfRangeException(nameof(vertexCapacity));
			return (int)maximum + 1;
		}

		internal static void ValidateRange(int sourceCount, int destinationCount, int offset, int start, int length)
		{
			if (offset < 0 || start < 0 || length < 0 || offset > sourceCount || start > destinationCount ||
				length > sourceCount - offset || length > destinationCount - start)
				throw new ArgumentOutOfRangeException(nameof(length));
		}
	}
}
