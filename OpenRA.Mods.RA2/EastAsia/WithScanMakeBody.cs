using System;
using OpenRA.Traits;

namespace OpenRA.Mods.EastAsia.Traits
{
    public class WithScanMakeBodyInfo : WithRetainedSpriteBodyInfo
    {
        [SequenceReference]
        public readonly string MakeSequence = "make";

        [SequenceReference]
        public readonly string ReturnSequence = "return-home";

        public override object Create(ActorInitializer init)
        {
            return new WithScanMakeBody(init, this);
        }
    }

    // A scanning upper assembly reaches heading zero before its fixed-facing
    // make sequence reverses. The normal make trait still owns sale completion.
    public class WithScanMakeBody : WithRetainedSpriteBody, ITick
    {
        readonly WithScanMakeBodyInfo scanInfo;
        bool returningHome;
        bool homeSettled;
        int heading;
        int headings;
        int direction;
        Action reverseComplete;

        public WithScanMakeBody(ActorInitializer init, WithScanMakeBodyInfo info)
            : base(init, info)
        {
            scanInfo = info;
        }

        public override void PlayCustomAnimationBackwards(Actor self, string name, Action after = null)
        {
            if (name != scanInfo.MakeSequence)
            {
                base.PlayCustomAnimationBackwards(self, name, after);
                return;
            }

            heading = DefaultAnimation.CurrentFrame;
            headings = DefaultAnimation.CurrentSequence.Length;
            direction = heading <= headings / 2 ? -1 : 1;
            reverseComplete = after;
            returningHome = true;
            homeSettled = false;
            DefaultAnimation.PlayFetchIndex(NormalizeSequence(self, scanInfo.ReturnSequence), () => heading);
            SynchronizeLayers(self);
        }

        public override void PlayCustomAnimation(Actor self, string name, Action after = null)
        {
            base.PlayCustomAnimation(self, name, after);
            SynchronizeLayers(self);
        }

        void SynchronizeLayers(Actor self)
        {
            foreach (var layer in self.TraitsImplementing<WithSynchronizedSpriteBody>())
                layer.Synchronize(this);
        }

        void ITick.Tick(Actor self)
        {
            if (!returningHome || IsTraitDisabled)
                return;

            if (heading == 0)
            {
                // Keep one complete game tick at home before folding begins.
                if (!homeSettled)
                {
                    homeSettled = true;
                    return;
                }

                returningHome = false;
                var complete = reverseComplete;
                reverseComplete = null;
                base.PlayCustomAnimationBackwards(self, scanInfo.MakeSequence, () =>
                {
                    complete?.Invoke();
                    // The make trait queues its final frame hold at frame end.
                    // Run after that hold so damage and shadow variants agree.
                    self.World.AddFrameEndTask(w =>
                    {
                        if (self.Disposed || DefaultAnimation.CurrentSequence.Name != scanInfo.MakeSequence)
                            return;

                        DefaultAnimation.ReplaceAnim(NormalizeSequence(self, scanInfo.MakeSequence));
                        SynchronizeLayers(self);
                    });
                });
                SynchronizeLayers(self);
                return;
            }

            heading = (heading + direction + headings) % headings;
        }

        public override void CancelCustomAnimation(Actor self)
        {
            returningHome = false;
            reverseComplete = null;
            base.CancelCustomAnimation(self);
            SynchronizeLayers(self);
        }
    }
}
