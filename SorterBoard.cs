using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace SE2Sorter;

/// <summary>A sorter's settings, as the player sets them.</summary>
/// <param name="Whitelist">True: only the listed items pass. False: every item except the listed ones passes.</param>
/// <param name="DrainAll">The sorter pulls allowed items from its back side and pushes them out of its front.</param>
/// <param name="Items">The listed items (item definition ids).</param>
public sealed record SorterSettings(bool Whitelist, bool DrainAll, ImmutableHashSet<Guid> Items)
{
    public static readonly SorterSettings Default = new(false, false, ImmutableHashSet<Guid>.Empty);

    public SorterSettings Toggle(Guid item) => this with { Items = Items.Contains(item) ? Items.Remove(item) : Items.Add(item) };
}

/// <summary>One item the filter can list.</summary>
/// <param name="Kind">Ore, Ingot, Component, Ammo, Tool, Bottle or Other: for the quick filters.</param>
public sealed record ItemEntry(Guid Id, string Name, string Kind);

/// <summary>The selected sorter as the server sees it.</summary>
/// <param name="Key">The terminal's id for the block (what the UI asked about).</param>
/// <param name="On">The block's on/off switch: switched off, the game doesn't keep it one-way.</param>
public sealed record SorterView(object Key, SorterSettings Settings, bool On);

/// <param name="Key">The terminal's id for the block.</param>
/// <param name="Change">What to alter, applied to the settings as they are when the server gets to it.</param>
public sealed record SorterCommand(object Key, Func<SorterSettings, SorterSettings> Change);

/// <summary>Where the threads meet: immutable snapshots one way, a queue of commands the other.</summary>
public static class SorterBoard
{
    /// <summary>Set by the UI: the terminal's id for the selected sorter, if a sorter is the whole selection.</summary>
    public static volatile object? Selected;
    /// <summary>Published by the server: the selected sorter's settings.</summary>
    public static volatile SorterView? View;
    /// <summary>Published once by the server: every item, sorted by name.</summary>
    public static volatile IReadOnlyList<ItemEntry> Items = Array.Empty<ItemEntry>();
    public static readonly ConcurrentQueue<SorterCommand> Commands = new();
}
