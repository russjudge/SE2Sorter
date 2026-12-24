using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Conveyors;
using Keen.VRage.Core.EngineComponents;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Filesystem;
using Keen.VRage.Library.Filesystem.StorageManagers;
using Keen.VRage.Library.Utils;
using SE2Core;

namespace SE2Sorter.Game;

/// <summary>
/// Makes the stock Conveyor Sorter (both sizes) a working sorter, using the game's own, so far unused, conveyor
/// filter: <c>FilterComponent</c> (whitelist/blacklist, one-way, drain all; saved with the block) and the stock
/// "Filter" section of the terminal's Control page that comes with it.
///
/// Nothing on disk changes. As the world's definitions load, the game's own override mechanism (partial
/// definitions of kind Override) is used to change, for each size and for server and client:
///   - the composition: its conveyor part becomes one with a filter node (back port in, front port out), and a
///     FilterComponent slot is added;
///   - the prefab: a default filter object builder for that slot (old saves and new blocks take it from here).
/// Without the plugin, saved filters are dropped silently on load and the sorter is the stock block again.
///
/// A bad definition would stop every world from loading, so if this game build's sorter is not exactly the one
/// these files were written for (a game update, or the developers wiring the sorter up themselves), nothing is
/// changed and the log says why.
/// </summary>
internal static class SorterDefinitions
{
    private const string WorldSet = "World", Mount = "se2sorter", Stem = "c0f7e2a1-5b3d-4e8f-9a26-7d41b8e9c";
    private static Guid Ours(int id) => new($"{Stem}{id:x3}");
    private static string Folder => Path.Combine(Path.GetDirectoryName(typeof(SorterDefinitions).Assembly.Location) ?? AppContext.BaseDirectory, "Content", "Sorter");

    private const int ConveyorPart = 0x001;
    private static readonly (int Id, string File)[] NewDefinitions = { (ConveyorPart, "SorterConveyor.def") };

    /// <summary>Stock definition -> our override of it.</summary>
    private static readonly (string Stock, int Id, string File)[] Overrides =
    {
        ("8673022c-0200-4faa-a7ae-16c99a0fbbc2", 0x010, "SorterServerComposition150.def"),
        ("08bbbd8c-6739-4794-8a48-20e5b0bd4fde", 0x011, "SorterServerComposition50.def"),
        ("82c780bc-3a36-48ed-9c48-c2dedf0b6a6e", 0x012, "SorterClientComposition150.def"),
        ("c2290672-7fdd-40e3-995f-a622883e2846", 0x013, "SorterClientComposition50.def"),
        ("c73c7530-ebf7-463b-9d0d-f14f826f2225", 0x020, "SorterServerPrefab150.def"),
        ("a079d0d0-1040-45e7-81fe-f015b6845bb6", 0x021, "SorterServerPrefab50.def"),
        ("79e0d423-3c9e-4ccb-b438-b55b8a333f8f", 0x022, "SorterClientPrefab150.def"),
        ("fb6202e2-ebef-42a4-9300-28ba95a59269", 0x023, "SorterClientPrefab50.def"),
    };

    private static readonly object Gate = new();
    private static MethodBase? _fileHandle;
    private static PropertyInfo? _nativeFiles;
    private static FieldInfo? _mountedLists, _locatorList;
    private static string? _refused;

    public static bool Applied { get; private set; }

    private static IEnumerable<(int Id, string File)> Files => NewDefinitions.Concat(Overrides.Select(o => (o.Id, o.File)));

