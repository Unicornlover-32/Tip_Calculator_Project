namespace TipCalculator.Core;

/// <summary>The three sections of a tip sheet (brief section 5.4).</summary>
public enum StaffSection
{
    /// <summary>Front-of-house staff (and the general manager). Share the floor pool by hours.</summary>
    Floor = 0,

    /// <summary>Kitchen staff. Share the chef pool by hours.</summary>
    Chef = 1,

    /// <summary>People paid a fixed euro amount each period (e.g. the tip counters).</summary>
    Static = 2,
}

/// <summary>How the general manager's amount is worked out for a period.</summary>
public enum GmMode
{
    /// <summary>The top-earning chef's amount rounded to the nearest €5 (brief section 6.3).</summary>
    Automatic = 0,

    /// <summary>An amount typed in by the user (used, for example, when no chefs worked — open question Q3).</summary>
    Manual = 1,

    /// <summary>The general manager receives nothing this period.</summary>
    None = 2,
}

/// <summary>How the general manager's amount is rounded to €5 (open question Q2).</summary>
public enum GmRounding
{
    /// <summary>Nearest €5; halfway rounds up (€52.50 → €55). The brief's default.</summary>
    Nearest = 0,

    /// <summary>Always up to the next €5.</summary>
    Up = 1,

    /// <summary>Always down to the previous €5.</summary>
    Down = 2,
}

/// <summary>How payouts are rounded to whole euros for the cash envelopes (open question Q1).</summary>
public enum PayoutRoundingMode
{
    /// <summary>Nearest euro (halfway rounds up). Any euros left over stay in the pot. The brief's example uses this.</summary>
    NearestEuro = 0,

    /// <summary>Always round down. Any euros left over stay in the pot.</summary>
    RoundDown = 1,

    /// <summary>Hand out every euro: the people with the largest cents get the leftover euros.</summary>
    ShareEveryEuro = 2,

    /// <summary>
    /// Chefs are rounded up to the next whole euro (€69.33 → €70) and floor staff, including the general manager,
    /// are rounded down (€592.89 → €592). Static amounts on their own go to the nearest euro. Any euros left over
    /// stay in the pot. The app's default.
    /// </summary>
    ChefsUpFloorDown = 3,
}
