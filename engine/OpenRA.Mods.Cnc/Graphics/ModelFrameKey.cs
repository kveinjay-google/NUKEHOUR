// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, licensed under the GNU General Public License v3.

using System;
using System.Collections.Generic;
using OpenRA.Graphics;

namespace OpenRA.Mods.Cnc.Graphics
{
	// Capture once, before queueing deferred draws. Identity of the animation
	// delegates is actor-specific, but their evaluated pose can be shared.
	readonly struct ModelPartPose
	{
		internal readonly IModel Model;
		internal readonly WVec Offset;
		internal readonly Int32Matrix4x4 Rotation;
		internal readonly uint Frame;
		internal readonly bool ShowShadow;

		internal ModelPartPose(in ModelAnimation part)
		{
			Model = part.Model;
			Offset = part.OffsetFunc();
			Rotation = part.RotationFunc().AsMatrix();
			Frame = part.FrameFunc();
			ShowShadow = part.ShowShadow;
		}
	}

	// Only the offscreen sprites are reusable. Position, elevation, alpha,
	// terrain lighting and tint are still applied by each world draw.
	readonly struct ModelFrameKey : IEquatable<ModelFrameKey>
	{
		readonly WorldRenderer renderer;
		readonly FixedModelTransformCache.Entry transform;
		readonly float[] ambient, diffuse;
		readonly PaletteReference color, normals, shadow;
		readonly List<ModelPartPose> parts;
		readonly int hash;

		internal ModelFrameKey(WorldRenderer renderer, FixedModelTransformCache.Entry transform,
			float[] ambient, float[] diffuse, PaletteReference color, PaletteReference normals, PaletteReference shadow,
			List<ModelPartPose> parts)
		{
			this.renderer = renderer;
			this.transform = transform;
			this.ambient = ambient;
			this.diffuse = diffuse;
			this.color = color;
			this.normals = normals;
			this.shadow = shadow;
			this.parts = parts;

			var h = HashCode.Combine(renderer, transform, ambient, diffuse, color, normals, shadow, parts.Count);
			foreach (var p in parts)
				h = HashCode.Combine(h, p.Model, p.Offset, p.Frame, p.ShowShadow, p.Rotation.M11, p.Rotation.M12, p.Rotation.M21);
			hash = h;
		}

		public bool Equals(ModelFrameKey other)
		{
			// The fixed cache owns immutable, exact camera/ground/scale/light
			// transforms. Eviction can cost a hit but never invalidates a key.
			if (hash != other.hash || renderer != other.renderer || transform != other.transform ||
				ambient != other.ambient || diffuse != other.diffuse || color != other.color ||
				normals != other.normals || shadow != other.shadow)
				return false;

			if (parts == other.parts)
				return true;
			if (parts == null || other.parts == null || parts.Count != other.parts.Count)
				return false;

			for (var i = 0; i < parts.Count; i++)
			{
				var a = parts[i];
				var b = other.parts[i];
				if (a.Model != b.Model || a.Offset != b.Offset || a.Frame != b.Frame ||
					a.ShowShadow != b.ShowShadow || a.Rotation != b.Rotation)
					return false;
			}

			return true;
		}

		public override bool Equals(object obj) => obj is ModelFrameKey other && Equals(other);
		public override int GetHashCode() => hash;
	}
}
