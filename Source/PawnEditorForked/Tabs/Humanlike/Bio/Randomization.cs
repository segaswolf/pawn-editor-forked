using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PawnEditor;

public partial class TabWorker_Bio_Humanlike
{
    // First age vanilla checks for a growth-moment trait.
    private const int FirstGrowthCheckAge = 3;
    // Bound for the ungated trait fill, so heavy trait modlists can't loop forever.
    private const int MaxTraitFillAttempts = 20;
    // With Biotech, vanilla only gives sexuality traits from this age.
    private const int SexualityTraitAge = 13;
    // The three vanilla checks against (PawnGenerator.TryGenerateSexualityTraitFor), by defName.
    private static readonly HashSet<string> SexualityTraitNames = new() { "Gay", "Bisexual", "Asexual" };

    public override IEnumerable<FloatMenuOption> GetRandomizationOptions(Pawn pawn)
    {
        // The template's xenotype comes from the pawn's kind and faction: mostly baseliner for a player colony.
        yield return new("PawnEditor.AllFactionXenotype".Translate(), () => RandomizeAll(pawn));
        // Full reroll that keeps the pawn's xenotype (def or custom).
        yield return new("PawnEditor.AllKeepXenotype".Translate(), () => RandomizeAll(pawn, keepXenotype: true));
        yield return new("Appearance".Translate(), () => RandomizeAppearance(pawn));
        yield return new("Traits".Translate(), () => RandomizeTraits(pawn));
        // Separate option, so the plain "Traits" reroll never touches backstory-forced traits.
        if (HasBackstoryForcedTraits(pawn) || ProgressionEducationCompat.HasProficiencies(pawn))
            yield return new("PawnEditor.TraitsIncludingForced".Translate(), () => RandomizeTraits(pawn, true));
        // One entry per trait the reroll may touch; the others stay as they are.
        foreach (var trait in RerollableTraits(pawn))
            yield return new(RerollTraitLabel(trait), () => RerollTrait(pawn, trait));
        yield return new("PawnEditor.ExtraTrait".Translate(), () => AddRandomTrait(pawn));
        yield return new("Skills".Translate(), () => RandomizeSkills(pawn));
        yield return new("Backstory".Translate(), () => RandomizeBackstory(pawn));
        if (pawn.story.Childhood != null && pawn.story.Adulthood != null)
        {
            yield return new("PawnEditor.ChildhoodBackstory".Translate(), () => RandomizeBackstory(pawn, BackstorySlot.Childhood));
            yield return new("PawnEditor.AdulthoodBackstory".Translate(), () => RandomizeBackstory(pawn, BackstorySlot.Adulthood));
        }
        if (VAspirECompat.Active && VAspirECompat.GetFulfillmentNeed(pawn) is { } fulfillment)
            yield return new("PawnEditor.Aspirations".Translate(), () => VAspirECompat.ReinitializeAspirations(fulfillment));
    }

    /// <summary>Rerolls the pawn in place: same pawn, name, faction, relations, gear and health.</summary>
    public static void RandomizeAll(Pawn pawn, bool keepXenotype = false)
    {
        var template = GenerateTemplate(pawn);
        try
        {
            if (!keepXenotype) CopyGenes(template, pawn);
            if (template.gender != pawn.gender) SetGender(pawn, template.gender);
            pawn.ageTracker.AgeBiologicalTicks = template.ageTracker.AgeBiologicalTicks;
            pawn.ageTracker.AgeChronologicalTicks = template.ageTracker.AgeChronologicalTicks;
        }
        finally
        {
            template.Discard(true);
        }

        RandomizeBackstory(pawn);
        RandomizeTraits(pawn);
        RandomizeSkills(pawn); // after backstory and traits, which both affect skills
        RandomizeAppearance(pawn);
    }

    /// <summary>A throwaway pawn of the same kind and life stage, used as the source of random values.</summary>
    private static Pawn GenerateTemplate(Pawn pawn)
    {
        var request = new PawnGenerationRequest(pawn.kindDef, pawn.Faction)
        {
            AllowedDevelopmentalStages = pawn.DevelopmentalStage,
            CanGeneratePawnRelations = false,
            ForbidAnyTitle = true,
        };
        return PawnGenerator.GeneratePawn(request);
    }

