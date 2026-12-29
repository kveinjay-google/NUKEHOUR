using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRA.Mods;

namespace OpenRA.Mods.RA2.Mods
{
	// Host-owned data grammar. Loading a compiled class never grants a package permission to use it.
	public static class Ra2ModProfileContract
	{
		static bool Text(string value) => value == null || (value.Length <= 4096 && !value.Any(char.IsControl));
		static bool Number(string value) => value == null || (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= -1000000 && n <= 1000000);
		static ModProfileNodeRule Scalar() => new(valueValidator: Text);
		static ModProfileNodeRule Fields(string names) => new(names.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToDictionary(x => x, _ => Scalar(), StringComparer.Ordinal));
		static ModProfileNodeRule Dictionary() => new(additionalChild: Scalar());
		static bool Resource(string value) => value == null || value.StartsWith("mod|content/", StringComparison.Ordinal) || value.StartsWith("base|", StringComparison.Ordinal) || value.StartsWith("retail|", StringComparison.Ordinal);

		public static ModProfilePolicy Create(ModData host, IEnumerable<string> newLocalTemplates = null)
		{
			var traits = new Dictionary<string, ModProfileNodeRule>(StringComparer.Ordinal) { ["Inherits"] = Scalar() };
			void Trait(string name, string fields, string dictionaries = "")
			{
				var type = host.ObjectCreator.FindType(name + "Info") ?? throw new InvalidOperationException("Missing data-contract trait: " + name);
				var nodes = fields.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToDictionary(x => x, _ => Scalar(), StringComparer.Ordinal);
				foreach (var field in dictionaries.Split(' ', StringSplitOptions.RemoveEmptyEntries)) nodes[field] = Dictionary();
				foreach (var field in new[] { "Speed", "HP", "Cost", "ShadowIndex", "InnerSupportRadius", "OuterSupportRadius", "BaseActorFacing" })
					if (nodes.ContainsKey(field)) nodes[field] = new ModProfileNodeRule(valueValidator: Number);
				if (nodes.ContainsKey("Filename")) nodes["Filename"] = new ModProfileNodeRule(valueValidator: Resource);
				traits.Add(name, new ModProfileNodeRule(nodes, compiledType: type));
			}
			Trait("Aircraft", "Speed", "");
			Trait("Armament", "Weapon", "");
			Trait("BaseBuilderBotModule", "BarracksTypes ConstructionYardTypes DefenseTypes NavalProductionTypes PowerTypes ProductionTypes RefineryTypes VehiclesFactoryTypes", "BuildingFractions BuildingLimits");
			Trait("Buildable", "Description Icon Prerequisites", "");
			Trait("CaptureManagerBotModule", "CapturingActorTypes", "");
			Trait("ChronoResourceDelivery", "Image", "");
			Trait("Faction", "Description InternalName Name RandomFactionMembers Side", "");
			Trait("FreeActor", "Actor", "");
			Trait("GainsExperience", "", "Conditions");
			Trait("HarvesterBotModule", "HarvesterTypes RefineryTypes", "");
			Trait("Health", "HP", "");
			Trait("McvManagerBotModule", "ConstructionYardTypes McvFactoryTypes McvTypes", "");
			Trait("Mobile", "Speed", "");
			Trait("PaletteFromFile", "Filename Name ShadowIndex", "");
			Trait("PlayerColorPalette", "BaseName BasePalette RemapIndex", "");
			Trait("ProvidesPrerequisite", "Factions Prerequisite", "");
			Trait("Rearmable", "RearmActors", "");
			Trait("RenderSprites", "Image PlayerPalette", "");
			Trait("RenderVoxels", "Image NormalsPalette PlayerPalette", "");
			Trait("SpawnActorOnDeath", "Actor", "");
			Trait("SquadManagerBotModule", "AirUnitsTypes ConstructionYardTypes ExcludeFromSquadsTypes NavalProductionTypes NavalUnitsTypes ProtectionTypes", "");
			Trait("StartingUnits", "BaseActor BaseActorFacing Class ClassName Factions InnerSupportRadius OuterSupportRadius SupportActors", "");
			Trait("Tooltip", "Name", "");
			Trait("Transforms", "IntoActor", "");
			Trait("UnitBuilderBotModule", "", "UnitLimits UnitsToBuild");
			Trait("Valued", "Cost", "");
			Trait("WithBuildingRepairDecoration", "", "");

			var weaponFields = new Dictionary<string, ModProfileNodeRule>(StringComparer.Ordinal)
			{
				["Inherits"] = Scalar(), ["ReloadDelay"] = new(valueValidator: Number), ["Range"] = Scalar(),
				["Burst"] = new(valueValidator: Number), ["BurstDelays"] = Scalar(),
				["Warhead"] = new(new Dictionary<string, ModProfileNodeRule> { ["Damage"] = new(valueValidator: Number), ["Versus"] = Dictionary() }, valueValidator: x => x == null || x == "SpreadDamage")
			};
			var sequenceFields = new Dictionary<string, ModProfileNodeRule>(StringComparer.Ordinal);
			foreach (var key in "Start Length Facings Tick Frames Offset ShadowStart ShadowZOffset ZOffset ZRamp UseClassicFacingFudge FlipX FlipY Scale Alpha BlendMode".Split(' ')) sequenceFields[key] = Scalar();
			sequenceFields["Filename"] = new ModProfileNodeRule(valueValidator: Resource);
			var sequences = new ModProfileNodeRule(new Dictionary<string, ModProfileNodeRule> { ["Inherits"] = Scalar() }, additionalChild: new ModProfileNodeRule(sequenceFields));
			var map = new Dictionary<string, ModProfileNodeRule>(StringComparer.Ordinal);
			foreach (var key in "MapFormat RequiresMod Title Author Tileset MapSize Bounds Visibility Categories".Split(' ')) map[key] = Scalar();
			map["Players"] = new(additionalChild: Fields("Name Faction NonCombatant OwnsWorld Playable Allies Enemies Color LockFaction LockColor LockSpawn LockTeam"));
			map["Actors"] = new(additionalChild: Fields("Owner Location Facing Health SubCell"));
			var categories = new Dictionary<string, ModProfileNodeRule>
			{
				["rules"] = new(additionalChild: new ModProfileNodeRule(traits)),
				["weapons"] = new(additionalChild: new ModProfileNodeRule(weaponFields)),
				["sequences"] = new(additionalChild: sequences),
				["modelSequences"] = new(additionalChild: new ModProfileNodeRule(additionalChild: new ModProfileNodeRule(valueValidator: Resource, voxelReference: true))),
				["voices"] = new(additionalChild: new ModProfileNodeRule(new Dictionary<string, ModProfileNodeRule> { ["Voices"] = Dictionary() })),
				["map"] = new(map)
			};
			var templates = "105mm 120mm 120mmx Comet aegis amcv apoc beag beaghusk carrier cmin dest dog dred e1 e2 engineer flakt fv gaairc gacnst gadept gapile gapill gapowr garefn gatech gaweap gaweat gayard ggi gtgcan harv htk htnk hyd lcrf mtnk nacnst nadept naflak nahand nalasr namisl napowr naradr narefn nasam natech naweap nayard sapc shad shadhusk smcv sref sub tesla tnkd v3 zep zephusk".Split(' ');
			return new ModProfilePolicy("nukehour-ra2-data-v1", host.RuntimeContract.Digest, "ra2-data-adapter-2",
				categories, new Dictionary<string, string>(), templates.Concat(newLocalTemplates ?? Array.Empty<string>()), type => GeneratedAotObjectRegistry.TryCreateBasic(type, out _));
		}
	}
}
