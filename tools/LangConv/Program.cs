using CommandLine;
using LogicTools;

namespace LangConv;

internal sealed record Configuration
{
    [Option('d', "directory", HelpText = "The path of the language directory (content/lang). This holds all the target files and the yml source files of the game texts as well. The modes are read from ../../modes: the texts of a group in modes/<group>/lang, of a real mode in modes/<group>/lang/<Mode> (with mode.yml), the images in modes/<group>/img and modes/<group>/img/<Mode> (a mode can't be named roles, stage or icons); the images are copied to ../img. A schema.json for the texts is written into modes/<group>/lang (all elements of the group) and into each mode folder (the elements of the mode).")]
    public DirectoryInfo Directory { get; set; } = new(Environment.CurrentDirectory);

    [Option('m', "mode", HelpText = "A mode information file. The mode group key is derived from the file name.")]
    public IEnumerable<FileInfo> Modes { get; set; } = [];

    [Option("mode-package-pattern", HelpText = "The pattern for the namespace name of single modes.")]
    public string ModePackagePattern { get; set; } = "Theme.{package}.Mode_{mode}";

    [Option("no-print-missing-lang-string-warning", HelpText = "If set it wont print any warning message if a language string was not set in a language mode that has a default specified.")]
    public bool NoPrintMissingLangStringWarning { get; set; }
}

public enum AbortCode
{
    None = 0,
    FileNotFound = 1,
    CannotParseData = 2,
    ValidationError = 3,
}

