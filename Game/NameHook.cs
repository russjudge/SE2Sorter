using Keen.VRage.Library.Localization;
using Keen.VRage.Library.Utils;
using SE2Core;

namespace SE2Sorter.Game;

/// <summary>
/// Shows the Conveyor Sorter's name without "(No Functionality)", in every language, by rewriting the one
/// translation the game looks up for it ("ConveyorSorter" in BlockNames*.loc-texts). Nothing on disk changes.
/// Every translated string passes through LocalizationPackage.GetText, so the check here is one comparison.
/// </summary>
internal static class NameHook
{
    private static StringId _key;

    public static void Declare(Feature f)
    {
        _key = StringId.Get("ConveyorSorter");
        f.Postfix(typeof(LocalizationPackage), "GetText", typeof(NameHook), nameof(GetTextPostfix), args: new[] { typeof(StringId) });
    }

    private static void GetTextPostfix(StringId id, ref string __result)
    {
        if (id == _key && __result != null)
            __result = SorterName.Clean(__result);
    }
}
