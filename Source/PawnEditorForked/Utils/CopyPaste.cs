using System;
using System.Linq;
using RimWorld;
using Verse;

namespace PawnEditor;

/// <summary>
/// Copy a pawn's gear and paste it onto another: the copy and paste icons in the colony lists, and
/// Gear > Quick actions (asked for by Буквально 1984-7, Steam, Nov: the icons were easy to miss).
/// </summary>
/// <remarks>
/// Pasting replaces the target's gear in the chosen parts with fresh copies; the copied pawn keeps its own.
/// The clipboard holds the pawn itself, so a paste copies what it wears at that moment.
/// </remarks>
public static partial class PawnEditor
{
    [Flags]
    public enum GearParts
    {
        None = 0,
        Apparel = 1,
        Equipment = 2,
        Inventory = 4,
        All = Apparel | Equipment | Inventory,
    }

    private static Pawn clipboard;

    /// <summary>A discarded pawn (deleted in the editor) has nothing left to copy from.</summary>
    public static bool CanPaste => clipboard is { Discarded: false };

    public static Pawn CopiedPawn => CanPaste ? clipboard : null;

    public static void Copy(Pawn pawn)
    {
        clipboard = pawn;
    }

    public static void ClearClipboard()
    {
        clipboard = null;
    }

    public static void Paste(Pawn into) => Paste(into, GearParts.All);

    public static void Paste(Pawn into, GearParts parts)
    {
        // Onto itself it would destroy the gear first and then copy from nothing.
        if (into == null || !CanPaste || into == clipboard) return;

        if (parts.HasFlag(GearParts.Apparel) && into.apparel != null && clipboard.apparel != null)
        {
            into.apparel.DestroyAll();
            // Captured from the clipboard pawn, applied to the clone: keeps "forced" as well as "locked".
            foreach (var apparel in clipboard.apparel.WornApparel.ToList())
                ApparelWearingState.Capture(clipboard, apparel).WearOn(into, apparel.Clone());
        }

        if (parts.HasFlag(GearParts.Equipment) && into.equipment != null && clipboard.equipment != null)
        {
            into.equipment.DestroyAllEquipment();
            foreach (var eq in clipboard.equipment.AllEquipmentListForReading.ToList())
                EquipmentPlacement.Equip(into, eq.Clone());
        }

        if (parts.HasFlag(GearParts.Inventory) && into.inventory != null && clipboard.inventory != null)
        {
            into.inventory.DestroyAll();
            // FIX #008: Snapshot list to avoid collection-modified errors.
            var items = clipboard.inventory.innerContainer.ToList();
            foreach (var thing in items) into.inventory.innerContainer.TryAdd(thing.Clone(), false);
        }

        Notify_PointsUsed();
        RefreshPawnGraphics(into);
    }

    /// <summary>Whether the pawn has anything in these parts, i.e. whether a paste would replace something.</summary>
    public static bool HasGear(Pawn pawn, GearParts parts) =>
        (parts.HasFlag(GearParts.Apparel) && pawn?.apparel?.WornApparel.Count > 0)
        || (parts.HasFlag(GearParts.Equipment) && pawn?.equipment?.AllEquipmentListForReading.Count > 0)
        || (parts.HasFlag(GearParts.Inventory) && pawn?.inventory?.innerContainer.Count > 0);

    private static T Clone<T>(this T thing) where T : Thing
    {
        var clone = (T)ThingMaker.MakeThing(thing.def, thing.Stuff);
        clone.HitPoints = thing.HitPoints;

        // FIX #008: Copy stackCount, quality, and color.
        clone.stackCount = thing.stackCount;

        if (thing.TryGetComp<CompQuality>() is { } srcQ && clone.TryGetComp<CompQuality>() is { } dstQ)
            dstQ.SetQuality(srcQ.Quality, ArtGenerationContext.Outsider);

        if (thing.TryGetComp<CompColorable>() is { Active: true } srcC && clone.TryGetComp<CompColorable>() is { } dstC)
            dstC.SetColor(srcC.Color);

        if (thing is ThingWithComps twc)
            foreach (var comp in twc.AllComps)
                comp.PostSplitOff(clone);

        // Odyssey unique weapons roll new traits, color and name when made; duplicating keeps them, so does this.
        UniqueWeaponUtility.CopyTo(thing, clone);

        return clone;
    }
}
