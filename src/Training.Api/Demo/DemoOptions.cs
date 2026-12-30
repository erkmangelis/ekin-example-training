using System.ComponentModel.DataAnnotations;

namespace Training.Api.Demo;

/// <summary>The public demo, bound from the <c>Demo</c> section. Off unless <c>Demo:Enabled</c> is true.</summary>
internal sealed class DemoOptions
{
    public const string SectionName = "Demo";

    public bool Enabled { get; set; }

    /// <summary>How long a visitor's companies and accounts live. Reopening the page starts a fresh visit.</summary>
    [Range(5, 24 * 60)]
    public int VisitMinutes { get; set; } = 120;

    /// <summary>
    /// Visits alive at once. Each one is two company databases and three videos to convert, so this
    /// stays small; past it, new visitors are asked to come back later.
    /// </summary>
    [Range(1, 1000)]
    public int MaxVisits { get; set; } = 40;

    /// <summary>New visits per minute from one address.</summary>
    [Range(1, 1000)]
    public int VisitsPerMinute { get; set; } = 4;
}
