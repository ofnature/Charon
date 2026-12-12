using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Charon.Features.Tweaks;

/// <summary>What a hidden chat message was.</summary>
public enum ChatFilterKind
{
    None,
    LoginNotice,
    GoldSellerAd,
}

/// <summary>
/// The announcements the server prints in chat at login (English client), recognised by their wording, since
/// they are server text and not rows of the game data. The wordings are facts read out of XASlave's Clean Chat
/// defaults (AGPL: facts only, matching code is Charon's own): "Welcome to FINAL FANTASY XIV!" or "Welcome to
/// &lt;World&gt;!", the seasonal and Moogle Treasure Trove notices ("* The ... event is ...", ending in a
/// https://sqex.to/ link), and the phishing reminder ("** Be Wary of Phishing Attempts via Tell **" and the
/// line after it, ending in a sqex.to link). They arrive on the Notice and SystemMessage channels.
///
/// A message is hidden only when EVERY line in it is one of these, so a message that carries anything else -
/// a reply, an error, a GM notice - is always shown.
/// </summary>
public static class LoginNotices
{
    /// <summary>XivChatType.Notice and XivChatType.SystemMessage.</summary>
    public static readonly IReadOnlySet<int> Channels = new HashSet<int> { 3, 57 };

    private const string SqexLink = "https://sqex.to/";

    public static bool AllRecognised(string text, IReadOnlySet<string> worlds)
    {
        var any = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
                continue;
            if (!IsNotice(line, worlds))
                return false;
            any = true;
        }

        return any;
    }

    public static bool IsNotice(string line, IReadOnlySet<string> worlds)
    {
        if (line == "Welcome to FINAL FANTASY XIV!")
            return true;
        if (line.StartsWith("Welcome to ", StringComparison.Ordinal) && line.EndsWith('!')
            && worlds.Contains(line["Welcome to ".Length..^1]))
            return true;
        if (line == "** Be Wary of Phishing Attempts via Tell **")
            return true;
        if (line.StartsWith("If you receive a Tell containing a URL", StringComparison.Ordinal) && EndsWithSqexLink(line))
            return true;
        return line.StartsWith("* The ", StringComparison.Ordinal) && line.Contains(" event is ", StringComparison.Ordinal)
               && EndsWithSqexLink(line);
    }

    /// <summary>Ends in "https://sqex.to/" + a short code of letters and digits (a trailing full stop allowed).</summary>
    public static bool EndsWithSqexLink(string line)
    {
        var at = line.LastIndexOf(SqexLink, StringComparison.Ordinal);
        if (at < 0)
            return false;
        var code = line[(at + SqexLink.Length)..].TrimEnd('.');
        return code.Length is > 0 and <= 32 && code.All(char.IsAsciiLetterOrDigit);
    }
}

/// <summary>
/// Gold-seller (RMT) adverts in public chat. Charon's own rule; the idea and two seller names (okaygold,
/// cheapgil) come from XASlave's Clean Chat (AGPL: facts only).
///
/// Sellers disguise their site name (o -> 0, l -> |, full-width letters, "wvvw", dots written as commas or
/// spaces), so the text is normalised and squeezed to letters and digits before it is looked at. An advert is
/// either a known seller's name, or gil AND real money AND a website together - all three, because each one
/// alone is ordinary chat: a crafter's shout says "cheap", "orders", "Discord" and "gil" without being a seller
/// (so those words are deliberately NOT signs), and a Eureka tracker link (https://ffxiv-eureka.com/...) has no
/// gil. Real money (usd, $, euro, % off, coupon) is what a player selling for gil never mentions. Only meant
/// for strangers' Say / Shout / Yell / Tell; the caller decides that.
/// </summary>
public static class GoldSellerAds
{
    /// <summary>Say, Shout, TellIncoming, Yell.</summary>
    public static readonly IReadOnlySet<int> Channels = new HashSet<int> { 10, 11, 13, 30 };

    /// <summary>Gil storefronts, squeezed (letters and digits only).</summary>
    public static readonly IReadOnlyList<string> Sellers =
    [
        "okaygold", "cheapgil", "mmogah", "u4gm", "eznpc", "igvault", "mmowts", "aoeah", "lootbar", "mmoexp",
        "gamecatkeys", "buyffxivgil", "ffxivgilsale",
    ];

    private static readonly string[] MoneyWords = ["usd", "eur", "coupon", "promo"];
    private static readonly string[] MoneySigns = ["$", "€", "£", "%off", "% off", "off%"];
    private static readonly string[] SiteWords = ["com", "www", "net", "org", "website", "site"];

    public static bool Looks(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 1000)
            return false;
        var plain = text.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        var squeezed = new string(plain.Replace('0', 'o').Replace('|', 'l').Where(char.IsLetterOrDigit).ToArray())
            .Replace("vv", "w");
        if (Sellers.Any(s => squeezed.Contains(s, StringComparison.Ordinal)))
            return true;

        var words = Words(plain);
        var gil = words.Any(IsGil);
        var money = MoneyWords.Any(words.Contains) || MoneySigns.Any(m => plain.Contains(m, StringComparison.Ordinal));
        var site = SiteWords.Any(words.Contains) || squeezed.Contains("www", StringComparison.Ordinal);
        return gil && money && site;
    }

    /// <summary>"gil", "gils", or an amount written onto it ("500kgil", "10mgil").</summary>
    private static bool IsGil(string word)
    {
        if (word is "gil" or "gils")
            return true;
        if (!word.EndsWith("gil", StringComparison.Ordinal) || word.Length == 3)
            return false;
        var amount = word[..^3];
        return amount.Length <= 8 && amount.All(c => char.IsDigit(c) || c is 'k' or 'm');
    }

    private static HashSet<string> Words(string normal)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        var current = new StringBuilder();
        foreach (var c in normal + " ")
        {
            if (char.IsLetterOrDigit(c))
            {
                current.Append(c);
                continue;
            }

            if (current.Length > 0)
                words.Add(current.ToString());
            current.Clear();
        }

        return words;
    }
}
