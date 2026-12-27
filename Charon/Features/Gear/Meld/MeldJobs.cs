namespace Charon.Features.Gear.Meld;

/// <summary>
/// ClassJob row ids and role groups the meld planner needs — the part of Daedalus's JobRegistry the
/// Meld Optimizer used, moved with it on 2026-12-20. Beastmaster (row 43) is a STR melee job: Daedalus
/// left it out of every group, so it fell to the generic priorities and showed no main stat.
/// </summary>
public static class MeldJobs
{
    public const uint Gladiator = 1;
    public const uint Pugilist = 2;
    public const uint Marauder = 3;
    public const uint Lancer = 4;
    public const uint Archer = 5;
    public const uint Conjurer = 6;
    public const uint Thaumaturge = 7;
    public const uint Carpenter = 8;
    public const uint Culinarian = 15;
    public const uint Miner = 16;
    public const uint Botanist = 17;
    public const uint Fisher = 18;
    public const uint Paladin = 19;
    public const uint Monk = 20;
    public const uint Warrior = 21;
    public const uint Dragoon = 22;
    public const uint Bard = 23;
    public const uint WhiteMage = 24;
    public const uint BlackMage = 25;
    public const uint Arcanist = 26;
    public const uint Summoner = 27;
    public const uint Scholar = 28;
    public const uint Rogue = 29;
    public const uint Ninja = 30;
    public const uint Machinist = 31;
    public const uint DarkKnight = 32;
    public const uint Astrologian = 33;
    public const uint Samurai = 34;
    public const uint RedMage = 35;
    public const uint BlueMage = 36;
    public const uint Gunbreaker = 37;
    public const uint Dancer = 38;
    public const uint Reaper = 39;
    public const uint Sage = 40;
    public const uint Viper = 41;
    public const uint Pictomancer = 42;
    public const uint Beastmaster = 43;

    public static bool IsHandLand(uint jobId) => jobId is >= Carpenter and <= Fisher;

    public static bool IsHealer(uint jobId) => jobId is WhiteMage or Conjurer or Scholar or Arcanist or Astrologian or Sage;

    public static bool IsTank(uint jobId) => jobId is Paladin or Gladiator or Warrior or Marauder or DarkKnight or Gunbreaker;

    public static bool IsMeleeDps(uint jobId) => jobId is
        Monk or Pugilist or Dragoon or Lancer or Ninja or Rogue or Samurai or Reaper or Viper or Beastmaster;

    public static bool IsRangedPhysicalDps(uint jobId) => jobId is Bard or Archer or Machinist or Dancer;

    public static bool IsCasterDps(uint jobId) => jobId is
        BlackMage or Thaumaturge or Summoner or RedMage or Pictomancer or BlueMage;

    /// <summary>The game's job icon (62000 + row id).</summary>
    public static uint IconId(uint jobId) => jobId is >= 1 and <= Beastmaster ? 62000u + jobId : 0u;
}
