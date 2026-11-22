using System;
using System.Reflection;
using System.Xml;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace PawnEditor;

/// <summary>
/// Optional support for Rimpsyche - Personality Core (Maux36.Rimpsyche, workshop 3535112473). Requested by LAJ-47FC9
/// (Steam, 14 Nov): its window couldn't be opened from the editor and blueprints lost the pawn's personality.
/// </summary>
/// <remarks>
/// <para>Uses the same public pieces Rimpsyche offers Character Editor and Prepare Carefully (read in its source,
/// github.com/jagerguy36/Rimpsyche, v1.0.45, 20 Nov): <c>PsycheDataUtil.GetSerializedStringPsycheData</c> /
/// <c>InjectSerializedStringPsycheData</c> carry the whole personality (facets, interests, sexuality) as one string;
/// <c>Rimpsyche_UI_Utility.DrawEditButton</c> draws its own button that opens its own window.</para>
/// <para>Trait edits need nothing from us: Rimpsyche patches <c>TraitSet.GainTrait</c> and <c>RemoveTrait</c>, and
/// the editor goes through those. Blueprints and duplicates clear <c>allTraits</c> directly, which it can't see;
/// their personality is injected afterwards, and a blueprint without one gets <see cref="Revalidate"/>.</para>
/// <para>All by reflection: without the mod every method here does nothing.</para>
/// </remarks>
[ModCompat("Maux36.Rimpsyche")]
public static class RimPsycheCompat
{
    public static string Name = "Rimpsyche";
    private const string BlueprintNode = "rimpsyche";

    private static readonly Type CompType = AccessTools.TypeByName("Maux36.RimPsyche.CompPsyche");
    private static readonly Type DataUtilType = AccessTools.TypeByName("Maux36.RimPsyche.PsycheDataUtil");
    private static readonly Type UiUtilType = AccessTools.TypeByName("Maux36.RimPsyche.Rimpsyche_UI_Utility");

    private static readonly MethodInfo GetDataMethod = DataUtilType == null ? null
        : AccessTools.Method(DataUtilType, "GetSerializedStringPsycheData", new[] { typeof(Pawn), typeof(bool) });
    private static readonly MethodInfo InjectDataMethod = DataUtilType == null ? null
        : AccessTools.Method(DataUtilType, "InjectSerializedStringPsycheData", new[] { typeof(Pawn), typeof(string), typeof(bool), typeof(bool) });
    private static readonly MethodInfo DirtyTraitCacheMethod = CompType == null ? null
        : AccessTools.Method(CompType, "DirtyTraitCache", new[] { typeof(TraitDef) });
    private static readonly MethodInfo DrawEditButtonMethod = UiUtilType == null ? null
        : AccessTools.Method(UiUtilType, "DrawEditButton", new[] { typeof(Rect), typeof(Pawn) });

    /// <summary>The personality can be read and written: what blueprints and duplicates need.</summary>
    public static bool Active => CompType != null && GetDataMethod != null && InjectDataMethod != null;

    /// <summary>For <see cref="ModCompatReport"/>: every piece we call was found, the button and trait hook too.</summary>
    public static bool Available => Active && DirtyTraitCacheMethod != null && DrawEditButtonMethod != null;

    /// <summary>The pawn has a personality (Rimpsyche only tracks some races).</summary>
    public static bool HasPsyche(Pawn pawn) => GetComp(pawn) != null;

    /// <summary>The whole personality as Rimpsyche's own string, or null.</summary>
    public static string Capture(Pawn pawn)
    {
        if (!HasPsyche(pawn)) return null;
        return Diagnostics.Run("Reading Rimpsyche personality", pawn,
            () => GetDataMethod.Invoke(null, new object[] { pawn, false }) as string);
    }

    /// <summary>Puts a personality captured with <see cref="Capture"/> on the pawn. Sexuality isn't re-rolled.</summary>
    public static void Apply(Pawn pawn, string data)
    {
        if (data.NullOrEmpty() || !HasPsyche(pawn)) return;
        Diagnostics.Run("Setting Rimpsyche personality", pawn,
            () => { InjectDataMethod.Invoke(null, new object[] { pawn, data, false, false }); });
    }

    public static void CopyData(Pawn source, Pawn destination) => Apply(destination, Capture(source));

    public static void WriteBlueprint(XmlWriter writer, Pawn pawn)
    {
        var data = Capture(pawn);
        if (data.NullOrEmpty()) return;
        writer.WriteStartElement(BlueprintNode);
        writer.WriteAttributeString("MayRequire", "maux36.rimpsyche");
        writer.WriteString(data);
        writer.WriteEndElement();
    }

    /// <summary>Blueprints saved without the mod have no node; the pawn keeps what Rimpsyche rolled for it.</summary>
    public static void LoadBlueprint(Pawn pawn, XmlNode root)
    {
        if (!Active) return;
        var node = root?.SelectSingleNode(BlueprintNode);
        if (node == null) Revalidate(pawn);
        else Apply(pawn, node.InnerText?.Trim());
    }

    /// <summary>
    /// Makes Rimpsyche re-read the traits: the blueprint cleared the rolled ones without it seeing (a rolled
    /// "gay" removed that way stays in its sexuality). Any sexuality def sets the check, and it reads them all.
    /// </summary>
    private static void Revalidate(Pawn pawn)
    {
        var comp = GetComp(pawn);
        if (comp == null || DirtyTraitCacheMethod == null) return;
        Diagnostics.Run("Refreshing Rimpsyche after loading traits", pawn,
            () => { DirtyTraitCacheMethod.Invoke(comp, new object[] { TraitDefOf.Gay }); });
    }

    /// <summary>Draws Rimpsyche's own personality button, which opens its own window. False if there's nothing to draw.</summary>
    public static bool DrawEditButton(Rect rect, Pawn pawn)
    {
        if (DrawEditButtonMethod == null || !HasPsyche(pawn)) return false;
        DrawEditButtonMethod.Invoke(null, new object[] { rect, pawn });
        return true;
    }

    private static ThingComp GetComp(Pawn pawn)
    {
        if (!Active || pawn?.AllComps == null) return null;
        foreach (var comp in pawn.AllComps)
            if (CompType.IsInstanceOfType(comp)) return comp;
        return null;
    }
}
