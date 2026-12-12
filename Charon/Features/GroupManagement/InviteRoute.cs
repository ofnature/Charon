namespace Charon.Features.GroupManagement;

/// <summary>
/// Which of the game's two invite calls a party invite goes through.
///
/// The ordinary call did nothing inside Eureka (2026-11-16), so the in-instance call was used whenever
/// the client said it was in an instance area. A HOUSING WARD is an instance area too: on 2026-12-08
/// Korha mass-invited from the Empyreum while the others stood in Kugane - the in-instance call was
/// accepted seven times and no invite arrived. That call names the target by content id within OUR
/// instance, so it is only used for a target who is here: in a duty (everyone in it is in it with us),
/// or in an instance area when the target is in our object table. Anyone else gets the ordinary call.
/// </summary>
public static class InviteRoute
{
    public static bool UseInInstanceCall(bool boundByDuty, bool instanceArea, bool targetHere) =>
        boundByDuty || (instanceArea && targetHere);
}
