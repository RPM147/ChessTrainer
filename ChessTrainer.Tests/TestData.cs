using System.Runtime.CompilerServices;

namespace ChessTrainer.Tests;

internal static class TestData
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        string root = Directory.CreateTempSubdirectory("ChessTrainer-").FullName;
        Environment.SetEnvironmentVariable("CHESSTRAINER_DATA_DIR", root);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(root, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        };
    }
}
