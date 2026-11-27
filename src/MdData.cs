using System;
using System.Collections.Generic;

namespace Mephisto
{
    // Static Mirror Dungeon data, from Charge-Grinder (teams.py / paths.py).
    public sealed class KeywordInfo
    {
        public string Name;          // template of the keyword icon on gifts ("Burn")
        public Pt StartPos;          // keyword button on the starting E.G.O gift screen
        public int StartGift;        // which of the starting gifts to take (0 or 1)
        public bool Status;          // status keyword (sin team) vs damage type
        public string[] Buy;         // preferred gifts (templates in assets\ui\teams\<Name>\gifts)
    }

    // A fusion that always gives the same gift: Parts (2-3 gift ids) -> Result.
    public sealed class Recipe
    {
        public readonly string Keyword, Result;
        public readonly string[] Parts;
        public bool Hard;   // the parts only show up in Hard
        public Recipe(string keyword, string result, params string[] parts) { Keyword = keyword; Result = result; Parts = parts; }
        public override string ToString() { return Result + " = " + string.Join(" + ", Parts); }
    }

    public static class MdData
    {
        public static readonly string[] KeywordNames = { "Burn", "Bleed", "Tremor", "Rupture", "Sinking", "Poise", "Charge", "Slash", "Pierce", "Blunt" };

        public static readonly Dictionary<string, KeywordInfo> Keywords = new Dictionary<string, KeywordInfo>(StringComparer.OrdinalIgnoreCase)
        {
            { "Burn", new KeywordInfo { Name = "Burn", StartPos = new Pt(315, 370), StartGift = 0, Status = true,
                Buy = new[] { "glimpse", "wing", "dust", "stew", "paraffin", "ash", "disk", "hellterfly", "fiery" } } },
            { "Bleed", new KeywordInfo { Name = "Bleed", StartPos = new Pt(535, 370), StartGift = 0, Status = true,
                Buy = new[] { "redstained", "gossypium", "smokeswires", "millarca", "muzzle", "hymn", "contaminatedneedle", "fracturedblade", "scripture", "rustedknife", "clerid" } } },
            { "Tremor", new KeywordInfo { Name = "Tremor", StartPos = new Pt(755, 370), StartGift = 0, Status = true,
                Buy = new[] { "downpour", "truthbell", "cogs", "nixie", "synaesthesia", "spanner", "clockwork", "biovial", "eyeball", "bracelet", "reverberation" } } },
            { "Rupture", new KeywordInfo { Name = "Rupture", StartPos = new Pt(975, 370), StartGift = 1, Status = true,
                Buy = new[] { "thrill", "breast", "thunderbranch", "battery", "rope", "bundle", "umbrella", "lamp" } } },
            { "Sinking", new KeywordInfo { Name = "Sinking", StartPos = new Pt(315, 665), StartGift = 0, Status = true,
                Buy = new[] { "musicsheet", "midwinter", "tangledbones", "headlessportrait", "compass", "crumbs", "meltedspring", "redorder" } } },
            { "Poise", new KeywordInfo { Name = "Poise", StartPos = new Pt(535, 665), StartGift = 1, Status = true,
                Buy = new[] { "clearmirror", "nebulizer", "clover", "recollection", "pendant", "horseshoe", "bamboohat", "brokenblade", "finifugality", "devil" } } },
            { "Charge", new KeywordInfo { Name = "Charge", StartPos = new Pt(755, 665), StartGift = 0, Status = true,
                Buy = new[] { "gloves", "forcefield", "bolt", "wristguards", "imitativegenerator", "vitae", "employeecard", "batterysocket" } } },
            { "Slash", new KeywordInfo { Name = "Slash", StartPos = new Pt(975, 665), StartGift = 1, Status = false, Buy = new[] { "slashmemory" } } },
            { "Pierce", new KeywordInfo { Name = "Pierce", StartPos = new Pt(315, 840), StartGift = 1, Status = false, Buy = new[] { "piercememory" } } },
            { "Blunt", new KeywordInfo { Name = "Blunt", StartPos = new Pt(535, 840), StartGift = 0, Status = false, Buy = new[] { "bluntmemory" } } },
        };

        public static KeywordInfo Keyword(string name)
        {
            KeywordInfo k;
            if (name != null && Keywords.TryGetValue(name.Trim(), out k)) return k;
            return Keywords["Burn"];
        }

