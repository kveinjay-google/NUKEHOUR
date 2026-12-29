namespace OpenRA.Mods.RA2.Missions
{
	// Local presentation timing only, at the campaign's 25 ticks/second.
	public sealed class RetailCampaignHandoffPolicy
	{
		int firstReady = -1;
		int lastNotice = -250;
		int lastCameraActivity = -125;

		public void NoteCameraActivity(int tick) => lastCameraActivity = tick;

		// 0: wait; 1: notify without moving the camera; 2: notify and focus.
		public int Observe(int tick, bool hasReady, bool cameraMoved, bool hasSelection)
		{
			if (cameraMoved) lastCameraActivity = tick;
			if (!hasReady) { firstReady = -1; return 0; }
			if (firstReady < 0) firstReady = tick;
			// A bounded two-second batch, with no more than one notice per ten
			// seconds. New arrivals never extend the batch indefinitely.
			if (tick - firstReady < 50 || tick - lastNotice < 250) return 0;
			firstReady = -1;
			lastNotice = tick;
			return !hasSelection && tick - lastCameraActivity >= 125 ? 2 : 1;
		}
	}
}
