#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Primitives;

namespace OpenRA.Mods.Cnc.Graphics
{
	struct Limb
	{
		public float Scale;
		public float[] Bounds;
		public byte[] Size;
		public ModelRenderData RenderData;
	}

	public class Voxel : IModel
	{
		readonly Limb[] limbData;
		readonly float[] transforms;
		readonly uint frames;
		readonly uint limbs;
		Rectangle? aggregateBounds;
		VoxelLoader pendingLoader;
		string pendingVxl;

		// Geometry only: bounded independently of untrusted file frame counts.
		const int FrameBoundsCacheCapacity = 64;
		const int TransformationCacheCapacity = 128;
		readonly Dictionary<uint, float[]> frameBoundsCache = new();
		readonly Dictionary<ulong, float[]> transformationCache = new();

		uint IModel.Frames => frames;
		uint IModel.Sections => limbs;

		// Some original unused civilian models have several rigid VXL sections but
		// one shared HVA body transform (e.g. JEEP). Keep animated multi-part files strict.
		public static float[] ExpandStaticTransform(float[] source, uint frames, uint sourceLimbs, uint targetLimbs)
		{
			if (frames < 1 || frames > 4096 || sourceLimbs < 1 || sourceLimbs > 32 || targetLimbs < 1 || targetLimbs > 32 ||
				source.Length != 16L * frames * sourceLimbs || (sourceLimbs != targetLimbs && sourceLimbs != 1))
				throw new InvalidOperationException("Invalid bounded voxel transform layout.");
			if (sourceLimbs == targetLimbs) return source;
			var result = new float[16 * frames * targetLimbs];
			for (var frame = 0; frame < frames; frame++)
				for (var limb = 0; limb < targetLimbs; limb++)
					Array.Copy(source, frame * 16, result, (frame * targetLimbs + limb) * 16, 16);
			return result;
		}

		public Voxel(VoxelLoader loader, VxlReader vxl, HvaReader hva, (string Vxl, string Hva) files)
			: this(loader, vxl, hva, files, false) { }

		internal Voxel(VoxelLoader loader, VxlReader vxl, HvaReader hva, (string Vxl, string Hva) files, bool deferGeometry)
		{
			if (vxl.LimbCount != hva.LimbCount && hva.LimbCount != 1)
				throw new InvalidOperationException($"{files.Vxl}.vxl and {files.Hva}.hva limb counts don't match.");

			transforms = (float[])ExpandStaticTransform(hva.Transforms, hva.FrameCount, hva.LimbCount, vxl.LimbCount).Clone();
			frames = hva.FrameCount;
			limbs = vxl.LimbCount;

			limbData = new Limb[vxl.LimbCount];
			for (var i = 0; i < vxl.LimbCount; i++)
			{
				var vl = vxl.Limbs[i];
				var l = default(Limb);
				l.Scale = vl.Scale;
				l.Bounds = (float[])vl.Bounds.Clone();
				l.Size = (byte[])vl.Size.Clone();
				if (!deferGeometry)
					l.RenderData = loader.GenerateRenderData(vl);
				limbData[i] = l;
			}

			// Keep only the stable metadata needed by bounds, animation and save bindings.
			// The column dictionaries are short-lived, even after the first render.
			if (deferGeometry)
			{
				pendingLoader = loader;
				pendingVxl = files.Vxl;
			}
		}

		// Called on the render owner thread, before the frame starts drawing models.
		internal void PrepareRenderData()
		{
			if (pendingLoader == null)
				return;

			var vxl = pendingLoader.ReadGeometry(pendingVxl);
			if (vxl.LimbCount != limbs)
				throw new InvalidOperationException($"Model {pendingVxl} changed while loading.");

			for (var i = 0; i < limbs; i++)
			{
				var limb = vxl.Limbs[i];
				var data = limbData[i];
				if (limb.Scale != data.Scale || !limb.Size.AsSpan().SequenceEqual(data.Size) ||
					!limb.Bounds.AsSpan().SequenceEqual(data.Bounds))
					throw new InvalidOperationException($"Model {pendingVxl} section {i} changed while loading.");
			}

			for (var i = 0; i < limbs; i++)
				limbData[i].RenderData = pendingLoader.GenerateRenderData(vxl.Limbs[i]);

			pendingLoader = null;
			pendingVxl = null;
		}

