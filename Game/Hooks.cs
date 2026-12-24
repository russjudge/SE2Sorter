using Keen.Game2.Client.UI.TerminalScreen.ControlPanel.Views;
using Keen.Game2.Simulation.StreamedUI.Terminal.ControlPanel;
using Keen.Game2.Simulation.StreamedUI.Terminal.ControlPanel.BlockDetails;
using Keen.VRage.DCS.Scenes;
using Keen.VRage.Library.Utils;
using SE2Core;

namespace SE2Sorter.Game;

/// <summary>
/// The plugin's features and every game hook/member each one needs. SE2Core checks everything exists before
/// patching, then patches only complete features (one ON/OFF log line each).
///
///   Name    - the Conveyor Sorter's name without "(No Functionality)", in every language.
///   Filter  - the Conveyor Sorter (both sizes) gets the game's own conveyor filter: items pass only from its back
///             port to its front port, and only those its whitelist/blacklist allows; saved with the block.
///             Includes keeping the game's own, unfinished Filter section off the Control page: it crashes the game
///             (its item list can't be sent to the terminal), so the filter is never on without this.
///   Panel   - the sorter's settings on the Control page (the plugin's own), and the server tick behind it.
/// </summary>
[FeatureDeclarations]
internal static class Hooks
{
    public static Feature Name = null!, Filter = null!, Panel = null!;

    public static void Declare()
    {
        Name = Feature.Define("Sorter name without (No Functionality)", NameHook.Declare);
        Filter = Feature.Define("Sorter filter (one-way, whitelist/blacklist)", f =>
        {
            SorterDefinitions.Declare(f);
            f.Prefix(typeof(StreamedControlPanelSessionComponent), "Attach", typeof(Hooks), nameof(StockFilterPanelPrefix),
                args: new[] { typeof(HashSet<SubclassOf<BlockDetailModel>>), typeof(List<Keen.VRage.Multiplayer.SecureIds.EntityId>), typeof(ControlPanelListModel) });
        });
        Panel = Feature.Define("Sorter settings on the Control page", f =>
        {
            f.Postfix(typeof(BlockControlsScreen), ".ctor", typeof(Hooks), nameof(BlockControlsPostfix));
            f.Postfix(typeof(Scene), "Tick", typeof(Hooks), nameof(SceneTickPostfix));
        }, Filter);
    }

    /// <summary>Engine thread, 1 Hz (called by the plugin's pump).</summary>
    public static void Tick()
    {
        if (Sessions.Server == null)
            SorterBoard.View = null;
    }

    /// <summary>The terminal asks the server for one section per kind of setting the selected blocks have. The
    /// game's Filter section is struck off that list before it is sent.</summary>
    private static void StockFilterPanelPrefix(HashSet<SubclassOf<BlockDetailModel>> detailViewTypes)
    {
        int removed = detailViewTypes.RemoveWhere(t => typeof(FilterBlockDetailModel).IsAssignableFrom(t.Type));
        if (removed > 0 && !_strikeLogged)
        {
            _strikeLogged = true;
            Log.Write("Kept the game's own (unfinished) Filter section off the Control page.");
        }
    }

    private static bool _strikeLogged;

    private static void BlockControlsPostfix(BlockControlsScreen __instance) => Panel.Run(() => SorterPanel.AddTo(__instance));

    /// <summary>Every scene tick (client, server and others). Must stay cheap for scenes that aren't the server's.</summary>
    private static void SceneTickPostfix(Scene __instance)
    {
        var server = Sessions.Server;
        if (server != null && ReferenceEquals(__instance, server.Scene))
            Panel.Run(() => SorterServer.Tick(server));
    }
}
