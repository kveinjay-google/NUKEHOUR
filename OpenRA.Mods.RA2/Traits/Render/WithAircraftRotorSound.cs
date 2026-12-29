using System;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Plays retail helicopter rotor attack, random loop segments, and decay. Cosmetic only.")]
	public sealed class WithAircraftRotorSoundInfo : ConditionalTraitInfo, Requires<AircraftInfo>
	{
		public readonly string StartSound = "vcholo1a.wav";
		public readonly string[] LoopSounds = { "vcholo2a.wav", "vcholo2b.wav", "vcholo2c.wav" };
		public readonly string StopSound = "vcholo3a.wav";
		public readonly float Volume = 0.45f;
		public override object Create(ActorInitializer init) => new WithAircraftRotorSound(this);
	}

	public sealed class WithAircraftRotorSound : ConditionalTrait<WithAircraftRotorSoundInfo>, ITickRender, INotifyRemovedFromWorld, INotifyActorDisposing
	{
		readonly AircraftRotorAudio audio;
		public WithAircraftRotorSound(WithAircraftRotorSoundInfo info) : base(info)
		{
			audio = new AircraftRotorAudio(info.StartSound, () => info.LoopSounds.RandomOrDefault(Game.CosmeticRandom), info.StopSound,
				(clip, pos) => Game.Sound.Play(SoundType.World, clip, pos, info.Volume), sound => Game.Sound.StopSound(sound));
		}

		// Render time and cosmetic RNG must never influence World.Tick or SharedRandom.
		void ITickRender.TickRender(WorldRenderer wr, Actor self)
		{
			var visible = !self.World.FogObscures(self) && !self.World.ShroudObscures(self.CenterPosition);
			audio.Update(!IsTraitDisabled && !self.IsDead, self.CenterPosition, visible);
		}

		void INotifyRemovedFromWorld.RemovedFromWorld(Actor self) => audio.Dispose();
		void INotifyActorDisposing.Disposing(Actor self) => audio.Dispose();
	}

	// One active sound per actor, no PCM copies, no simulation-clock or RNG dependency.
	public sealed class AircraftRotorAudio : IDisposable
	{
		readonly string start, decay;
		readonly Func<string> loop;
		readonly Func<string, WPos, ISound> play;
		readonly Action<ISound> stop;
		ISound current;
		bool enabled, disposed, unavailable;

		public AircraftRotorAudio(string start, Func<string> loop, string decay, Func<string, WPos, ISound> play, Action<ISound> stop)
		{
			this.start = start; this.loop = loop; this.decay = decay; this.play = play; this.stop = stop;
		}

		public void Update(bool active, WPos position, bool audible = true)
		{
			if (disposed) return;
			// Do not reveal a hidden actor by playing its decay at its current position.
			if (!audible) { Stop(); enabled = false; unavailable = false; return; }
			if (active != enabled)
			{
				var hadSound = current != null;
				Stop(); enabled = active; unavailable = false;
				if (active || hadSound)
					current = play(active ? start : decay, position);
				unavailable = current == null;
			}
			else if (active && !unavailable && current?.Complete == true)
			{
				current = play(loop(), position);
				unavailable = current == null;
			}
			current?.SetPosition(position);
		}

		void Stop()
		{
			if (current != null) stop(current);
			current = null;
		}

		public void Dispose() { Stop(); disposed = true; }
	}
}
