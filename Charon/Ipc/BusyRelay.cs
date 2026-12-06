using System.Text.Json;
using System.Text.Json.Serialization;

namespace Charon.Ipc;

/// <summary>One frame on the <c>charon.busy</c> relay channel.</summary>
public sealed class BusyMessage
{
    /// <summary>"busy" (the sender holds Charon's Busy) or "release" (lift Charon's Busy for a while).</summary>
    [JsonPropertyName("act")]
    public string Act { get; set; } = string.Empty;

    /// <summary>The sender's character name.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;
}

/// <summary>Codec for Auto Busy across the fleet. Tolerant parse: bad JSON, an unknown act or no name is null.</summary>
public static class BusyRelay
{
    public const string ActBusy = "busy";
    public const string ActRelease = "release";

    public static string Serialize(string act, string name) =>
        JsonSerializer.Serialize(new BusyMessage { Act = act, Name = name });

    public static BusyMessage? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            var message = JsonSerializer.Deserialize<BusyMessage>(json);
            if (message == null || message.Name.Length == 0 || (message.Act != ActBusy && message.Act != ActRelease))
                return null;
            return message;
        }
        catch
        {
            return null;
        }
    }
}
