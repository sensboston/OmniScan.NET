namespace OmniScan.Net.Core;

/// <summary>
/// When to ask for a rating: once, in the fifth run (window session) in which something was saved.
/// One object per run; the count and the "asked" mark live in the settings.
/// </summary>
public sealed class RatePrompt(AppSettings settings)
{
    /// <summary>The run in which the question comes.</summary>
    public const int Runs = 5;

    private bool _counted;

    /// <summary>Something was saved in this run. True when the question is due now.</summary>
    public bool NoteSaved()
    {
        if (settings.RatingAsked)
            return false;
        if (!_counted)
        {
            _counted = true;
            settings.SavedRuns++;
        }
        return settings.SavedRuns >= Runs;
    }

    /// <summary>The question was shown: never again, whatever the answer.</summary>
    public void MarkAsked() => settings.RatingAsked = true;
}
