using Mining.Core.Career;

namespace Mining.App.ViewModels;

/// <summary>The player's mining career: rank, XP and achievements, worked out from the refinery ledger and the career counts.</summary>
public sealed partial class MainViewModel
{
    private CareerTracker? _careerTracker;

    /// <summary>The career's tracker; set by the host (null in tests that do not need it). Setting it works the career out.</summary>
    public CareerTracker? CareerTracker
    {
        get => _careerTracker;
        set
        {
            _careerTracker = value;
            RefreshCareer();
        }
    }

    /// <summary>Where the career stands now, or null with no tracker.</summary>
    public CareerSnapshot? Career { get; private set; }

    /// <summary>Works the career out again from the ledger and the counts (UI thread). Achievements reached now are recorded.</summary>
    public void RefreshCareer()
    {
        Career = _careerTracker?.Snapshot(RefineryLedger.Entries, DateTime.UtcNow);
        Raise(nameof(Career));
    }
}
