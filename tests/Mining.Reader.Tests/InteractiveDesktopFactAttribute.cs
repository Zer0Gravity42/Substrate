using System.Runtime.InteropServices;
using System.Text;

namespace Mining.Reader.Tests;

/// <summary>
/// A <see cref="FactAttribute"/> that skips itself unless this process can show windows on an
/// unlocked, interactive desktop (the input desktop is "Default"). Headless agents, services and a
/// locked workstation (input desktop "Winlogon") are skipped with the reason. xUnit v2 has no
/// runtime skip, so the check runs when the test is discovered.
/// </summary>
public sealed class InteractiveDesktopFactAttribute : FactAttribute
{
    private const uint DESKTOP_READOBJECTS = 0x0001;
    private const int UOI_NAME = 2;

    public InteractiveDesktopFactAttribute()
    {
        if (WhyNotInteractive() is { } reason)
            Skip = reason;
    }

    private static string? WhyNotInteractive()
    {
        if (!Environment.UserInteractive)
            return "no interactive desktop (non-interactive session)";

        nint desktop = 0;
        try
        {
            desktop = OpenInputDesktop(0, false, DESKTOP_READOBJECTS);
            if (desktop == 0)
                return "no interactive desktop (the input desktop cannot be opened: locked or headless)";

            var name = new StringBuilder(256);
            if (!GetUserObjectInformation(desktop, UOI_NAME, name, name.Capacity * 2, out _))
                return "no interactive desktop (the input desktop name cannot be read)";
            return string.Equals(name.ToString(), "Default", StringComparison.OrdinalIgnoreCase)
                ? null
                : $"the input desktop is '{name}', not 'Default' (workstation locked?)";
        }
        catch (Exception ex)
        {
            return $"no interactive desktop ({ex.GetType().Name})";
        }
        finally
        {
            if (desktop != 0) CloseDesktop(desktop);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint OpenInputDesktop(uint flags, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint access);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetUserObjectInformationW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetUserObjectInformation(nint obj, int index, StringBuilder info, int length, out int needed);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseDesktop(nint desktop);
}
