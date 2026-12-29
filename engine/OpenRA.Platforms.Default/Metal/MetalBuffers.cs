using System;
using System.Runtime.InteropServices;

namespace OpenRA.Platforms.Default
{
	interface IMetalVertexBuffer
	{
		int Count { get; }
		ulong EnsureUploaded(int requiredCount);
	}
	sealed class MetalVertexBuffer<T> : IVertexBuffer<T>, IMetalVertexBuffer where T : struct
	{
		readonly MetalGraphicsContext context;
		readonly byte[] storage;
		readonly int count;
		readonly int stride = Marshal.SizeOf<T>();
		ulong token;
		int uploadedCount;
		bool disposed;
		bool dirty = true;
		public int Count => count;

		internal MetalVertexBuffer(MetalGraphicsContext context, int count)
		{
			this.context = context;
			this.count = count;
			storage = new byte[MetalResourceLimits.BufferBytes(count, stride)];
			if (MemoryMarshal.AsBytes(new T[1].AsSpan()).Length != stride)
				throw new ArgumentException("Metal vertex buffers require blittable structs with matching managed and native layouts.");
		}

		void VerifyUsable()
		{
			context.VerifyUsable();
			if (disposed)
				throw new ObjectDisposedException(nameof(MetalVertexBuffer<T>));
		}

		public void Bind()
		{
			VerifyUsable();
			context.BindVertices(this, stride);
		}

		public ulong EnsureUploaded(int requiredCount)
		{
			VerifyUsable();
			MetalResourceLimits.DrawVertexCount(0, requiredCount, count);
			if (requiredCount > 0 && (dirty || requiredCount > uploadedCount))
			{
				context.UploadBuffer(ref token, storage, requiredCount * stride);
				uploadedCount = requiredCount;
				dirty = false;
			}

			return token;
		}

		public void SetData(T[] vertices, int length) => SetData(vertices, 0, 0, length);
		public void SetData(ref T[] vertices, int length) => SetData(vertices, 0, 0, length);

		public void SetData(T[] vertices, int offset, int start, int length)
		{
			VerifyUsable();
			if (vertices == null)
				throw new ArgumentNullException(nameof(vertices));
			MetalResourceLimits.ValidateRange(vertices.Length, count, offset, start, length);
			if (length == 0)
				return;
			var bytes = MemoryMarshal.AsBytes(vertices.AsSpan(offset, length));
			bytes.CopyTo(storage.AsSpan(start * stride, length * stride));
			context.RecordVertexWrite(length * stride);
			dirty = true;
		}

		public void Dispose()
		{
			if (disposed)
				return;
			context.ReleaseResource(ref token);
			disposed = true;
		}
	}

	sealed class MetalIndexBuffer : IIndexBuffer
	{
		readonly MetalGraphicsContext context;
		readonly uint[] indices, prefixMax;
		ulong token;
		bool disposed;

		internal MetalIndexBuffer(MetalGraphicsContext context, uint[] indices)
		{
			this.context = context;
			if (indices == null)
				throw new ArgumentNullException(nameof(indices));
			var bytes = new byte[MetalResourceLimits.BufferBytes(indices.Length, sizeof(uint))];
			this.indices = (uint[])indices.Clone();
			prefixMax = new uint[indices.Length];
			uint maximum = 0;
			for (var i = 0; i < indices.Length; i++)
			{
				maximum = Math.Max(maximum, this.indices[i]);
				prefixMax[i] = maximum;
			}

			MemoryMarshal.AsBytes(this.indices.AsSpan()).CopyTo(bytes);
			if (bytes.Length != 0)
				context.UploadBuffer(ref token, bytes);
		}

		public void Bind()
		{
			context.VerifyUsable();
			if (disposed)
				throw new ObjectDisposedException(nameof(MetalIndexBuffer));
			context.BindIndices(this);
		}

		internal int RequiredVertexCount(int offset, int count, int vertexCount)
		{
			context.VerifyUsable();
			if (disposed)
				throw new ObjectDisposedException(nameof(MetalIndexBuffer));
			return MetalResourceLimits.IndexedVertexCount(indices, prefixMax, offset, count, vertexCount);
		}

		internal ulong Token => token;

		public void Dispose()
		{
			if (disposed)
				return;
			context.ReleaseResource(ref token);
			disposed = true;
		}
	}
}
