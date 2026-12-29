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

using OpenRA.Graphics;

namespace OpenRA.Traits
{
	public enum GameSaveSnapshotPresentationStage
	{
		RendererBindings,
		RenderLayers,
		UserInterface,
		UserInterfaceBindings
	}

	/// <summary>
	/// Rebinds presentation resources after the complete saved actor graph and mutable map layers
	/// have been restored and a new WorldRenderer has been constructed. Implementations preserve
	/// simulation state, pending callbacks, and the player's remembered fog information.
	/// </summary>
	[RequireExplicitImplementation]
	public interface IGameSaveSnapshotPresentation
	{
		GameSaveSnapshotPresentationStage SnapshotPresentationStage { get; }
		void RestoreSnapshotPresentation(World world, WorldRenderer renderer);
	}
}