        // Known theme packs (floor numbers for Normal / Hard). Names are compared after removing spaces and symbols,
        // so "Hell's Chicken" read by OCR matches "HellsChicken".
        public static readonly Dictionary<string, int[][]> Packs = new Dictionary<string, int[][]>(StringComparer.OrdinalIgnoreCase)
        {
            { "TheForgotten", F(new[] { 1 }, new[] { 1 }) }, { "TheOutcast", F(new[] { 1 }, new[] { 1 }) },
            { "FlatbrokeGamblers", F(new[] { 1, 2 }, new[] { 1 }) }, { "AutomatedFactory", F(new[] { 1, 2 }, new[] { 1, 2 }) },
            { "TheUnloving", F(new[] { 1, 2 }, new[] { 1, 2 }) }, { "NagelundHammer", F(new[] { 1 }, new[] { 1 }) },
            { "FaithErosion", F(new[] { 1, 2 }, new[] { 1 }) }, { "TheUnconfronting", F(new[] { 3 }, new[] { 2, 3 }) },
            { "NestWorkshopandTechnology", F(new[] { 1, 2 }, new[] { 1 }) }, { "FallingFlowers", F(new[] { 3 }, new[] { 2, 3 }) },
            { "TearfulThings", F(new[] { 4, 5 }, new[] { 3, 4 }) }, { "TheUnchanging", F(new int[0], new[] { 4, 5 }) },
            { "LakeWorld", F(new[] { 2 }, new[] { 1 }) }, { "CrawlingAbyss", F(new[] { 4, 5 }, new[] { 3, 4 }) },
            { "TheEvilDefining", F(new int[0], new[] { 4, 5 }) }, { "DregsoftheManor", F(new[] { 3 }, new[] { 1 }) },
            { "ACertainWorld", F(new[] { 4, 5 }, new[] { 3, 4 }) }, { "TheHeartbreaking", F(new int[0], new[] { 5 }) },
            { "LaManchalandReopening", F(new int[0], new[] { 5 }) }, { "TheInfiniteProcession", F(new int[0], new[] { 5 }) },
            { "TheDreamEnding", F(new int[0], new[] { 5 }) }, { "FourHousesandGreed", F(new int[0], new[] { 5 }) },
            { "TheSurrenderedWitnessing", F(new int[0], new[] { 5 }) }, { "CharmWanderDoubt", F(new[] { 4, 5 }, new[] { 3, 4 }) },
            { "Textbook", F(new int[0], new[] { 5 }) }, { "BladeandArtwork", F(new int[0], new[] { 5 }) },
            { "TheUnsevering", F(new int[0], new[] { 5 }) }, { "HellsChicken", F(new[] { 2 }, new[] { 2 }) },
            { "SEA", F(new[] { 2 }, new[] { 2, 3 }) }, { "MiracleinDistrict20", F(new[] { 4 }, new[] { 3, 4 }) },
            { "toClaimTheirBones", F(new[] { 4, 5 }, new[] { 3, 4 }) }, { "TimekillingTime", F(new[] { 4, 5 }, new[] { 4, 5 }) },
            { "MurderontheWARPExpress", F(new[] { 4, 5 }, new[] { 4, 5 }) }, { "TheNoonofViolet", F(new[] { 4 }, new[] { 3, 4 }) },
            { "FullStoppedbyaBullet", F(new[] { 4 }, new[] { 3, 4 }) }, { "LCBRegularCheckup", F(new[] { 5 }, new[] { 5 }) },
            { "NocturnalSweeping", F(new[] { 5 }, new[] { 5 }) }, { "HatredandDespair", F(new[] { 3, 4 }, new[] { 3, 4 }) },
            { "SpringCultivation", F(new[] { 5 }, new[] { 5 }) }, { "TheDuskofAmber", F(new[] { 4, 5 }, new[] { 4, 5 }) },
            { "TwiningThreads", F(new[] { 5 }, new[] { 5 }) }, { "SlicersDicers", F(new[] { 5 }, new[] { 4 }) },
            { "TobeCleaved", F(new[] { 2, 3 }, new[] { 1, 2 }) }, { "PiercersPenetrators", F(new[] { 5 }, new[] { 4 }) },
            { "TobePierced", F(new[] { 2, 3 }, new[] { 1, 2 }) }, { "CrushersBreakers", F(new[] { 5 }, new[] { 4 }) },
            { "TobeCrushed", F(new[] { 2, 3 }, new[] { 1, 2 }) }, { "RepressedWrath", F(new[] { 4, 5 }, new[] { 3, 4 }) },
            { "EmotionalRepression", F(new[] { 3 }, new[] { 2 }) }, { "AddictingLust", F(new[] { 4, 5 }, new[] { 3, 4 }) },
            { "EmotionalSeduction", F(new[] { 3 }, new[] { 2 }) }, { "TreadwheelSloth", F(new[] { 4, 5 }, new[] { 3, 4 }) },
            { "EmotionalIndolence", F(new[] { 3 }, new[] { 2 }) }, { "DevouredGluttony", F(new[] { 4, 5 }, new[] { 3, 4 }) },
            { "EmotionalCraving", F(new[] { 3 }, new[] { 2 }) }, { "DegradedGloom", F(new[] { 4, 5 }, new[] { 3, 4 }) },
            { "EmotionalFlood", F(new[] { 3 }, new[] { 2 }) }, { "VainPride", F(new[] { 4, 5 }, new[] { 3, 4 }) },
            { "EmotionalSubservience", F(new[] { 3 }, new[] { 2 }) }, { "InsignificantEnvy", F(new[] { 4, 5 }, new[] { 3, 4 }) },
            { "EmotionalJudgment", F(new[] { 3 }, new[] { 2 }) }, { "MnesticExperience", F(new[] { 5 }, new[] { 5 }) },
        };

