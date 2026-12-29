using System;
using OpenRA.Graphics;

namespace OpenRA.Platforms.Default
{
	sealed class MetalShader : IShader
	{
		readonly MetalGraphicsContext context;
		readonly float[] constants = new float[128];
		readonly MetalTexture[] textures = new MetalTexture[10];
		internal readonly int Program;
		internal readonly int Stride;

		internal MetalShader(MetalGraphicsContext context, IShaderBindings bindings)
		{
			this.context = context;
			Program = MetalShaderPrograms.Resolve(bindings.VertexShaderName, bindings.FragmentShaderName);
			Stride = Program == 0 ? 48 : Program == 1 ? 36 : Program == 6 ? 16 : 8;
			var components = Program == 0 ? new[] { 3, 4, 1, 4 } :
				Program == 1 ? new[] { 3, 4, 2 } : Program == 6 ? new[] { 2, 2 } : new[] { 2 };
			var attributes = bindings.Attributes;
			if (bindings.Stride != Stride || attributes.Length != components.Length)
				throw new InvalidOperationException("Native Metal shader vertex layout has an unexpected stride or attribute count.");
			var offset = 0;
			for (var i = 0; i < components.Length; i++)
			{
				var type = Program == 0 && i == 2 ? ShaderVertexAttributeType.UInt : ShaderVertexAttributeType.Float;
				if (attributes[i].Components != components[i] || attributes[i].Offset != offset || attributes[i].Type != type)
					throw new InvalidOperationException("Native Metal shader vertex layout differs from the compiled pipeline.");
				offset += components[i] * 4;
			}
		}

		int UniformOffset(string name)
		{
			return (Program, name) switch
			{
				(0, "Scroll") => 0, (0, "p1") => 4, (0, "p2") => 8, (0, "PaletteRows") => 12,
				(0, "EnableDepthPreview") => 16, (0, "DepthTextureScale") => 18,
				(0, "EnablePixelArtScaling") => 19, (0, "DepthPreviewParams") => 20,
				(1, "View") => 0, (1, "TransformMatrix") => 16, (1, "Palettes") => 32,
				(1, "PaletteRows") => 34, (1, "LightDirection") => 36,
				(1, "AmbientLight") => 40, (1, "DiffuseLight") => 44,
				(2, "Tint") => 0, (3, "Color") => 0, (3, "Blend") => 4,
				(4, "Blend") => 0, (5, "From") => 0, (5, "To") => 1, (5, "Blend") => 2,
				(6, "Pos") => 0, (6, "Scroll") => 4, (6, "p1") => 8, (6, "p2") => 12,
				_ => throw new ArgumentException($"Unknown native Metal uniform {name} for program {Program}.", nameof(name))
			};
		}

		public void SetBool(string name, bool value) => SetVec(name, value ? 1f : 0f);
		public void SetVec(string name, float x)
		{
			context.VerifyUsable();
			constants[UniformOffset(name)] = x;
		}

		public void SetVec(string name, float x, float y)
		{
			context.VerifyUsable();
			var offset = UniformOffset(name);
			constants[offset] = x;
			constants[offset + 1] = y;
		}

		public void SetVec(string name, float x, float y, float z)
		{
			context.VerifyUsable();
			var offset = UniformOffset(name);
			constants[offset] = x;
			constants[offset + 1] = y;
			constants[offset + 2] = z;
		}

		public void SetVec(string name, float[] values, int length)
		{
			context.VerifyUsable();
			if (values == null || length < 1 || length > 4 || length > values.Length)
				throw new ArgumentOutOfRangeException(nameof(length));
			Array.Copy(values, 0, constants, UniformOffset(name), length);
		}

		public void SetMatrix(string name, float[] matrix)
		{
			context.VerifyUsable();
			if (Program != 1 || (name != "View" && name != "TransformMatrix") || matrix == null || matrix.Length != 16)
				throw new ArgumentException("Native Metal expects a registered column-major 4x4 matrix.", nameof(matrix));
			Array.Copy(matrix, 0, constants, UniformOffset(name), 16);
		}

		public void SetTexture(string name, ITexture texture)
		{
			context.VerifyUsable();
			var index = (Program, name) switch
			{
				(0, "Texture0") => 0, (0, "Texture1") => 1, (0, "Texture2") => 2, (0, "Texture3") => 3,
				(0, "Texture4") => 4, (0, "Texture5") => 5, (0, "Texture6") => 6, (0, "Texture7") => 7,
				(0, "Palette") => 8, (0, "ColorShifts") => 9,
				(1, "DiffuseTexture") => 0, (1, "Palette") => 1,
				(2, "WorldTexture") => 0, (3, "WorldTexture") => 0, (4, "WorldTexture") => 0,
				(5, "WorldTexture") => 0, (6, "VortexTexture") => 0, (6, "WorldTexture") => 1,
				_ => throw new ArgumentException($"Unknown native Metal texture {name}.", nameof(name))
			};
			if (texture != null && (!(texture is MetalTexture native) || native.Context != context))
				throw new ArgumentException("Texture belongs to another graphics context.", nameof(texture));
			textures[index] = (MetalTexture)texture;
		}

		public void PrepareRender() { context.VerifyUsable(); }
		public void Bind() { context.VerifyUsable(); context.BindShader(this); }

		internal unsafe void CopyTo(ref MetalNative.DrawPacket packet)
		{
			packet.Program = Program;
			fixed (float* destination = packet.Constants)
				for (var i = 0; i < constants.Length; i++)
					destination[i] = constants[i];
			fixed (ulong* destination = packet.Textures)
				for (var i = 0; i < textures.Length; i++)
				{
					var texture = textures[i];
					if (texture?.IsDisposed == true)
						texture = textures[i] = null;
					destination[i] = texture?.Token ?? 0;
					if (texture?.ScaleFilter == TextureScaleFilter.Linear)
						packet.LinearSamplers |= 1u << i;
				}
		}
	}
}
