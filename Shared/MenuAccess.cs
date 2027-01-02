namespace Quartermaster;

// Pure scene classification, separately testable without running Unity.
public static class MenuAccess
{
    public static bool Block(bool battle, bool liveRaidWorld, bool runningRaid, bool frontend, bool stopped)
    {
        if (battle) return true;
        if (liveRaidWorld) return !stopped || !frontend;
        if (runningRaid) return !frontend;
        return false;
    }
}
