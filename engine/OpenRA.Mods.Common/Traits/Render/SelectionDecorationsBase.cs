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
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits.Render
{
	public abstract class SelectionDecorationsBaseInfo : TraitInfo
	{
		public readonly Color SelectionBoxColor = Color.White;
		public readonly bool ShowSelectionBox = true;
	}

	public abstract class SelectionDecorationsBase : ISelectionDecorations, IRenderAnnotations, INotifyCreated, IAnnotationOnlyRender
	{
		IDecoration[] decorations;
		IDecoration[] selectedDecorations;

		protected readonly SelectionDecorationsBaseInfo Info;

		DeveloperMode developerMode;

		protected SelectionDecorationsBase(SelectionDecorationsBaseInfo info)
		{
			Info = info;
		}

		void INotifyCreated.Created(Actor self)
		{
			selectedDecorations = self.TraitsImplementing<IDecoration>().ToArray();
			decorations = selectedDecorations.Where(d => !d.RequiresSelection).ToArray();
		}

		static IEnumerable<WPos> ActivityTargetPath(Actor self)
		{
			if (!self.IsInWorld || self.IsDead)
				yield break;

			var activity = self.CurrentActivity;
			if (activity != null)
			{
				var targets = activity.GetTargets(self);
				yield return self.CenterPosition;

				foreach (var t in targets.Where(t => t.Type != TargetType.Invalid))
					yield return t.CenterPosition;
			}
		}

		IEnumerable<IRenderable> IRenderAnnotations.RenderAnnotations(Actor self, WorldRenderer wr)
		{
			if (self.World.FogObscures(self))
				return Enumerable.Empty<IRenderable>();

			return DrawDecorations(self, wr);
		}

		bool IRenderAnnotations.SpatiallyPartitionable => true;

		IEnumerable<IRenderable> DrawDecorations(Actor self, WorldRenderer wr)
		{
			var selected = self.World.Selection.Contains(self);
			var regularWorld = self.World.Type == WorldType.Regular;
			var statusBars = Game.Settings.Game.StatusBars;

			// Hold Alt to temporarily reveal health bars on all visible units
			// (same modifier as force-move; display-only, does not block orders).
			var showAllBars = regularWorld && Game.GetModifierKeys().HasModifier(Modifiers.Alt);

			// Health bars are shown when:
			//  * actor is selected / in active drag rectangle / under the mouse
			//  * Alt is held
			//  * status bar preference is set to "always show"
			//  * status bar preference is set to "when damaged" and actor is damaged
			var displayHealth = selected || showAllBars || (regularWorld && statusBars == StatusBarsType.AlwaysShow)
				|| (regularWorld && statusBars == StatusBarsType.DamageShow && self.GetDamageState() != DamageState.Undamaged);

			// Extra bars are shown when:
			//  * actor is selected / in active drag rectangle / under the mouse
			//  * Alt is held
			//  * status bar preference is set to "always show" or "when damaged"
			var displayExtra = selected || showAllBars || (regularWorld && statusBars != StatusBarsType.Standard);

			// PERF: Only search rollover enumerable if needed.
			if (!displayHealth || !displayExtra)
				if (self.World.Selection.RolloverContains(self))
					displayHealth = displayExtra = true;

			if (selected && Info.ShowSelectionBox)
				foreach (var r in RenderSelectionBox(self, wr, Info.SelectionBoxColor))
					yield return r;

			if (displayHealth || displayExtra)
				foreach (var r in RenderSelectionBars(self, wr, displayHealth, displayExtra))
					yield return r;

			if (selected && self.World.LocalPlayer != null)
			{
				developerMode ??= self.World.LocalPlayer.PlayerActor.Trait<DeveloperMode>();

				if (DebugVisualizationPolicy.IsEnabled(developerMode.PathDebug, Platform.IsIOS))
					yield return new TargetLineRenderable(ActivityTargetPath(self), Color.Green, 1, 2);
			}

			// Hide decorations for spectators that zoom out further than the normal minimum level
			// This avoids graphical glitches with pip rows and icons overlapping the selection box
			if (wr.Viewport.Zoom < wr.Viewport.MinZoom)
				yield break;

			var renderDecorations = selected ? selectedDecorations : decorations;
			foreach (var r in renderDecorations)
				foreach (var rr in r.RenderDecoration(self, wr, this))
					yield return rr;
		}

		// Subclasses can reimplement either render interface. Only the two stock
		// implementations are known to leave the world sprite pass empty.
		bool IAnnotationOnlyRender.CanRenderAnnotationsOnly =>
			GetType() == typeof(SelectionDecorations) || GetType() == typeof(IsometricSelectionDecorations);

		void IAnnotationOnlyRender.PrepareAnnotations(Actor self, WorldRenderer wr, List<IFinalizedRenderable> destination)
		{
			if (self.World.FogObscures(self))
				return;

			// Only bypass the outer iterator when neither bars nor a selection box
			// can be requested. Other callers still get the deferred selection state.
			var globalBars = self.World.Type == WorldType.Regular &&
				(Game.Settings.Game.StatusBars != StatusBarsType.Standard || Game.GetModifierKeys().HasModifier(Modifiers.Alt));
			var selection = self.World.Selection;
			if (globalBars || selection.Contains(self) || selection.RolloverContains(self))
			{
				foreach (var item in DrawDecorations(self, wr))
					destination.Add(item.PrepareRender(wr));
				return;
			}

			if (wr.Viewport.Zoom < wr.Viewport.MinZoom)
				return;

			// Unselected actors can still have live decorations such as ranks.
			foreach (var decoration in decorations)
				foreach (var item in decoration.RenderDecoration(self, wr, this))
					destination.Add(item.PrepareRender(wr));
		}

		IEnumerable<IRenderable> ISelectionDecorations.RenderSelectionAnnotations(Actor self, WorldRenderer worldRenderer, Color color)
		{
			return RenderSelectionBox(self, worldRenderer, color);
		}

		int2 ISelectionDecorations.GetDecorationOrigin(Actor self, WorldRenderer wr, string pos, int2 margin)
		{
			return GetDecorationOrigin(self, wr, pos, margin);
		}

		protected abstract int2 GetDecorationOrigin(Actor self, WorldRenderer wr, string pos, int2 margin);
		protected abstract IEnumerable<IRenderable> RenderSelectionBox(Actor self, WorldRenderer wr, Color color);
		protected abstract IEnumerable<IRenderable> RenderSelectionBars(Actor self, WorldRenderer wr, bool displayHealth, bool displayExtra);
	}
}
