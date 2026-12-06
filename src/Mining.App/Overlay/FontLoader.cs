using System.Windows.Media;
using Mining.App.Services;

namespace Mining.App.Overlay;

/// <summary>
/// The overlay's fonts: Blender Pro (the game's HUD font) from %LOCALAPPDATA%\MiningOverlay\fonts when
/// the file is there, else Bahnschrift, else Segoe UI. The font files are personal and may be missing
/// or broken: nothing here ever throws, and WPF falls through the family list at render time.
/// </summary>
public static class FontLoader
{
    public const string Fallback = "Bahnschrift, Segoe UI";
    public const string BoldFile = "BlenderPro-Bold.ttf";
    public const string MediumFile = "BlenderPro-Medium.ttf";

    private static readonly Lazy<FontFamily> BoldFamily = new(() => Load(AppPaths.Default.Fonts, BoldFile));
    private static readonly Lazy<FontFamily> MediumFamily = new(() => Load(AppPaths.Default.Fonts, MediumFile));

    /// <summary>For all overlay text except the far tag; use with <see cref="System.Windows.FontWeights.Bold"/>.</summary>
    public static FontFamily Bold() => BoldFamily.Value;

    /// <summary>For the far tag; use with <see cref="System.Windows.FontWeights.Medium"/>.</summary>
    public static FontFamily Medium() => MediumFamily.Value;

    /// <summary>The family in <paramref name="file"/> (in <paramref name="folder"/>) followed by the fallbacks, or the fallbacks alone.</summary>
    public static FontFamily Load(string folder, string file)
    {
        try
        {
            var path = Path.GetFullPath(Path.Combine(folder, file));
            if (File.Exists(path) && FamilyName(path) is { } name)
            {
                var folderUri = new Uri(Path.GetDirectoryName(path)!.TrimEnd('\\') + "\\");
                return new FontFamily(folderUri, $"./{file}#{name}, {Fallback}");
            }
        }
        catch (Exception)
        {
            // Unreadable folder or file: the fallbacks below.
        }
        return new FontFamily(Fallback);
    }

    /// <summary>The family name stored in the font file, or null when it cannot be read (not a font, locked).</summary>
    private static string? FamilyName(string path)
    {
        try
        {
            var typeface = new GlyphTypeface(new Uri(path));
            var names = typeface.FamilyNames;
            return names.TryGetValue(System.Globalization.CultureInfo.GetCultureInfo("en-us"), out var en) ? en : names.Values.FirstOrDefault();
        }
        catch (Exception)
        {
            return null;
        }
    }
}
