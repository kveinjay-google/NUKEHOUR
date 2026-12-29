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

using System.Collections.Generic;
using System.IO;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.Player)]
	public class GameSaveViewportManagerInfo : TraitInfo
	{
		public override object Create(ActorInitializer init) { return new GameSaveViewportManager(); }
	}

	public class GameSaveViewportManager : IWorldLoaded, IGameSaveTraitData, IGameSaveSnapshotPresentation
	{
		WorldRenderer worldRenderer;

		void IWorldLoaded.WorldLoaded(World w, WorldRenderer wr) { worldRenderer = wr; }

		GameSaveSnapshotPresentationStage IGameSaveSnapshotPresentation.SnapshotPresentationStage => GameSaveSnapshotPresentationStage.RendererBindings;
		void IGameSaveSnapshotPresentation.RestoreSnapshotPresentation(World world, WorldRenderer renderer) { worldRenderer = renderer; }

		List<MiniYamlNode> IGameSaveTraitData.IssueTraitData(Actor self)
		{
			// HACK: Store the viewport state for the skirmish observer on the first bot's trait
			// TODO: This won't make sense for MP saves
			var localPlayer = worldRenderer.World.LocalPlayer;
			if ((localPlayer != null && localPlayer.PlayerActor != self) ||
				(localPlayer == null && self.Owner != self.World.Players.FirstOrDefault(p => p.IsBot)))
				return null;

			var nodes = new List<MiniYamlNode>()
			{
				new("Viewport", FieldSaver.FormatValue(worldRenderer.Viewport.CenterPosition)),
				new("ViewportCenter", FieldSaver.FormatValue(worldRenderer.Viewport.CenterLocation)),
				new("ViewportZoom", FieldSaver.FormatValue(worldRenderer.Viewport.Zoom)),
				new("LocalPlayer", localPlayer?.InternalName ?? ""),
				new("RenderPlayerName", worldRenderer.World.RenderPlayer?.InternalName ?? "")
			};

			var renderPlayer = worldRenderer.World.RenderPlayer;
			if (localPlayer == null && renderPlayer != null)
				nodes.Add(new MiniYamlNode("RenderPlayer", FieldSaver.FormatValue(renderPlayer.PlayerActor.ActorID)));

			return nodes;
		}

		void IGameSaveTraitData.ResolveTraitData(Actor self, MiniYaml data)
		{
			var world = worldRenderer.World;
			var localPlayerNode = data.NodeWithKeyOrDefault("LocalPlayer");
			if (localPlayerNode != null && (localPlayerNode.Value.Value ?? "") != (world.LocalPlayer?.InternalName ?? ""))
				throw new InvalidDataException("The saved human player does not match the restored local player.");

			var renderPlayer = world.RenderPlayer;
			var renderPlayerNameNode = data.NodeWithKeyOrDefault("RenderPlayerName");
			var renderPlayerNode = data.NodeWithKeyOrDefault("RenderPlayer");
			if (renderPlayerNameNode != null)
			{
				var name = renderPlayerNameNode.Value.Value;
				renderPlayer = string.IsNullOrEmpty(name) ? null : world.Players.FirstOrDefault(player => player.InternalName == name);
				if (!string.IsNullOrEmpty(name) && renderPlayer == null)
					throw new InvalidDataException($"The saved view player '{name}' is missing.");
			}
			else if (renderPlayerNode != null)
			{
				var renderPlayerActorID = FieldLoader.GetValue<uint>("RenderPlayer", renderPlayerNode.Value.Value);
				var actor = world.GetActorById(renderPlayerActorID);
				if (actor?.Owner == null || actor.Owner.PlayerActor != actor)
					throw new InvalidDataException($"The saved view player actor '{renderPlayerActorID}' is missing.");

				renderPlayer = actor.Owner;
			}

			if (renderPlayer != world.RenderPlayer && world.LocalPlayer != null && !world.LocalPlayer.UnlockedRenderPlayer)
				throw new InvalidDataException("The saved view cannot be assigned to the restored local player.");

			var viewport = worldRenderer.Viewport;
			var center = viewport.CenterLocation;
			var centerNode = data.NodeWithKeyOrDefault("ViewportCenter");
			var viewportNode = data.NodeWithKeyOrDefault("Viewport");
			if (centerNode != null)
				center = FieldLoader.GetValue<int2>("ViewportCenter", centerNode.Value.Value);
			else if (viewportNode != null)
				center = worldRenderer.ScreenPxPosition(FieldLoader.GetValue<WPos>("Viewport", viewportNode.Value.Value));

			float? zoom = null;
			var zoomNode = data.NodeWithKeyOrDefault("ViewportZoom");
			if (zoomNode != null)
			{
				zoom = FieldLoader.GetValue<float>("ViewportZoom", zoomNode.Value.Value);
				if (!float.IsFinite(zoom.Value) || zoom.Value <= 0)
					throw new InvalidDataException("The saved viewport zoom must be a finite positive value.");
			}

			if (centerNode != null || viewportNode != null || zoom.HasValue)
				viewport.RestoreSavedView(center, zoom);

			if (renderPlayerNameNode != null || renderPlayerNode != null)
				world.RenderPlayer = renderPlayer;
		}
	}
}
