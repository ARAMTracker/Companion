namespace AramTrackerCompanion.Settings;

// Writes a file whole or not at all: to a file beside it, then moved over it.
internal static class AtomicFile
{
    // Another program, such as an antivirus scan or the search indexer, can hold the file for a moment, and the write then
    // fails. It's tried again a few times, about 0.4 seconds in all, before that's an error.
    private static readonly int[] Waits = [10, 25, 50, 100, 200];

    public static void WriteAllText(string path, string contents) => Write(path, temporary => File.WriteAllText(temporary, contents));

    public static void WriteAllBytes(string path, byte[] contents) => Write(path, temporary => File.WriteAllBytes(temporary, contents));

    private static void Write(string path, Action<string> write)
    {
        var temporary = path + ".tmp";

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                write(temporary);
                File.Move(temporary, path, overwrite: true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && attempt < Waits.Length)
            {
                Thread.Sleep(Waits[attempt]);
            }
        }
    }
}