        static int[][] F(int[] normal, int[] hard) { return new[] { normal, hard }; }

        // Slow or deadly packs that Charge-Grinder avoids by default.
        public static readonly string[] AvoidNormal =
        {
            "AutomatedFactory", "TheUnloving", "FaithErosion", "TobeCrushed", "TheNoonofViolet",
            "MurderontheWARPExpress", "FullStoppedbyaBullet", "VainPride", "CrawlingAbyss", "TimekillingTime",
            "NocturnalSweeping", "toClaimTheirBones", "TheDuskofAmber", "CharmWanderDoubt"
        };

        public static readonly string[] AvoidHard =
        {
            "TheNoonofViolet", "MurderontheWARPExpress", "FullStoppedbyaBullet", "TimekillingTime",
            "NocturnalSweeping", "Line4", "Line3", "toClaimTheirBonesBokGak", "TheEvilDefining",
            "SinkingDeluge", "PoisedBreathing", "InertSloth", "EmotionalFlood", "CrawlingAbyss",
            "TreadwheelSloth", "VainPride", "PitifulEnvy", "TyrannicalPride", "UnrelentingMight",
            "Line5", "TheSurrenderedWitnessing", "ImpenetrablePath", "TheDuskofAmber",
            "CharmWanderDoubt", "Textbook", "BladeandArtwork", "TheUnsevering"
        };

        // Fusion recipes with a fixed result (Charge-Grinder's fuse1-4 lists). Ids are template names of the gift icons.
        public static readonly Recipe[] Recipes =
        {
            new Recipe("Burn", "book", "stew", "paraffin"),
            new Recipe("Burn", "soothe", "book", "dust", "ash"),
            new Recipe("Burn", "purloinedflame", "disk", "hearthflame", "intellect") { Hard = true },
            new Recipe("Bleed", "devotion", "millarca", "hymn"),
            new Recipe("Bleed", "redmist", "devotion", "smokeswires", "muzzle"),
            new Recipe("Bleed", "hemorrhagicshock", "bloodsack", "rustedknife", "ironstake") { Hard = true },
            new Recipe("Tremor", "oscillation", "truthbell", "cogs", "nixie"),
            new Recipe("Tremor", "epicenter", "wobblingkeg", "gemstone") { Hard = true },
            new Recipe("Tremor", "vibrobell", "epicenter", "clockwork", "venomousskin") { Hard = true },
            new Recipe("Rupture", "trance", "battery", "rope", "bundle"),
            new Recipe("Rupture", "effigy", "apocalypse", "bonestake") { Hard = true },
            new Recipe("Rupture", "ruin", "effigy", "thunderbranch", "gun") { Hard = true },
            new Recipe("Sinking", "musicsheet", "midwinter", "tangledbones", "headlessportrait"),
            new Recipe("Sinking", "globe", "overcoat", "cantabile") { Hard = true },
            new Recipe("Sinking", "wave", "globe", "distantstar", "thornypath") { Hard = true },
            new Recipe("Poise", "reminiscence", "recollection", "pendant"),
            new Recipe("Poise", "luckypouch", "reminiscence", "clover", "horseshoe"),
            new Recipe("Poise", "spirits", "endorphinkit", "angel", "devil") { Hard = true },
            new Recipe("Charge", "T-1", "forcefield", "bolt", "wristguards"),
            new Recipe("Charge", "insulator", "minitelepole", "UPS") { Hard = true },
            new Recipe("Charge", "T-5", "insulator", "rod", "vitae") { Hard = true },
        };

        public static Recipe RecipeFor(string result)
        {
            foreach (var r in Recipes) if (r.Result.Equals(result.Trim(), StringComparison.OrdinalIgnoreCase)) return r;
            return null;
        }

        // Packs with useful unique gifts that Charge-Grinder prefers.
        public static readonly string[] PreferDefault = { "TheOutcast", "HellsChicken", "LCBRegularCheckup" };

        public static List<string> SplitNames(string csv)
        {
            var l = new List<string>();
            if (string.IsNullOrWhiteSpace(csv)) return l;
            foreach (var p in csv.Split(',', ';', '\n'))
            {
                string t = p.Trim();
                if (t.Length > 0) l.Add(t);
            }
            return l;
        }
    }
}
