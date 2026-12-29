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
using System.IO;
using OpenRA.Graphics;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	public abstract class RenderPostProcessPassBase : IRenderPostProcessPass, INotifyActorDisposing,
		IGameSaveSnapshotPresentation, IGameSaveSnapshotHostResource
	{
		Renderer renderer;
		IShader shader;
		IVertexBuffer<RenderPostProcessPassVertex> buffer;
		readonly PostProcessPassType type;
		readonly string shaderName;

		protected RenderPostProcessPassBase(string name, PostProcessPassType type)
			: this(type, () => Game.Renderer.CreateShader(new RenderPostProcessPassShaderBindings(name)))
		{
			shaderName = name;
		}

		protected RenderPostProcessPassBase(PostProcessPassType type, Func<IShader> createShader)
		{
			this.type = type;
			InitializeResources(createShader);
		}

		void InitializeResources(Func<IShader> createShader)
		{
			renderer = Game.Renderer;
			try
			{
				shader = createShader();
			}
			catch (InvalidProgramException e)
			{
				// Post-processing is presentation-only. Shader creation/compilation
				// failure must not prevent creating the simulation world.
				Log.Write("graphics", "Optional post-process shader disabled: " + e.Message);
				return;
			}
			var vertices = new RenderPostProcessPassVertex[]
			{
				new(-1, -1),
				new(1, -1),
				new(1, 1),
				new(1, 1),
				new(-1, 1),
				new(-1, -1)
			};

			buffer = renderer.CreateVertexBuffer<RenderPostProcessPassVertex>(6);
			buffer.SetData(ref vertices, 6);
		}

		GameSaveSnapshotPresentationStage IGameSaveSnapshotPresentation.SnapshotPresentationStage => GameSaveSnapshotPresentationStage.RendererBindings;
		void IGameSaveSnapshotPresentation.RestoreSnapshotPresentation(World world, WorldRenderer renderer) => RestoreSnapshotPresentation(world, renderer);
		protected virtual void RestoreSnapshotPresentation(World world, WorldRenderer renderer)
		{
			if (string.IsNullOrEmpty(shaderName))
				throw new InvalidDataException("The saved post-process pass has no registered shader name.");

			InitializeResources(() => Game.Renderer.CreateShader(new RenderPostProcessPassShaderBindings(shaderName)));
		}

		PostProcessPassType IRenderPostProcessPass.Type => type;
		bool IRenderPostProcessPass.Enabled => shader != null && buffer != null && Enabled;
		void IRenderPostProcessPass.Draw(WorldRenderer wr)
		{
			if (shader == null || buffer == null)
				return;

			shader.SetTexture("WorldTexture", Game.Renderer.WorldBufferSnapshot());
			PrepareRender(wr, shader);
			shader.PrepareRender();
			renderer.DrawBatch(buffer, shader, 0, 6, PrimitiveType.TriangleList);
		}

		protected abstract bool Enabled { get; }
		protected abstract void PrepareRender(WorldRenderer wr, IShader shader);

		void IGameSaveSnapshotHostResource.ValidateSnapshotHostResource(object restoredTrait)
		{
			if (restoredTrait is not RenderPostProcessPassBase restored ||
				restored.shaderName != shaderName || restored.type != type)
				throw new InvalidDataException("The restored post-process pass differs from its host resources.");
		}

		void IGameSaveSnapshotHostResource.TransferSnapshotHostResource(object restoredTrait) { DisposeResources(); }
		void INotifyActorDisposing.Disposing(Actor self) { DisposeResources(); }

		void DisposeResources()
		{
			var released = buffer;
			buffer = null;
			shader = null;
			renderer = null;
			released?.Dispose();
		}
	}
}