    /// <summary>Replaces the pawn's xenotype and its genes with the template's. Quirk-granted genes stay.</summary>
    private static void CopyGenes(Pawn from, Pawn to)
    {
        if (!ModsConfig.BiotechActive || from.genes == null || to.genes == null) return;
        try
        {
            GrantedGenes.RemoveAllExceptGranted(to);
            to.genes.SetXenotypeDirect(from.genes.Xenotype);
            AddGenesSafely(to, from.genes.Endogenes.Select(g => g.def).ToList(), false, "randomized endogenes");
            AddGenesSafely(to, from.genes.Xenogenes.Select(g => g.def).ToList(), true, "randomized xenogenes");
            to.genes.xenotypeName = from.genes.xenotypeName;
            to.genes.iconDef = from.genes.iconDef;
        }
        catch (Exception ex)
        {
            Log.Error($"[Pawn Editor] Randomizing the xenotype failed: {ex.Message}");
        }
    }

    /// <summary>Adds each gene, skipping nulls (removed mods). One failing gene doesn't stop the rest.</summary>
    private static void AddGenesSafely(Pawn pawn, List<GeneDef> geneDefs, bool xenogene, string context)
    {
        if (geneDefs == null) return;
        foreach (var geneDef in geneDefs)
        {
            if (geneDef == null) continue;
            try { pawn.genes.AddGene(geneDef, xenogene); }
            catch (Exception ex) { Log.Warning($"[Pawn Editor] Skipped gene {geneDef.defName} ({context}): {ex.Message}"); }
        }
    }

    public static void RandomizeBackstory(Pawn pawn) => RandomizeBackstory(pawn, null);

    /// <param name="only">Rerolls just this slot; null rerolls both.</param>
    internal static void RandomizeBackstory(Pawn pawn, BackstorySlot? only)
    {
        // A new backstory rerolls skills: keep the passions and levels the user set.
        var skills = SnapshotSkills(pawn);
        if (only != BackstorySlot.Childhood && pawn.story.adulthood != null) RefillBackstorySlot(pawn, BackstorySlot.Adulthood);
        if (only != BackstorySlot.Adulthood && pawn.story.childhood != null) RefillBackstorySlot(pawn, BackstorySlot.Childhood);
        RestoreSkills(pawn, skills);
    }

    private static void RefillBackstorySlot(Pawn pawn, BackstorySlot slot)
    {
        var factionDef = pawn.Faction.def;
        PawnBioAndNameGenerator.FillBackstorySlotShuffled(pawn, slot,
            PawnBioAndNameGenerator.GetBackstoryCategoryFiltersFor(pawn, factionDef), factionDef);
    }

    private static Dictionary<SkillDef, (Passion passion, int level)> SnapshotSkills(Pawn pawn)
    {
        var snapshot = new Dictionary<SkillDef, (Passion passion, int level)>();
        if (pawn.skills?.skills == null) return snapshot;
        foreach (var record in pawn.skills.skills)
            if (record?.def != null)
                snapshot[record.def] = (record.passion, record.levelInt);
        return snapshot;
    }

    private static void RestoreSkills(Pawn pawn, Dictionary<SkillDef, (Passion passion, int level)> snapshot)
    {
        if (pawn.skills?.skills == null) return;
        foreach (var record in pawn.skills.skills)
        {
            if (record?.def == null || !snapshot.TryGetValue(record.def, out var saved)) continue;
            record.passion = saved.passion;
            record.levelInt = saved.level;
        }

        if (VSECompat.Active) VSECompat.SyncPassionHediffs(pawn);
    }

    public static void RandomizeAppearance(Pawn pawn)
    {
        RandomizeStyleItems(pawn);
        RandomizeSkinColorGene(pawn);
        RandomizeHairColorGene(pawn); // after skin: hair color depends on it
        RandomizeShape(pawn);
    }

    private static void RandomizeStyleItems(Pawn pawn)
    {
        pawn.story.hairDef = PawnStyleItemChooser.RandomHairFor(pawn);
        if (!ModLister.IdeologyInstalled) return;
        pawn.style.FaceTattoo = PawnStyleItemChooser.RandomTattooFor(pawn, TattooType.Face);
        pawn.style.BodyTattoo = PawnStyleItemChooser.RandomTattooFor(pawn, TattooType.Body);
        pawn.style.beardDef = PawnStyleItemChooser.RandomBeardFor(pawn);
    }

