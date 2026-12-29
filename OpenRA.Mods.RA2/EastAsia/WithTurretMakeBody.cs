using System;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.EastAsia.Traits
{
    [Desc("Turns the rendered upper assembly home before reversing a fixed-facing construction sequence.")]
    public class WithTurretMakeBodyInfo : WithSpriteBodyInfo, Requires<TurretedInfo>
    {
        public readonly string Turret = "primary";

        [SequenceReference]
        public readonly string MakeSequence = "make";

        [SequenceReference]
        public readonly string MakeShadowSequence = "make-shadow";

        [SequenceReference]
        public readonly string TurnSequence = "turret";

        [SequenceReference]
        public readonly string TurnShadowSequence = "ground-shadow";

        [Desc("Visual return-home turn per simulation tick, from 1 through 128 angle units.")]
        public readonly int HomeTurnStep = 32;

        public override object Create(ActorInitializer init) { return new WithTurretMakeBody(init, this); }
    }

    // WithMakeAnimation still owns construction conditions and the normal sale callback.
    // This body supplies the short return-home visual and its synchronized ground shadow.
    public class WithTurretMakeBody : WithSpriteBody, ITick
    {
        sealed class FacingState
        {
            public WAngle Angle;
        }

        readonly WithTurretMakeBodyInfo makeInfo;
        readonly FacingState display;
        readonly Animation shadow;
        Turreted turret;
        bool shadowVisible;
        bool returningHome;
        Action reverseComplete;

        public WAngle DisplayFacing => display.Angle;

        public WithTurretMakeBody(ActorInitializer init, WithTurretMakeBodyInfo info)
            : this(init, info, new FacingState()) { }

        WithTurretMakeBody(ActorInitializer init, WithTurretMakeBodyInfo info, FacingState facing)
            : base(init, info, () => facing.Angle)
        {
            if (info.HomeTurnStep < 1 || info.HomeTurnStep > 128)
                throw new ArgumentOutOfRangeException(nameof(info.HomeTurnStep), "Use 1 through 128 angle units.");

            makeInfo = info;
            display = facing;
            var sprites = init.Self.Trait<RenderSprites>();
            shadow = new Animation(init.World, sprites.GetImage(init.Self), () => display.Angle);
            shadow.Play(info.MakeShadowSequence);
            sprites.Add(new AnimationWithOffset(shadow, null, () => IsTraitDisabled || !shadowVisible),
                info.Palette, info.IsPlayerPalette);
        }

        protected override void Created(Actor self)
        {
            base.Created(self);
            turret = self.TraitsImplementing<Turreted>().Single(t => t.Name == makeInfo.Turret);
            display.Angle = turret.WorldOrientation.Yaw;
        }

        public override void PlayCustomAnimation(Actor self, string name, Action after = null)
        {
            base.PlayCustomAnimation(self, name, after);
            if (name == makeInfo.MakeSequence)
            {
                shadowVisible = true;
                shadow.PlayThen(makeInfo.MakeShadowSequence, () => shadowVisible = false);
            }
        }

        public override void PlayCustomAnimationBackwards(Actor self, string name, Action after = null)
        {
            if (name != makeInfo.MakeSequence)
            {
                base.PlayCustomAnimationBackwards(self, name, after);
                return;
            }

            display.Angle = turret.WorldOrientation.Yaw;
            reverseComplete = after;
            returningHome = true;
            shadowVisible = true;
            DefaultAnimation.PlayRepeating(NormalizeSequence(self, makeInfo.TurnSequence));
            shadow.PlayRepeating(makeInfo.TurnShadowSequence);
        }

        void ITick.Tick(Actor self)
        {
            if (!returningHome || IsTraitDisabled)
                return;

            var home = turret.Info.InitialFacing;
            // Leave a full tick at the home pose before beginning the reverse sequence.
            if (display.Angle == home)
            {
                returningHome = false;
                var complete = reverseComplete;
                reverseComplete = null;
                base.PlayCustomAnimationBackwards(self, makeInfo.MakeSequence, complete);
                shadow.PlayBackwardsThen(makeInfo.MakeShadowSequence, () => shadowVisible = false);
                return;
            }

            display.Angle = OpenRA.Mods.Common.Util.TickFacing(display.Angle, home, new WAngle(makeInfo.HomeTurnStep));
        }

        public override void CancelCustomAnimation(Actor self)
        {
            returningHome = false;
            reverseComplete = null;
            shadowVisible = false;
            base.CancelCustomAnimation(self);
        }
    }
}
