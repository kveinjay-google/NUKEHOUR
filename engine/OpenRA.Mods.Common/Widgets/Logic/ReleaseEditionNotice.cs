namespace OpenRA.Mods.Common.Widgets.Logic
{
	static class ReleaseEditionNotice
	{
		public static bool BlockRestrictedMode()
		{
			if (!ReleaseEditionPolicy.RestrictedModes)
				return false;

			ConfirmationDialogs.ButtonPrompt(Game.ModData,
				"label-mode-not-open", "label-mode-not-open", onConfirm: () => { }, confirmText: "button-mode-not-open-ok");
			return true;
		}
	}
}
