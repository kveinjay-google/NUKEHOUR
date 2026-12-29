using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Plays an aircraft's ground deployment animation without a construction animation on spawn.")]
	public sealed class WithAircraftDeployAnimationInfo : TraitInfo, Requires<WithSpriteBodyInfo>
	{
		[SequenceReference] public readonly string Sequence = "deploy";
		public readonly string Body = "deployment";
		[GrantedConditionReference] public readonly string Condition = "deploy-animation";
		public override object Create(ActorInitializer init) => new WithAircraftDeployAnimation(init.Self, this);
	}

	public sealed class WithAircraftDeployAnimation : INotifyDeployTriggered
	{
		readonly WithAircraftDeployAnimationInfo info;
		readonly WithSpriteBody body;
		int token = Actor.InvalidConditionToken;

		public WithAircraftDeployAnimation(Actor self, WithAircraftDeployAnimationInfo info)
		{
			this.info = info;
			body = self.TraitsImplementing<WithSpriteBody>().Single(b => b.Info.Name == info.Body);
		}

		void Play(Actor self, bool deploy, bool skip)
		{
			void Finish()
			{
				if (self.Disposed || self.IsDead)
					return;
				if (token != Actor.InvalidConditionToken)
					token = self.RevokeCondition(token);
				foreach (var notify in self.TraitsImplementing<INotifyDeployComplete>())
					if (deploy) notify.FinishedDeploy(self); else notify.FinishedUndeploy(self);
			}

			if (skip) { Finish(); return; }
			token = self.GrantCondition(info.Condition);
			if (deploy)
				body.PlayCustomAnimation(self, info.Sequence, () => self.World.AddFrameEndTask(w => Finish()));
			else
				body.PlayCustomAnimationBackwards(self, info.Sequence, () => self.World.AddFrameEndTask(w => Finish()));
		}

		void INotifyDeployTriggered.Deploy(Actor self, bool skipMakeAnim) => Play(self, true, skipMakeAnim);
		void INotifyDeployTriggered.Undeploy(Actor self, bool skipMakeAnim) => Play(self, false, skipMakeAnim);
	}
}