    public static void Declare(Feature f)
    {
        f.Postfix(typeof(ProjectBasedDefinitionSetManagerComponent), "GetDefinitionLocator", typeof(SorterDefinitions), nameof(LocatorPostfix));
        _mountedLists = f.NeedField(typeof(ProjectBasedDefinitionSetManagerComponent), "_mountedLists");
        _fileHandle = f.NeedMethod(typeof(FileHandle), "CreateNormalizedFileHandle", new[] { typeof(RootPath), typeof(string) });
        _nativeFiles = f.NeedProperty("Keen.VRage.Library.Filesystem.NativeFileSystem", "Instance");
        _locatorList = typeof(DefinitionListLocator).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).FirstOrDefault(x => x.FieldType == typeof(DefinitionList));
        f.Need("the list inside DefinitionListLocator", () => _locatorList != null);
        foreach (var (_, name) in Files)
            f.Need($"file Content\\Sorter\\{name}", () => File.Exists(Path.Combine(Folder, name)));
        // Everything the .def files name as text: a rename here would only show up as a definition that can't be
        // read, which stops every world from loading. Checked up front instead.
        f.NeedType("Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Conveyors.FilterComponent");
        f.NeedType("Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Conveyors.FilterComponentObjectBuilder");
        f.NeedType("Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Conveyors.ConveyorComponentDefinitionObjectBuilder");
        f.NeedType("Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Conveyors.ConveyorSubgraphNode+ExternalEdge");
        f.NeedType("Keen.VRage.DCS.Definitions.EntityCompositeDefinitionObjectBuilder");
        f.NeedType("Keen.VRage.Core.Game.Definitions.PrefabDefinitionObjectBuilder");
        var node = f.NeedType("Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Conveyors.ConveyorSubgraphNode");
        f.Need("ConveyorSubgraphNode.FilterTag / FilterOutputEdge", () => node != null && Member(node, "FilterTag") && Member(node, "FilterOutputEdge"));
        f.Need("this game build's sorter is the one the plugin was written for", () =>
        {
            _refused ??= StockSorter.Mismatch() ?? "";
            if (_refused.Length > 0)
                Log.Write($"Sorter left as it is: {_refused}");
            return _refused.Length == 0;
        });
    }

    private static bool Member(Type type, string name) =>
        type.GetMember(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Length > 0;

    /// <summary>Runs after every other plugin's patch and builds on their result, so blocks other plugins add
    /// (SE2Projector) are kept.</summary>
    [HarmonyPriority(Priority.Last)]
    private static void LocatorPostfix(string setName, ProjectBasedDefinitionSetManagerComponent __instance, ref IDefinitionObjectBuilderLocator __result)
    {
        if (setName != WorldSet)
            return;
        var before = __result;
        __result = Hooks.Filter.Run(() => { lock (Gate) return WithOurs(__instance, before) ?? before; }, before);
    }

    private static IDefinitionObjectBuilderLocator? WithOurs(ProjectBasedDefinitionSetManagerComponent manager, IDefinitionObjectBuilderLocator before)
    {
        var world = before is DefinitionListLocator l
            ? (DefinitionList)_locatorList!.GetValue(l)!
            : ((Dictionary<string, DefinitionList>)_mountedLists!.GetValue(manager)!)[WorldSet];
        var known = world.Definitions;
        var missing = Overrides.Select(o => o.Stock).Where(g => !known.ContainsKey(Guid.Parse(g))).ToList();
        if (missing.Count > 0)
        {
            Log.Write($"Sorter left as it is: this game build no longer has {string.Join(", ", missing)}.");
            return null;
        }
        if (known.ContainsKey(Ours(ConveyorPart)))
            return null; // already in this list

        RegisterFiles();
        var entries = new List<DefinitionLoadingData>
        {
            new(Ours(ConveyorPart), typeof(ConveyorComponentDefinition)),
        };
        foreach (var (stockId, id, _) in Overrides)
        {
            var stock = known[Guid.Parse(stockId)];
            // Ours deserializes into the stock definition's object builder, after the stock file and before it is
            // used; the stock entry has to list it.
            entries.Add(new DefinitionLoadingData(Ours(id), stock.Type, PartialDefinitionKind.Override, stock.Guid));
            entries.Add(new DefinitionLoadingData(stock.Guid, stock.Type, [Ours(id)], [], stock.PartialKind, stock.BaseGuid, stock.Flags));
        }
        var merged = world.MergeWith(new DefinitionList(entries.ToArray()), out _);
        Applied = true;
        Log.Write($"Conveyor Sorter (both sizes) given the stock conveyor filter ({known.Count} -> {merged.Definitions.Count} definitions).");
        return new DefinitionListLocator(merged);
    }

    /// <summary>Makes Content\Sorter readable through the game's own file system and names each file's GUID.</summary>
    private static void RegisterFiles()
    {
        var content = ContentStorageManager.Instance;
        var cache = Singleton<FileSystem>.Instance.ContentCache;
        if (!content.FileExists(Path.Combine(Mount, NewDefinitions[0].File)))
            content.MountPath(Mount, new LocalFileReader(Folder, (IFileReader)_nativeFiles!.GetValue(null)!), ignoreCaches: true);
        foreach (var (id, file) in Files)
        {
            Guid guid = Ours(id);
            var handle = new ResourceHandle(in guid);
            if (!cache.TryTranslateResourceHandle(handle, out _))
                cache.SetMapping(handle, (FileHandle)_fileHandle!.Invoke(null, new object[] { RootPath.Content, Path.Combine(Mount, file) })!);
        }
    }

    /// <summary>
    /// Reads the stock sorter's files in the game's content folder and checks that every list the override files
    /// extend still has exactly the entries they were written for (build 4.1.1.97).
    /// </summary>
    private static class StockSorter
    {
        private static readonly string[] ServerKeys = { "b7bf405c-71aa-46a1-a5ec-4c690f2ab7e3", "e58b8f69-45da-40d4-82b0-f1a82564a53a", "d358358e-30b3-484a-b8b8-2e5568c7298b", "bc5652a0-1296-4040-adc3-a2b9c35d5afc", "4f2bc5f9-6a6d-4347-a1eb-5937cbce6727", "1f792cb4-64c8-41e7-9b71-1fbc68598714" };
        private static readonly string[] ClientKeys = { "b7bf405c-71aa-46a1-a5ec-4c690f2ab7e3", "e58b8f69-45da-40d4-82b0-f1a82564a53a", "a1687822-b4c2-4bcb-961e-3e44fae3221d", "d358358e-30b3-484a-b8b8-2e5568c7298b", "bc5652a0-1296-4040-adc3-a2b9c35d5afc", "72e2ef60-d699-48a2-9959-4e246eecdacc", "24f8dfe2-6b3f-4764-a9db-6e4383dcae5d", "4f2bc5f9-6a6d-4347-a1eb-5937cbce6727", "1f792cb4-64c8-41e7-9b71-1fbc68598714" };
        private static readonly string[] ClientPrefabKeys = { "b7bf405c-71aa-46a1-a5ec-4c690f2ab7e3", "e58b8f69-45da-40d4-82b0-f1a82564a53a", "a1687822-b4c2-4bcb-961e-3e44fae3221d", "d358358e-30b3-484a-b8b8-2e5568c7298b", "bc5652a0-1296-4040-adc3-a2b9c35d5afc", "4f2bc5f9-6a6d-4347-a1eb-5937cbce6727", "72e2ef60-d699-48a2-9959-4e246eecdacc", "24f8dfe2-6b3f-4764-a9db-6e4383dcae5d", "1f792cb4-64c8-41e7-9b71-1fbc68598714" };

        /// <summary>Null when everything matches, else what differs.</summary>
        public static string? Mismatch()
        {
            // The game's DLLs sit in <SE2>\Game2, its content in <SE2>\GameData (also right in compat-check, which
            // loads the game's DLLs where they are installed).
            string game2 = Path.GetDirectoryName(typeof(FilterComponent).Assembly.Location) ?? AppContext.BaseDirectory;
            string content = Path.GetFullPath(Path.Combine(game2, "..", "GameData", "Vanilla", "Content"));
            if (!Directory.Exists(content))
                return $"the game's content folder wasn't found at {content}.";
            string blocks = Path.Combine(content, "Blocks", "Conveyors", "ConveyorSorter"), templates = Path.Combine(content, "Templates", "Blocks", "Breakable");
            return Keys(Path.Combine(blocks, "150", "ConveyorSorter150_ServerComposition.def"), "Components", ServerKeys)
                ?? Keys(Path.Combine(blocks, "50", "ConveyorSorter50_ServerComposition.def"), "Components", ServerKeys)
                ?? Keys(Path.Combine(blocks, "150", "ConveyorSorter150_ClientComposition.def"), "Components", ClientKeys)
                ?? Keys(Path.Combine(blocks, "50", "ConveyorSorter50_ClientComposition.def"), "Components", ClientKeys)
                ?? Keys(Path.Combine(templates, "ConveyorSorter_Server.def"), "_entity.ObjectBuilders", ServerKeys)
                ?? Keys(Path.Combine(templates, "ConveyorSorter_Client.def"), "_entity.ObjectBuilders", ClientPrefabKeys)
                ?? NoOwnBuilders(Path.Combine(blocks, "150", "ConveyorSorter150_Server.def"))
                ?? NoOwnBuilders(Path.Combine(blocks, "50", "ConveyorSorter50_Server.def"))
                ?? NoOwnBuilders(Path.Combine(blocks, "150", "ConveyorSorter150_Client.def"))
                ?? NoOwnBuilders(Path.Combine(blocks, "50", "ConveyorSorter50_Client.def"));
        }

        private static string? Keys(string file, string path, string[] expected)
        {
            try
            {
                var node = Value(file);
                foreach (var part in path.Split('.'))
                    node = node.GetProperty(part);
                var keys = node.GetProperty("Keys").EnumerateArray().Select(k => k.GetString()).ToArray();
                return keys.SequenceEqual(expected) ? null : $"{Path.GetFileName(file)} lists different parts than expected.";
            }
            catch (Exception e)
            {
                return $"{Path.GetFileName(file)} couldn't be read ({e.GetType().Name}: {e.Message}).";
            }
        }

        private static string? NoOwnBuilders(string file)
        {
            try
            {
                return Value(file).GetProperty("_entity").TryGetProperty("ObjectBuilders", out _) ? $"{Path.GetFileName(file)} now sets its own parts." : null;
            }
            catch (Exception e)
            {
                return $"{Path.GetFileName(file)} couldn't be read ({e.GetType().Name}: {e.Message}).";
            }
        }

        private static JsonElement Value(string file)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            return doc.RootElement.GetProperty("$Value").Clone();
        }
    }
}
