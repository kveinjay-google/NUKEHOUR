#region Copyright & License Information
/* Copyright (c) The OpenRA Developers and Contributors. GPL version 3 or later. */
#endregion

using System.Globalization;
using OpenRA.Network;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public static class LatencyText
	{
		public static string Format(LatencyReading reading) => reading.State switch
		{
			LatencyState.Available => reading.Milliseconds.ToString(CultureInfo.InvariantCulture) + " ms",
			LatencyState.Pending => FluentProvider.GetMessage("label-latency-pending"),
			LatencyState.Stale => FluentProvider.GetMessage("label-latency-stale"),
			LatencyState.Hidden => string.Empty,
			_ => FluentProvider.GetMessage("label-latency-unavailable"),
		};
	}
}
