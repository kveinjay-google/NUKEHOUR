using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Network;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.World)]
	public sealed class Ra2EconomyRulesInfo : TraitInfo, ILobbyOptions, Requires<ResourceLayerInfo>
	{
		public readonly bool Visible = true;
		public readonly bool Locked = false;
		IEnumerable<LobbyOption> ILobbyOptions.LobbyOptions(MapPreview map)
		{
			var ids = new[] { "oil-income", "ore-regrowth", "gems-regrowth" };
			for (var i = 0; i < ids.Length; i++)
				yield return new LobbyOption(map, ids[i], ids[i] + ".label", ids[i] + ".description", Visible, 40 + i,
					Ra2EconomyRules.Rates.ToDictionary(r => r.ToString(CultureInfo.InvariantCulture), r => "economy-rate-" + r),
					i == 0 ? "200" : "130", Locked);
		}
		public override object Create(ActorInitializer init) => new Ra2EconomyRules(init.World.LobbyInfo.GlobalSettings);
	}

	// Only serialized match options affect the economy on every participant and replay.
	public sealed class Ra2EconomyRules : IResourceSeedRateModifier, IWorldLoaded, ITick, ISync
	{
		public static readonly int[] Rates = { 100, 130, 150, 200, 250, 300, 400 };
		public readonly int OilIncome;
		readonly int oreRate;
		readonly int gemsRate;
		readonly List<CPos[]> gemFields = new();
		IResourceLayer resources;
		[Sync] int gemClock = 2300;
		[Sync] int gemCursor;
		[Sync] bool scriptedGrowthEnabled = true;

		public Ra2EconomyRules(Session.Global settings)
		{
			OilIncome = ParseRate(settings.OptionOrDefault("oil-income", "200"), 200);
			oreRate = ParseRate(settings.OptionOrDefault("ore-regrowth", "130"), 130);
			gemsRate = ParseRate(settings.OptionOrDefault("gems-regrowth", "130"), 130);
		}

		public static int ParseRate(string value, int fallback) =>
			int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var rate) && Rates.Contains(rate) ? rate : fallback;
		public int ResourceRate(string type) => type switch
		{
			"Ore" => scriptedGrowthEnabled ? oreRate : 0,
			"Gems" => scriptedGrowthEnabled ? gemsRate : 0,
			_ => 100,
		};

		internal void SetScriptedGrowth(bool enabled) => scriptedGrowthEnabled = enabled;

		void IWorldLoaded.WorldLoaded(World world, WorldRenderer renderer)
		{
			resources = world.WorldActor.Trait<IResourceLayer>();
			// Connected original gem deposits each have one renewable source, never an entire-map scan per tick.
			// Original map cells also let a completely mined deposit recover without changing its mineral type.
			if (!world.WorldActor.Info.TraitInfo<ResourceLayerInfo>().ResourceTypes.TryGetValue("Gems", out var gemInfo))
				return;
			var index = gemInfo.ResourceIndex;
			var cells = world.Map.AllCells.Where(c => world.Map.Resources[c].Type == index).ToArray();
			var unseen = new HashSet<CPos>(cells);
			foreach (var cell in cells)
			{
				if (!unseen.Remove(cell))
					continue;
				var field = new List<CPos>();
				var queue = new Queue<CPos>();
				queue.Enqueue(cell);
				while (queue.Count > 0)
				{
					var current = queue.Dequeue();
					field.Add(current);
					foreach (var offset in CVec.Directions)
						if (unseen.Remove(current + offset))
							queue.Enqueue(current + offset);
				}
				gemFields.Add(field.ToArray());
			}
		}

		void ITick.Tick(Actor self)
		{
			if (!scriptedGrowthEnabled || resources == null || gemFields.Count == 0 || !ResourceSeedClock.Advance(ref gemClock, 23, gemsRate))
				return;
			foreach (var field in gemFields)
				for (var i = 0; i < field.Length; i++)
				{
					var cell = field[(int)(((long)gemCursor + i) % field.Length)];
					if (!resources.CanAddResource("Gems", cell))
						continue;
					resources.AddResource("Gems", cell);
					break;
				}
			gemCursor = gemCursor == int.MaxValue ? 0 : gemCursor + 1;
		}
	}

	public sealed class Ra2OilIncomeInfo : TraitInfo, Requires<CashTricklerInfo>
	{
		public override object Create(ActorInitializer init) => new Ra2OilIncome(init.Self);
	}

	public sealed class Ra2OilIncome : ICashTricklerModifier
	{
		readonly int rate;
		public Ra2OilIncome(Actor self) => rate = self.World.WorldActor.Trait<Ra2EconomyRules>().OilIncome;
		public int GetCashTricklerModifier() => rate;
	}
}
