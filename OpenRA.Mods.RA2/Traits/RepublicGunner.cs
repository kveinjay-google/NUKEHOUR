using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("The first passenger selects a Republic transport's weapon mode.")]
	public sealed class RepublicGunnerInfo : TraitInfo, Requires<CargoInfo>
	{
		[ActorReference(dictionaryReference: LintDictionaryReference.Keys)]
		public readonly Dictionary<string, string> PassengerConditions = new();

		[GrantedConditionReference]
		public IEnumerable<string> Conditions => PassengerConditions.Values;

		public override object Create(ActorInitializer init) => new RepublicGunner(this);
	}

	public sealed class RepublicGunner : INotifyPassengerEntered, INotifyPassengerExited
	{
		readonly RepublicGunnerInfo info;
		string condition;
		int token = Actor.InvalidConditionToken;

		public RepublicGunner(RepublicGunnerInfo info) { this.info = info; }

		void Update(Actor self)
		{
			var gunner = self.Trait<Cargo>().Passengers.FirstOrDefault();
			var next = gunner != null && info.PassengerConditions.TryGetValue(gunner.Info.Name, out var selected) ? selected : null;
			if (condition == next) return;
			if (token != Actor.InvalidConditionToken) token = self.RevokeCondition(token);
			condition = next;
			if (condition != null) token = self.GrantCondition(condition);
		}

		void INotifyPassengerEntered.OnPassengerEntered(Actor self, Actor passenger) => Update(self);
		void INotifyPassengerExited.OnPassengerExited(Actor self, Actor passenger) => Update(self);
	}
}
