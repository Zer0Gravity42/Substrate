using System.Globalization;

namespace Mining.Core.Updates;

/// <summary>
/// A SemVer 2.0 version: <c>X.Y.Z</c>, an optional <c>-prerelease</c> part, and build metadata after <c>+</c>
/// (accepted and ignored, as SemVer says). A leading <c>v</c> or <c>V</c> is allowed, so release tags such as
/// <c>v1.2.3</c> and the running app's informational version such as <c>1.0.0+3c2e3d3</c> both parse.
/// </summary>
public sealed class SemVersion : IComparable<SemVersion>, IEquatable<SemVersion>
{
    private SemVersion(int major, int minor, int patch, string prerelease)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        Prerelease = prerelease;
    }

    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }

    /// <summary>The part after <c>-</c> (e.g. <c>beta.2</c>), or empty for a normal release.</summary>
    public string Prerelease { get; }

    public bool IsPrerelease => Prerelease.Length > 0;

    public static SemVersion? Parse(string? text) => TryParse(text, out var v) ? v : null;

    public static bool TryParse(string? text, out SemVersion version)
    {
        version = null!;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var s = text.Trim();
        if (s[0] is 'v' or 'V')
            s = s[1..];
        var plus = s.IndexOf('+');
        if (plus >= 0)
        {
            if (!ValidIdentifiers(s[(plus + 1)..], numericNoLeadingZero: false))
                return false;
            s = s[..plus];
        }
        var prerelease = "";
        var dash = s.IndexOf('-');
        if (dash >= 0)
        {
            prerelease = s[(dash + 1)..];
            if (!ValidIdentifiers(prerelease, numericNoLeadingZero: true))
                return false;
            s = s[..dash];
        }
        var parts = s.Split('.');
        if (parts.Length != 3)
            return false;
        var numbers = new int[3];
        for (var i = 0; i < 3; i++)
        {
            if (!IsNumber(parts[i]) || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
                return false;
        }
        version = new SemVersion(numbers[0], numbers[1], numbers[2], prerelease);
        return true;
    }

    /// <summary>SemVer 2.0 precedence: numbers first, then a release outranks its prereleases, then prerelease identifiers left to right.</summary>
    public int CompareTo(SemVersion? other)
    {
        if (other is null)
            return 1;
        var c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        if (c != 0) return c;
        c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;
        if (!IsPrerelease || !other.IsPrerelease)
            return other.IsPrerelease.CompareTo(IsPrerelease); // the release (no prerelease) is higher
        var a = Prerelease.Split('.');
        var b = other.Prerelease.Split('.');
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            var aNum = IsNumber(a[i]);
            var bNum = IsNumber(b[i]);
            if (aNum && bNum)
            {
                // Compare by length first so long numbers cannot overflow.
                c = a[i].Length != b[i].Length ? a[i].Length.CompareTo(b[i].Length) : string.CompareOrdinal(a[i], b[i]);
            }
            else if (aNum != bNum)
            {
                c = aNum ? -1 : 1; // numeric identifiers rank below alphanumeric ones
            }
            else
            {
                c = string.CompareOrdinal(a[i], b[i]);
            }
            if (c != 0) return Math.Sign(c);
        }
        return a.Length.CompareTo(b.Length);
    }

    public bool Equals(SemVersion? other) => other is not null && CompareTo(other) == 0;

    public override bool Equals(object? obj) => obj is SemVersion v && Equals(v);

    public override int GetHashCode() => HashCode.Combine(Major, Minor, Patch, Prerelease);

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}") + (IsPrerelease ? "-" + Prerelease : "");

    public static bool operator >(SemVersion a, SemVersion b) => a.CompareTo(b) > 0;
    public static bool operator <(SemVersion a, SemVersion b) => a.CompareTo(b) < 0;
    public static bool operator >=(SemVersion a, SemVersion b) => a.CompareTo(b) >= 0;
    public static bool operator <=(SemVersion a, SemVersion b) => a.CompareTo(b) <= 0;

    private static bool IsNumber(string s) =>
        s.Length > 0 && s.All(char.IsAsciiDigit) && (s.Length == 1 || s[0] != '0');

    private static bool ValidIdentifiers(string s, bool numericNoLeadingZero)
    {
        if (s.Length == 0)
            return false;
        foreach (var id in s.Split('.'))
        {
            if (id.Length == 0 || !id.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-'))
                return false;
            if (numericNoLeadingZero && id.All(char.IsAsciiDigit) && id.Length > 1 && id[0] == '0')
                return false;
        }
        return true;
    }
}
