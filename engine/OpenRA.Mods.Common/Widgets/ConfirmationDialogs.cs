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

using System;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	public static class ConfirmationDialogs
	{
		public static void ButtonPrompt(
			ModData modData,
			string title,
			string text,
			object[] titleArguments = null,
			object[] textArguments = null,
			Action onConfirm = null,
			string confirmText = null,
			Action onCancel = null,
			string cancelText = null,
			Action onOther = null,
			string otherText = null,
			bool hideTitle = false)
		{
			var promptName = onOther != null ? "THREEBUTTON_PROMPT" : "TWOBUTTON_PROMPT";
			var prompt = Ui.OpenWindow(promptName);
			var confirmButton = prompt.GetOrNull<ButtonWidget>("CONFIRM_BUTTON");
			var cancelButton = prompt.GetOrNull<ButtonWidget>("CANCEL_BUTTON");
			var otherButton = prompt.GetOrNull<ButtonWidget>("OTHER_BUTTON");

			var titleMessage = FluentProvider.GetMessage(title, titleArguments);
			var titleLabel = prompt.Get<LabelWidget>("PROMPT_TITLE");
			titleLabel.Visible = !hideTitle;
			titleLabel.GetText = () => titleMessage;

			var headerTemplate = prompt.Get<LabelWidget>("PROMPT_TEXT");
			var textMessage = FluentProvider.GetMessage(text, textArguments);
			var headerLines = textMessage.Split('\n');
			var headerHeight = 0;
			foreach (var l in headerLines)
			{
				var line = (LabelWidget)headerTemplate.Clone();
				line.GetText = () => l;
				line.Bounds.Y += headerHeight;
				prompt.AddChild(line);

				headerHeight += headerTemplate.Bounds.Height;
			}

			prompt.Bounds.Height += headerHeight;
			prompt.Bounds.Y -= headerHeight / 2;

			if (onConfirm != null && confirmButton != null)
			{
				confirmButton.Visible = true;
				confirmButton.Bounds.Y += headerHeight;
				confirmButton.OnClick = () =>
				{
					Ui.CloseWindow();
					onConfirm();
				};

				if (!string.IsNullOrEmpty(confirmText))
				{
					var confirmTextMessage = FluentProvider.GetMessage(confirmText);
					confirmButton.GetText = () => confirmTextMessage;
				}
			}

			if (onCancel != null && cancelButton != null)
			{
				cancelButton.Visible = true;
				cancelButton.Bounds.Y += headerHeight;
				cancelButton.OnClick = () =>
				{
					Ui.CloseWindow();
					onCancel();
				};

				if (!string.IsNullOrEmpty(cancelText))
				{
					var cancelTextMessage = FluentProvider.GetMessage(cancelText);
					cancelButton.GetText = () => cancelTextMessage;
				}
			}

			if (onOther != null && otherButton != null)
			{
				otherButton.Visible = true;
				otherButton.Bounds.Y += headerHeight;
				otherButton.OnClick = onOther;

				if (!string.IsNullOrEmpty(otherText))
				{
					var otherTextMessage = FluentProvider.GetMessage(otherText);
					otherButton.GetText = () => otherTextMessage;
				}
			}

			if (title == "dialog-save-error-title" && prompt is ConfirmationPromptWidget savePrompt)
			{
				savePrompt.SaveArchiveStyle = true;
				foreach (var child in prompt.Children)
					if (child is ButtonWidget button)
						button.Background = "cc-save-face-neutral";
			}

			IosTouchDialogLogic.Relayout(prompt);
		}

		public static void TextInputPrompt(ModData modData,
			string title, string prompt, string initialText,
			Action<string> onAccept, Action onCancel = null,
			string acceptText = null, string cancelText = null,
			Func<string, bool> inputValidator = null, bool password = false, string roomName = null, string roomError = null, string promptTemplate = null, Widget modalParent = null)
		{
			var template = roomName != null ? "ROOM_PASSWORD_PROMPT" : promptTemplate ?? "TEXT_INPUT_PROMPT";
			ReplayArchiveModalWidget overlay = null;
			if (modalParent != null)
			{
				overlay = new ReplayArchiveModalWidget
				{
					Bounds = new WidgetBounds(-modalParent.RenderOrigin.X, -modalParent.RenderOrigin.Y,
						Game.Renderer.Resolution.Width, Game.Renderer.Resolution.Height)
				};
				modalParent.AddChild(overlay);
			}

			var panel = overlay == null ? Ui.OpenWindow(template) : Ui.LoadWidget(template, overlay, new WidgetArgs());
			void ClosePrompt()
			{
				panel.Get<TextFieldWidget>("INPUT_TEXT").YieldKeyboardFocus();
				if (overlay == null)
					Ui.CloseWindow();
				else
					modalParent.RemoveChild(overlay);
			}
			if (roomName != null)
			{
				var roomLabel = panel.Get<LabelWidget>("ROOM_NAME");
				roomLabel.GetText = () => WidgetUtils.TruncateText(roomName, Math.Max(1, roomLabel.Bounds.Width), Game.Renderer.Fonts[roomLabel.Font]);
				panel.Get<LabelWidget>("PASSWORD_ERROR").GetText = () => roomError ?? "";
				panel.Get<LabelWidget>("PASSWORD_ERROR").IsVisible = () => !string.IsNullOrEmpty(roomError);
			}
			Func<bool> doValidate = null;
			ButtonWidget acceptButton = null, cancelButton = null;

			var titleMessage = FluentProvider.GetMessage(title);
			panel.Get<LabelWidget>("PROMPT_TITLE").GetText = () => titleMessage;

			var promptMessage = FluentProvider.GetMessage(prompt);
			panel.Get<LabelWidget>("PROMPT_TEXT").GetText = () => promptMessage;

			var input = panel.Get<TextFieldWidget>("INPUT_TEXT");
			if (password)
			{
				var parent = input.Parent;
				var masked = new PasswordFieldWidget(input) { Background = input.Background };
				parent.RemoveChild(input);
				parent.AddChild(masked);
				input = masked;
			}
			var isValid = false;
			input.Text = initialText;
			input.IsValid = () => isValid;
			input.OnEnterKey = _ =>
			{
				if (acceptButton.IsDisabled())
					return false;

				acceptButton.OnClick();
				return true;
			};
			input.OnEscKey = _ =>
			{
				if (cancelButton.IsDisabled())
					return false;

				cancelButton.OnClick();
				return true;
			};
			input.TakeKeyboardFocus();
			if (promptTemplate is "SAVE_RENAME_PROMPT" or "MATCH_OPTIONS_PEACE_PROMPT")
				Ui.RequestSystemTextInput(input);
			input.CursorPosition = input.Text.Length;
			input.OnTextEdited = () => doValidate();

			acceptButton = panel.Get<ButtonWidget>("ACCEPT_BUTTON");
			if (!string.IsNullOrEmpty(acceptText))
			{
				var acceptTextMessage = FluentProvider.GetMessage(acceptText);
				acceptButton.GetText = () => acceptTextMessage;
			}

			acceptButton.OnClick = () =>
			{
				if (!doValidate())
					return;

				ClosePrompt();
				onAccept(input.Text);
			};

			cancelButton = panel.Get<ButtonWidget>("CANCEL_BUTTON");
			if (!string.IsNullOrEmpty(cancelText))
			{
				var cancelTextMessage = FluentProvider.GetMessage(cancelText);
				cancelButton.GetText = () => cancelTextMessage;
			}

			cancelButton.OnClick = () =>
			{
				ClosePrompt();
				onCancel?.Invoke();
			};

			if (overlay != null)
				overlay.OnDismiss = cancelButton.OnClick;

			doValidate = () =>
			{
				if (inputValidator == null)
					return true;

				isValid = inputValidator(input.Text);
				if (isValid)
				{
					acceptButton.Disabled = false;
					return true;
				}

				acceptButton.Disabled = true;
				return false;
			};

			doValidate();
			if (roomName == null)
				IosTouchDialogLogic.Relayout(panel);
		}
	}
}
