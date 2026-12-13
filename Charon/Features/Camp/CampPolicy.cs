using System;
using System.Collections.Generic;
using System.Numerics;

namespace Charon.Features.Camp;

/// <summary>How a toon fights from camp. Tanks and melee need to reach the mob; everyone else reaches it from the circle.</summary>
public enum CampRole
{
    Melee,
    Ranged,
}

/// <summary>What a camping toon is doing this tick.</summary>
public enum CampMode
{
    /// <summary>Dead, zoning, mounted, in a cutscene: nothing is asked of anybody.</summary>
    Waiting,

    /// <summary>Out of combat and on its spot.</summary>
    AtSpot,

    /// <summary>Out of combat and walking back to its spot.</summary>
    Returning,

    /// <summary>In combat, kept inside the leash circle; it moves only to dodge.</summary>
    Holding,

    /// <summary>In combat, melee, its target is inside the circle: the boss AI may walk it to the mob.</summary>
    Free,

    /// <summary>In combat and outside the leash: coming back in.</summary>
    PullingBack,
}

/// <summary>
/// One tick's answer. <see cref="StandNear"/> is the request for Minerva (null = release it, so its own
/// uptime walk applies); <see cref="WalkTo"/> is where Charon's own nav should go IF it walks at all —
/// <see cref="CampPolicy.CharonWalks"/> decides that, since Minerva gets the first chance.
/// </summary>
public sealed record CampDecision(CampMode Mode, (Vector3 Point, float Range)? StandNear, Vector3? WalkTo, string Status);

/// <summary>Everything the decision needs, read by the adapter each tick.</summary>
public sealed record CampInputs(
    Vector3 Anchor,
    Vector3 Spot,
    Vector3 Position,
    float Leash,
    bool InCombat,
    CampRole Role,
    Vector3? TargetPosition,
    bool Busy,
    bool MustNotMove,
    bool Casting);

/// <summary>
/// The camp: a spot the driver sets, where chosen toons stay while the driver pulls mobs to them.
/// Pure — no Dalamud types.
///
/// Why it exists (user, 2026-12-13): after dropping out of the eight-seat mount the fleet stands at
/// the camp, but Minerva's uptime walk takes each character toward its target — melee to 1.5-3y,
/// casters to about 15y — so as each pull comes in they step forward with it, fight by fight, until
/// healers and casters are 15-20y out on the mobs' spawn, an Earthly Star goes down out there and
/// pulls more, and they die. The cure is a fixed anchor nobody's position is measured from but the
/// driver's: every return goes to a spot around the ANCHOR, never around where the toon happens to be,
/// so nothing can accumulate.
///
/// The rules:
///   - Out of combat: go to your spot (a random point within the spread of the anchor), arriving
///     within <see cref="ArriveYalms"/>; set off again only past <see cref="RestartYalms"/> so a toon
///     standing on its spot does not twitch.
///   - In combat: stay inside the LEASH circle around the anchor (Minerva's stand-near: it dodges, and
///     inside the circle it does not walk to the mob). A melee toon is let off the lead while its
///     target is inside the circle, so it can get behind the mob; once the mob leaves the circle it is
///     held again. Hysteresis on both edges so a mob on the boundary does not flip it every tick.
///   - Nothing is ever walked while dead, zoning, mounted or in a cutscene; Charon's own walk also
///     waits while a cast is going or a mechanic forbids movement.
/// </summary>
public sealed class CampPolicy
{
    /// <summary>Close enough to a spot to call it reached.</summary>
    public const float ArriveYalms = 0.8f;

    /// <summary>How far off its spot a resting toon may be before it walks back.</summary>
    public const float RestartYalms = 1.8f;

    /// <summary>How far past the leash before a toon is brought back (stops a boundary flicker).</summary>
    public const float LeashSlack = 1f;

    /// <summary>How far a mob may stray past the leash before a melee toon is held again.</summary>
    public const float FreeSlack = 2f;

    /// <summary>How long Minerva is given to move a toon before Charon walks it instead.</summary>
    public static readonly TimeSpan MinervaGrace = TimeSpan.FromSeconds(3);

    public const float MinSpread = 0f;
    public const float MaxSpread = 8f;
    public const float MinLeash = 3f;
    public const float MaxLeash = 25f;

    private bool _returning;
    private bool _pulling;
    private bool _free;

    public static float ClampSpread(float spread) =>
        float.IsFinite(spread) ? Math.Clamp(spread, MinSpread, MaxSpread) : 3f;

    /// <summary>The leash is never tighter than the spread plus a little room — a circle the spots fall outside of would pull everyone in at the first pull.</summary>
    public static float ClampLeash(float leash, float spread)
    {
        var floor = Math.Max(MinLeash, ClampSpread(spread) + 2f);
        return float.IsFinite(leash) ? Math.Clamp(leash, floor, Math.Max(floor, MaxLeash)) : Math.Max(floor, 8f);
    }

