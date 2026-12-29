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
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Traits;

namespace OpenRA
{
	public static class GameSaveSnapshotPresentation
	{
		/// <summary>
		/// Runs the explicitly opted-in presentation callbacks once for a restored world candidate.
		/// The caller owns loading notifications, saved viewport application and failure disposal.
		/// </summary>
		public static void Restore(World world, WorldRenderer renderer)
		{
			if (world == null)
				throw new ArgumentNullException(nameof(world));
			if (renderer == null)
				throw new ArgumentNullException(nameof(renderer));
			if (renderer.World != world)
				throw new ArgumentException("The renderer must belong to the restored world.", nameof(renderer));

			// TraitDict preserves actor ID and trait construction order within each phase.
			// Capture the plan before callbacks can modify the trait graph.
			var callbacks = world.TraitDict.ActorsWithTrait<IGameSaveSnapshotPresentation>()
				.Select(pair => (pair.Trait, Stage: pair.Trait.SnapshotPresentationStage))
				.OrderBy(entry => entry.Stage)
				.ThenBy(entry => ReferenceEquals(entry.Trait, world.ScreenMap) ? 0 : 1)
				.ToArray();

			foreach (var callback in callbacks)
				if (!Enum.IsDefined(typeof(GameSaveSnapshotPresentationStage), callback.Stage))
					throw new InvalidDataException($"Trait '{callback.Trait.GetType().FullName}' has an invalid snapshot presentation stage.");

			foreach (var callback in callbacks)
				callback.Trait.RestoreSnapshotPresentation(world, renderer);
		}
	}
}