    private static void RandomizeSkinColorGene(Pawn pawn)
    {
        if (pawn.genes.GetMelaninGene() is { } oldDef && pawn.genes.GetGene(oldDef) is { } oldGene) pawn.genes.RemoveGene(oldGene);
        if (PawnSkinColors.RandomSkinColorGene(pawn) is { } newDef) pawn.genes.AddGene(newDef, false);
    }

    private static void RandomizeHairColorGene(Pawn pawn)
    {
        if (pawn.genes.GetHairColorGene() is { } oldDef && pawn.genes.GetGene(oldDef) is { } oldGene) pawn.genes.RemoveGene(oldGene);
        if (PawnHairColors.RandomHairColorGene(pawn.story.SkinColorBase) is { } newDef)
        {
            pawn.genes.AddGene(newDef, false);
            return;
        }

        pawn.story.HairColor = PawnHairColors.RandomHairColor(pawn, pawn.story.SkinColorBase, pawn.ageTracker.AgeBiologicalYears);
        Log.Error("No hair color gene for " + pawn.LabelShort + ". Getting random color as fallback.");
    }

    /// <summary>Rerolls body and head type. Sex is left alone.</summary>
    public static void RandomizeShape(Pawn pawn)
    {
        var headTypes = HeadTypeCandidates(pawn);
        pawn.story.bodyType = PawnGenerator.GetBodyTypeFor(pawn);
        pawn.story.headType = headTypes.RandomElement();
        PawnEditor.RefreshPawnGraphics(pawn);
    }

    private static IEnumerable<HeadTypeDef> HeadTypeCandidates(Pawn pawn)
    {
        var headTypes = DefDatabase<HeadTypeDef>.AllDefs.Where(h => h.gender != pawn.gender.Opposite() && h.randomChosen);
        if (!HARCompat.Active) return headTypes;
        // HAR rejects head types whose gender doesn't match the pawn.
        return HARCompat.FilterHeadTypes(headTypes, pawn).Where(type => type.gender == Gender.None || type.gender == pawn.gender);
    }

    /// <summary>Traits required by the pawn's kindDef or backstories (not gene-granted ones).</summary>
    private static List<TraitRequirement> GetTraitRequirements(Pawn pawn) =>
        (pawn.kindDef.forcedTraits ?? Enumerable.Empty<TraitRequirement>()).Concat(pawn.story.AllBackstories.SelectMany(
                backstory => backstory.forcedTraits ?? Enumerable.Empty<BackstoryTrait>(),
                (_, backstoryTrait) => new TraitRequirement { def = backstoryTrait.def, degree = backstoryTrait.degree }))
            .ToList();

    private static bool IsRequiredTrait(Trait trait, List<TraitRequirement> requirements) =>
        requirements.Any(req => req.def == trait.def && req.degree == trait.degree);

    private static bool HasBackstoryForcedTraits(Pawn pawn)
    {
        if (pawn?.story?.traits?.allTraits == null) return false;
        var requirements = GetTraitRequirements(pawn);
        return pawn.story.traits.allTraits.Any(trait => trait.sourceGene == null && IsRequiredTrait(trait, requirements));
    }

    /// <param name="includeForced">Also reroll kindDef/backstory-forced traits. Gene-granted traits are always kept.</param>
    private static void RandomizeTraits(Pawn pawn, bool includeForced = false)
    {
        var traits = pawn.story.traits;
        var kept = KeptTraits(pawn, includeForced);
        // Snapshot before removing, so an empty reroll can put them back.
        var previousTraits = traits.allTraits.Except(kept).ToList();
        foreach (var trait in previousTraits) traits.RemoveTrait(trait, true);

        // Gene and proficiency traits don't count towards the target: with Progression: Education a pawn can
        // already hold three proficiency traits, and counting them meant no trait was ever rolled.
        var uncounted = kept.Count(trait => trait.sourceGene != null || ProgressionEducationCompat.IsProficiencyTrait(trait.def)
                                            || IsekaiLevelingCompat.IsSystemTrait(trait.def));
        var targetCount = uncounted + Mathf.Min(GrowthUtility.GrowthMomentAges.Length, PawnGenerator.TraitsCountRange.RandomInRange);
        GainGrowthMomentTraits(pawn, targetCount);
        FillRemainingTraits(pawn, targetCount);
        RestoreTraitsIfNoneRolled(pawn, previousTraits, kept.Count);

        // Proficiencies are schooling, not personality: only the forced reroll touches them (within their track).
        if (includeForced) ProgressionEducationCompat.RandomizeProficiencies(pawn);
        AddSexualityTraits(pawn);
    }

