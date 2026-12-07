namespace Werewolf;

/// <summary>
/// Selects the plugin assemblies (the mode groups, e.g. <c>Theme.werewolf.dll</c>) the server loads
/// at startup.
/// </summary>
public static class PluginList
{
    /// <summary>
    /// The configured list (<c>[game-server] plugins</c> in <c>config.ini</c> or
    /// <c>GAME_SERVER_PLUGINS</c>, separated by spaces) wins. If it is empty, the server loads every
    /// line of <c>plugins.txt</c> (the docker image writes one line per mode group; empty lines and
    /// lines starting with <c>#</c> are skipped).
    /// </summary>
    /// <param name="configured">the configured list, may be empty</param>
    /// <param name="pluginsTxt">the lines of <c>plugins.txt</c>, or <c>null</c> if the file doesn't exist</param>
    public static IReadOnlyList<string> Select(string configured, IEnumerable<string>? pluginsTxt)
    {
        var list = configured.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (list.Length > 0)
            return list;
        return pluginsTxt is null
            ? []
            : [.. pluginsTxt.Select(x => x.Trim()).Where(x => x.Length > 0 && x[0] != '#')];
    }
}
