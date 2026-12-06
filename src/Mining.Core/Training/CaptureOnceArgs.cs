namespace Mining.Core.Training;

/// <summary>
/// <c>ReaderEval capture-once</c>'s arguments (after the verb) and where it may write. Two forms:
/// <c>&lt;process&gt; &lt;out.png&gt; [--overwrite]</c> refuses an existing file unless <c>--overwrite</c> is given;
/// <c>&lt;process&gt; &lt;folder&gt; --prefix &lt;manufacturer&gt;-fov&lt;fov&gt;</c> auto-numbers like the app's
/// training-capture hotkey (<see cref="TrainingCapture.Reserve"/>, never overwrites). Neither writes inside a git repository.
/// </summary>
public sealed record CaptureOnceArgs(string Process, string? OutFile, string? Folder, string? Prefix, bool Overwrite)
{
    public const string Usage =
        "ReaderEval capture-once <process name, e.g. StarCitizen> <out.png> [--overwrite]\n" +
        "       ReaderEval capture-once <process name> <folder> --prefix <argo|gatac|misc|drake>-fov<50-140>   (auto-numbers <prefix>-0001.png, never overwrites)";

    /// <summary>Null with a reason when the arguments are not one of the two forms.</summary>
    public static CaptureOnceArgs? Parse(IReadOnlyList<string> args, out string? error)
    {
        ArgumentNullException.ThrowIfNull(args);
        var positional = new List<string>();
        string? prefix = null;
        var overwrite = false;
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--overwrite":
                    overwrite = true;
                    break;
                case "--prefix":
                    if (i + 1 >= args.Count || string.IsNullOrWhiteSpace(args[i + 1]))
                    {
                        error = "--prefix needs a value such as argo-fov116";
                        return null;
                    }
                    prefix = args[++i];
                    break;
                default:
                    if (args[i].StartsWith("--", StringComparison.Ordinal))
                    {
                        error = $"unknown option {args[i]}";
                        return null;
                    }
                    positional.Add(args[i]);
                    break;
            }
        }

        if (positional.Count != 2)
        {
            error = "give a process name and an output file (or a folder with --prefix)";
            return null;
        }
        if (prefix is not null)
        {
            if (!TrainingCapture.IsValidPrefix(prefix))
            {
                error = $"--prefix \"{prefix}\" is not <manufacturer>-fov<fov> with a manufacturer of {string.Join(", ", TrainingCapture.Manufacturers)} "
                        + $"and a FOV of {TrainingCapture.MinFov}-{TrainingCapture.MaxFov}";
                return null;
            }
            if (overwrite)
            {
                error = "--overwrite does not apply to --prefix (auto-numbered captures never overwrite)";
                return null;
            }
            error = null;
            return new CaptureOnceArgs(positional[0], null, positional[1], prefix, false);
        }
        error = null;
        return new CaptureOnceArgs(positional[0], positional[1], null, null, overwrite);
    }

    /// <summary>Why the capture would not be saved (checked before capturing), or null.</summary>
    public string? Precheck()
    {
        if (OutFile is { } file)
        {
            var full = Path.GetFullPath(file);
            if (TrainingCapture.RepositoryAbove(Path.GetDirectoryName(full)!) is { } repo)
                return $"{full} is inside the git repository {repo}; captures are full frames and stay out of repositories";
            if (Directory.Exists(full))
                return $"{full} is a folder (add --prefix <manufacturer>-fov<fov> to auto-number captures in it)";
            if (File.Exists(full) && !Overwrite)
                return $"{full} already exists; not overwritten (add --overwrite to replace it, or use <folder> --prefix to auto-number)";
            return null;
        }
        return TrainingCapture.FolderProblem(Path.GetFullPath(Folder!));
    }

    /// <summary>
    /// Opens the file to write the PNG to: the named file (<see cref="FileMode.CreateNew"/>, or replaced only with
    /// <see cref="Overwrite"/>) or the next auto-numbered name. Throws <see cref="IOException"/> rather than overwrite.
    /// </summary>
    public (FileStream Stream, string Path) Open()
    {
        if (Precheck() is { } problem)
            throw new IOException(problem);
        if (OutFile is { } file)
        {
            var full = Path.GetFullPath(file);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            var stream = new FileStream(full, Overwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write, FileShare.None);
            return (stream, full);
        }
        var reservation = TrainingCapture.Reserve(Path.GetFullPath(Folder!), Prefix!, withSidecar: false);
        return (reservation.Png, reservation.PngPath);
    }
}
