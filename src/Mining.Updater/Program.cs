namespace Mining.Updater;

/// <summary>
/// Started by the app with the unpacked, checksum-verified update. Waits for the app to exit, installs the update
/// (or leaves the app as it was), writes a one-line result for the app, and starts the app again.
/// </summary>
internal static class Program
{
    public static readonly TimeSpan AppExitTimeout = TimeSpan.FromSeconds(60);

    private static int Main(string[] args)
    {
        var request = InstallRequest.Parse(args, out var error);
        if (request is null)
            return 2; // nothing to report to: the result file is one of the arguments

        var logPath = Path.Combine(Path.GetDirectoryName(request.ResultFile)!, "updater.log");
        void Log(string line)
        {
            try
            {
                File.AppendAllText(logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}{Environment.NewLine}");
            }
            catch (Exception)
            {
            }
        }

        Log($"update to {request.Version}: {request.Source} -> {request.Target}");
        if (!AppProcess.WaitForExit(request.WaitPid, AppExitTimeout))
        {
            Log("the app did not exit; nothing changed");
            ResultFile.Write(request.ResultFile, false, request.Version, "The app did not close in time, so the update was not installed.");
            return 3;
        }

        InstallResult result;
        try
        {
            result = new Installer(Log).Install(request);
        }
        catch (Exception ex)
        {
            Log($"unexpected: {ex}");
            result = new InstallResult(false, $"The update failed unexpectedly ({ex.Message}). If the app does not start, the old files are in {request.Rollback}.");
        }
        Log(result.Message);
        ResultFile.Write(request.ResultFile, result.Ok, request.Version, result.Message);

        try
        {
            AppProcess.Start(Path.Combine(request.Target, request.ExeName), request.Target);
        }
        catch (Exception ex)
        {
            Log($"could not restart the app: {ex.Message}");
        }
        return result.Ok ? 0 : 1;
    }
}
