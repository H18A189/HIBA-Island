namespace HibaIsland.Platform;

internal static class Diagnostics
{
    public static string DirectoryPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HIBA Island");

    public static void Report(Exception error)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            string file = Path.Combine(DirectoryPath, "diagnostics.log");
            if (File.Exists(file) && new FileInfo(file).Length > 262144) File.Delete(file);
            File.AppendAllText(file, $"{DateTimeOffset.Now:O} {error.GetType().Name} " +
                $"{error.HResult:X8} {error.TargetSite?.Name}{Environment.NewLine}");
        }
        catch (Exception) { /* Logging must remain safe even with a read-only profile. */ }
    }
}
