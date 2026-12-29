using System;

namespace OpenRA.Mods.RA2.Missions
{
	// A looped sound event can contain several separate samples and a pause between them.
	internal sealed class Ra2WaypointAudioPlayback
	{
		readonly string[] samples;
		readonly bool playAll;
		readonly bool random;
		readonly int minimumDelay;
		readonly int maximumDelay;
		int nextSample;
		long nextPlaybackAt;

		public float Volume { get; }
		public string Cue { get; }

		public ISound Current { get; private set; }

		public Ra2WaypointAudioPlayback(string[] samples, bool playAll, bool random, int minimumDelay, int maximumDelay, float volume = 1f, string cue = null)
		{
			this.samples = samples;
			this.playAll = playAll;
			this.random = random;
			this.minimumDelay = minimumDelay;
			this.maximumDelay = maximumDelay;
			Volume = volume;
			Cue = cue;
		}

		public bool Advance(long milliseconds, Func<string, ISound> play)
		{
			if (Current != null)
			{
				if (!Current.Complete)
					return true;

				Current = null;
				nextPlaybackAt = milliseconds + (minimumDelay == maximumDelay
					? minimumDelay : Game.CosmeticRandom.Next(minimumDelay, maximumDelay + 1));
			}

			if (milliseconds < nextPlaybackAt)
				return true;

			for (var attempt = 0; attempt < samples.Length; attempt++)
			{
				if (playAll && random && nextSample == 0)
					for (var i = samples.Length - 1; i > 0; i--)
					{
						var j = Game.CosmeticRandom.Next(i + 1);
						(samples[i], samples[j]) = (samples[j], samples[i]);
					}

				var index = random && !playAll ? Game.CosmeticRandom.Next(samples.Length) : nextSample;
				nextSample = (nextSample + 1) % samples.Length;
				Current = play(samples[index]);
				if (Current != null)
					return true;
			}

			return false;
		}
	}
}
