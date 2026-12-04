using System.Diagnostics;

namespace RaidActions.App;

/// <summary>
/// Keeps raid-extractor's always-on battle recorder (`RaidExtractor battle-capture watch`, read-only) running (Ehsan 2026-11-24: "from now on make
/// sure you record everything, we really need the recordings to fix the bot and have a reliable simulator"; nothing had been recorded since 23 Nov
/// 21:17 because the recorder was not running). Started hidden when it is not running; its log goes next to raid-extractor's output.
/// </summary>
public static class BattleRecorder
{
    public static string Ensure(string extractorRoot)
    {
        try
        {
            if (Running(extractorRoot)) return "the battle recorder is running";
            var bin = Path.Combine(extractorRoot, "src", "RaidExtractor", "bin");
            var exe = Directory.Exists(bin)
                ? new DirectoryInfo(bin).EnumerateFiles("RaidExtractor.exe", SearchOption.AllDirectories).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()
                : null;
            if (exe is null) return "the battle recorder is not built (raid-extractor scripts\\build.ps1): nothing is recorded";
            var log = Path.Combine(extractorRoot, "output", "logs", $"recorder-{DateTime.Now:yyyyMMdd}.log");
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            // Through cmd with file redirection: the recorder outlives this bot (each rotation ends the bot's process). Started through the shell so it
            // inherits none of this bot's handles (2026-12-05 03:19: started with UseShellExecute = false, the recorder kept the bot's own stdout, the
            // account's bot.log, open for its whole life; every later bot of that account could not open its log and died at once).
            var psi = new ProcessStartInfo("cmd.exe", $"/c \"\"{exe.FullName}\" battle-capture watch >> \"{log}\" 2>&1\"")
            {
                WorkingDirectory = extractorRoot, UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var shell = Process.Start(psi);
            if (shell is null) return "the battle recorder did not start";
            Thread.Sleep(3000);
            var started = Process.GetProcessesByName("RaidExtractor").Where(x => { try { return x.StartTime > DateTime.Now.AddSeconds(-10); } catch (InvalidOperationException) { return false; } })
                .OrderByDescending(x => x.StartTime).FirstOrDefault();
            if (started is null) return "the battle recorder did not start (see " + log + ")";
            File.WriteAllText(PidFile(extractorRoot), $"{started.Id} {started.StartTime.ToUniversalTime():o}");
            var p = started;
            return $"the battle recorder started (pid {p.Id}; log {log})";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return "the battle recorder could not be started: " + e.Message;
        }
    }

    private static string PidFile(string extractorRoot) => Path.Combine(extractorRoot, "output", "logs", "recorder.pid");

    /// <summary>The recorder this bot (or an earlier one) started: its pid and start time from recorder.pid, still alive.</summary>
    private static bool Running(string extractorRoot)
    {
        try
        {
            var parts = File.Exists(PidFile(extractorRoot)) ? File.ReadAllText(PidFile(extractorRoot)).Split(' ') : [];
            if (parts.Length < 2 || !int.TryParse(parts[0], out var pid)) return false;
            using var p = Process.GetProcessById(pid);
            return p.ProcessName.Equals("RaidExtractor", StringComparison.OrdinalIgnoreCase)
                && Math.Abs((p.StartTime.ToUniversalTime() - DateTime.Parse(parts[1], null, System.Globalization.DateTimeStyles.RoundtripKind).ToUniversalTime()).TotalSeconds) < 2;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException or FormatException) { return false; }
    }
}
