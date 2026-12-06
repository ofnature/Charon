using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Dalamud.Plugin;

namespace Charon.Services.Game;

/// <summary>
/// Which of XASlave's options are switched on in this client, so a Charon feature that does the same
/// job can stand down instead of fighting it (two plugins rewriting one window title, one guide line,
/// one server bar). Read from XASlave's own config file at most every 10 seconds; XASlave not loaded,
/// or a file that cannot be read, counts as off.
/// </summary>
public sealed class XaSlaveSettings
{
    private static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(10);

    private readonly IDalamudPluginInterface _pluginInterface;
    private HashSet<string> _on = new();
    private DateTime _nextReadUtc;

    public XaSlaveSettings(IDalamudPluginInterface pluginInterface) => _pluginInterface = pluginInterface;

    /// <summary>True when XASlave is loaded and its top-level boolean <paramref name="key"/> is true.</summary>
    public bool IsOn(string key)
    {
        var now = DateTime.UtcNow;
        if (now >= _nextReadUtc)
        {
            _nextReadUtc = now + ReadEvery;
            _on = Read();
        }

        return _on.Contains(key);
    }

    private HashSet<string> Read()
    {
        try
        {
            if (!_pluginInterface.InstalledPlugins.Any(p => p.IsLoaded && p.InternalName == "XASlave"))
                return new HashSet<string>();
            var file = Path.Combine(_pluginInterface.ConfigFile.DirectoryName ?? string.Empty, "XASlave.json");
            if (!File.Exists(file))
                return new HashSet<string>();
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            return json.RootElement.EnumerateObject()
                .Where(p => p.Value.ValueKind == JsonValueKind.True)
                .Select(p => p.Name)
                .ToHashSet();
        }
        catch
        {
            return new HashSet<string>(); // unreadable: assume it is not in the way
        }
    }
}
