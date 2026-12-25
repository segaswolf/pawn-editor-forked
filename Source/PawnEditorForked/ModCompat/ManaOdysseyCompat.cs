using System;
using System.Xml;
using HarmonyLib;
using Verse;

namespace PawnEditor;

/// <summary>
/// Optional support for Mana Odyssey (JellyCreative.AManaOdyssey, workshop 3846855664). Requested by Rox (Steam,
/// 11 Dec): blueprints and duplicates kept the magic traits and gear but lost core refinement and spell points.
/// </summary>
/// <remarks>
/// <para>Read in its shipped source (v1.0.5): everything a mage has (core refinement, affinities, spells and their
/// levels, spell points, passives, slots) lives in <c>ManaOdyssey.Core.CompManaCore</c> and is saved by its
/// <c>PostExposeData</c>. There is no public API to capture it, so <see cref="CompScribe"/> copies it through that same
/// save code. Its spells are not abilities and its health hediff saves nothing, so the comp is the whole of it.</para>
/// <para>No <c>SyncTraits</c> after loading: the traits and the core's hediff are already copied with the rest of the pawn,
/// and the core's own trait memo comes along, so they agree. Calling it on a pawn whose core was never rolled put
/// freshly rolled magic traits on the copy that the original didn't have (caught by the duplicate and blueprint
/// trait tests, 25 Dec).</para>
/// <para>Known limit: a spell made in the Spellforge exists only in the save that forged it; a blueprint taken to
/// another save loses it.</para>
/// </remarks>
[ModCompat("JellyCreative.AManaOdyssey")]
public static class ManaOdysseyCompat
{
    public static string Name = "Mana Odyssey";
    private const string BlueprintNode = "manaOdyssey";

    private static readonly Type CompType = AccessTools.TypeByName("ManaOdyssey.Core.CompManaCore");

    public static bool Active => CompType != null;

    /// <summary>For <see cref="ModCompatReport"/>: the comp was found; its own save code does the rest.</summary>
    public static bool Available => Active;

    public static bool HasCore(Pawn pawn) => GetComp(pawn) != null;

    /// <summary>The pawn's whole magic state as XML, or null.</summary>
    public static string Capture(Pawn pawn)
    {
        var comp = GetComp(pawn);
        if (comp == null) return null;
        return Diagnostics.Run("Reading Mana Odyssey core", pawn, () => CompScribe.Save(comp));
    }

    /// <summary>Puts a state captured with <see cref="Capture"/> on the pawn.</summary>
    public static void Apply(Pawn pawn, string data)
    {
        var comp = GetComp(pawn);
        if (comp == null || data.NullOrEmpty()) return;
        Diagnostics.Run("Setting Mana Odyssey core", pawn, () => { CompScribe.Load(comp, data); });
    }

    public static void CopyData(Pawn source, Pawn destination) => Apply(destination, Capture(source));

    public static void WriteBlueprint(XmlWriter writer, Pawn pawn)
    {
        var data = Capture(pawn);
        if (data.NullOrEmpty()) return;
        writer.WriteStartElement(BlueprintNode);
        writer.WriteAttributeString("MayRequire", "jellycreative.amanaodyssey");
        writer.WriteString(data);
        writer.WriteEndElement();
    }

    /// <summary>Blueprints saved without the mod have no node; the pawn keeps the core it rolled.</summary>
    public static void LoadBlueprint(Pawn pawn, XmlNode root)
    {
        if (!Active) return;
        var node = root?.SelectSingleNode(BlueprintNode);
        if (node != null) Apply(pawn, node.InnerText?.Trim());
    }

    private static ThingComp GetComp(Pawn pawn)
    {
        if (!Active || pawn?.AllComps == null) return null;
        foreach (var comp in pawn.AllComps)
            if (CompType.IsInstanceOfType(comp)) return comp;
        return null;
    }
}
