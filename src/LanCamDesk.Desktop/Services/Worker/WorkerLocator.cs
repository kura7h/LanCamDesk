namespace LanCamDesk.Desktop.Services.Worker;

/// <summary>Where to find the Python interpreter and the worker package.</summary>
public sealed record WorkerLaunchInfo(string PythonPath, string WorkerDirectory);

/// <summary>
/// Resolves the worker location. Order:
/// <list type="number">
/// <item><c>LANCAMDESK_WORKER_DIR</c> / <c>LANCAMDESK_PYTHON</c> environment variables.</item>
/// <item><c>src/worker</c> found by walking up from the app directory (development layout),
/// or a <c>worker</c> folder next to the executable (published layout).</item>
/// <item>Python from <c>&lt;worker&gt;/.venv/Scripts/python.exe</c>, otherwise <c>python.exe</c> on PATH.</item>
/// </list>
/// </summary>
public static class WorkerLocator
{
    public const string WorkerDirEnvVar = "LANCAMDESK_WORKER_DIR";
    public const string PythonEnvVar = "LANCAMDESK_PYTHON";
    private const string PackageName = "lancamdesk_worker";

    public static WorkerLaunchInfo Resolve() => Resolve(AppContext.BaseDirectory);

    public static WorkerLaunchInfo Resolve(string startDirectory)
    {
        var workerDir = FindWorkerDirectory(startDirectory)
            ?? throw new WorkerException(WorkerErrorCodes.WorkerUnavailable,
                "The camera worker (src/worker) could not be found. " +
                $"Run LanCamDesk from the repository or set {WorkerDirEnvVar}.");

        return new WorkerLaunchInfo(FindPython(workerDir), workerDir);
    }

    public static bool IsWorkerDirectory(string? dir) =>
        !string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, PackageName, "__main__.py"));

    private static string? FindWorkerDirectory(string startDirectory)
    {
        var fromEnv = Environment.GetEnvironmentVariable(WorkerDirEnvVar);
        if (IsWorkerDirectory(fromEnv)) return Path.GetFullPath(fromEnv!);

        for (var dir = new DirectoryInfo(startDirectory); dir is not null; dir = dir.Parent)
        {
            var published = Path.Combine(dir.FullName, "worker");
            if (IsWorkerDirectory(published)) return published;

            var development = Path.Combine(dir.FullName, "src", "worker");
            if (IsWorkerDirectory(development)) return development;
        }

        return null;
    }

    private static string FindPython(string workerDir)
    {
        var fromEnv = Environment.GetEnvironmentVariable(PythonEnvVar);
        if (!string.IsNullOrWhiteSpace(fromEnv)) return fromEnv;

        var venvPython = Path.Combine(workerDir, ".venv", "Scripts", "python.exe");
        return File.Exists(venvPython) ? venvPython : "python.exe";
    }
}
