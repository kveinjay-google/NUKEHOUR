using OpenRA.Mods.Common.Traits.Render;

namespace OpenRA.Mods.EastAsia.Traits
{
    public class WithRetainedSpriteBodyInfo : WithSpriteBodyInfo
    {
        public override object Create(ActorInitializer init)
        {
            return new WithRetainedSpriteBody(init, this);
        }
    }

    // Pair RequiresCondition with PauseOnCondition when a hidden body's animation
    // must retain its heading and remaining frame time through a power outage.
    public class WithRetainedSpriteBody : WithSpriteBody
    {
        public WithRetainedSpriteBody(ActorInitializer init, WithRetainedSpriteBodyInfo info)
            : base(init, info) { }

        protected override void TraitEnabled(Actor self)
        {
            if (DefaultAnimation.CurrentSequence == null)
                base.TraitEnabled(self);
        }
    }
}
