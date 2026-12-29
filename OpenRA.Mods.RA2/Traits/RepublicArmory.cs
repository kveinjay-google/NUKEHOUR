using System;
using System.Collections.Generic;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Finite source armory charges used to train infantry to their maximum experience level.")]
	public sealed class RepublicArmoryInfo : TraitInfo, Requires<BuildingInfo>
	{
		public readonly int Charges = 6;
		public override object Create(ActorInitializer init) => new RepublicArmory(init.Self, this);
	}

	public sealed class RepublicArmory : ISync
	{
		readonly Actor self;
		[Sync] public int RemainingCharges { get; private set; }
		public RepublicArmory(Actor self, RepublicArmoryInfo info)
		{
			if (info.Charges < 0 || info.Charges > 64) throw new ArgumentOutOfRangeException(nameof(info.Charges), "Armory charges must be between zero and 64.");
			this.self = self;
			RemainingCharges = info.Charges;
		}
		public bool CanTrain(Actor trainee)
		{
			if (self.IsDead || !self.IsInWorld || trainee.IsDead || !trainee.IsInWorld || RemainingCharges <= 0 ||
				!(self.Owner == trainee.Owner || self.Owner.RelationshipWith(trainee.Owner) == PlayerRelationship.Ally)) return false;
			var experience = trainee.TraitOrDefault<GainsExperience>();
			return trainee.Info.HasTraitInfo<RepublicArmoryTrainingInfo>() && experience != null && experience.Level < experience.MaxLevel;
		}
		// Simulation orders and activities execute sequentially: validate and debit in the same callback.
		public bool TryTrain(Actor trainee)
		{
			if (!CanTrain(trainee)) return false;
			var experience = trainee.Trait<GainsExperience>();
			RemainingCharges--;
			experience.GiveLevels(experience.MaxLevel - experience.Level);
			return true;
		}
	}

	[Desc("Infantry may enter a friendly Republic armory and leave at maximum experience.")]
	public sealed class RepublicArmoryTrainingInfo : TraitInfo, Requires<GainsExperienceInfo>, Requires<IMoveInfo>
	{
		[CursorReference] public readonly string Cursor = "enter";
		[VoiceReference] public readonly string Voice = "Move";
		public override object Create(ActorInitializer init) => new RepublicArmoryTraining(this);
	}

	public sealed class RepublicArmoryTraining : IIssueOrder, IResolveOrder, IOrderVoice
	{
		readonly RepublicArmoryTrainingInfo info;
		public RepublicArmoryTraining(RepublicArmoryTrainingInfo info) { this.info = info; }
		public IEnumerable<IOrderTargeter> Orders { get { yield return new TrainingTargeter(info.Cursor); } }
		public Order IssueOrder(Actor self, IOrderTargeter order, in Target target, bool queued) => order.OrderID == "RepublicArmoryTrain" ? new Order(order.OrderID, self, target, queued) : null;
		public string VoicePhraseForOrder(Actor self, Order order) => order.OrderString == "RepublicArmoryTrain" ? info.Voice : null;
		public void ResolveOrder(Actor self, Order order)
		{
			if (order.OrderString != "RepublicArmoryTrain" || order.Target.Type != TargetType.Actor ||
				order.Target.Actor.TraitOrDefault<RepublicArmory>()?.CanTrain(self) != true) return;
			self.QueueActivity(order.Queued, new TrainAtArmory(self, order.Target));
			self.ShowTargetLines();
		}
		sealed class TrainingTargeter : UnitOrderTargeter
		{
			public TrainingTargeter(string cursor) : base("RepublicArmoryTrain", 6, cursor, false, true) { }
			public override bool CanTargetActor(Actor self, Actor target, TargetModifiers modifiers, ref string cursor) => target.TraitOrDefault<RepublicArmory>()?.CanTrain(self) == true;
			public override bool CanTargetFrozenActor(Actor self, FrozenActor target, TargetModifiers modifiers, ref string cursor) => false;
		}
		sealed class TrainAtArmory : Enter
		{
			public TrainAtArmory(Actor self, in Target target) : base(self, target, Color.Yellow) { }
			protected override bool TryStartEnter(Actor self, Actor targetActor)
			{
				if (targetActor.TraitOrDefault<RepublicArmory>()?.CanTrain(self) == true) return true;
				Cancel(self, true);
				return false;
			}
			protected override void OnEnterComplete(Actor self, Actor targetActor) => targetActor.TraitOrDefault<RepublicArmory>()?.TryTrain(self);
		}
	}
}