    /// <summary>Traits a single reroll may swap: the ones the plain "Traits" reroll would remove.</summary>
    internal static List<Trait> RerollableTraits(Pawn pawn)
    {
        if (pawn?.story?.traits?.allTraits == null) return new List<Trait>();
        var kept = KeptTraits(pawn, false);
        return pawn.story.traits.allTraits.Where(trait => !kept.Contains(trait)).ToList();
    }

    /// <summary>Why the single reroll leaves this trait alone, for its tooltip; null when it doesn't.</summary>
    /// <remarks>Same order as <see cref="KeptTraits"/>. Without it the tooltip just lacked the reroll line and
    /// gave no reason (Segas, 23 Nov, an Undergrounder in pregame).</remarks>
    internal static string RerollLockReason(Pawn pawn, Trait trait)
    {
        if (trait.sourceGene != null) return "PawnEditor.TraitLocked.Gene".Translate(trait.sourceGene.LabelCap);
        if (ProgressionEducationCompat.IsProficiencyTrait(trait.def)) return "PawnEditor.TraitLocked.Proficiency".Translate();
        if (IsekaiLevelingCompat.IsSystemTrait(trait.def)) return "PawnEditor.TraitLocked.Isekai".Translate();

        var backstory = pawn.story.AllBackstories.FirstOrDefault(b =>
            b.forcedTraits?.Any(forced => forced.def == trait.def && forced.degree == trait.Degree) == true);
        if (backstory != null) return "PawnEditor.TraitLocked.Backstory".Translate(backstory.TitleCapFor(pawn.gender));
        if (pawn.kindDef.forcedTraits?.Any(forced => forced.def == trait.def && forced.degree == trait.Degree) == true)
            return "PawnEditor.TraitLocked.PawnKind".Translate(pawn.kindDef.LabelCap.Resolve());
        return null;
    }

    internal static string RerollTraitLabel(Trait trait) => "PawnEditor.OneTrait".Translate(trait.LabelCap);

    /// <summary>
    /// Swaps one trait for a random one and leaves the rest alone. Goes through the trait menu's path, so
    /// skill bonuses follow the change like a manual add or remove. A sexuality trait rerolls the sexuality.
    /// </summary>
    internal static void RerollTrait(Pawn pawn, Trait trait)
    {
        if (pawn?.story?.traits?.allTraits.Contains(trait) != true) return;
        var rerolled = false;
        ListingMenu_Trait.ApplyTraitDeltaAndRefresh(pawn, () =>
        {
            pawn.story.traits.RemoveTrait(trait, true);
            rerolled = IsSexualityTrait(trait.def) ? RerollSexuality(pawn, trait.def) : GainOtherTrait(pawn, trait.def);
            if (!rerolled) pawn.story.traits.GainTrait(new Trait(trait.def, trait.Degree, trait.ScenForced));
        });
        if (!rerolled)
            Messages.Message("PawnEditor.OneTraitFailed".Translate(trait.LabelCap), MessageTypeDefOf.RejectInput, false);
    }

    /// <summary>One more random trait, keeping all the others. Requested by 2ScoopsPlz (Steam, 13 Oct).</summary>
    internal static void AddRandomTrait(Pawn pawn)
    {
        if (pawn?.story?.traits == null) return;
        var added = false;
        ListingMenu_Trait.ApplyTraitDeltaAndRefresh(pawn, () => added = GainOtherTrait(pawn, null));
        if (!added)
            Messages.Message("PawnEditor.ExtraTraitFailed".Translate(), MessageTypeDefOf.RejectInput, false);
    }

    private static bool IsSexualityTrait(TraitDef def) => def != null && SexualityTraitNames.Contains(def.defName);

    /// <summary>A random trait the pawn doesn't have, other than <paramref name="removed"/> (if any) and other than a sexuality.</summary>
    private static bool GainOtherTrait(Pawn pawn, TraitDef removed)
    {
        var traits = pawn.story.traits;
        for (var attempt = 0; attempt < MaxTraitFillAttempts; attempt++)
        {
            var trait = PawnGenerator.GenerateTraitsFor(pawn, 1, null, true).FirstOrFallback();
            if (trait == null || trait.def == removed || IsSexualityTrait(trait.def) || traits.allTraits.Any(t => t.def == trait.def))
                continue;
            traits.GainTrait(trait);
            return true;
        }
        return false;
    }

