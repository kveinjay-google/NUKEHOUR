#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Missions;
using OpenRA.Widgets;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
	/// <summary>
	/// Presents campaign-only mission messages in the dedicated upper HUD area.
	/// Other notification pools remain owned by the normal chat and transient displays.
	/// </summary>
	public sealed class RetailCampaignMissionNotificationsLogic : ChromeLogic, INotificationHandler<TextNotification>
	{
		readonly TextNotificationsDisplayWidget display;
		readonly LabelWidget overall;
		readonly LabelWidget current;
		readonly RetailCampaignRuntime runtime;
		string wrappedOverall = "";
		string wrappedCurrent = "";
		string previousOverall;
		string previousCurrent;
		int previousWidth;
		TextNotification lastLine;
		int repetitions;

		[ObjectCreator.UseCtor]
		public RetailCampaignMissionNotificationsLogic(Widget widget, World world)
		{
			display = widget.Get<TextNotificationsDisplayWidget>("MISSION_NOTIFICATIONS_DISPLAY");
			runtime = world.WorldActor.TraitOrDefault<RetailCampaignRuntime>();
			overall = widget.Get<LabelWidget>("CAMPAIGN_OVERALL_OBJECTIVE");
			current = widget.Get<LabelWidget>("CAMPAIGN_CURRENT_TASK");
			overall.IsVisible = current.IsVisible = () => runtime?.HasCampaignGuidance == true;
			overall.GetText = () => wrappedOverall;
			current.GetText = () => wrappedCurrent;
		}

		public override void Tick()
		{
			var a = runtime?.HasCampaignGuidance == true
				? FluentProvider.GetMessage("campaign-guidance-overall", "text", runtime.CampaignOverallObjective) : "";
			var b = runtime?.HasCampaignGuidance == true
				? FluentProvider.GetMessage("campaign-guidance-current", "text", runtime.CampaignCurrentTask) : "";
			if (a == previousOverall && b == previousCurrent && previousWidth == overall.Bounds.Width) return;
			previousOverall = a;
			previousCurrent = b;
			previousWidth = overall.Bounds.Width;
			wrappedOverall = Wrap(a, overall);
			wrappedCurrent = Wrap(b, current);
			overall.Bounds.Height = current.Bounds.Height = 0;
			if (!string.IsNullOrEmpty(a)) overall.IncreaseHeightToFitCurrentText();
			if (!string.IsNullOrEmpty(b)) current.IncreaseHeightToFitCurrentText();
			current.Bounds.Y = overall.Bounds.Bottom + 4;
			display.Bounds.Y = string.IsNullOrEmpty(a) ? 0 : current.Bounds.Bottom + 8;
		}

		static string Wrap(string text, LabelWidget label)
		{
			var font = Game.Renderer.Fonts[label.Font];
			return RetailCampaignTextLayout.WrapLongLines(
				WidgetUtils.WrapText(text, label.Bounds.Width, font), label.Bounds.Width, s => font.Measure(s).X);
		}

		void INotificationHandler<TextNotification>.Handle(TextNotification notification)
		{
			if (notification.Pool != TextNotificationPool.Mission)
				return;

			var lineToDisplay = notification;
			if (display.Children.Count > 0 && notification.CanIncrementOnDuplicate() && notification == lastLine)
			{
				repetitions++;
				lineToDisplay = new TextNotification(
					notification.Pool,
					notification.ClientId,
					notification.Prefix,
					$"{notification.Text} ({repetitions + 1})",
					notification.PrefixColor,
					notification.TextColor);

				display.RemoveMostRecentNotification();
			}
			else
				repetitions = 0;

			lastLine = notification;
			display.AddNotification(lineToDisplay);
		}
	}
}
