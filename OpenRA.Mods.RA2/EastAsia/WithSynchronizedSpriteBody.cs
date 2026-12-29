using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.EastAsia.Traits
{
    [Desc("Uses the named sprite body's current frame for a matching overlay sequence.")]
    public class WithSynchronizedSpriteBodyInfo : WithSpriteBodyInfo
    {
        public readonly string SourceBody = "body";
        public readonly Dictionary<string, string> SequenceMap = new();

        public override object Create(ActorInitializer init)
        {
            return new WithSynchronizedSpriteBody(init, this);
        }
    }

    public class WithSynchronizedSpriteBody : WithSpriteBody
    {
        readonly WithSynchronizedSpriteBodyInfo synchronizedInfo;
        WithSpriteBody source;

        public WithSynchronizedSpriteBody(ActorInitializer init, WithSynchronizedSpriteBodyInfo info)
            : base(init, info)
        {
            synchronizedInfo = info;
        }

        protected override void Created(Actor self)
        {
            // RenderSprites updates registered animations in order. The source body
            // must precede this layer so both render the same frame in each tick.
            source = self.TraitsImplementing<WithSpriteBody>()
                .TakeWhile(body => body != this)
                .Single(body => body.Info.Name == synchronizedInfo.SourceBody);
            base.Created(self);
        }

        protected override void TraitEnabled(Actor self)
        {
            CancelCustomAnimation(self);
        }

        public override void CancelCustomAnimation(Actor self)
        {
            DefaultAnimation.PlayFetchIndex(NormalizeSequence(self, Info.Sequence),
                () => FetchFrame(self));
        }

        public void Synchronize(WithSpriteBody sourceBody)
        {
            if (source == sourceBody && DefaultAnimation.CurrentSequence != null)
                DefaultAnimation.Tick(0);
        }

        int FetchFrame(Actor self)
        {
            var sourceAnimation = source.DefaultAnimation;
            // A source created while its condition is false has no sequence yet.
            // Hold the matching initial pose until that source first starts.
            if (sourceAnimation.CurrentSequence == null)
                return 0;

            var sourceName = RenderSprites.UnnormalizeSequence(sourceAnimation.CurrentSequence.Name);
            var sequence = synchronizedInfo.SequenceMap.TryGetValue(sourceName, out var mapped)
                ? mapped : Info.Sequence;
            sequence = NormalizeSequence(self, sequence);
            if (DefaultAnimation.CurrentSequence.Name != sequence)
                DefaultAnimation.ReplaceAnim(sequence);

            return sourceAnimation.CurrentFrame;
        }
    }
}