    /// <summary>Vanilla's sexuality roll, retried until it lands somewhere new (no trait counts: straight).</summary>
    private static bool RerollSexuality(Pawn pawn, TraitDef removed)
    {
        for (var attempt = 0; attempt < MaxTraitFillAttempts; attempt++)
        {
            PawnGenerator.TryGenerateSexualityTraitFor(pawn, true);
            var rolled = pawn.story.traits.allTraits.FirstOrDefault(t => IsSexualityTrait(t.def));
            if (rolled == null || rolled.def != removed) return true;
            pawn.story.traits.RemoveTrait(rolled, true);
        }
        return false;
    }

    /// <summary>Traits the reroll must not remove.</summary>
    private static HashSet<Trait> KeptTraits(Pawn pawn, bool includeForced)
    {
        var requirements = GetTraitRequirements(pawn);
        return pawn.story.traits.allTraits
            .Where(trait => trait.sourceGene != null
                // Proficiency traits have commonality 0: the generator could never roll them back.
                || ProgressionEducationCompat.IsProficiencyTrait(trait.def)
                // Isekai rank and title traits follow the level; they have commonality 0 too.
                || IsekaiLevelingCompat.IsSystemTrait(trait.def)
                || (!includeForced && IsRequiredTrait(trait, requirements)))
            .ToHashSet();
    }

    /// <summary>One trait per growth birthday the pawn has passed, like vanilla.</summary>
    private static void GainGrowthMomentTraits(Pawn pawn, int targetCount)
    {
        var traits = pawn.story.traits;
        var age = pawn.ageTracker.AgeBiologicalYears;
        for (var year = FirstGrowthCheckAge; year <= age && traits.allTraits.Count < targetCount; year++)
        {
            if (!GrowthUtility.IsGrowthBirthday(year)) continue;
            var trait = PawnGenerator.GenerateTraitsFor(pawn, 1, null, true).FirstOrFallback();
            if (trait != null) traits.GainTrait(trait);
        }
    }

    /// <summary>Fills the rest without the birthday gate: young pawns, or modlists where candidates keep conflicting.</summary>
    private static void FillRemainingTraits(Pawn pawn, int targetCount)
    {
        var traits = pawn.story.traits;
        for (var attempt = 0; attempt < MaxTraitFillAttempts && traits.allTraits.Count < targetCount; attempt++)
        {
            var trait = PawnGenerator.GenerateTraitsFor(pawn, 1, null, true).FirstOrFallback();
            if (trait != null && !traits.allTraits.Any(t => t.def == trait.def)) traits.GainTrait(trait);
        }
    }

    /// <summary>If the reroll added nothing beyond the kept traits, gives back the old ones instead of leaving none.</summary>
    private static void RestoreTraitsIfNoneRolled(Pawn pawn, List<Trait> previousTraits, int keptCount)
    {
        var traits = pawn.story.traits;
        if (traits.allTraits.Count > keptCount || previousTraits.Count == 0) return;
        foreach (var trait in previousTraits)
            traits.GainTrait(new Trait(trait.def, trait.Degree, trait.ScenForced));
        Messages.Message("Pawn Editor: couldn't generate new traits for this pawn, kept the existing ones.",
            MessageTypeDefOf.RejectInput, false);
    }

    /// <summary>The sexuality step vanilla runs after generating traits.</summary>
    private static void AddSexualityTraits(Pawn pawn)
    {
        if (PawnGenerator.HasSexualityTrait(pawn)) return;

        if (LovePartnerRelationUtility.HasAnyLovePartnerOfTheSameGender(pawn)
            || LovePartnerRelationUtility.HasAnyExLovePartnerOfTheSameGender(pawn))
            pawn.story.traits.GainTrait(new(TraitDefOf.Gay, PawnGenerator.RandomTraitDegree(TraitDefOf.Gay)));

        if (!ModsConfig.BiotechActive || pawn.ageTracker.AgeBiologicalYears >= SexualityTraitAge)
            PawnGenerator.TryGenerateSexualityTraitFor(pawn, true);
    }

    private static void RandomizeSkills(Pawn pawn)
    {
        foreach (var skillRecord in pawn.skills.skills) skillRecord.passion = Passion.None;
        PawnGenerator.GenerateSkills(pawn, new(pawn.kindDef, pawn.Faction));
        // GenerateSkills sets vanilla passions; drop any orphan VSE passion hediffs.
        if (VSECompat.Active) VSECompat.SyncPassionHediffs(pawn);
    }
}