[Serializable]
public class AbortException(AbortCode code, string message) : Exception(message)
{
    public AbortCode Code { get; } = code;
}

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            _ = await new Parser(x =>
            {
                x.AllowMultiInstance = true;
                x.AutoHelp = true;
                x.AutoVersion = true;
                x.HelpWriter = Console.Error;
            }).ParseArguments<Configuration>(args)
                .WithParsedAsync(Run);
        }
        catch (AbortException e)
        {
            Console.Error.WriteLine($"FATAL: {e.Message}");
            return (int)e.Code;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"FATAL: unhandled exception");
            var ex = e;
            while (ex is not null)
            {
                Console.Error.WriteLine($"{ex.GetType().FullName}: {ex}");
                Console.Error.WriteLine(ex.StackTrace);
                ex = ex.InnerException;
            }
            return 255;
        }
        return 0;
    }

    private static async Task Run(Configuration config)
    {
        Console.WriteLine("INFO: Loading files");
        var modeSources = FindModeSources(config);
        await Task.WhenAll(
            Task.WhenAll(config.Modes.Select(x => LoadMode(x))),
            LoadIndexFile(config.Directory),
            LoadAllLanguageFiles(config.Directory, modeSources)
        );
        DropUnused(modeSources);
        await AddModesToIndex(modeSources);
        Console.WriteLine("INFO: Analyze files");
        var data = GetData(config);
        if (data is null)
            return;
        Console.WriteLine("INFO: Validate content");
        if (!await Validation.IValidator.CheckAllAsync(data))
            throw new AbortException(AbortCode.ValidationError, "A validation error occurred. No files are changed.");
        Console.WriteLine("INFO: Cleanup");
        data.Cleanup();
        Console.WriteLine("INFO: Write files");
        await Task.WhenAll(
            data.LangIndex.Write(new FileInfo(Path.Combine(config.Directory.FullName, "index.json"))),
            data.LangGame.WriteAsync(Path.Combine(config.Directory.FullName, "game")),
            Task.WhenAll(
                data.LangModes.SelectMany(x =>
                {
                    return !data.LangIndex.Modes.TryGetValue(x.Key, out var indexMode)
                        ? []
                        : x.Value.Select(async y =>
                        {
                            var node = y.Value.Clone();
                            var current = y.Key;
                            while (current is not null)
                            {
                                if (!indexMode.Themes.TryGetValue(current, out var indexTheme))
                                    break;
                                if (current != y.Key)
                                    node.WithDefault(x.Value[current]);
                                current = indexTheme.Default;
                            }
                            await node.WriteAsync(Path.Combine(config.Directory.FullName, "modes", x.Key, y.Key));
                        });
                })
            )
        );
        Console.WriteLine("INFO: Copy mode images");
        CopyModeImages(config, modeSources);
        Console.WriteLine("INFO: OK");
    }

    /// <summary>
    /// The source folders of one real mode in a mode group. The texts and images of the group are
    /// shared by its modes; the folder of a mode overrides and adds to them.
    /// </summary>
    /// <param name="Id">The mode id, e.g. <c>Theme.werewolf.Mode_BasicWerewolf</c></param>
    /// <param name="Group">The mode group, e.g. <c>werewolf</c></param>
    /// <param name="Mode">The real mode, e.g. <c>BasicWerewolf</c></param>
    /// <param name="SharedLang">Texts of the group: the <c>*.yml</c> files in <c>modes/&lt;group&gt;/lang</c></param>
    /// <param name="Lang">Texts of the mode: <c>modes/&lt;group&gt;/lang/&lt;Mode&gt;</c> with <c>mode.yml</c></param>
    /// <param name="SharedImages">Images of the group: <c>modes/&lt;group&gt;/img</c> (its folders <c>roles</c>, <c>stage</c>, <c>icons</c> and <c>mode.png</c>)</param>
    /// <param name="Images">Images of the mode: <c>modes/&lt;group&gt;/img/&lt;Mode&gt;</c></param>
    internal sealed record ModeSource(
        string Id,
        string Group,
        string Mode,
        DirectoryInfo SharedLang,
        DirectoryInfo Lang,
        DirectoryInfo SharedImages,
        DirectoryInfo Images);

    private const string ModeIndexFile = "mode.yml";

    private static List<ModeSource> FindModeSources(Configuration config)
    {
        var root = new DirectoryInfo(Path.Combine(config.Directory.FullName, "..", "..", "modes"));
        if (!root.Exists)
            throw new AbortException(AbortCode.FileNotFound, $"Mode directory not found: {root.FullName}");
        var result = new List<ModeSource>();
        foreach (var group in root.EnumerateDirectories().OrderBy(x => x.Name, StringComparer.Ordinal))
        {
            var lang = new DirectoryInfo(Path.Combine(group.FullName, "lang"));
            if (!lang.Exists)
                continue;
            foreach (var mode in lang.EnumerateDirectories().OrderBy(x => x.Name, StringComparer.Ordinal))
            {
                // the images of a mode are in img/<Mode>, next to the image folders of the group
                if (imageFolders.Any(x => string.Equals(x.From, mode.Name, StringComparison.OrdinalIgnoreCase)))
                    throw new AbortException(AbortCode.ValidationError,
                        $"The mode {group.Name}/{mode.Name} can't have this name: modes/{group.Name}/img/{mode.Name} is the folder of the {mode.Name.ToLowerInvariant()} images of the group (reserved names: {string.Join(", ", imageFolders.Select(x => x.From))}). Rename the mode.");
                var id = config.ModePackagePattern.Replace("{package}", group.Name).Replace("{mode}", mode.Name);
                var images = new DirectoryInfo(Path.Combine(group.FullName, "img"));
                result.Add(new ModeSource(id, group.Name, mode.Name, lang, mode, images,
                    new DirectoryInfo(Path.Combine(images.FullName, mode.Name))));
            }
        }
        return result;
    }

    private static async Task AddModesToIndex(List<ModeSource> modeSources)
    {
        foreach (var source in modeSources)
        {
            var file = new FileInfo(Path.Combine(source.Lang.FullName, ModeIndexFile));
            if (!file.Exists)
                throw new AbortException(AbortCode.FileNotFound, $"Cannot read file {file.FullName}");
            var mode = await LangIndex.ReadMode(file);
            mode.Factions = infos.TryGetValue(source.Group, out var info)
                ? info.ForMode(source.Mode).Factions.ToDictionary(x => x.Key, x => x.Value.Characters)
                : [];
            mode.Settings = info?.ForMode(source.Mode).Settings ?? [];
            mode.Spares = info?.ForMode(source.Mode).Spares ?? [];
            if (!LangIndex!.Modes.TryAdd(source.Id, mode))
                throw new AbortException(AbortCode.CannotParseData, $"Mode {source.Id} is defined twice ({file.FullName})");
        }
    }

    private static readonly (string From, string To)[] imageFolders =
        [("roles", "roles"), ("stage", "stage"), ("icons", Path.Combine("system", "icons"))];

    /// <summary>
    /// Copy the images of each mode to the folders the UI loads them from:
    /// <c>roles/</c>, <c>stage/</c> and <c>system/icons/</c> with a subfolder per mode id, and the
    /// mode icon <c>mode.png</c> as <c>system/icons/&lt;mode id&gt;.png</c>. The images of the
    /// group are copied first, then the ones of the mode (they replace an image of the same
    /// name). The image of a character of the group that the mode doesn't use
    /// (<c>roles/&lt;Character&gt;.*</c>) is left out. Everything named <c>Theme.*</c> in these
    /// folders is written by this method only, and is deleted first.
    /// </summary>
    private static void CopyModeImages(Configuration config, List<ModeSource> modeSources)
    {
        var target = new DirectoryInfo(Path.Combine(config.Directory.FullName, "..", "img"));
        foreach (var (_, to) in imageFolders)
        {
            var dir = new DirectoryInfo(Path.Combine(target.FullName, to));
            if (!dir.Exists)
                continue;
            foreach (var old in dir.EnumerateFileSystemInfos("Theme.*"))
            {
                if (old is DirectoryInfo oldDir)
                    oldDir.Delete(recursive: true);
                else old.Delete();
            }
        }
        foreach (var source in modeSources)
        {
            var unused = UnusedNames(source, x => x.Characters, x => x.Characters);
            foreach (var images in new[] { source.SharedImages, source.Images })
            {
                if (!images.Exists)
                    continue;
                foreach (var (from, to) in imageFolders)
                {
                    var dir = new DirectoryInfo(Path.Combine(images.FullName, from));
                    if (dir.Exists)
                        CopyDirectory(dir, new DirectoryInfo(Path.Combine(target.FullName, to, source.Id)));
                }
                var icon = new FileInfo(Path.Combine(images.FullName, "mode.png"));
                if (icon.Exists)
                {
                    var dest = Path.Combine(target.FullName, "system", "icons", $"{source.Id}.png");
                    _ = Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    _ = icon.CopyTo(dest, overwrite: true);
                }
            }
            var roles = new DirectoryInfo(Path.Combine(target.FullName, "roles", source.Id));
            if (!roles.Exists)
                continue;
            foreach (var file in roles.EnumerateFiles().Where(x => unused.Contains(Path.GetFileNameWithoutExtension(x.Name))))
            {
                Console.WriteLine($"INFO: {source.Id}: leave out the image roles/{file.Name} (the mode doesn't use the character)");
                file.Delete();
            }
        }
    }

    /// <summary>
    /// The names of one kind of element that the group of <paramref name="source"/> has and its
    /// mode doesn't use (from the info of the group; empty without it).
    /// </summary>
    private static HashSet<string> UnusedNames(ModeSource source, Func<Info, IEnumerable<string>> group, Func<ModeInfo, IEnumerable<string>> mode)
    {
        if (!infos.TryGetValue(source.Group, out var info) || !info.RealModes.TryGetValue(source.Mode, out var modeInfo))
            return [];
        var result = new HashSet<string>(group(info), StringComparer.Ordinal);
        result.ExceptWith(mode(modeInfo));
        return result;
    }

    /// <summary>The sections of the theme texts with an entry per element of the logic.</summary>
    private static readonly (string[] Path, Func<Info, IEnumerable<string>> Group, Func<ModeInfo, IEnumerable<string>> Mode)[] elementSections =
    [
        (["theme", "character"], x => x.Characters, x => x.Characters),
        (["theme", "label"], x => x.Labels.Keys, x => x.Labels.Keys),
        (["theme", "scene"], x => x.Scenes, x => x.Scenes),
        (["theme", "phase"], x => x.Phases, x => x.Phases),
        (["theme", "sequence"], x => x.Sequences.Keys, x => x.Sequences.Keys),
        (["theme", "voting"], x => x.Votings.Keys, x => x.Votings.Keys),
        (["theme", "event", "player-notification"], x => x.PlayerNotification, x => x.PlayerNotification),
        (["theme", "chat"], x => x.Chats, x => x.Chats),
    ];

    /// <summary>
    /// Removes the texts of the elements of the group that a mode doesn't use (the shared texts of
    /// a group have the texts of all its modes). Texts of names that are no element of the group
    /// stay: the validation reports them.
    /// </summary>
    private static void DropUnused(List<ModeSource> modeSources)
    {
        foreach (var source in modeSources)
        {
            if (!LangModes.TryGetValue(source.Id, out var themes))
                continue;
            foreach (var (path, group, mode) in elementSections)
            {
                var unused = UnusedNames(source, group, mode);
                if (unused.Count == 0)
                    continue;
                foreach (var (themeName, theme) in themes.OrderBy(x => x.Key, StringComparer.Ordinal))
                {
                    var node = theme;
                    foreach (var part in path)
                        node = node?.Nodes.GetValueOrDefault(part);
                    if (node is null)
                        continue;
                    foreach (var name in unused.Where(node.Nodes.ContainsKey).Order(StringComparer.Ordinal))
                    {
                        _ = node.Nodes.Remove(name);
                        Console.WriteLine($"INFO: {source.Id}: leave out {string.Join('.', path)}.{name} of theme {themeName} (the mode doesn't use it)");
                    }
                }
            }
        }
    }

    private static void CopyDirectory(DirectoryInfo source, DirectoryInfo target)
    {
        target.Create();
        foreach (var file in source.EnumerateFiles())
            _ = file.CopyTo(Path.Combine(target.FullName, file.Name), overwrite: true);
        foreach (var dir in source.EnumerateDirectories())
            CopyDirectory(dir, new DirectoryInfo(Path.Combine(target.FullName, dir.Name)));
    }

    private static readonly Dictionary<string, Info> infos = [];
    private static LangIndex? LangIndex;
    private static LangNode? LangGame;
    private static readonly Dictionary<string, Dictionary<string, LangNode>> LangModes = [];
    private static readonly Dictionary<string, DirectoryInfo> ModeLangDirectories = [];
    /// <summary>The folder of the shared texts of each mode group (<c>modes/&lt;group&gt;/lang</c>).</summary>
    private static readonly Dictionary<string, DirectoryInfo> GroupLangDirectories = [];
    private static readonly object lockObject = new();

    private static Data? GetData(Configuration config)
    {
        if (LangIndex is null || LangGame is null)
            return null;
        var modeTrees = LangModes.ToDictionary(
            x => x.Key,
            x => LangTree.Apply(
                (
                    LangIndex.Modes.TryGetValue(x.Key, out var indexMode) ?
                    x.Value.Where(
                        y => indexMode.Themes.TryGetValue(y.Key, out var indexTheme)
                            && indexTheme.Enabled
                    ) :
                    []
                ).Select(y => y.Value).Append(LangGame)
            )
        );
        return new Data(config, infos, LangIndex, LangGame, LangModes, modeTrees, ModeLangDirectories, GroupLangDirectories);
    }

    private static readonly System.Text.Json.JsonSerializerOptions jsonSerializerOptions = new()
    {
        WriteIndented = true,
        Converters =
        {
            new System.Text.Json.Serialization.JsonStringEnumConverter()
        },
    };

    private static async Task LoadMode(FileInfo file)
    {
        if (!file.Exists)
            throw new AbortException(AbortCode.FileNotFound, $"Mode file {file.FullName} not found");
        Console.WriteLine($"INFO: Load mode {file.FullName}");
        using var stream = new FileStream(file.FullName, FileMode.Open);
        var info = await System.Text.Json.JsonSerializer.DeserializeAsync<LogicTools.Info>(stream, jsonSerializerOptions);
        _ = info ?? throw new AbortException(AbortCode.CannotParseData, $"Cannot read file {file.FullName}");
        var name = Path.GetFileNameWithoutExtension(file.Name);
        lock (lockObject)
            infos.Add(name, info);
    }

    private static async Task LoadIndexFile(DirectoryInfo directory)
    {
        var fullPath = Path.Combine(directory.FullName, "raw/index.yml");
        if (!File.Exists(fullPath))
            throw new AbortException(AbortCode.FileNotFound, $"Cannot read file {fullPath}");
        LangIndex = await LangIndex.Read(new FileInfo(fullPath));
    }

    private static async Task LoadAllLanguageFiles(DirectoryInfo directory, List<ModeSource> modeSources)
    {
        await Task.WhenAll(
            LoadLanguageFiles(
                new DirectoryInfo(Path.Combine(directory.FullName, "raw/game")),
                node => LangGame = node
            ),
            Task.WhenAll(
                modeSources.Select(LoadLanguageFilesFromPackage)
            )
        );
    }

    /// <summary>
    /// The theme texts of a mode: the files of the group, then the files of the mode, which
    /// replace a text of the group with the same key. A file <c>&lt;theme&gt;.&lt;name&gt;.&lt;lang&gt;.yml</c>
    /// belongs to the theme <c>&lt;theme&gt;</c>.
    /// </summary>
    private static async Task LoadLanguageFilesFromPackage(ModeSource source)
    {
        var result = await LoadThemes(source.SharedLang);
        foreach (var (theme, node) in await LoadThemes(source.Lang))
        {
            if (result.TryGetValue(theme, out var shared))
                shared.Override(node);
            else result.Add(theme, node);
        }
        lock (lockObject)
        {
            LangModes.Add(source.Id, result);
            ModeLangDirectories.Add(source.Id, source.Lang);
            GroupLangDirectories.TryAdd(source.Group, source.SharedLang);
        }
    }

    private static async Task<Dictionary<string, LangNode>> LoadThemes(DirectoryInfo directory)
    {
        var result = new Dictionary<string, LangNode>();
        var lockResult = new object();
        await Task.WhenAll(
            directory.EnumerateFiles("*.yml")
                .Where(x => x.Name != ModeIndexFile)
                .Select(x =>
                {
                    var pos = x.Name.IndexOf('.');
                    return (x, pos >= 0 ? x.Name.Remove(pos) : "");
                })
                .GroupBy(x => x.Item2)
                .Select(async x =>
                {
                    var node = await LoadLanguageFiles(x.Select(x => x.x))
                        ?? throw new AbortException(AbortCode.CannotParseData, $"No files found for mode `{x.Key}` in {directory.FullName}");
                    lock (lockResult)
                        result.Add(x.Key, node);
                })
        );
        return result;
    }

    private static async Task LoadLanguageFiles(DirectoryInfo directory, Action<LangNode> loaded)
    {
        if (!directory.Exists)
            throw new AbortException(AbortCode.FileNotFound, $"Language directory not found: {directory.FullName}");
        loaded(await LoadLanguageFiles(directory.EnumerateFiles())
            ?? throw new AbortException(AbortCode.FileNotFound, $"Language directory has no language files: {directory.FullName}")
        );
    }

    private static async Task<LangNode?> LoadLanguageFiles(IEnumerable<FileInfo> files)
    {
        LangNode? node = null;
        foreach (var file in files)
        {
            var lang = Path.GetExtension(Path.GetFileNameWithoutExtension(file.Name))
                ?? throw new AbortException(AbortCode.CannotParseData, $"File {file.FullName} has no language specified.");
            lang = lang.TrimStart('.');
            var newNode = await LangNode.LoadAsync(file.FullName, lang);
            if (node is null)
                node = newNode;
            else node.Merge(newNode);
        }
        return node;
    }
}
