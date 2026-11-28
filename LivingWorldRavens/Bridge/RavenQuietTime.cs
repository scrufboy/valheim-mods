using System;

namespace LwcRavens;

internal sealed class RavenQuietTime
{
    private readonly Func<int, int, int> chooseSeconds;
    private int players = -1;
    private bool raidActive;
    private bool spokeWhileEmpty;
    private float next;

    public RavenQuietTime(Func<int, int, int> chooseSeconds) => this.chooseSeconds = chooseSeconds;

    public bool Update(float now, int online, bool raiding, bool activity)
    {
        bool rosterChanged = players != online;
        if (rosterChanged) spokeWhileEmpty = false;
        if (!rosterChanged && raidActive == raiding && !activity) return false;

        players = online;
        raidActive = raiding;
        Schedule(now);
        return true;
    }

    public bool Take(float now)
    {
        if (players < 0 || raidActive || spokeWhileEmpty || now < next) return false;
        Schedule(now);
        return true;
    }

    public void Spoke() => spokeWhileEmpty = players == 0;

    private void Schedule(float now)
    {
        next = now + (players == 0 ? chooseSeconds(25 * 60, 40 * 60 + 1) : chooseSeconds(25 * 60, 35 * 60 + 1));
    }
}
