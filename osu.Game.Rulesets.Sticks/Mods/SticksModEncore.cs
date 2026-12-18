using osu.Framework.Localisation;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Sticks.Beatmaps;

namespace osu.Game.Rulesets.Sticks.Mods
{
    public class SticksModEncore : Mod, IApplicableToBeatmapConverter
    {
        public override string Name => "Encore";
        public override string Acronym => "EN";
        public override LocalisableString Description => "Play click rhythms and opposite-hand accents on converted maps.";
        public override ModType Type => ModType.Conversion;
        public override bool Ranked => false;

        public void ApplyToBeatmapConverter(IBeatmapConverter beatmapConverter)
        {
            if (beatmapConverter is SticksBeatmapConverter sticksConverter)
                sticksConverter.AddClickNotes = true;
        }
    }

    public class SticksModDoubleEncore : Mod, IApplicableToBeatmapConverter
    {
        public override string Name => "Double Encore";
        public override string Acronym => "DE";
        public override LocalisableString Description => "Play Encore rhythms with held buttons and opposite-hand replies.";
        public override ModType Type => ModType.Conversion;
        public override bool Ranked => false;

        public void ApplyToBeatmapConverter(IBeatmapConverter beatmapConverter)
        {
            if (beatmapConverter is SticksBeatmapConverter converter)
            {
                converter.AddClickNotes = true;
                converter.AddClickHolds = true;
            }
        }
    }
}
