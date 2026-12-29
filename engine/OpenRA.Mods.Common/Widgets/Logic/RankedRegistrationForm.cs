using System;
using System.Linq;
using System.Text;
using OpenRA.Support;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public static class RankedRegistrationForm
	{
		static bool Letter(char c) => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' ||
			c is >= '\u3400' and <= '\u4dbf' or >= '\u4e00' and <= '\u9fff' or >= '\uf900' and <= '\ufaff';

		public static string Validate(string username, string password, string confirmation)
		{
			var name = (username ?? "").Trim().Normalize(NormalizationForm.FormC);
			if (name.Length < 3 || name.Length > 24)
				return "label-ranked-error-username-length";
			if (!Letter(name[0]) || name.Any(c => !Letter(c) && !(c is >= '0' and <= '9') && c != '_'))
				return "label-ranked-error-username-format";
			if (password == null || password.Length < 12 || password.Length > 128)
				return "label-ranked-error-password-length";
			return password == confirmation ? null : "label-ranked-error-password-match";
		}

		public static string ValidateRecovery(string username, string code, string password, string confirmation)
		{
			if (string.IsNullOrWhiteSpace(username) || username.Trim().Length < 3 || username.Trim().Length > 96)
				return "label-ranked-error-username-length";
			if (string.IsNullOrWhiteSpace(code) || code.Trim().Length < 8 || code.Trim().Length > 64)
				return "label-ranked-error-recovery-code";
			if (password == null || password.Length < 12 || password.Length > 128)
				return "label-ranked-error-password-length";
			return password == confirmation ? null : "label-ranked-error-password-match";
		}

		public static void ApplyRecoveryEntryLayout(Widget content, bool phone)
		{
			var login = content.Get("LOGIN_BUTTON");
			var register = content.Get("REGISTER_BUTTON");
			var recovery = content.Get("RECOVER_BUTTON");
			var status = content.Get("STATUS");
			var username = content.Get("USERNAME");
			var password = content.Get("PASSWORD");
			var usernameLabel = content.Get("USERNAME_LABEL");
			var passwordLabel = content.Get("PASSWORD_LABEL");
			var back = content.Get("BACK_BUTTON").Bounds;

			var left = usernameLabel.Bounds.Left;
			var width = username.Bounds.Right - left;
			var gap = Math.Max(4, content.Bounds.Height / 60);
			var top = username.Bounds.Top;
			var available = back.Top - gap - top;
			var row = Math.Min(login.Bounds.Height, (available - 4 * gap) / 5);
			var labelWidth = width * (phone ? 24 : 30) / 100;
			var y = top;
			foreach (var (label, field) in new[] { (usernameLabel, username), (passwordLabel, password) })
			{
				label.Bounds = new WidgetBounds(left, y, labelWidth, row);
				field.Bounds = new WidgetBounds(left + labelWidth, y, width - labelWidth, row);
				y += row + gap;
			}

			status.Bounds = new WidgetBounds(left, y, width, row);
			y += row + gap;
			login.Bounds = new WidgetBounds(left, y, width, row);
			y += row + gap;
			var half = (width - gap) / 2;
			register.Bounds = new WidgetBounds(left, y, half, row);
			recovery.Bounds = new WidgetBounds(left + half + gap, y, width - half - gap, row);
		}

		public static void ApplyFieldTheme(Widget content, bool phone, bool tactical)
		{
			foreach (var id in new[] { "USERNAME", "PASSWORD", "CONFIRM_PASSWORD", "RECOVERY_CODE" })
				if (content.GetOrNull<TextFieldWidget>(id) is TextFieldWidget field)
					field.RankedPhoneMetalStyle = phone && !tactical;
		}

		public static void ApplyRecoveryLayout(Widget content, int minimumTarget)
		{
			var w = content.Bounds.Width;
			var h = content.Bounds.Height;
			var margin = w * 8 / 100;
			var width = w - 2 * margin;
			if (content.GetOrNull("RECOVERY_FRAME") is Widget frame)
				frame.Bounds = new WidgetBounds(w * 4 / 100, h * 12 / 100, w * 92 / 100, h * 80 / 100);
			content.Get("TITLE").Bounds = new WidgetBounds(margin, h * 15 / 100, width, h * 10 / 100);
			content.Get("STATUS").Bounds = new WidgetBounds(margin, h * 27 / 100, width, h * 15 / 100);
			content.Get("RECOVERY_CODES").Bounds = new WidgetBounds(margin, h * 44 / 100, width, h * 32 / 100);
			content.Get("RECOVERY_CONTINUE").Bounds = new WidgetBounds(margin, h * 80 / 100, width,
				Math.Max(minimumTarget, h * 9 / 100));
		}

		public static void ApplyWideLayout(Widget content, int minimumTarget)
		{
			var w = content.Bounds.Width;
			var h = content.Bounds.Height;
			var left = w * 7 / 100;
			var width = w * 86 / 100;
			var labelWidth = width * 25 / 100;
			var fieldHeight = Math.Max(minimumTarget, h * 10 / 100);
			var row = 0;
			foreach (var pair in new[] { ("USERNAME_LABEL", "USERNAME"), ("PASSWORD_LABEL", "PASSWORD"), ("CONFIRM_PASSWORD_LABEL", "CONFIRM_PASSWORD") })
			{
				var y = h * (30 + row * 16) / 100;
				content.Get(pair.Item1).Bounds = new WidgetBounds(left, y, labelWidth, fieldHeight);
				content.Get(pair.Item2).Bounds = new WidgetBounds(left + labelWidth, y, width - labelWidth, fieldHeight);
				row++;
			}

			content.Get("STATUS").Bounds = new WidgetBounds(left, h * 75 / 100, width, h * 8 / 100);
			var gap = Math.Max(8, w / 100);
			var half = (width - gap) / 2;
			content.Get("LOGIN_BUTTON").Bounds = new WidgetBounds(left, h * 86 / 100, half, fieldHeight);
			content.Get("REGISTER_BUTTON").Bounds = new WidgetBounds(left + half + gap, h * 86 / 100, width - half - gap, fieldHeight);
		}

		public static void ApplyLayout(Widget content, bool ios, IosScreenSnapshot snapshot)
		{
			var policy = IosMenuLayoutPolicy.Create(ios, snapshot);
			var w = content.Bounds.Width;
			var h = content.Bounds.Height;
			var left = w * (policy.IsPhone ? 5 : 54) / 100;
			var width = policy.IsPhone ? w * 90 / 100 : w * 93 / 100 - left;
			var height = Math.Max(policy.MinimumTarget, h * 9 / 100);
			var gap = policy.IsPhone ? Math.Max(3, h / 100) : Math.Max(6, h * 2 / 100);
			var y = policy.IsPhone ? Math.Max(policy.MinimumTarget + 12, h * 18 / 100) : h * 20 / 100;
			var labelWidth = width * (policy.IsPhone ? 42 : 28) / 100;
			foreach (var row in new[] { ("USERNAME_LABEL", "USERNAME"), ("PASSWORD_LABEL", "PASSWORD"), ("CONFIRM_PASSWORD_LABEL", "CONFIRM_PASSWORD") })
			{
				content.Get(row.Item1).Bounds = new WidgetBounds(left, y, labelWidth, height);
				var field = content.Get(row.Item2);
				field.Bounds = new WidgetBounds(left + labelWidth, y, width - labelWidth, height);
				if (field is TextFieldWidget text)
				{ text.RankedPhoneMetalStyle = policy.IsPhone; text.LeftMargin = 12; text.RightMargin = 12; }
				y += height + gap;
			}

			var statusHeight = Math.Max(24, h * 18 / 100);
			content.Get("STATUS").Bounds = new WidgetBounds(left, y, width, statusHeight);
			y += statusHeight + gap;
			var buttonGap = Math.Max(8, w / 100);
			var half = (width - buttonGap) / 2;
			content.Get("REGISTER_BUTTON").Bounds = new WidgetBounds(left, y, half, height);
			content.Get("LOGIN_BUTTON").Bounds = new WidgetBounds(left + half + buttonGap, y, width - half - buttonGap, height);
		}
	}
}
