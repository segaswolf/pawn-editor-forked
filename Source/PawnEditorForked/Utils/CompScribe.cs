using System;
using System.Xml;
using Verse;

namespace PawnEditor;

/// <summary>
/// Copies a ThingComp's saved state as XML, through its own <c>PostExposeData</c>: exactly what a save game keeps.
/// </summary>
/// <remarks>
/// <para>For mods that keep all their pawn data in one comp and offer no API to read or write it (Mana Odyssey). The
/// comp's own save code does the work, so fields the mod adds later come along without a change here.</para>
/// <para>Loading runs the three phases a save load runs (vars, cross-references, post-load init), with the XML only in
/// the first, like <c>ScribeLoader.FinalizeLoading</c>. Comps that save references to other things are not supported:
/// nothing here resolves them.</para>
/// </remarks>
internal static class CompScribe
{
    private sealed class Wrapper : IExposable
    {
        public ThingComp Comp;
        public void ExposeData() => Comp.PostExposeData();
    }

    /// <summary>The comp's state as XML, or null if Scribe is busy (a save or load is running).</summary>
    public static string Save(ThingComp comp)
    {
        if (comp == null || Scribe.mode != LoadSaveMode.Inactive) return null;
        return Scribe.saver.DebugOutputFor(new Wrapper { Comp = comp });
    }

    /// <summary>Overwrites the comp's state with XML from <see cref="Save"/>. False if it could not run.</summary>
    public static bool Load(ThingComp comp, string xml)
    {
        if (comp == null || xml.NullOrEmpty() || Scribe.mode != LoadSaveMode.Inactive) return false;
        var doc = new XmlDocument();
        doc.LoadXml(xml);
        try
        {
            Scribe.loader.curXmlParent = doc.DocumentElement;
            Scribe.mode = LoadSaveMode.LoadingVars;
            comp.PostExposeData();

            Scribe.loader.curXmlParent = null;
            Scribe.loader.curPathRelToParent = null;
            Scribe.mode = LoadSaveMode.ResolvingCrossRefs;
            comp.PostExposeData();
            Scribe.mode = LoadSaveMode.PostLoadInit;
            comp.PostExposeData();
            return true;
        }
        finally
        {
            Scribe.loader.ForceStop();
            Scribe.mode = LoadSaveMode.Inactive;
        }
    }
}
