namespace Mining.Core.Updates;

/// <summary>Names of the release files, as the packaging script makes them.</summary>
public static class UpdatePackage
{
    public const string ChecksumsName = "checksums.txt";

    /// <summary>The app's own exe: a package without it at its root is not this app and is refused.</summary>
    public const string AppExeName = "Mining.App.exe";

    public const string UpdaterExeName = "Mining.Updater.exe";

    public static string ZipName(SemVersion version) => $"Substrate-{version}-win-x64.zip";

    /// <summary>The name releases up to 1.4.0 gave their zip.</summary>
    public static string OldZipName(SemVersion version) => $"MiningOverlay-{version}-win-x64.zip";

    /// <summary>The zip of a release: the conventional name for its version (Substrate-, or MiningOverlay- before 1.4.1), else the only <c>*-win-x64.zip</c>, else the only zip.</summary>
    public static ReleaseAsset? PickZip(ReleaseInfo release)
    {
        ArgumentNullException.ThrowIfNull(release);
        if (release.Version is { } v && release.Assets.FirstOrDefault(a => string.Equals(a.Name, ZipName(v), StringComparison.OrdinalIgnoreCase)
                || string.Equals(a.Name, OldZipName(v), StringComparison.OrdinalIgnoreCase)) is { } exact)
            return exact;
        var win = release.Assets.Where(a => a.Name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase)).ToList();
        if (win.Count == 1)
            return win[0];
        var zips = release.Assets.Where(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToList();
        return zips.Count == 1 ? zips[0] : null;
    }

    public static ReleaseAsset? PickChecksums(ReleaseInfo release)
    {
        ArgumentNullException.ThrowIfNull(release);
        return release.Assets.FirstOrDefault(a => string.Equals(a.Name, ChecksumsName, StringComparison.OrdinalIgnoreCase));
    }
}

public enum UpdateOutcome
{
    /// <summary>The repository is still the placeholder: no check was made.</summary>
    NotConfigured,
    UpToDate,
    Available,
    /// <summary>A newer release exists, but none of the newer ones has both the zip and checksums.txt.</summary>
    NoPackage,
    Failed,
}

public sealed record UpdateDecision(UpdateOutcome Outcome, string Message, SemVersion? Current = null, ReleaseInfo? Release = null,
    ReleaseAsset? Zip = null, ReleaseAsset? Checksums = null)
{
    public SemVersion? Latest => Release?.Version;
}

/// <summary>
/// Picks the update to offer, if any: the newest published (not draft) release whose tag is a SemVer version
/// (<c>vX.Y.Z</c>) above the running one and which carries the zip and checksums.txt. Prereleases (GitHub's flag
/// or a <c>-suffix</c> on the tag) count only when <c>includePrereleases</c> is on.
/// </summary>
public static class UpdateDecider
{
    public static UpdateDecision Decide(IReadOnlyList<ReleaseInfo> releases, string? runningVersion, bool includePrereleases)
    {
        ArgumentNullException.ThrowIfNull(releases);
        if (SemVersion.Parse(runningVersion) is not { } current)
            return new UpdateDecision(UpdateOutcome.Failed, $"Cannot tell this app's version (\"{runningVersion}\").");

        var eligible = releases
            .Where(r => !r.Draft && r.Version is not null)
            .Where(r => includePrereleases || (!r.Prerelease && !r.Version!.IsPrerelease))
            .OrderByDescending(r => r.Version!)
            .ToList();
        if (eligible.Count == 0 || eligible[0].Version! <= current)
            return new UpdateDecision(UpdateOutcome.UpToDate, $"Up to date ({current}).", current, eligible.FirstOrDefault());

        foreach (var release in eligible.Where(r => r.Version! > current))
        {
            if (UpdatePackage.PickZip(release) is { } zip && UpdatePackage.PickChecksums(release) is { } sums)
                return new UpdateDecision(UpdateOutcome.Available, $"Version {release.Version} is available (you have {current}).", current, release, zip, sums);
        }
        return new UpdateDecision(UpdateOutcome.NoPackage,
            $"Version {eligible[0].Version} is out, but its release has no app zip and checksums.txt to install from.", current, eligible[0]);
    }

    /// <summary>The release notes cut to a few short lines for the in-app notice.</summary>
    public static string ShortNotes(string? notes, int maxLines = 4, int maxChars = 280)
    {
        if (string.IsNullOrWhiteSpace(notes))
            return "";
        var lines = notes.Replace("\r", "").Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith("#", StringComparison.Ordinal) && !l.StartsWith("<!--", StringComparison.Ordinal))
            .Select(l => l.TrimStart('-', '*', ' ').Replace("**", "").Replace("`", ""))
            .Where(l => l.Length > 0)
            .Take(maxLines + 1)
            .ToList();
        var text = string.Join("\n", lines.Take(maxLines));
        var cut = lines.Count > maxLines;
        if (text.Length > maxChars)
        {
            text = text[..maxChars].TrimEnd();
            cut = true;
        }
        return cut ? text + " …" : text;
    }
}

/// <summary>Asks the feed and decides; never throws (a failure becomes <see cref="UpdateOutcome.Failed"/> with a plain message).</summary>
public sealed class UpdateChecker(IReleaseFeed feed, UpdateSource source)
{
    public UpdateSource Source { get; } = source ?? throw new ArgumentNullException(nameof(source));

    public async Task<UpdateDecision> CheckAsync(string? runningVersion, bool includePrereleases, CancellationToken cancel = default)
    {
        if (!Source.IsConfigured)
            return new UpdateDecision(UpdateOutcome.NotConfigured, "Updates are not set up in this build (no release repository yet).",
                SemVersion.Parse(runningVersion));
        try
        {
            var releases = await feed.GetReleasesAsync(Source, cancel).ConfigureAwait(false);
            return UpdateDecider.Decide(releases, runningVersion, includePrereleases);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return new UpdateDecision(UpdateOutcome.Failed, "Update check timed out.", SemVersion.Parse(runningVersion));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var why = ex is UpdateException ? ex.Message : ex is HttpRequestException ? "no connection to GitHub" : ex.Message;
            return new UpdateDecision(UpdateOutcome.Failed, $"Update check failed: {why}", SemVersion.Parse(runningVersion));
        }
    }
}
