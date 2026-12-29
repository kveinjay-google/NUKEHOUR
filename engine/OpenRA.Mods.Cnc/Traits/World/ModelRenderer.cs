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
using OpenRA.Mods.Cnc.Graphics;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Cnc.Traits
{
	public class ModelRenderProxy
	{
		public readonly Sprite Sprite;
		public readonly Sprite ShadowSprite;
		public readonly float ShadowDirection;
		internal readonly float MinimumScreenZ;
		public readonly float3[] ProjectedShadowBounds;

		public ModelRenderProxy(Sprite sprite, Sprite shadowSprite, float3[] projectedShadowBounds, float shadowDirection)
			: this(sprite, shadowSprite, projectedShadowBounds, shadowDirection, 0) { }

		internal ModelRenderProxy(Sprite sprite, Sprite shadowSprite, float3[] projectedShadowBounds, float shadowDirection, float minimumScreenZ)
		{
			MinimumScreenZ = minimumScreenZ;
			Sprite = sprite;
			ShadowSprite = shadowSprite;
			ProjectedShadowBounds = projectedShadowBounds;
			ShadowDirection = shadowDirection;
		}
	}

	[TraitLocation(SystemActors.World | SystemActors.EditorWorld)]
	[Desc("Render voxels")]
	public class ModelRendererInfo : TraitInfo, Requires<IModelCacheInfo>
	{
		public override object Create(ActorInitializer init) { return new ModelRenderer(this, init.Self); }
	}

	public sealed class ModelRenderer : IDisposable, IRenderer, INotifyActorDisposing, IGameSaveSnapshotHostResource
	{
		// Static constants
		static readonly float[] ShadowDiffuse = new float[] { 0, 0, 0 };
		static readonly float[] ShadowAmbient = new float[] { 1, 1, 1 };
		static readonly float2 SpritePadding = new(2, 2);
		static readonly float[] ZeroVector = new float[] { 0, 0, 0, 1 };
		static readonly float[] ZVector = new float[] { 0, 0, 1, 1 };
		static readonly float[] FlipMtx = Util.ScaleMatrix(1, -1, 1);
		static readonly float[] ShadowScaleFlipMtx = Util.ScaleMatrix(2, -2, 2);

		readonly Renderer renderer;
		readonly IShader shader;
		public readonly IModelCache ModelCache;

		readonly Dictionary<Sheet, IFrameBuffer> mappedBuffers = new();
		readonly Stack<KeyValuePair<Sheet, IFrameBuffer>> unmappedBuffers = new();
		readonly List<(Sheet Sheet, Action Func)> doRender = new();
		readonly int sheetSize;
		readonly FixedModelTransformCache fixedTransforms = new();
		const int MaxCachedPoses = 512;
		readonly Dictionary<ModelFrameKey, ModelRenderProxy> frameCache = new();

		List<ModelPartPose> poseScratch;
		SheetBuilder sheetBuilderForFrame;
		bool isInFrame;

		// Color pixels only: excludes depth attachments and driver overhead.
		// Read cache bookkeeping without touching textures or retained proxies.
		public (int MappedBuffers, int UnmappedBuffers, int QueuedRenders, long ColorPixelEstimateBytes) GetCacheSnapshot()
		{
			var mapped = mappedBuffers.Count;
			var unmapped = unmappedBuffers.Count;
			return (mapped, unmapped, doRender.Count, 4L * sheetSize * sheetSize * (mapped + unmapped));
		}

		public void SetPalette(HardwarePalette palette)
		{
			shader.SetTexture("Palette", palette.Texture);
			shader.SetVec("PaletteRows", palette.Height);
		}

		public ModelRenderer(ModelRendererInfo info, Actor self)
		{
			renderer = Game.Renderer;
			shader = renderer.CreateShader(new ModelShaderBindings());
			renderer.WorldRenderers = renderer.WorldRenderers.Append(this).ToArray();

			ModelCache = self.Trait<IModelCache>();

			sheetSize = Game.Settings.Graphics.SheetSize;
			var a = 2f / sheetSize;
			var view = new[]
			{
				a, 0, 0, 0,
				0, -a, 0, 0,
				0, 0, -2 * a, 0,
				-1, 1, 0, 1
			};

			shader.SetMatrix("View", view);
		}

		public ModelRenderProxy RenderAsync(
			WorldRenderer wr, IEnumerable<ModelAnimation> models, in WRot camera, float scale,
			in WRot groundOrientation, in WRot lightSource, float[] lightAmbientColor, float[] lightDiffuseColor,
			PaletteReference color, PaletteReference normals, PaletteReference shadowPalette)
		{
			return RenderPose(wr, models, camera, scale, groundOrientation, lightSource, lightAmbientColor,
				lightDiffuseColor, color, normals, shadowPalette, false);
		}

		internal ModelRenderProxy RenderPose(
			WorldRenderer wr, IEnumerable<ModelAnimation> models, in WRot camera, float scale,
			in WRot groundOrientation, in WRot lightSource, float[] lightAmbientColor, float[] lightDiffuseColor,
			PaletteReference color, PaletteReference normals, PaletteReference shadowPalette, bool visibleOnly)
		{
			if (!isInFrame)
				throw new InvalidOperationException("BeginFrame has not been called. You cannot render until a frame has been started.");

			// Keep this entry's owned arrays alive for the deferred RenderFunc.
			var fixedTransform = fixedTransforms.Get(camera, scale, groundOrientation, lightSource);
			// A cache miss transfers ownership to the deferred draw and its key.
			// Detach before invoking any component callback, including visibility.
			var parts = poseScratch ?? new List<ModelPartPose>(2);
			poseScratch = null;
			var reusable = true;
			void Capture(in ModelAnimation part)
			{
				if (visibleOnly && !part.IsVisible)
					return;

				parts.Add(new ModelPartPose(part));
				reusable &= part.Model is Voxel;
			}

			if (models is List<ModelAnimation> components)
			{
				foreach (var part in components)
					Capture(part);
			}
			else
			{
				foreach (var part in models)
					Capture(part);
			}

			reusable &= parts.Count > 0 && parts.Count <= 8;
			var key = reusable ? new ModelFrameKey(wr, fixedTransform, lightAmbientColor, lightDiffuseColor,
				color, normals, shadowPalette, parts) : default;
			if (reusable && frameCache.TryGetValue(key, out var cached))
			{
				parts.Clear();
				if (parts.Capacity <= 8)
					poseScratch = parts;
				return cached;
			}

			var proxy = QueueModel(wr, parts, fixedTransform, lightAmbientColor, lightDiffuseColor, color, normals, shadowPalette);
			if (reusable && frameCache.Count < MaxCachedPoses)
				frameCache.Add(key, proxy);

			return proxy;
		}

		ModelRenderProxy QueueModel(WorldRenderer wr, List<ModelPartPose> models, FixedModelTransformCache.Entry fixedTransform,
			float[] lightAmbientColor, float[] lightDiffuseColor, PaletteReference color, PaletteReference normals, PaletteReference shadowPalette)
		{
			var minZ = float.MaxValue;
			var scaleTransform = fixedTransform.ScaleTransform;
			var shadowTransform = fixedTransform.ShadowTransform;
			var invShadowTransform = fixedTransform.InvShadowTransform;
			var cameraTransform = fixedTransform.CameraTransform;
			var invCameraTransform = fixedTransform.InvCameraTransform;

			// Sprite rectangle
			var tl = new float2(float.MaxValue, float.MaxValue);
			var br = new float2(float.MinValue, float.MinValue);

			// Shadow sprite rectangle
			var stl = new float2(float.MaxValue, float.MaxValue);
			var sbr = new float2(float.MinValue, float.MinValue);

			// Only the current pose uses this scratch. Bound it independently of
			// part count and keep it local in case a model callback renders again.
			Span<float> screenOffset = stackalloc float[4];
			Span<float> offsetVec = stackalloc float[4];
			Span<float> translation = stackalloc float[16];
			Span<float> scaledRotation = stackalloc float[16];
			Span<float> worldBounds = stackalloc float[6];
			Span<float> screenBounds = stackalloc float[6];
			Span<float> shadowBounds = stackalloc float[6];
			screenOffset[3] = 1f;

			// Both passes need these exact matrices. Keep them with the deferred
			// render instead of rebuilding them (also on a split body/shadow sheet).
			var transforms = new (float[] World, float[] Rotation)[models.Count];
			for (var part = 0; part < models.Count; part++)
			{
				var m = models[part];
				// Queue all newly visible geometry before the first vertex upload.
				if (m.Model is Voxel voxel)
					voxel.PrepareRenderData();

				// Convert screen offset back to world coords.
				var xyz = wr.ScreenVectorComponents(m.Offset);
				screenOffset[0] = xyz.X;
				screenOffset[1] = xyz.Y;
				screenOffset[2] = xyz.Z;
				Util.MatrixVectorMultiply(invCameraTransform, screenOffset, offsetVec);
				Util.TranslationMatrix(offsetVec[0], offsetVec[1], offsetVec[2], translation);

				var rotation = Util.MakeFloatMatrix(m.Rotation);
				Util.MatrixMultiply(scaleTransform, rotation, scaledRotation);
				var worldTransform = new float[16];
				Util.MatrixMultiply(translation, scaledRotation, worldTransform);
				transforms[part] = (worldTransform, rotation);

				var bounds = m.Model.Bounds(m.Frame);
				minZ = ModelRenderable.MinimumScreenZ(minZ, screenOffset[2], cameraTransform, scaledRotation, bounds);
				Util.MatrixAABBMultiply(worldTransform, bounds, worldBounds);
				Util.MatrixAABBMultiply(cameraTransform, worldBounds, screenBounds);
				Util.MatrixAABBMultiply(shadowTransform, worldBounds, shadowBounds);

				// Aggregate bounds rects
				tl = float2.Min(tl, new float2(screenBounds[0], screenBounds[1]));
				br = float2.Max(br, new float2(screenBounds[3], screenBounds[4]));
				stl = float2.Min(stl, new float2(shadowBounds[0], shadowBounds[1]));
				sbr = float2.Max(sbr, new float2(shadowBounds[3], shadowBounds[4]));
			}

			// Inflate rects to ensure rendering is within bounds
			tl -= SpritePadding;
			br += SpritePadding;
			stl -= SpritePadding;
			sbr += SpritePadding;

			var screenCorners = ProjectShadowCorners(stl, sbr,
				fixedTransform.ShadowGroundNormal, fixedTransform.ShadowScreenTransform);

			// Shadows are rendered at twice the resolution to reduce artifacts
			CalculateSpriteGeometry(tl, br, 1, out var spriteSize, out var spriteOffset);
			CalculateSpriteGeometry(stl, sbr, 2, out var shadowSpriteSize, out var shadowSpriteOffset);

			sheetBuilderForFrame ??= new SheetBuilder(SheetType.BGRA, AllocateSheet);

			var sprite = sheetBuilderForFrame.Allocate(spriteSize, 0, spriteOffset);
			var shadowSprite = sheetBuilderForFrame.Allocate(shadowSpriteSize, 0, shadowSpriteOffset);
			var sb = sprite.Bounds;
			var ssb = shadowSprite.Bounds;
			var spriteCenter = new float2(sb.Left + sb.Width / 2, sb.Top + sb.Height / 2);
			var shadowCenter = new float2(ssb.Left + ssb.Width / 2, ssb.Top + ssb.Height / 2);

			// The deferred passes own separate correction matrices.
			var correctionTransform = new float[16];
			var shadowCorrectionTransform = new float[16];
			Util.TranslationMatrix(spriteCenter.X - spriteOffset.X, sheetSize - (spriteCenter.Y - spriteOffset.Y), 0, translation);
			Util.MatrixMultiply(translation, FlipMtx, correctionTransform);
			Util.TranslationMatrix(shadowCenter.X - shadowSpriteOffset.X, sheetSize - (shadowCenter.Y - shadowSpriteOffset.Y), 0, translation);
			Util.MatrixMultiply(translation, ShadowScaleFlipMtx, shadowCorrectionTransform);

			void RenderFunc(bool drawBody, bool drawShadow)
			{
				// One bounded workspace per invocation, including split-sheet passes.
				// Only the final uniforms escape to the shader, each with its own storage.
				Span<float> scratch = stackalloc float[16];
				Span<float> transform = stackalloc float[16];
				Span<float> shadow = stackalloc float[16];
				Span<float> lightTransform = stackalloc float[16];
				Span<float> sectionLight = stackalloc float[16];
				for (var part = 0; part < models.Count; part++)
				{
					var m = models[part];
					var (worldTransform, rotations) = transforms[part];
					if (drawBody)
					{
						Util.MatrixMultiply(cameraTransform, worldTransform, scratch);
						Util.MatrixMultiply(correctionTransform, scratch, transform);
					}

					if (drawShadow && m.ShowShadow)
					{
						Util.MatrixMultiply(shadowTransform, worldTransform, scratch);
						Util.MatrixMultiply(shadowCorrectionTransform, scratch, shadow);
					}

					if (!Util.TryMatrixInverse(rotations, scratch))
						throw new InvalidOperationException("Failed to invert the model rotation during RenderAsync.");

					Util.MatrixMultiply(scratch, invShadowTransform, lightTransform);

					var frame = m.Frame;
					for (uint i = 0; i < m.Model.Sections; i++)
					{
						var rd = m.Model.RenderData(i);
						if (rd.Count == 0)
							continue;
						var t = m.Model.TransformationMatrix(i, frame);
						if (!Util.TryMatrixInverse(t, scratch))
							throw new InvalidOperationException($"Failed to invert the transformed matrix of frame {i} during RenderAsync.");

						// Transform light vector from shadow -> world -> limb coords
						Util.MatrixMultiply(scratch, lightTransform, sectionLight);
						var lightDirection = ExtractRotationVector(sectionLight);

						if (drawBody)
							Render(rd, ModelCache, Util.MatrixMultiply(transform, t), lightDirection,
								lightAmbientColor, lightDiffuseColor, color.TextureIndex, normals.TextureIndex);

						// Disable shadow normals by forcing zero diffuse and identity ambient light
						if (drawShadow && m.ShowShadow)
							Render(rd, ModelCache, Util.MatrixMultiply(shadow, t), lightDirection,
								ShadowAmbient, ShadowDiffuse, shadowPalette.TextureIndex, normals.TextureIndex);
					}
				}
			}

			// Allocating the shadow can roll over to a fresh framebuffer sheet.
			if (sprite.Sheet == shadowSprite.Sheet)
				doRender.Add((sprite.Sheet, () => RenderFunc(true, true)));
			else
			{
				doRender.Add((sprite.Sheet, () => RenderFunc(true, false)));
				doRender.Add((shadowSprite.Sheet, () => RenderFunc(false, true)));
			}

			return new ModelRenderProxy(sprite, shadowSprite, screenCorners, fixedTransform.ShadowDirection, minZ);
		}

		static float3[] ProjectShadowCorners(float2 tl, float2 br, float[] normal, float[] transform)
		{
			// Scratch never escapes this call. Only the result must outlive it for
			// the deferred proxy; keep its ownership separate from subsequent units.
			Span<float> corner = stackalloc float[4];
			Span<float> projected = stackalloc float[4];
			var result = new float3[4];
			for (var i = 0; i < 4; i++)
			{
				corner[0] = i == 0 || i == 3 ? tl.X : br.X;
				corner[1] = i == 0 || i == 2 ? tl.Y : br.Y;
				corner[2] = -(corner[1] * normal[1] / normal[2] + corner[0] * normal[0] / normal[2]);
				corner[3] = 1;
				for (var j = 0; j < 4; j++)
				{
					projected[j] = 0;
					for (var k = 0; k < 4; k++)
						projected[j] += transform[4 * k + j] * corner[k];
				}

				result[i] = new float3(projected[0], projected[1], 0);
			}

			return result;
		}

		static void CalculateSpriteGeometry(float2 tl, float2 br, float scale, out Size size, out int2 offset)
		{
			var width = (int)(scale * (br.X - tl.X));
			var height = (int)(scale * (br.Y - tl.Y));
			offset = (0.5f * scale * (br + tl)).ToInt2();

			// Width and height must be even to avoid rendering glitches
			if ((width & 1) == 1)
				width++;
			if ((height & 1) == 1)
				height++;

			size = new Size(width, height);
		}

		static float[] ExtractRotationVector(ReadOnlySpan<float> mtx)
		{
			var tVec = new float[4];
			Span<float> tOrigin = stackalloc float[4];
			Util.MatrixVectorMultiply(mtx, ZVector, tVec);
			Util.MatrixVectorMultiply(mtx, ZeroVector, tOrigin);
			tVec[0] -= tOrigin[0] * tVec[3] / tOrigin[3];
			tVec[1] -= tOrigin[1] * tVec[3] / tOrigin[3];
			tVec[2] -= tOrigin[2] * tVec[3] / tOrigin[3];

			// Renormalize
			var w = (float)Math.Sqrt(tVec[0] * tVec[0] + tVec[1] * tVec[1] + tVec[2] * tVec[2]);
			tVec[0] /= w;
			tVec[1] /= w;
			tVec[2] /= w;
			tVec[3] = 1f;

			return tVec;
		}

		void Render(
			ModelRenderData renderData,
			IModelCache cache,
			float[] t, float[] lightDirection,
			float[] ambientLight, float[] diffuseLight,
			float colorPaletteTextureIndex, float normalsPaletteTextureIndex)
		{
			var texture = renderData.Sheet.GetTexture();
			if (shader is IModelDrawShader threaded && threaded.TryDrawModel(cache.VertexBuffer, texture,
				renderData.Start, renderData.Count, colorPaletteTextureIndex, normalsPaletteTextureIndex,
				t, lightDirection, ambientLight, diffuseLight))
			{
				Support.PerfHistory.Increment("batches", 1);
				return;
			}

			shader.SetTexture("DiffuseTexture", texture);
			shader.SetVec("Palettes", colorPaletteTextureIndex, normalsPaletteTextureIndex);
			shader.SetMatrix("TransformMatrix", t);
			shader.SetVec("LightDirection", lightDirection, 4);
			shader.SetVec("AmbientLight", ambientLight, 3);
			shader.SetVec("DiffuseLight", diffuseLight, 3);

			shader.PrepareRender();
			renderer.DrawBatch(cache.VertexBuffer, shader, renderData.Start, renderData.Count, PrimitiveType.TriangleList);
		}

		public void BeginFrame()
		{
			if (isInFrame)
				throw new InvalidOperationException("BeginFrame has already been called. A new frame cannot be started until EndFrame has been called.");

			isInFrame = true;

			foreach (var kv in mappedBuffers)
				unmappedBuffers.Push(kv);
			mappedBuffers.Clear();
		}

		IFrameBuffer EnableFrameBuffer(Sheet s)
		{
			var fbo = mappedBuffers[s];
			Game.Renderer.Flush();
			fbo.Bind();

			Game.Renderer.EnableDepthBuffer();
			return fbo;
		}

		static void DisableFrameBuffer(IFrameBuffer fbo)
		{
			Game.Renderer.Flush();
			Game.Renderer.DisableDepthBuffer();
			fbo.Unbind();
		}

		public void EndFrame()
		{
			if (!isInFrame)
				throw new InvalidOperationException("BeginFrame has not been called. There is no frame to end.");

			isInFrame = false;
			sheetBuilderForFrame = null;
			frameCache?.Clear();

			if (doRender.Count == 0)
				return;

			Sheet currentSheet = null;
			IFrameBuffer fbo = null;
			try
			{
				foreach (var v in doRender)
				{
					// Change sheet; relinquish the previous binding before attempting
					// a new one, so a failed switch cannot unbind it twice.
					if (v.Sheet != currentSheet)
					{
						var previous = fbo;
						fbo = null;
						if (previous != null)
							DisableFrameBuffer(previous);

						currentSheet = v.Sheet;
						fbo = EnableFrameBuffer(currentSheet);
					}

					v.Func();
				}
			}
			finally
			{
				try
				{
					if (fbo != null)
						DisableFrameBuffer(fbo);
				}
				finally
				{
					// Delegates capture models/world state. Release even if drawing
					// or framebuffer teardown fails; never replay a failed frame.
					doRender.Clear();
				}
			}
		}

		public Sheet AllocateSheet()
		{
			// Reuse cached fbo
			if (unmappedBuffers.Count > 0)
			{
				var kv = unmappedBuffers.Pop();
				mappedBuffers.Add(kv.Key, kv.Value);
				return kv.Key;
			}

			var framebuffer = renderer.CreateFrameBuffer(new Size(sheetSize, sheetSize));
			var sheet = new Sheet(SheetType.BGRA, framebuffer.Texture);
			mappedBuffers.Add(sheet, framebuffer);

			return sheet;
		}

		public void Dispose()
		{
			foreach (var kvp in mappedBuffers.Concat(unmappedBuffers))
			{
				kvp.Key.Dispose();
				kvp.Value.Dispose();
			}

			mappedBuffers.Clear();
			unmappedBuffers.Clear();
			frameCache.Clear();
			fixedTransforms.Clear();
			renderer.WorldRenderers = renderer.WorldRenderers.Where(r => r != this).ToArray();
		}

		void IGameSaveSnapshotHostResource.ValidateSnapshotHostResource(object restoredTrait)
		{
			if (!ReferenceEquals(this, restoredTrait))
				throw new InvalidOperationException("The snapshot must retain the fresh host model renderer.");
		}

		void IGameSaveSnapshotHostResource.TransferSnapshotHostResource(object restoredTrait) { }

		void INotifyActorDisposing.Disposing(Actor a)
		{
			Dispose();
		}
	}
}
