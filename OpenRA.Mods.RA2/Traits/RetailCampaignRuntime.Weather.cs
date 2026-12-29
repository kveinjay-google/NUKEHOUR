#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenRA.GameRules;
using OpenRA.Mods.RA2.Traits.SupportPowers;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime
	{
		sealed class CampaignStorm
		{
			public Actor Source;
			public WPos Position;
			public WeaponInfo Weapon;
			public WeatherControlSupportPowerInfo Settings;
			public int Duration;
			public int Deferment;
			public long Age;
		}

		readonly List<CampaignStorm> campaignStorms = new();
		int completedCampaignStorms;

		void StartCampaignWeather(Player owner, int waypoint, bool sustained)
		{
			var cell = WaypointCell(waypoint);
			if (cell is { } target)
				StartCampaignWeatherAt(owner, target, sustained, waypoint);
		}

		void StartScenarioIonStorm(Player owner, int duration)
		{
			if (campaignStorms.Any(storm => storm.Deferment == 0))
				return;

			// The original start action supplies no waypoint and picks a playable cell.
			var cells = world.Map.AllCells.Where(c => world.Map.Contains(c)).ToArray();
			if (cells.Length != 0)
				StartCampaignWeatherAt(owner, cells[world.SharedRandom.Next(cells.Length)], true, -1, duration);
		}

		internal void LaunchCampaignWeatherPower(Actor source, WPos position, WeatherControlSupportPowerInfo settings)
		{
			QueueScenarioStorm(source, position, settings.WeaponInfo, settings, settings.Duration, Math.Max(0, settings.Deferment));
		}

		int ScenarioLightningDeferment()
		{
			const string Key = "LightningDeferment";
			const int DefaultDeferment = 250;
			var original = FindRetailRuleValue(retailRulesIni, "General", Key);
			var scenario = FindRetailRuleValue(missionIni, "General", Key);
			if (int.TryParse(scenario, NumberStyles.Integer, CultureInfo.InvariantCulture, out var delay) ||
				int.TryParse(original, NumberStyles.Integer, CultureInfo.InvariantCulture, out delay))
				return Math.Max(0, delay);

			return DefaultDeferment;
		}

		void StartCampaignWeatherAt(Player owner, CPos cell, bool sustained, int waypoint, int? scenarioDuration = null)
		{
			// Retail environmental triggers may name a country absent from [Houses].
			// The strike remains environmental rather than silently disappearing.
			owner ??= world.WorldActor.Owner;
			var settings = world.Map.Rules.Actors.Values
				.SelectMany(a => a.TraitInfos<WeatherControlSupportPowerInfo>()).FirstOrDefault()
				?? new WeatherControlSupportPowerInfo();
			if (!world.Map.Rules.Weapons.TryGetValue((settings.Weapon ?? "LightningStorm").ToLowerInvariant(), out var weapon))
				throw new InvalidDataException("Campaign lightning requires the weather weapon.");
			var position = world.Map.CenterOfCell(cell);
			if (scenarioDuration.HasValue)
			{
				QueueScenarioStorm(owner.PlayerActor, position, weapon, settings, scenarioDuration.Value, ScenarioLightningDeferment());
				return;
			}

			var storm = new CampaignStorm
			{
				Source = owner.PlayerActor,
				Position = position,
				Weapon = weapon,
				Settings = settings,
				Duration = Math.Clamp(settings.Duration, 1, 15000),
			};
			if (!sustained)
			{
				StrikeCampaignLightning(storm, storm.Position);
				return;
			}

			if (campaignStorms.Count >= 16)
				throw new InvalidDataException("Too many simultaneous campaign storms.");
			campaignStorms.Add(storm);
			ActivateCampaignStorm(storm);
			Log.Write("debug", $"Campaign scripted weather started: {info.Mission}; waypoint={waypoint}; owner={owner.InternalName}.");
		}

		void QueueScenarioStorm(Actor source, WPos position, WeaponInfo weapon, WeatherControlSupportPowerInfo settings, int duration, int deferment)
		{
			if (campaignStorms.Any(storm => storm.Deferment == 0))
				return;

			var pending = campaignStorms.FirstOrDefault();
			var storm = new CampaignStorm
			{
				Source = source,
				Position = position,
				Weapon = weapon,
				Settings = settings,
				Duration = duration,
				Deferment = pending == null ? deferment : Math.Min(deferment, pending.Deferment),
			};
			if (pending != null)
				campaignStorms[campaignStorms.IndexOf(pending)] = storm;
			else
				campaignStorms.Add(storm);

			if (storm.Deferment == 0)
				ActivateCampaignStorm(storm);
		}

		void ActivateCampaignStorm(CampaignStorm storm)
		{
			StrikeCampaignLightning(storm, storm.Position);
			foreach (var palette in CampaignWeatherPalettes(storm))
				palette.SetScenarioStorm(true);
		}

		IEnumerable<WeatherPaletteEffect> CampaignWeatherPalettes(CampaignStorm storm)
			=> world.WorldActor.TraitsImplementing<WeatherPaletteEffect>()
				.Where(p => p.Info.Type == storm.Settings.PaletteEffectType);

		void StopCampaignWeather(CampaignStorm storm)
		{
			campaignStorms.Remove(storm);
			completedCampaignStorms++;
			foreach (var palette in CampaignWeatherPalettes(storm))
				palette.SetScenarioStorm(campaignStorms.Any(active => active.Deferment == 0 &&
					active.Settings.PaletteEffectType == palette.Info.Type));
		}

		void StopActiveCampaignStorms()
		{
			foreach (var storm in campaignStorms.Where(storm => storm.Deferment == 0).ToArray())
				StopCampaignWeather(storm);
		}

		void StrikeCampaignLightning(CampaignStorm storm, WPos position)
			=> storm.Weapon.Impact(Target.FromPos(position), new WarheadArgs { SourceActor = storm.Source, ImpactPosition = position });

		void TickCampaignWeather()
		{
			foreach (var storm in campaignStorms.ToArray())
			{
				if (storm.Deferment > 0)
				{
					if (--storm.Deferment == 0)
						ActivateCampaignStorm(storm);
					continue;
				}

				storm.Age++;
				if (storm.Duration != -1 && storm.Age > storm.Duration)
				{
					StopCampaignWeather(storm);
					continue;
				}
				if (storm.Age % (Math.Clamp(storm.Settings.HitDelay, 0, 15000) + 1) == 0)
					StrikeCampaignLightning(storm, storm.Position);
				if (storm.Age % (Math.Clamp(storm.Settings.ScatterDelay, 0, 15000) + 1) != 0)
					continue;
				for (var i = 0; i < Math.Clamp(storm.Settings.ScatterCount, 0, 16); i++)
				{
					var x = world.SharedRandom.Next(storm.Settings.OffsetsX.X, storm.Settings.OffsetsX.Y);
					var y = world.SharedRandom.Next(storm.Settings.OffsetsY.X, storm.Settings.OffsetsY.Y);
					StrikeCampaignLightning(storm, storm.Position + new WVec(x, y, 0));
				}
			}
		}
	}
}
