using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Plays retail movement effects independently of selection and orders.")]
	public class RetailMovementSoundsInfo : ConditionalTraitInfo, Requires<IMoveInfo>
	{
		public readonly string[] RandomStartSounds = System.Array.Empty<string>();
		public readonly string[] StartSounds = System.Array.Empty<string>();
		public readonly string[] LoopSounds = System.Array.Empty<string>();
		public readonly string[] StopSounds = System.Array.Empty<string>();
		public readonly float Volume = 1f;
		public readonly int StartDelayMilliseconds = 0;
		public readonly MovementType ValidMovementTypes = MovementType.Horizontal | MovementType.Vertical;

		public override object Create(ActorInitializer init) => new RetailMovementSounds(init, this);
	}

	public class RetailMovementSounds : ConditionalTrait<RetailMovementSoundsInfo>, ITickRender,
		INotifyRemovedFromWorld, INotifyKilled, INotifyActorDisposing
	{
		readonly IMove movement;
		ISound sound;
		bool moving;
		int startIndex;
		long nextSoundAt;

		public RetailMovementSounds(ActorInitializer init, RetailMovementSoundsInfo info) : base(info)
		{
			movement = init.Self.Trait<IMove>();
		}

		void ITickRender.TickRender(WorldRenderer wr, Actor self)
		{
			// Presentation state and randomness must never affect synchronized movement.
			if (IsTraitDisabled || self.IsDead || !self.IsInWorld ||
				!self.CanBeViewedByPlayer(self.World.RenderPlayer))
			{
				Stop();
				moving = false;
				return;
			}

			var nowMoving = (movement.CurrentMovementTypes & Info.ValidMovementTypes) != 0;
			if (nowMoving != moving)
			{
				Stop();
				moving = nowMoving;
				startIndex = 0;
				nextSoundAt = System.Environment.TickCount64 + (Info.StartDelayMilliseconds > 0 ?
					Game.CosmeticRandom.Next(Info.StartDelayMilliseconds + 1) : 0);
				if (!moving)
					sound = Play(self, Info.StopSounds.RandomOrDefault(Game.CosmeticRandom));
			}

			if (sound != null && !sound.Complete)
			{
				sound.SetPosition(self.CenterPosition);
				return;
			}

			if (!moving || System.Environment.TickCount64 < nextSoundAt)
				return;

			string file;
			if (startIndex == 0 && Info.RandomStartSounds.Length > 0)
			{
				file = Info.RandomStartSounds.RandomOrDefault(Game.CosmeticRandom);
				startIndex++;
			}
			else
				file = startIndex < Info.StartSounds.Length ? Info.StartSounds[startIndex++] :
					Info.LoopSounds.RandomOrDefault(Game.CosmeticRandom);
			sound = Play(self, file);
			// Missing optional retail audio must not cause a retry every tick.
			if (sound == null)
				nextSoundAt = System.Environment.TickCount64 + 1000;
		}

		ISound Play(Actor self, string file) => string.IsNullOrEmpty(file) ? null :
			Game.Sound.Play(SoundType.World, file, self.CenterPosition, Info.Volume);

		void Stop()
		{
			if (sound != null)
				Game.Sound.StopSound(sound);
			sound = null;
		}

		protected override void TraitDisabled(Actor self) { Stop(); moving = false; }
		void INotifyRemovedFromWorld.RemovedFromWorld(Actor self) { Stop(); moving = false; }
		void INotifyActorDisposing.Disposing(Actor self) { Stop(); moving = false; }
		void INotifyKilled.Killed(Actor self, AttackInfo attackInfo) { Stop(); moving = false; }
	}
}
