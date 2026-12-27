using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Charon.Features.Retainers;

/// <summary>
/// The reply of Plutus's <c>Plutus.GetPricesJson</c> gate:
/// <c>{"ok":true,"status":"…","world":"Maduin","items":{"5057":{"nq":[199,200],"hq":[450]}}}</c>.
/// An item missing from <c>items</c> was not read; an empty list means nobody is selling one. Pure.
/// </summary>
public sealed record PlutusPrices(bool Ok, string Status, string World, IReadOnlyDictionary<uint, MarketQuote> Quotes)
{
    public static PlutusPrices Failed(string why) => new(false, why, string.Empty, new Dictionary<uint, MarketQuote>());

    public static PlutusPrices Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var quotes = new Dictionary<uint, MarketQuote>();
            foreach (var item in root.GetProperty("items").EnumerateObject())
            {
                if (uint.TryParse(item.Name, out var id))
                    quotes[id] = new MarketQuote(Asks(item.Value, "nq"), Asks(item.Value, "hq"));
            }

            return new PlutusPrices(root.GetProperty("ok").GetBoolean(), root.GetProperty("status").GetString() ?? string.Empty,
                root.GetProperty("world").GetString() ?? string.Empty, quotes);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return Failed("Plutus sent an answer this Charon cannot read");
        }
    }

    private static List<long> Asks(JsonElement item, string quality) =>
        item.GetProperty(quality).EnumerateArray().Select(p => p.GetInt64()).Order().ToList();
}