		public float[] TransformationMatrix(uint limb, uint frame)
		{
			if (frame >= frames)
				throw new ArgumentOutOfRangeException(nameof(frame), $"Only {frames} frames exist.");
			if (limb >= limbs)
				throw new ArgumentOutOfRangeException(nameof(limb), $"Only {limbs} limbs exist.");

			// Return a copy: callers historically own and may mutate this array.
			lock (limbData)
				return (float[])TransformationMatrixCached(limb, frame).Clone();
		}

		float[] TransformationMatrixCached(uint limb, uint frame)
		{
			var key = ((ulong)frame << 32) | limb;
			if (transformationCache.TryGetValue(key, out var cached))
				return cached;

			var l = limbData[limb];
			var t = new float[16];
			Array.Copy(transforms, 16 * (limbs * frame + limb), t, 0, 16);

			// Fix limb position
			t[12] *= l.Scale * (l.Bounds[3] - l.Bounds[0]) / l.Size[0];
			t[13] *= l.Scale * (l.Bounds[4] - l.Bounds[1]) / l.Size[1];
			t[14] *= l.Scale * (l.Bounds[5] - l.Bounds[2]) / l.Size[2];

			// Center, flip and scale
			t = Util.MatrixMultiply(t, Util.TranslationMatrix(l.Bounds[0], l.Bounds[1], l.Bounds[2]));
			t = Util.MatrixMultiply(Util.ScaleMatrix(l.Scale, -l.Scale, l.Scale), t);

			if (transformationCache.Count >= TransformationCacheCapacity)
				transformationCache.Clear();
			transformationCache.Add(key, t);
			return t;
		}

		public ModelRenderData RenderData(uint limb)
		{
			PrepareRenderData();
			return limbData[limb].RenderData;
		}

		public float[] Size
		{
			get
			{
				return limbData.Select(a => a.Size.Select(b => a.Scale * b).ToArray())
					.Aggregate((a, b) => new float[]
					{
						Math.Max(a[0], b[0]),
						Math.Max(a[1], b[1]),
						Math.Max(a[2], b[2])
					});
			}
		}

		public float[] Bounds(uint frame)
		{
			if (frame >= frames)
				throw new ArgumentOutOfRangeException(nameof(frame), $"Only {frames} frames exist.");

			lock (limbData)
				return (float[])BoundsCached(frame).Clone();
		}

		float[] BoundsCached(uint frame)
		{
			if (frameBoundsCache.TryGetValue(frame, out var cached))
				return cached;

			var ret = new[]
			{
				float.MaxValue, float.MaxValue, float.MaxValue,
				float.MinValue, float.MinValue, float.MinValue
			};

			for (uint j = 0; j < limbs; j++)
			{
				var l = limbData[j];
				var b = new[]
				{
					0, 0, 0,
					l.Bounds[3] - l.Bounds[0],
					l.Bounds[4] - l.Bounds[1],
					l.Bounds[5] - l.Bounds[2]
				};

				// Calculate limb bounding box
				var bb = Util.MatrixAABBMultiply(TransformationMatrixCached(j, frame), b);
				for (var i = 0; i < 3; i++)
				{
					ret[i] = Math.Min(ret[i], bb[i]);
					ret[i + 3] = Math.Max(ret[i + 3], bb[i + 3]);
				}
			}

			if (frameBoundsCache.Count >= FrameBoundsCacheCapacity)
				frameBoundsCache.Clear();
			frameBoundsCache.Add(frame, ret);
			return ret;
		}

		public Rectangle AggregateBounds
		{
			get
			{
				// Frame geometry is immutable. Publish one value per model under
				// the same lock as the bounds and transformation caches.
				lock (limbData)
					return aggregateBounds ??= CalculateAggregateBounds();
			}
		}

		Rectangle CalculateAggregateBounds()
		{
			// Corner offsets
			var ix = new uint[] { 0, 0, 0, 0, 3, 3, 3, 3 };
			var iy = new uint[] { 1, 1, 4, 4, 1, 1, 4, 4 };
			var iz = new uint[] { 2, 5, 2, 5, 2, 5, 2, 5 };

			// Calculate the smallest sphere that covers the model limbs
			var rSquared = 0f;
			for (var f = 0U; f < frames; f++)
			{
				var bounds = BoundsCached(f);
				for (var i = 0; i < 8; i++)
				{
					var x = bounds[ix[i]];
					var y = bounds[iy[i]];
					var z = bounds[iz[i]];
					rSquared = Math.Max(rSquared, x * x + y * y + z * z);
				}
			}

			var r = (int)Math.Sqrt(rSquared) + 1;
			return Rectangle.FromLTRB(-r, -r, r, r);
		}
	}
}