    /// <summary>Ground distance: height is ignored (camps sit on slopes, and a spot is about where you stand).</summary>
    public static float Flat(Vector3 a, Vector3 b)
    {
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>Forget the walk/leash state, for a new camp or a new spot.</summary>
    public void Reset()
    {
        _returning = false;
        _pulling = false;
        _free = false;
    }

    public CampDecision Decide(CampInputs input)
    {
        if (input.Busy)
        {
            Reset();
            return new CampDecision(CampMode.Waiting, null, null, "waiting (dead, zoning, mounted or in a cutscene)");
        }

        var canWalk = !input.MustNotMove && !input.Casting;
        var toSpot = Flat(input.Position, input.Spot);

        if (!input.InCombat)
        {
            _pulling = false;
            _free = false;

            if (_returning && toSpot <= ArriveYalms)
                _returning = false;
            else if (!_returning && toSpot > RestartYalms)
                _returning = true;

            var park = (input.Spot, 1f);
            if (!_returning)
                return new CampDecision(CampMode.AtSpot, park, null, $"on my spot ({toSpot:F1}y off it)");

            return new CampDecision(CampMode.Returning, park, canWalk ? input.Spot : null,
                $"walking back to my spot ({toSpot:F1}y)");
        }

        _returning = false;
        var fromAnchor = Flat(input.Position, input.Anchor);
        var leash = input.Leash;

        if (input.Role == CampRole.Melee && input.TargetPosition is { } target)
        {
            var mobOut = Flat(target, input.Anchor);
            _free = _free ? mobOut <= leash + FreeSlack : mobOut <= leash;
        }
        else
        {
            _free = false;
        }

        // Off the lead, a melee toon stands on the far side of a mob near the edge — past the leash by its
        // reach. That is bounded by the mob, which is inside the circle, so it is not measured against the leash.
        if (_free)
        {
            _pulling = false;
            return new CampDecision(CampMode.Free, null, null,
                $"fighting — the mob is inside the circle, free to reach it ({fromAnchor:F1}y from camp)");
        }

        if (_pulling && fromAnchor <= leash)
            _pulling = false;
        else if (!_pulling && fromAnchor > leash + LeashSlack)
            _pulling = true;

        if (_pulling)
            return new CampDecision(CampMode.PullingBack, (input.Anchor, leash), canWalk ? input.Spot : null,
                $"outside the {leash:F0}y leash ({fromAnchor:F1}y from camp) — coming back in");

        return new CampDecision(CampMode.Holding, (input.Anchor, leash), null,
            $"holding inside the {leash:F0}y circle ({fromAnchor:F1}y from camp)");
    }

    /// <summary>
    /// Whether Charon's own nav should do the walking. Without Minerva, always. With it, Minerva is asked
    /// first (it dodges on the way) and Charon walks only if it has had <see cref="MinervaGrace"/> and is not
    /// steering — which is what a box with Minerva's AI switched off looks like.
    /// </summary>
    public static bool CharonWalks(bool minervaPresent, bool minervaSteering, TimeSpan walkWantedFor) =>
        !minervaPresent || (!minervaSteering && walkWantedFor >= MinervaGrace);
}

/// <summary>Where each camper stands.</summary>
public static class CampSpots
{
    /// <summary>
    /// A spot within <paramref name="spread"/> of the anchor. Each member gets its own slice of the circle
    /// (its place in the member list, so no two pick the same side), a random angle inside the middle of
    /// that slice, and a random distance kept off the very centre — the driver stands there when the camp is
    /// set, and a ring of toons reads less like a stack than a disc does. <paramref name="u1"/> and
    /// <paramref name="u2"/> are uniform randoms in [0, 1).
    /// </summary>
    public static Vector3 Pick(Vector3 anchor, float spread, int index, int count, double u1, double u2)
    {
        spread = CampPolicy.ClampSpread(spread);
        if (spread <= 0f)
            return anchor;

        count = Math.Max(1, count);
        index = Math.Clamp(index, 0, count - 1);
        var slice = 2.0 * Math.PI / count;
        var angle = (index + 0.15 + 0.7 * Math.Clamp(u1, 0, 1)) * slice;
        var radius = spread * (0.4 + 0.6 * Math.Sqrt(Math.Clamp(u2, 0, 1)));
        return new Vector3(anchor.X + (float)(Math.Cos(angle) * radius), anchor.Y,
            anchor.Z + (float)(Math.Sin(angle) * radius));
    }

    /// <summary>This toon's place in the member list (case-insensitive), or -1 when it is not on it.</summary>
    public static int IndexOf(IReadOnlyList<string> members, string name)
    {
        for (var i = 0; i < members.Count; i++)
        {
            if (members[i].Equals(name, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }
}
