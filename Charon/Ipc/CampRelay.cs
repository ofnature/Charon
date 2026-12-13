using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Charon.Ipc;

/// <summary>One frame on the <c>charon.camp</c> relay channel.</summary>
public sealed class CampMessage
{
    /// <summary>"set" (the driver's camp, re-sent while it stands), "break", or "state" (a camper reporting in).</summary>
    [JsonPropertyName("act")]
    public string Act { get; set; } = string.Empty;

    /// <summary>The sender's character name.</summary>
    [JsonPropertyName("from")]
    public string From { get; set; } = string.Empty;

    /// <summary>A number the driver picks for each new camp, so a re-send is told apart from a new one.</summary>
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("territory")]
    public uint Territory { get; set; }

    [JsonPropertyName("x")]
    public float X { get; set; }

    [JsonPropertyName("y")]
    public float Y { get; set; }

    [JsonPropertyName("z")]
    public float Z { get; set; }

    /// <summary>How far from the anchor a camper's spot may be.</summary>
    [JsonPropertyName("spread")]
    public float Spread { get; set; }

    /// <summary>How far from the anchor a camper may go in combat.</summary>
    [JsonPropertyName("leash")]
    public float Leash { get; set; }

    /// <summary>The toons asked to stay. A toon not on the list ignores the camp.</summary>
    [JsonPropertyName("members")]
    public List<string> Members { get; set; } = new();

    /// <summary>A camper's state ("holding", "returning" ...), for the driver's board.</summary>
    [JsonPropertyName("mode")]
    public string Mode { get; set; } = string.Empty;

    /// <summary>A camper's distance from the anchor.</summary>
    [JsonPropertyName("dist")]
    public float Distance { get; set; }

    /// <summary>The camp a camper's state is about (its driver's name).</summary>
    [JsonPropertyName("driver")]
    public string Driver { get; set; } = string.Empty;

    /// <summary>A camper's own status line, for the driver's tab in a Debug build. Extend-only: may be empty.</summary>
    [JsonPropertyName("detail")]
    public string Detail { get; set; } = string.Empty;
}

/// <summary>Codec for the camp. Tolerant parse: bad JSON, an unknown act or a missing sender is null.</summary>
public static class CampRelay
{
    public const string ActSet = "set";
    public const string ActBreak = "break";
    public const string ActState = "state";

    public static string Set(string from, int id, uint territory, float x, float y, float z, float spread, float leash,
        IEnumerable<string> members) =>
        JsonSerializer.Serialize(new CampMessage
        {
            Act = ActSet, From = from, Id = id, Territory = territory, X = x, Y = y, Z = z,
            Spread = spread, Leash = leash, Members = new List<string>(members),
        });

    public static string Break(string from, int id) =>
        JsonSerializer.Serialize(new CampMessage { Act = ActBreak, From = from, Id = id });

    public static string State(string from, string driver, string mode, float distance, string detail = "") =>
        JsonSerializer.Serialize(new CampMessage
        {
            Act = ActState, From = from, Driver = driver, Mode = mode, Distance = distance, Detail = detail,
        });

    public static CampMessage? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            var message = JsonSerializer.Deserialize<CampMessage>(json);
            if (message == null || message.From.Length == 0)
                return null;

            message.Members ??= new List<string>();
            message.Detail ??= string.Empty;
            return message.Act switch
            {
                ActSet when float.IsFinite(message.X) && float.IsFinite(message.Z) => message,
                ActBreak => message,
                ActState when message.Driver.Length > 0 => message,
                _ => null,
            };
        }
        catch
        {
            return null;
        }
    }
}
