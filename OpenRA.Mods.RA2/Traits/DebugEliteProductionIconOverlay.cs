using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Shows the existing elite rank on producible units while debug elite production is enabled.")]
	public sealed class DebugEliteProductionIconOverlayInfo : TraitInfo, Requires<DeveloperModeInfo>
	{
		public readonly string Image = "rank";
		[SequenceReference(nameof(Image))]
		public readonly string Sequence = "elite";
		[PaletteReference]
		public readonly string Palette = "pips";
		public override object Create(ActorInitializer init) => new DebugEliteProductionIconOverlay(init, this);
	}

	public sealed class DebugEliteProductionIconOverlay : IProductionIconOverlay
	{
		public const float SpriteScale = 1.5f;
		readonly Actor self;
		readonly DebugEliteProductionIconOverlayInfo info;
		Sprite sprite;

		public DebugEliteProductionIconOverlay(ActorInitializer init, DebugEliteProductionIconOverlayInfo info)
		{
			self = init.Self;
			this.info = info;
		}

		public Sprite Sprite
		{
			get
			{
				if (sprite == null)
				{
					var animation = new Animation(self.World, info.Image);
					animation.Play(info.Sequence);
					var source = animation.Image;
					// Keep the retail rank readable on phone and HD cameos without adding assets.
					sprite = new Sprite(source.Sheet, source.Bounds, source.ZRamp, float3.Zero,
						source.Channel, source.BlendMode, SpriteScale);
				}
				return sprite;
			}
		}

		public string Palette => info.Palette;

		public float2 Offset(float2 iconSize)
		{
			var size = Sprite.Size;
			return new float2(System.Math.Max(0, (iconSize.X - size.X) / 2 - 2),
				System.Math.Min(0, (size.Y - iconSize.Y) / 2 + 2));
		}

		public bool IsOverlayActive(ActorInfo actor)
		{
			var experience = actor.TraitInfoOrDefault<GainsExperienceInfo>();
			return self.Trait<DeveloperMode>().EliteBuild && experience?.Conditions?.Count > 0;
		}
	}
}
