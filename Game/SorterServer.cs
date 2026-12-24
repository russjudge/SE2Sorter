using System.Collections.Immutable;
using System.Diagnostics;
using Keen.Game2.Simulation.GameSystems.Definitions;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Conveyors;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Multiplayer.SecureIds;
using SE2Core;

namespace SE2Sorter.Game;

/// <summary>
/// Server tick: reads the selected sorter's FilterComponent for the panel and applies the player's changes to it.
/// The FilterComponent itself does the sorting (the conveyor system asks it) and saves its settings with the block.
/// </summary>
internal static class SorterServer
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static Session? _session;
    private static Dictionary<Guid, ItemDefinition>? _items;
    private static object? _key;
    private static FilterComponent? _filter;
    private static PowerableBlockComponent? _power;
    private static double _nextPublish, _nextItems, _nextFind;
    private static bool _gone;
    private static int _misses;

    public static void Tick(Session server)
    {
        double now = Clock.Elapsed.TotalSeconds;
        if (!ReferenceEquals(server, _session))
        {
            _session = server;
            Forget();
            _items = null; // definitions may be new for this world
            SorterBoard.Items = Array.Empty<ItemEntry>();
        }
        if (_items == null && now >= _nextItems)
        {
            _nextItems = now + 5;
            try { ReadItems(); }
            catch (Exception e) { _items = null; Log.Write($"Couldn't list the items (trying again in 5 s): {e}"); }
        }

        var key = SorterBoard.Selected;
        if (key == null)
        {
            if (_key != null)
                Forget();
            SorterBoard.Commands.Clear();
            return;
        }

        bool changed = false;
        if (!Equals(key, _key))
        {
            Forget();
            _key = key;
            _nextFind = 0;
        }
        if (_filter == null && !_gone && now >= _nextFind)
        {
            _nextFind = now + 1;
            Find(server, key);
            changed = _filter != null;
        }
        if (_filter != null && !Alive(_filter.Entity))
        {
            Forget();
            _key = key;
            _gone = true; // don't look it up again: asking about a removed block logs a line every time
        }
        while (SorterBoard.Commands.TryDequeue(out var c))
        {
            if (_filter == null || _items == null || !Equals(c.Key, key))
                continue;
            var before = Read(_filter);
            var after = c.Change(before);
            Apply(_filter, before, after);
            changed = true;
        }
        if (_filter == null)
            return;
        if (changed || now >= _nextPublish)
        {
            _nextPublish = now + 0.5;
            SorterBoard.View = new SorterView(key, Read(_filter), _power?.Enabled ?? true);
        }
    }

    private static void Forget()
    {
        _key = null;
        _filter = null;
        _power = null;
        _gone = false;
        _misses = 0;
        SorterBoard.View = null;
    }

    private static bool Alive(Entity? e) => e?.CompositionData != null;

    private static void Find(Session server, object key)
    {
        if (key is not EntityId id)
            return;
        var entity = server.SessionComponents.Components.OfType<ISecureEntityIds>().FirstOrDefault()?.TryGetEntity(id, null);
        if (entity == null)
        {
            // Maybe not known yet; a removed block, though, logs a line in the game log on every lookup.
            _gone = ++_misses >= 3;
            return;
        }
        _filter = entity.Components.OfType<FilterComponent>().FirstOrDefault();
        _power = entity.Components.OfType<PowerableBlockComponent>().FirstOrDefault();
        if (_filter == null)
        {
            _gone = true; // it won't grow one
            Log.Write("The selected sorter has no filter (the plugin's change to the sorter isn't in this world?).");
        }
    }

    private static SorterSettings Read(FilterComponent f) =>
        new(f.IsWhitelist, f.DrainAll, f.FilteredItems.Select(d => d.Guid).ToImmutableHashSet());

    private static void Apply(FilterComponent f, SorterSettings before, SorterSettings after)
    {
        if (after.Whitelist != before.Whitelist || !after.Items.SetEquals(before.Items))
        {
            // Start from what the filter holds, so items the panel doesn't list (or doesn't know) stay as they are.
            var set = new HashSet<ItemDefinition>(f.FilteredItems.Where(d => !before.Items.Contains(d.Guid) || after.Items.Contains(d.Guid)));
            foreach (var id in after.Items.Except(before.Items))
                if (_items!.TryGetValue(id, out var def))
                    set.Add(def);
            if (f.IsWhitelist != after.Whitelist)
                f.IsWhitelist = after.Whitelist; // the synced property; on its own it doesn't reach the conveyors
            f.SetNewFilter(set, after.Whitelist);  // this does
        }
        if (after.DrainAll != before.DrainAll)
            f.DrainAll = after.DrainAll;
        Log.Write($"Sorter set: {(after.Whitelist ? "whitelist" : "blacklist")} of {after.Items.Count} item(s), drain all {(after.DrainAll ? "on" : "off")}.");
    }

    /// <summary>Every item, as the game's own (unfinished) filter panel lists them.</summary>
    private static void ReadItems()
    {
        _items = new Dictionary<Guid, ItemDefinition>();
        var list = new List<ItemEntry>();
        foreach (var def in Keen.VRage.Library.Utils.Singleton<DefinitionManager>.Instance.GetPostProcessor<ItemDefinitionPostProcessor>().AllItems)
        {
            if ((def.Type & (ItemTypes.Quest | ItemTypes.Datapad | ItemTypes.BlockSchematic)) != 0)
                continue; // not things that travel through conveyors
            string name = def.DisplayName.EvaluateText();
            if (string.IsNullOrWhiteSpace(name) || !_items.TryAdd(def.Guid, def))
                continue;
            list.Add(new ItemEntry(def.Guid, name, Kind(def.Type)));
        }
        SorterBoard.Items = list.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        Log.Write($"{list.Count} items can be listed in a sorter's filter.");
    }

    private static string Kind(ItemTypes t) =>
        (t & ItemTypes.Ore) != 0 ? "Ore"
        : (t & ItemTypes.Material) != 0 ? "Material"
        : (t & ItemTypes.Component) != 0 ? "Component"
        : (t & ItemTypes.Consumable) != 0 ? "Consumable"
        : (t & ItemTypes.Item) != 0 ? "Item"
        : "Other";
}
