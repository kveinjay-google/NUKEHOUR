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
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Lint;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Support;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	public class ProductionIcon
	{
		public ActorInfo Actor;
		public IProductionPaletteAction Action;
		public bool FullCell;
		public (int LineHeight, int Rows, int ArtworkRows) Layout;
		public ProductionIconPresentation.ArtworkPlan Artwork;
		public string IconCaption;
		public string SecondLine;
		public SpriteFont CaptionFont;
		public float CaptionExtentPixels;
		public string Price;
		public int Cost;
		public string Name;
		public HotkeyReference Hotkey;
		public Sprite Sprite;
		public PaletteReference Palette;
		public PaletteReference IconClockPalette;
		public PaletteReference IconDarkenPalette;
		public float2 Pos;
		public List<ProductionItem> Queued;
		public ProductionQueue ProductionQueue;
	}

	public static class ProductionPaletteMergePolicy
	{
		public static (TItem Item, TQueue Queue)[] MergeDistinct<TQueue, TItem>(
			IEnumerable<TQueue> queues,
			Func<TQueue, IEnumerable<TItem>> items,
			Func<TItem, string> key,
			Func<TItem, int> order)
		{
			var seen = new HashSet<string>(StringComparer.Ordinal);
			var merged = new List<(TItem Item, TQueue Queue)>();
			foreach (var queue in queues)
				foreach (var item in items(queue).OrderBy(order))
					if (seen.Add(key(item)))
						merged.Add((item, queue));

			return merged.ToArray();
		}
	}

	public class ProductionPaletteWidget : Widget, IWidgetTouchGestureTarget
	{
		public enum ReadyTextStyleOptions { Solid, AlternatingColor, Blinking }
		public readonly ReadyTextStyleOptions ReadyTextStyle = ReadyTextStyleOptions.AlternatingColor;
		public readonly Color TextColor = Color.White;
		public readonly Color ReadyTextAltColor = Color.Gold;
		public int Columns = 3;
		public int2 IconSize = new(64, 48);
		public int2 IconMargin = int2.Zero;
		public readonly int2 IconSpriteOffset = int2.Zero;
		public readonly int SwipeThreshold = 36;
		public readonly int TapSlop = 12;
		public readonly int TouchScrollStep = 24;

		public readonly float2 QueuedOffset = new(4, 2);
		public readonly TextAlign QueuedTextAlign = TextAlign.Left;

		public readonly string ClickSound = ChromeMetrics.Get<string>("ClickSound");
		public readonly string ClickDisabledSound = ChromeMetrics.Get<string>("ClickDisabledSound");
		public readonly string TooltipContainer;
		public readonly string TooltipTemplate = "PRODUCTION_TOOLTIP";

		// Note: LinterHotkeyNames assumes that these are disabled by default
		public readonly string HotkeyPrefix = null;
		public readonly int HotkeyCount = 0;
		public readonly HotkeyReference SelectProductionBuildingHotkey = new();

		public readonly string ClockAnimation = "clock";
		public readonly string ClockSequence = "idle";
		public readonly string ClockPalette = "chrome";

		public readonly string NotBuildableAnimation = "clock";
		public readonly string NotBuildableSequence = "idle";
		public readonly string NotBuildablePalette = "chrome";

		public readonly string OverlayFont = "TinyBold";
		public readonly string SymbolsFont = "Symbols";

		public readonly bool DrawTime = true;

		[FluentReference]
		public string ReadyText = "";

		[FluentReference]
		public string HoldText = "";

		public readonly string InfiniteSymbol = "\u221E";

		public int DisplayedIconCount { get; private set; }
		public int TotalIconCount { get; private set; }
		public int BuildCountMultiplier { get; set; } = 1;

		readonly Dictionary<string, (long Start, long End)> scriptedCameoFlashes = new(StringComparer.Ordinal);

		public void FlashCameo(string actorType, int duration)
		{
			if (duration <= 0)
				return;

			var tick = (long)World.WorldTick;
			scriptedCameoFlashes[actorType] = (tick, tick + duration);
		}

		bool ShouldFlashCameo(string actorType)
		{
			if (!scriptedCameoFlashes.TryGetValue(actorType, out var flash))
				return false;

			if (World.WorldTick < flash.Start || World.WorldTick >= flash.End)
			{
				scriptedCameoFlashes.Remove(actorType);
				return false;
			}

			return (World.WorldTick - flash.Start) % 8 < 4;
		}
		public event Action<int, int> OnIconCountChanged = (a, b) => { };
		public Func<ProductionSwipeDirection, bool> OnSwipeProductionType = direction => false;

		public ProductionIcon TooltipIcon { get; private set; }
		public Func<ProductionIcon> GetTooltipIcon;
		public readonly World World;
		readonly ModData modData;
		readonly OrderManager orderManager;
		readonly HashSet<string> buildableNames = new(StringComparer.Ordinal);

		public int MinimumRows = 4;
		public int MaximumRows = int.MaxValue;

		public int IconRowOffset = 0;
		public int MaxIconRowOffset = int.MaxValue;

		readonly Lazy<TooltipContainerWidget> tooltipContainer;
		ProductionQueue currentQueue;
		List<ProductionQueue> currentQueues = new();
		HotkeyReference[] hotkeys;

		public ProductionQueue CurrentQueue
		{
			get => currentQueue;
			set => SetCurrentQueues(value == null ? Array.Empty<ProductionQueue>() : new[] { value });
		}

		public IReadOnlyList<ProductionQueue> CurrentQueues => currentQueues;

		public void SetCurrentQueues(IEnumerable<ProductionQueue> queues)
		{
			currentQueues = queues?.Where(queue => queue != null).Distinct().ToList() ?? new List<ProductionQueue>();
			if (selectedTouchQueue != null && !currentQueues.Contains(selectedTouchQueue))
			{
				selectedTouchQueue = null;
				selectedTouchItem = null;
			}
			currentQueue = currentQueues.FirstOrDefault();
			if (currentQueue != null)
				UpdateCachedProductionIconOverlays();

			RefreshIcons();
		}

		static bool UsesProductionTouch => Platform.IsIOS || OperatingSystem.IsAndroid();

		public override Rectangle EventBounds
		{
			get
			{
				if (!UsesProductionTouch)
					return eventBounds;

				var rb = RenderBounds;
				return new Rectangle(rb.X, rb.Y,
					Columns * (IconSize.X + IconMargin.X) - IconMargin.X,
					MaximumRows * (IconSize.Y + IconMargin.Y) - IconMargin.Y);
			}
		}

		Dictionary<Rectangle, ProductionIcon> icons = new();
		Animation cantBuild;
		Animation clock;
		Rectangle eventBounds = Rectangle.Empty;

		readonly WorldRenderer worldRenderer;

		readonly Dictionary<string, float> artworkFractions;
		readonly Dictionary<(Sprite, int), Sprite> artwork = new();
		readonly Dictionary<(Sprite, int), (Sprite Body, Sprite Foot)> foregroundStrips = new();
		readonly Dictionary<(Sprite, bool, int, int), (Sprite First, Sprite Middle, Sprite Last)> pictureStrips = new();
		SpriteFont overlayFont, symbolFont, compactFont;
		float2 iconOffset, infiniteOffset;

		Player cachedQueueOwner;
		IProductionIconOverlay[] pios;
		int2? touchStart;
		ProductionIcon touchIcon;
		MouseButton touchButton;
		Modifiers touchModifiers;
		bool touchExceededTapSlop;
		ProductionSwipeAxis touchAxis;
		int touchAppliedRowOffset;
		bool touchScrolledRows;
		bool touchSingleColumnSwipeApplied;
		ProductionQueue selectedTouchQueue;
		string selectedTouchItem;
		ProductionQueue touchOriginQueue;
		string touchOriginItem;
		bool gridLayoutChanged;
		int backgroundFillHeight;
		int EffectiveTouchScrollStep => Math.Max(TouchScrollStep, IconSize.Y / 3);

		[CustomLintableHotkeyNames]
		public static IEnumerable<string> LinterHotkeyNames(MiniYamlNode widgetNode, Action<string> emitError)
		{
			var prefix = "";
			var prefixNode = widgetNode.Value.NodeWithKeyOrDefault("HotkeyPrefix");
			if (prefixNode != null)
				prefix = prefixNode.Value.Value;

			var count = 0;
			var countNode = widgetNode.Value.NodeWithKeyOrDefault("HotkeyCount");
			if (countNode != null)
				count = FieldLoader.GetValue<int>("HotkeyCount", countNode.Value.Value);

			if (count == 0)
				return Array.Empty<string>();

			if (string.IsNullOrEmpty(prefix))
				emitError($"{widgetNode.Location} must define HotkeyPrefix if HotkeyCount > 0.");

			return Exts.MakeArray(count, i => prefix + (i + 1).ToStringInvariant("D2"));
		}

		[ObjectCreator.UseCtor]
		public ProductionPaletteWidget(ModData modData, OrderManager orderManager, World world, WorldRenderer worldRenderer)
		{
			this.modData = modData;
			this.orderManager = orderManager;
			World = world;
			world.Map.TryOpen("ra2|uibits/production-cameos-en/catalog.json", out var catalog);
			using (catalog)
				artworkFractions = ProductionIconPresentation.ArtworkFractions(catalog);
			this.worldRenderer = worldRenderer;
			GetTooltipIcon = () => TooltipIcon;
			tooltipContainer = Exts.Lazy(() =>
				Ui.Root.Get<TooltipContainerWidget>(TooltipContainer));
		}

		public override void Initialize(WidgetArgs args)
		{
			base.Initialize(args);

			clock = new Animation(World, ClockAnimation);
			cantBuild = new Animation(World, NotBuildableAnimation);
			cantBuild.PlayFetchIndex(NotBuildableSequence, () => 0);
			hotkeys = Exts.MakeArray(HotkeyCount,
				i => modData.Hotkeys[HotkeyPrefix + (i + 1).ToStringInvariant("D2")]);

			overlayFont = Game.Renderer.Fonts[OverlayFont];
			if (!Game.Renderer.Fonts.TryGetValue("SupportPowerName", out compactFont))
				compactFont = overlayFont;
			Game.Renderer.Fonts.TryGetValue(SymbolsFont, out symbolFont);

			HoldText = FluentProvider.GetMessage(HoldText);
			ReadyText = FluentProvider.GetMessage(ReadyText);
			UpdateIconOffsets();

			if (ChromeMetrics.TryGet("InfiniteOffset", out infiniteOffset))
				infiniteOffset += QueuedOffset;
			else
				infiniteOffset = QueuedOffset;
		}

		void UpdateIconOffsets()
		{
			// The legacy -1px cameo nudge must not shift enlarged cards onto their rim.
			iconOffset = 0.5f * IconSize.ToFloat2() + (Columns == 1 ? float2.Zero : IconSpriteOffset);
		}

		public bool ExternalSidebarLayout;

		internal void ApplyRowLimit(int rows, int fillHeight)
		{
			// A resize can change the final frame without changing the grid pitch.
			if (backgroundFillHeight != fillHeight)
			{
				backgroundFillHeight = fillHeight;
				gridLayoutChanged = true;
			}

			ApplyRowLimit(rows);
		}

		public void ApplyRowLimit(int rows)
		{
			rows = Math.Max(1, rows);
			if (MaximumRows == rows && MaxIconRowOffset == rows) return;
			MaximumRows = MaxIconRowOffset = rows;
			gridLayoutChanged = true;
			IconRowOffset = 0;
		}

		public bool ApplyGridLayout(int columns, int2 iconSize, int2 iconMargin)
		{
			columns = Math.Max(1, columns);
			iconSize = new int2(Math.Max(1, iconSize.X), Math.Max(1, iconSize.Y));
			iconMargin = new int2(Math.Max(0, iconMargin.X), Math.Max(0, iconMargin.Y));
			if (Columns == columns && IconSize == iconSize && IconMargin == iconMargin)
				return false;

			Columns = columns;
			gridLayoutChanged = true;
			IconSize = iconSize;
			IconMargin = iconMargin;
			IconRowOffset = 0;
			if (overlayFont != null)
				UpdateIconOffsets();
			return true;
		}

		public void ScrollDown()
		{
			if (CanScrollDown)
				IconRowOffset++;
		}

		int LastRowOffset => Math.Max(0, (TotalIconCount + Columns - 1) / Columns - MaxIconRowOffset);

		public bool CanScrollDown => IconRowOffset < LastRowOffset;

		public void ScrollUp()
		{
			if (CanScrollUp)
				IconRowOffset--;
		}

		public bool CanScrollUp => IconRowOffset > 0;

		public void ScrollToTop()
		{
			IconRowOffset = 0;
		}

		public IEnumerable<ActorInfo> AllBuildables
		{
			get
			{
				return AllBuildableEntries().Select(entry => entry.Item);
			}
		}

		(ActorInfo Item, ProductionQueue Queue)[] AllBuildableEntries() =>
			ProductionPaletteMergePolicy.MergeDistinct(
				currentQueues,
				queue => queue.AllItems(),
				item => item.Name,
				item => item.TraitInfo<BuildableInfo>().BuildPaletteOrder);

		IProductionPaletteAction[] PaletteActions() => CurrentQueue?.Actor.Owner.PlayerActor
			.TraitsImplementing<IProductionPaletteAction>().ToArray() ?? Array.Empty<IProductionPaletteAction>();

		(ActorInfo Item, ProductionQueue Queue)[] DisplayBuildableEntries()
		{
			var entries = AllBuildableEntries().Where(entry => entry.Queue.MostLikelyProducer().Trait != null).ToList();
			foreach (var action in PaletteActions())
			{
				var queue = currentQueues.FirstOrDefault(q => q.Info.Type == action.QueueType &&
					q.Actor.Owner == World.LocalPlayer && q.MostLikelyProducer().Trait != null);
				if (queue != null && action.IsVisible(queue.Actor.Owner.PlayerActor) &&
					World.Map.Rules.Actors.TryGetValue(action.PaletteActor, out var actor) &&
					!entries.Any(e => e.Item.Name == actor.Name))
					entries.Add((actor, queue));
			}
			return entries.ToArray();
		}

		public override void Tick()
		{
			if (currentQueues.Any(queue => !queue.Actor.IsInWorld))
			{
				// SetCurrentQueues refreshes immediately using the remaining live queues.
				SetCurrentQueues(currentQueues.Where(queue => queue.Actor.IsInWorld));
				return;
			}

			// Buildability and producers remain live checks each tick. Share this
			// snapshot with icon layout instead of rebuilding the same entries twice.
			var displayEntries = DisplayBuildableEntries();
			TotalIconCount = displayEntries.Length;

			if (CurrentQueue != null)
			{
				if (CurrentQueue.Actor.Owner != cachedQueueOwner)
					UpdateCachedProductionIconOverlays();

				RefreshIcons(displayEntries);
			}
			else if (gridLayoutChanged)
				RefreshIcons(displayEntries);
		}

		public override void MouseEntered()
		{
			if (TooltipContainer != null)
				tooltipContainer.Value.SetTooltip(TooltipTemplate,
					new WidgetArgs() { { "player", World.LocalPlayer }, { "getTooltipIcon", GetTooltipIcon }, { "world", World } });
		}

		public override void MouseExited()
		{
			if (TooltipContainer != null)
				tooltipContainer.Value.RemoveTooltip();
		}

		public override bool HandleMouseInput(MouseInput mi)
		{
			var icon = icons.Where(i => i.Key.Contains(mi.Location))
				.Select(i => i.Value).FirstOrDefault();

			if (UsesProductionTouch && (mi.Button == MouseButton.Left || HasMouseFocus))
			{
				if (mi.Event == MouseInputEvent.Down && mi.Button == MouseButton.Left)
				{
					if (!TakeMouseFocus(mi))
						return false;

					touchStart = mi.Location;
					touchIcon = icon;
					touchButton = mi.Button;
					touchModifiers = mi.Modifiers;
					touchExceededTapSlop = false;
					touchAxis = ProductionSwipeAxis.None;
					touchAppliedRowOffset = 0;
					touchScrolledRows = false;
					touchSingleColumnSwipeApplied = false;
					return true;
				}

				if (HasMouseFocus && touchStart.HasValue && mi.Event == MouseInputEvent.Move)
				{
					TooltipIcon = null;
					var delta = mi.Location - touchStart.Value;
					if (!ProductionSwipePolicy.IsTap(delta, TapSlop))
						touchExceededTapSlop = true;

					if (touchAxis == ProductionSwipeAxis.None)
						touchAxis = ProductionSwipePolicy.ResolveAxis(delta, TapSlop + 1);

					if (touchAxis == ProductionSwipeAxis.Vertical)
						ApplyTouchVerticalScroll(delta.Y);

					return true;
				}

				if (HasMouseFocus && touchStart.HasValue && mi.Event == MouseInputEvent.Up)
				{
					var delta = mi.Location - touchStart.Value;
					var axis = touchAxis == ProductionSwipeAxis.None ?
						ProductionSwipePolicy.ResolveAxis(delta, TapSlop + 1) : touchAxis;
					var direction = mi.IsTouch && OperatingSystem.IsAndroid() ?
						ProductionSwipePolicy.ResolveMobileRelease(delta, EventBounds.Width, TapSlop, SwipeThreshold, touchScrolledRows) :
						axis == ProductionSwipeAxis.Horizontal ? ProductionSwipePolicy.Resolve(delta, SwipeThreshold) : ProductionSwipeDirection.None;
					var wasVerticalDrag = direction == ProductionSwipeDirection.None && axis == ProductionSwipeAxis.Vertical;
					if (wasVerticalDrag)
						ApplyTouchVerticalScroll(delta.Y);
					var tappedIcon = touchIcon;
					var tappedButton = touchButton;
					var tappedModifiers = touchModifiers;
					var wasTap = !touchExceededTapSlop && ProductionSwipePolicy.IsTap(delta, TapSlop);

					ResetTouchGesture();
					YieldMouseFocus(mi);

					if (wasVerticalDrag)
						return true;

					if (direction != ProductionSwipeDirection.None)
					{
						var changed = OnSwipeProductionType(direction);
						if (changed)
							Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);

						return true;
					}

					if (!wasTap)
						return true;

					return tappedIcon != null && HandleEvent(tappedIcon, tappedButton, tappedModifiers);
				}

				if (HasMouseFocus)
					return true;
			}

			if (mi.Event == MouseInputEvent.Move)
				TooltipIcon = icon;

			if (mi.Event == MouseInputEvent.Scroll)
			{
				if (mi.Delta.Y < 0 && CanScrollDown)
				{
					ScrollDown();
					Ui.ResetTooltips();
					Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);
				}
				else if (mi.Delta.Y > 0 && CanScrollUp)
				{
					ScrollUp();
					Ui.ResetTooltips();
					Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);
				}
			}

			if (icon == null)
				return false;

			// Eat mouse-up events
			if (mi.Event != MouseInputEvent.Down)
				return true;

			return HandleEvent(icon, mi.Button, mi.Modifiers);
		}

		public bool AcceptsTouch(int2 position)
		{
			if (!UsesProductionTouch || World.LocalPlayer == null || !EventBounds.Contains(position))
				return false;
			for (Widget widget = this; widget != Ui.Root; widget = widget.Parent)
				if (!widget.IsVisible() || widget.Parent == null || !widget.Parent.Children.Contains(widget))
					return false;
			return true;
		}

		public void BeginTouch(int2 position)
		{
			var icon = icons.FirstOrDefault(entry => entry.Key.Contains(position)).Value;
			touchOriginQueue = icon?.ProductionQueue;
			touchOriginItem = icon?.Name;
		}

		ProductionIcon LongPressCancellationTarget(int2 origin, int2 position)
		{
			var first = icons.FirstOrDefault(entry => entry.Key.Contains(origin)).Value;
			var last = icons.FirstOrDefault(entry => entry.Key.Contains(position)).Value;
			if (touchOriginQueue == null || first == null || last == null ||
				first.Name != touchOriginItem || last.Name != touchOriginItem ||
				first.ProductionQueue != touchOriginQueue || last.ProductionQueue != touchOriginQueue)
				return null;

			return first;
		}

		public void HandleTouchLongPress(int2 origin, int2 position)
		{
			if (!AcceptsTouch(origin) || !AcceptsTouch(position))
				return;

			var icon = LongPressCancellationTarget(origin, position);
			if (icon == null || icon.Action != null)
				return;

			selectedTouchQueue = icon.ProductionQueue;
			selectedTouchItem = icon.Name;
			CancelProductionItem(selectedTouchQueue, selectedTouchItem);
		}

		public void HandleTouchPinch(int direction)
		{
			if (!UsesProductionTouch || direction == 0)
				return;
			var mode = global::OpenRA.Mods.Common.Widgets.Logic.IosProductionPaletteLayoutPolicy.NextPinchMode(Columns, direction);
			if (Game.Settings.Game.IosProductionPaletteMode == mode)
				return;
			Game.Settings.Game.IosProductionPaletteMode = mode;
			Game.Settings.Save();
			Ui.ResetTooltips();
		}

		(ProductionQueue Queue, string Item) CancellationTarget()
		{
			bool Valid(ProductionQueue queue) => queue.Actor.IsInWorld && queue.Actor.Owner == World.LocalPlayer;
			foreach (var queue in currentQueues)
			{
				if (!Valid(queue))
					continue;
				var item = queue.CurrentItem();
				if (item != null)
					return (queue, item.Item);
			}
			return default;
		}

		public bool CanCancelSelectedProduction => UsesProductionTouch && World.LocalPlayer != null && CancellationTarget().Queue != null;

		public void CancelSelectedProduction()
		{
			if (!CanCancelSelectedProduction)
				return;
			var target = CancellationTarget();
			CancelProductionItem(target.Queue, target.Item);
		}

		public bool CanCancelSelectedCategoryProduction => World.LocalPlayer != null &&
			currentQueues.Any(queue => queue.Actor.IsInWorld && queue.Actor.Owner == World.LocalPlayer && queue.AllQueued().Any());

		public IEnumerable<Order> CreateSelectedCategoryCancellationOrders()
		{
			if (World.LocalPlayer == null)
				return Array.Empty<Order>();

			return currentQueues
				.Where(queue => queue.Actor.IsInWorld && queue.Actor.Owner == World.LocalPlayer)
				.SelectMany(queue => queue.AllQueued().GroupBy(item => item.Item).Select(items =>
				{
					// Normal cancellation first expands an infinite item into a finite batch.
					// Include that toggle and every resulting removal in the synchronized order.
					var count = items.Sum(item => item.Infinite ? (long)Math.Max(1, queue.Info.InfiniteBuildLimit) + 1 : 1);
					return Order.CancelProduction(queue.Actor, items.Key, checked((int)count));
				})).ToArray();
		}

		public void CancelSelectedCategoryProduction()
		{
			foreach (var order in CreateSelectedCategoryCancellationOrders())
				World.IssueOrder(order);
		}

		Order CreateCancellationOrder(ProductionQueue queue, string name)
		{
			// Query live queue state: cameo objects are rebuilt and can be stale.
			if (queue == null || !currentQueues.Contains(queue) || !queue.Actor.IsInWorld ||
				queue.Actor.Owner != World.LocalPlayer || !queue.AllQueued().Any(item => item.Item == name))
				return null;

			return Order.CancelProduction(queue.Actor, name, 1);
		}

		void CancelProductionItem(ProductionQueue queue, string name)
		{
			var order = CreateCancellationOrder(queue, name);
			if (order == null)
				return;

			World.IssueOrder(order);
			Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);
			Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Speech", queue.Info.CancelledAudio, World.LocalPlayer.Faction.InternalName);
			TextNotificationsManager.AddTransientLine(World.LocalPlayer, queue.Info.CancelledTextNotification);
		}

		void ApplyTouchVerticalScroll(int deltaY)
		{
			var rows = ProductionSwipePolicy.ResolveVerticalRows(deltaY, EffectiveTouchScrollStep);
			if (Columns != 1)
			{
				ApplyTouchRowOffset(rows);
				return;
			}

			// One single-column gesture pages three items, regardless of drag length.
			if (touchSingleColumnSwipeApplied || rows == 0)
				return;

			touchSingleColumnSwipeApplied = true;
			ApplyTouchRowOffset(rows > 0 ? 3 : -3);
		}

		void ApplyTouchRowOffset(int desiredRowOffset)
		{
			var changed = false;
			while (touchAppliedRowOffset < desiredRowOffset && CanScrollDown)
			{
				ScrollDown();
				touchAppliedRowOffset++;
				changed = true;
			}

			while (touchAppliedRowOffset > desiredRowOffset && CanScrollUp)
			{
				ScrollUp();
				touchAppliedRowOffset--;
				changed = true;
			}

			if (changed)
			{
				touchScrolledRows = true;
				Ui.ResetTooltips();
			}
		}

		void ResetTouchGesture()
		{
			touchStart = null;
			touchIcon = null;
			touchButton = MouseButton.None;
			touchModifiers = Modifiers.None;
			touchExceededTapSlop = false;
			touchAxis = ProductionSwipeAxis.None;
			touchAppliedRowOffset = 0;
			touchScrolledRows = false;
			touchSingleColumnSwipeApplied = false;
		}

		public override bool YieldMouseFocus(MouseInput mi)
		{
			ResetTouchGesture();
			return base.YieldMouseFocus(mi);
		}

		protected bool PickUpCompletedBuildingIcon(ProductionItem item, ProductionQueue queue)
		{
			if (item == null)
				return false;

			var actor = World.Map.Rules.Actors[item.Item];

			if (item.Done && actor.HasTraitInfo<BuildingInfo>())
			{
				World.OrderGenerator = new PlaceBuildingOrderGenerator(queue, item.Item, worldRenderer);
				return true;
			}

			return false;
		}

		public void PickUpCompletedBuilding()
		{
			foreach (var queue in currentQueues)
				if (PickUpCompletedBuildingIcon(queue.CurrentItem(), queue))
					return;
		}

		bool HandleLeftClick(
			ProductionItem item, ProductionIcon icon, ProductionQueue queue, int handleCount, Modifiers modifiers)
		{
			if (PickUpCompletedBuildingIcon(item, queue))
			{
				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);
				return true;
			}

			if (item != null && item.Paused)
			{
				// Resume a paused item
				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);
				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Speech", queue.Info.QueuedAudio, World.LocalPlayer.Faction.InternalName);
				TextNotificationsManager.AddTransientLine(World.LocalPlayer, queue.Info.QueuedTextNotification);

				World.IssueOrder(Order.PauseProduction(queue.Actor, icon.Name, false));
				return true;
			}

			var buildable = queue.BuildableItems().FirstOrDefault(a => a.Name == icon.Name);

			if (buildable != null)
			{
				if (queue.Info.PayUpFront &&
					queue.GetProductionCost(buildable) > queue.Actor.Owner.PlayerActor.Trait<PlayerResources>().GetCashAndResources())
					return false;
				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);

				// Queue a new item
				var canQueue = queue.CanQueue(buildable, out var notification, out var textNotification);
				if (!canQueue && textNotification == PopulationMessages.Blocked)
				{
					// Touch input has no hover tooltip. Include counts and the blocking reason even for a nonempty queue.
					var status = World.WorldActor.TraitOrDefault<PopulationLimits>()?.Status(queue.Actor.Owner, buildable);
					TextNotificationsManager.AddFeedbackLine(PopulationMessages.Feedback, "status", status ?? "");
					return false;
				}


				if (!queue.AllQueued().Any())
				{
					Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Speech", notification, World.LocalPlayer.Faction.InternalName);
					TextNotificationsManager.AddTransientLine(World.LocalPlayer, textNotification);
				}

				if (canQueue)
				{
					var queued = !modifiers.HasModifier(Modifiers.Ctrl);
					World.IssueOrder(Order.StartProduction(queue.Actor, icon.Name, handleCount, queued));
					return true;
				}
			}

			return false;
		}

		bool HandleRightClick(ProductionItem item, ProductionIcon icon, ProductionQueue queue, int handleCount)
		{
			if (item == null)
				return false;

			Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);

			if (queue.Info.DisallowPaused || item.Paused || item.Done || item.TotalCost == item.RemainingCost || !item.Started)
			{
				// Instantly cancel items that haven't started, have finished, or if the queue doesn't support pausing
				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Speech", queue.Info.CancelledAudio, World.LocalPlayer.Faction.InternalName);
				TextNotificationsManager.AddTransientLine(World.LocalPlayer, queue.Info.CancelledTextNotification);

				World.IssueOrder(Order.CancelProduction(queue.Actor, icon.Name, handleCount));
			}
			else
			{
				// Pause an existing item
				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Speech", queue.Info.OnHoldAudio, World.LocalPlayer.Faction.InternalName);
				TextNotificationsManager.AddTransientLine(World.LocalPlayer, queue.Info.OnHoldTextNotification);

				World.IssueOrder(Order.PauseProduction(queue.Actor, icon.Name, true));
			}

			return true;
		}

		bool HandleMiddleClick(ProductionItem item, ProductionIcon icon, ProductionQueue queue, int handleCount)
		{
			if (item == null)
				return false;

			// Directly cancel, skipping "on-hold"
			Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickSound, null);
			Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Speech", queue.Info.CancelledAudio, World.LocalPlayer.Faction.InternalName);
			TextNotificationsManager.AddTransientLine(World.LocalPlayer, queue.Info.CancelledTextNotification);

			World.IssueOrder(Order.CancelProduction(queue.Actor, icon.Name, handleCount));

			return true;
		}

		bool HandleEvent(ProductionIcon icon, MouseButton btn, Modifiers modifiers)
		{
			var queue = icon.ProductionQueue;
			if (icon.Action != null)
			{
				var player = queue.Actor.Owner.PlayerActor;
				if (btn == MouseButton.Left && !World.IsReplay && !World.Paused && queue.Actor.Owner == World.LocalPlayer && icon.Action.IsVisible(player))
					for (var i = 0; i < ProductionBatchPolicy.ResolveActionCount(BuildCountMultiplier); i++)
						World.IssueOrder(new Order(icon.Action.OrderString, player, false));
				return true;
			}
			if (UsesProductionTouch)
			{
				selectedTouchQueue = queue;
				selectedTouchItem = icon.Name;
			}
			var startCount = ProductionBatchPolicy.ResolveStartCount(modifiers, BuildCountMultiplier);

			// PERF: avoid an unnecessary enumeration by casting back to its known type
			var cancelCount = modifiers.HasModifier(Modifiers.Ctrl) ? ((List<ProductionItem>)queue.AllQueued()).Count : startCount;
			var item = icon.Queued.FirstOrDefault();
			var handled = btn == MouseButton.Left ? HandleLeftClick(item, icon, queue, startCount, modifiers)
				: btn == MouseButton.Right ? HandleRightClick(item, icon, queue, cancelCount)
				: btn == MouseButton.Middle && HandleMiddleClick(item, icon, queue, cancelCount);

			if (!handled)
				Game.Sound.PlayNotification(World.Map.Rules, World.LocalPlayer, "Sounds", ClickDisabledSound, null);

			return true;
		}

		public override bool HandleKeyPress(KeyInput e)
		{
			if (e.Event == KeyInputEvent.Up || CurrentQueue == null)
				return false;

			if (SelectProductionBuildingHotkey.IsActivatedBy(e))
				return SelectProductionBuilding();

			var batchModifiers = e.Modifiers.HasModifier(Modifiers.Shift) ? Modifiers.Shift : Modifiers.None;

			// HACK: enable production if the shift key is pressed
			e.Modifiers &= ~Modifiers.Shift;
			var toBuild = icons.Values.FirstOrDefault(i => i.Hotkey != null && i.Hotkey.IsActivatedBy(e));
			return toBuild != null && HandleEvent(toBuild, MouseButton.Left, batchModifiers);
		}

		bool SelectProductionBuilding()
		{
			var viewport = worldRenderer.Viewport;
			var selection = World.Selection;

			if (CurrentQueue == null)
				return true;

			var facility = CurrentQueue.MostLikelyProducer().Actor;

			if (facility == null || facility.OccupiesSpace == null)
				return true;

			if (selection.Actors.Count == 1 && selection.Contains(facility))
				viewport.Center(selection.Actors);
			else
				selection.Combine(World, new[] { facility }, false, true);

			Game.Sound.PlayNotification(World.Map.Rules, null, "Sounds", ClickSound, null);
			return true;
		}

		void UpdateCachedProductionIconOverlays()
		{
			cachedQueueOwner = CurrentQueue.Actor.Owner;
			pios = cachedQueueOwner.PlayerActor.TraitsImplementing<IProductionIconOverlay>().ToArray();
		}

		public void RefreshIcons()
		{
			var displayEntries = DisplayBuildableEntries();
			TotalIconCount = displayEntries.Length;
			RefreshIcons(displayEntries);
		}

		void RefreshIcons((ActorInfo Item, ProductionQueue Queue)[] displayEntries)
		{
			// Retain capacity, but discard old cell references. Do not mutate old icons:
			// an in-progress touch may still refer to one until its release/cancel.
			icons.Clear();
			if (CurrentQueue == null)
			{
				if (DisplayedIconCount != 0 || gridLayoutChanged)
				{
					gridLayoutChanged = false;
					OnIconCountChanged(DisplayedIconCount, 0);
					DisplayedIconCount = 0;
				}

				return;
			}

			var oldIconCount = DisplayedIconCount;
			DisplayedIconCount = 0;

			// Losing a producer can shorten the list while the last page is visible.
			IconRowOffset = Math.Clamp(IconRowOffset, 0, LastRowOffset);
			var rb = RenderBounds;
			var actions = PaletteActions();
			foreach (var entry in displayEntries.Skip(IconRowOffset * Columns).Take(MaxIconRowOffset * Columns))
			{
				var item = entry.Item;
				var queue = entry.Queue;
				var producer = queue.MostLikelyProducer();
				var faction = producer.Trait.Faction;
				var x = DisplayedIconCount % Columns;
				var y = DisplayedIconCount / Columns;
				var rect = new Rectangle(rb.X + x * (IconSize.X + IconMargin.X), rb.Y + y * (IconSize.Y + IconMargin.Y), IconSize.X, IconSize.Y);

				var bi = item.TraitInfo<BuildableInfo>();
				var generatedImage = ProductionIconPresentation.IsHighDefinitionEnabled(Game.Settings.Game, Platform.IsIOS)
					? ProductionIconPresentation.AvailableActorImage(item.Name, Columns == 1,
						image => ProductionIconPresentation.Has(World, image)) : null;
				var approved = generatedImage == null ? null : ProductionIconPresentation.ApprovedImage(item.Name,
					image => ProductionIconPresentation.Has(World, image));
				var uncaptioned = approved != null;
				generatedImage = approved ?? generatedImage;

				var rsi = item.TraitInfo<RenderSpritesInfo>();
				var icon = new Animation(World, generatedImage ?? rsi.GetImage(item, faction));
				icon.Play(generatedImage != null ? "icon" : bi.Icon);

				var palette = bi.IconPaletteIsPlayerPalette ? bi.IconPalette + producer.Actor.Owner.InternalName : bi.IconPalette;

				var paletteAction = actions.FirstOrDefault(a => a.PaletteActor == item.Name);
				var fullCell = generatedImage != null;
				var captionKey = paletteAction?.Caption ?? bi.IconCaption;
				if (fullCell && string.IsNullOrEmpty(captionKey))
					captionKey = item.TraitInfos<TooltipInfo>().FirstOrDefault(info => info.EnabledByDefault)?.Name;

				var caption = string.IsNullOrEmpty(captionKey) ? (fullCell ? item.Name : null) : FluentProvider.GetMessage(captionKey);
				var width = Math.Max(1, IconSize.X - 4);
				var font = overlayFont.Measure(caption).X > width || IconSize.Y < 44 ? compactFont : overlayFont;
				var lines = ProductionIconPresentation.CaptionLines(caption, width, IconSize.Y >= 46, s => font.Measure(s).X);
				var layout = ProductionIconPresentation.CaptionLayout(IconSize.Y,
					string.IsNullOrEmpty(lines.First) ? 0 : font.Measure(null).Y, lines.Second != null);
				var extent = font.FittedLabelBottomPixels(lines.Second ?? lines.First, width, layout.LineHeight, true);
				var picture = fullCell && !uncaptioned ? Artwork(item.Name, icon.Image) : icon.Image;
				var cost = paletteAction?.Cost ?? queue.GetProductionCost(item);
				var pi = new ProductionIcon()
				{
					Actor = item,
					Action = paletteAction,
					FullCell = fullCell,
					Artwork = ProductionIconPresentation.ArtworkSlices(picture.Bounds.Size, new Size(rect.Width, rect.Height),
						uncaptioned ? item.Name : null),
					Layout = layout,
					CaptionExtentPixels = extent,
					IconCaption = lines.First,
					SecondLine = lines.Second,
					CaptionFont = font,
					Cost = cost,
					Price = ProductionIconPresentation.Price(cost),
					Name = item.Name,
					Hotkey = DisplayedIconCount < HotkeyCount ? hotkeys[DisplayedIconCount] : null,
					Sprite = picture,
					Palette = worldRenderer.Palette(palette),
					IconClockPalette = worldRenderer.Palette(ClockPalette),
					IconDarkenPalette = worldRenderer.Palette(NotBuildablePalette),
					Pos = new float2(rect.Location),
					Queued = queue.AllQueued().Where(a => a.Item == item.Name).ToList(),
					ProductionQueue = queue
				};

				icons.Add(rect, pi);
				DisplayedIconCount++;
			}

			eventBounds = icons.Keys.Union();

			if (oldIconCount != DisplayedIconCount || gridLayoutChanged)
			{
				gridLayoutChanged = false;
				OnIconCountChanged(oldIconCount, DisplayedIconCount);
			}
		}

		// Only legacy cards have a baked-in label. Remasters use the entire texture.
		Sprite Artwork(string actor, Sprite source)
		{
			if (source.Channel != TextureChannel.RGBA)
				return source;

			if (ProductionIconPresentation.IsUncaptionedCrate(actor, source.Bounds.Size))
				return source;

			artworkFractions.TryGetValue(actor, out var fraction);
			var height = ProductionIconPresentation.ArtworkHeight(source.Bounds.Height, fraction);
			if (!artwork.TryGetValue((source, height), out var picture))
				artwork[(source, height)] = picture = Slice(source, 0, 0, source.Bounds.Width, height);

			return picture;
		}

		static Sprite Slice(Sprite source, int x, int y, int width, int height) =>
			new(source.Sheet, new Rectangle(source.Bounds.X + x, source.Bounds.Y + y, width, height),
				source.ZRamp, float3.Zero, source.Channel, source.BlendMode);

		// Artwork, progress and disabled shading must cover the same clip.
		static (float2 Origin, float2 Size) ProjectedCell(ProductionIcon icon, Size cell)
		{
			var renderer = Game.Renderer;
			var scale = renderer.WindowScale;
			if (!icon.FullCell || scale == (int)scale)
				return (icon.Pos, new float2(cell.Width, cell.Height));

			var x = (int)icon.Pos.X;
			var y = (int)icon.Pos.Y;
			var rx = renderer.UiRasterScaleX;
			var ry = renderer.UiRasterScaleY;
			var origin = new float2(ProductionIconPresentation.CellEdge(x, scale, rx),
				ProductionIconPresentation.CellEdge(y, scale, ry));
			var end = new float2(ProductionIconPresentation.CellEdge(x + cell.Width, scale, rx),
				ProductionIconPresentation.CellEdge(y + cell.Height, scale, ry));
			return (origin, end - origin);
		}

		void DrawArtwork(ProductionIcon icon, Size cell)
		{
			var source = icon.Sprite;
			var size = source.Bounds.Size;
			var plan = icon.Artwork;
			var (origin, projected) = ProjectedCell(icon, cell);
			var dx = projected.X / Math.Max(1, cell.Width);
			var dy = projected.Y / Math.Max(1, cell.Height);

			void DrawPart(Sprite part, float x, float y, float width, float height) =>
				WidgetUtils.DrawSprite(part, origin + new float2(x * dx, y * dy), new float2(width * dx, height * dy));

			if (plan.First == 0)
			{
				DrawPart(source, 0, 0, cell.Width, cell.Height);
				return;
			}

			// All views share the original atlas. Keys contain source landmarks
			// only, never screen coordinates or localized caption dimensions.
			var key = (source, plan.Horizontal, plan.First, plan.Last);
			if (!pictureStrips.TryGetValue(key, out var strips))
			{
				var length = plan.Horizontal ? size.Width : size.Height;
				Sprite Strip(int offset, int count) => plan.Horizontal
					? Slice(source, offset, 0, count, size.Height)
					: Slice(source, 0, offset, size.Width, count);
				strips = (Strip(0, plan.First), Strip(plan.First, length - plan.First - plan.Last),
					Strip(length - plan.Last, plan.Last));
				pictureStrips.Add(key, strips);
			}

			void DrawStrip(Sprite sprite, float from, float to)
			{
				if (!plan.Horizontal)
				{
					DrawPart(sprite, 0, from, cell.Width, to - from);
					return;
				}

				if (plan.Ground == 0)
				{
					DrawPart(sprite, from, 0, to - from, cell.Height);
					return;
				}

				if (!foregroundStrips.TryGetValue((sprite, plan.Ground), out var parts))
				{
					var width = sprite.Bounds.Width;
					parts = (Slice(sprite, 0, 0, width, plan.Ground),
						Slice(sprite, 0, plan.Ground, width, size.Height - plan.Ground));
					foregroundStrips.Add((sprite, plan.Ground), parts);
				}

				DrawPart(parts.Body, from, 0, to - from, plan.GroundStart);
				DrawPart(parts.Foot, from, plan.GroundStart, to - from, cell.Height - plan.GroundStart);
			}

			DrawStrip(strips.First, 0, plan.Start);
			DrawStrip(strips.Middle, plan.Start, plan.End);
			DrawStrip(strips.Last, plan.End, plan.Horizontal ? cell.Width : cell.Height);
		}

		void DrawCameos()
		{
			var allowUpscaling = Platform.IsIOS || Columns == 1;
			foreach (var icon in icons.Values)
			{
				using var iconSample = PerformanceCategoryProfiler.Global.Measure("Production Icon Draw");
				var cameo = new Size((int)icon.Sprite.Size.X, (int)icon.Sprite.Size.Y);
				var cell = new Size(IconSize.X, IconSize.Y);
				var center = icon.Pos + (icon.FullCell ? 0.5f * IconSize.ToFloat2() : iconOffset);
				Game.Renderer.EnableScissor(new Rectangle((int)icon.Pos.X, (int)icon.Pos.Y, IconSize.X, IconSize.Y));
				try
				{
					if (icon.FullCell && icon.Sprite.Channel == TextureChannel.RGBA)
						DrawArtwork(icon, cell);
					else
					{
						var scale = icon.FullCell ? ProductionIconPresentation.CoverScale(cameo, cell)
							: ProductionIconPresentation.Scale(cameo, cell, allowUpscaling);
						WidgetUtils.DrawSpriteCentered(icon.Sprite, icon.Palette, center, scale);
					}
				}
				finally { Game.Renderer.DisableScissor(); }

				// Draw the ProductionIconOverlay's sprites
				foreach (var pio in pios.Where(p => p.IsOverlayActive(icon.Actor)))
				{
					Game.Renderer.EnableScissor(new Rectangle((int)icon.Pos.X, (int)icon.Pos.Y, IconSize.X, IconSize.Y));
					try
					{
						var badge = center + pio.Offset(IconSize);
						// Rank emblems in the top corners must clear the price and queue.
						if (badge.X < center.X || icon.Queued.Count > 0)
							badge = new float2(badge.X, Math.Max(badge.Y, icon.Pos.Y + Math.Min(13, IconSize.Y / 3) + pio.Sprite.Size.Y * 0.5f));
						WidgetUtils.DrawSpriteCentered(pio.Sprite, worldRenderer.Palette(pio.Palette), badge);
					}
					finally { Game.Renderer.DisableScissor(); }
				}
			}
		}

		void DrawClocksAndMasks()
		{
			var allowUpscaling = Platform.IsIOS || Columns == 1;
			foreach (var icon in icons.Values)
			{
				var cameo = new Size((int)icon.Sprite.Size.X, (int)icon.Sprite.Size.Y);
				var cell = new Size(IconSize.X, IconSize.Y);
				var (origin, projected) = ProjectedCell(icon, cell);
				var center = origin + (icon.FullCell ? 0.5f * projected : iconOffset);
				var cover = icon.FullCell ? Math.Max(projected.X / Math.Max(1, cell.Width),
					projected.Y / Math.Max(1, cell.Height)) : 1f;
				var clip = new Rectangle((int)icon.Pos.X, (int)icon.Pos.Y, IconSize.X, IconSize.Y);
				if (!icon.FullCell)
				{
					var scale = ProductionIconPresentation.Scale(cameo, cell, allowUpscaling);
					var left = (int)Math.Floor(center.X - cameo.Width * scale / 2);
					var top = (int)Math.Floor(center.Y - cameo.Height * scale / 2);
					var right = (int)Math.Ceiling(center.X + cameo.Width * scale / 2);
					var bottom = (int)Math.Ceiling(center.Y + cameo.Height * scale / 2);
					clip = Rectangle.Intersect(clip, new Rectangle(left, top, right - left, bottom - top));
				}

				Game.Renderer.EnableScissor(clip);
				try
				{
				// Build progress
				if (icon.Queued.Count > 0)
				{
					var first = icon.Queued[0];
					clock.PlayFetchIndex(ClockSequence,
						() => (first.TotalTime - first.RemainingTime)
							* (clock.CurrentSequence.Length - 1) / Math.Max(1, first.TotalTime));
					clock.Tick();

					var clockScale = ProductionIconPresentation.MaskCoverScale(cameo, cell,
						new Size((int)clock.Image.Size.X, (int)clock.Image.Size.Y), allowUpscaling, icon.FullCell);
					WidgetUtils.DrawSpriteCentered(clock.Image, icon.IconClockPalette,
						center, clockScale * cover);
				}
				else if (icon.Action != null ? !icon.Action.IsVisible(icon.ProductionQueue.Actor.Owner.PlayerActor) ||
					icon.ProductionQueue.Actor.Owner.PlayerActor.Trait<PlayerResources>().GetCashAndResources() < icon.Action.Cost : !buildableNames.Contains(icon.Name))
				{
					var maskScale = ProductionIconPresentation.MaskCoverScale(cameo, cell,
						new Size((int)cantBuild.Image.Size.X, (int)cantBuild.Image.Size.Y), allowUpscaling, icon.FullCell);
					WidgetUtils.DrawSpriteCentered(cantBuild.Image, icon.IconDarkenPalette,
						center, maskScale * cover);
				}
				}
				finally { Game.Renderer.DisableScissor(); }
			}
		}

		public override void Draw()
		{
			if (CurrentQueue == null)
				return;

			// The iOS/HD shell supplies an explicit viewport; clips nest with mask clips.
			// Desktop legacy palettes have auto-sized zero Bounds and keep their old path.
			var clipped = Platform.IsIOS || ExternalSidebarLayout;
			if (clipped)
				Game.Renderer.EnableScissor(Rectangle.Intersect(RenderBounds,
					new Rectangle(0, 0, Game.Renderer.Resolution.Width, Game.Renderer.Resolution.Height)));
			try { DrawPalette(); }
			finally
			{
				if (clipped)
					Game.Renderer.DisableScissor();
			}
		}

		void DrawPalette()
		{
			if (CurrentQueue == null)
				return;

			buildableNames.Clear();
			foreach (var queue in currentQueues)
				foreach (var item in queue.BuildableItems())
					buildableNames.Add(item.Name);

			// Cells do not overlap. Group alpha cameos before multiplicative masks
			// instead of flushing the GPU batch twice for every unavailable icon.
			using (PerformanceCategoryProfiler.Global.Measure("Production AA Enable"))
				Game.Renderer.EnableAntialiasingFilter();
			DrawCameos();
			DrawClocksAndMasks();

			using (PerformanceCategoryProfiler.Global.Measure("Production AA Disable"))
				Game.Renderer.DisableAntialiasingFilter();

			// Overlays
			foreach (var icon in icons.Values)
			{
				Game.Renderer.EnableScissor(new Rectangle((int)icon.Pos.X, (int)icon.Pos.Y, IconSize.X, IconSize.Y));
				try { DrawLabels(icon); }
				finally { Game.Renderer.DisableScissor(); }
			}
		}

		void DrawLabels(ProductionIcon icon)
		{
			if (ShouldFlashCameo(icon.Actor.Name))
				WidgetUtils.FillRectWithColor(new Rectangle((int)icon.Pos.X, (int)icon.Pos.Y,
					IconSize.X, IconSize.Y), Color.FromArgb(115, 255, 255, 255));

			var available = icon.Action != null ? icon.ProductionQueue.Actor.Owner.PlayerActor.Trait<PlayerResources>().GetCashAndResources() >= icon.Cost
				: buildableNames.Contains(icon.Name) || icon.Queued.Count > 0;
			if (!string.IsNullOrEmpty(icon.IconCaption))
			{
				var font = icon.CaptionFont;
				var twoLines = icon.SecondLine != null;
				var lineHeight = icon.Layout.LineHeight;
				var color = ProductionIconPresentation.CaptionColor(available);
				var outline = ProductionIconPresentation.CaptionOutline;
				var renderer = Game.Renderer;
				var centerY = ProductionIconPresentation.CaptionCenterY((int)icon.Pos.Y + IconSize.Y,
					icon.CaptionExtentPixels, renderer.WindowScale, renderer.UiRasterScaleY);
				var bottom = new float2(icon.Pos.X + IconSize.X * 0.5f, centerY);
				var top = twoLines ? bottom - new float2(0, lineHeight + 1) : bottom;
				font.DrawFittedCaption(icon.IconCaption, top, IconSize.X - 4, lineHeight, color, outline);
				if (twoLines)
					font.DrawFittedCaption(icon.SecondLine, bottom, IconSize.X - 4, lineHeight, color, outline);
			}

			// Keep the price anchored on the left even as the queue changes.
			var total = icon.Queued.Count;
			var first = total > 0 ? icon.Queued[0] : null;
			var waiting = first != null && !icon.ProductionQueue.IsProducing(first) && !first.Done;
			var infinite = first != null && first.Infinite && symbolFont != null;
			var count = infinite ? InfiniteSymbol : total > 1 || waiting ? total.ToString(NumberFormatInfo.CurrentInfo) : null;
			var countFont = infinite ? symbolFont : overlayFont;
			var countSize = countFont.Measure(count);
			var inset = infinite ? infiniteOffset : QueuedOffset;
			var priceSize = compactFont.Measure(icon.Price);
			var row = ProductionIconPresentation.TopRow(IconSize.X, priceSize.X, countSize.X, (int)inset.X);
			var priceColor = available ? Color.FromArgb(255, 223, 119) :
				icon.Action != null ? Color.Red : Color.FromArgb(205, 190, 149);
			var priceHeight = Math.Min(priceSize.Y, Math.Max(1, IconSize.Y / 4));
			compactFont.DrawFittedLabel(icon.Price, icon.Pos + new float2(row.PriceLeft + row.PriceWidth * 0.5f, 1 + priceHeight * 0.5f),
				row.PriceWidth, priceHeight, priceColor, Color.Black);

			if (total == 0)
				return;

			var statusTop = 3 + priceHeight;
			if (count != null)
			{
				var countHeight = Math.Min(countSize.Y, Math.Max(1, IconSize.Y / 4));
				var x = row.CountLeft + 0.5f * row.CountWidth;
				countFont.DrawFittedLabel(count, icon.Pos + new float2(x, inset.Y + 0.5f * countHeight),
					row.CountWidth, countHeight, TextColor, Color.Black);
				statusTop = Math.Max(statusTop, (int)Math.Ceiling(inset.Y) + countHeight + 2);
			}

			// A two-line caption can leave less room than a native timer glyph.
			var statusHeight = icon.Layout.Rows - statusTop - 1;
			if (statusHeight <= 0)
				return;

			var statusCenter = icon.Pos + new float2(IconSize.X * 0.5f, statusTop + statusHeight * 0.5f);
			void Status(string text, Color color) =>
				overlayFont.DrawFittedLabel(text, statusCenter, IconSize.X - 4, statusHeight, color, Color.Black);

			if (first.Done)
			{
				if (ReadyTextStyle == ReadyTextStyleOptions.Solid || orderManager.LocalFrameNumber * worldRenderer.World.Timestep / 360 % 2 == 0)
					Status(ReadyText, TextColor);
				else if (ReadyTextStyle == ReadyTextStyleOptions.AlternatingColor)
					Status(ReadyText, ReadyTextAltColor);
			}
			else if (first.Paused)
				Status(HoldText, TextColor);
			else if (!waiting && DrawTime)
				Status(WidgetUtils.FormatTime(first.Queue.RemainingTimeActual(first), World.Timestep), TextColor);
		}

		public override string GetCursor(int2 pos)
		{
			var icon = icons.Where(i => i.Key.Contains(pos))
				.Select(i => i.Value).FirstOrDefault();

			return icon != null ? base.GetCursor(pos) : null;
		}
	}
}
