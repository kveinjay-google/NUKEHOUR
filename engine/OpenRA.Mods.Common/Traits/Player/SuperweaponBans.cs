using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRA.Network;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Synchronized room restrictions on construction of individual superweapon types.")]
	public sealed class SuperweaponBansInfo : TraitInfo, ILobbyOptions, ITechTreePrerequisiteInfo
	{
		public const string OptionId = "superweapon-bans";
		public static readonly string[] Categories = { "nuclear", "weather", "psychic", "genetic", "chrono", "iron" };
		public static readonly string[] ActorNames = { "namisl", "gaweat", "yappet", "yagntc", "gacsph", "nairon" };
		public static bool CategoryAvailable(int index, string modeId) => index >= 0 && index < Categories.Length
			&& (modeId != "republic" || Categories[index] is not ("psychic" or "genetic"));
		public static int Parse(string value) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var mask)
			&& mask >= 0 && mask < 64 ? mask : 0;
		public static IEnumerable<string> PrerequisitesFor(int mask) => Categories
			.Where((category, index) => (mask & (1 << index)) != 0).Select(category => "superweapon-ban." + category);

		IEnumerable<LobbyOption> ILobbyOptions.LobbyOptions(MapPreview map)
		{
			// Enumerate the complete bounded domain so normal server option validation applies.
			var values = Enumerable.Range(0, 64).ToDictionary(mask => mask.ToString(CultureInfo.InvariantCulture),
				mask => "superweapon-bans-count-" + PrerequisitesFor(mask).Count());
			yield return new LobbyOption(map, OptionId, "superweapon-bans-label", "superweapon-bans-description",
				true, 6, values, "0", false);
		}

		IEnumerable<string> ITechTreePrerequisiteInfo.Prerequisites(ActorInfo info) => PrerequisitesFor(63);
		public override object Create(ActorInitializer init) => new SuperweaponBans(init.World.LobbyInfo.GlobalSettings);
	}

	public sealed class SuperweaponBans : ITechTreePrerequisite
	{
		readonly string[] prerequisites;
		public SuperweaponBans(Session.Global settings)
		{
			prerequisites = SuperweaponBansInfo.PrerequisitesFor(
				SuperweaponBansInfo.Parse(settings.OptionOrDefault(SuperweaponBansInfo.OptionId, "0"))).ToArray();
		}

		public IEnumerable<string> ProvidesPrerequisites => prerequisites;
	}
}
