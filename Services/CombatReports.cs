using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Ironmantle.Services;

internal static class CombatReports
{
    internal static string Folder => Path.Combine(AppPaths.Root, "CombatReports");

    internal static async Task<string> BuildAsync(string root, DateTime start, DateTime end, string? ruby, CancellationToken token)
    {
        if (end.Date < start.Date) throw new ArgumentException("Choose an end date on or after the start.");
        var script = Path.Combine(AppContext.BaseDirectory, "CombatReport", "report.rb");
        if (!File.Exists(script) || !File.Exists(Path.Combine(AppContext.BaseDirectory, "CombatReport", "dashboard.html")))
            throw new FileNotFoundException("Combat report files are missing from this build.");

        var from = start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var to = end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Directory.CreateDirectory(Folder);
        var output = Path.Combine(Folder, (from == to ? from : $"{from}_{to}") + ".html");
        // Another character may be generating the same report. Only publish a finished snapshot.
        var temp = Path.Combine(Folder, Path.GetRandomFileName());
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = LichSessionLauncher.RubyCandidates(ruby).Select(LichLoginBridge.PromoteConsoleRuby).First(),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                ArgumentList = { script, root, from, to, temp }
            };
            token.ThrowIfCancellationRequested();
            using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start the combat report.");
            var error = process.StandardError.ReadToEndAsync();
            var summary = process.StandardOutput.ReadToEndAsync();
            try
            {
                await process.WaitForExitAsync(token);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill();
                await process.WaitForExitAsync();
                throw;
            }
            var reason = (await error).Trim();
            await summary;
            if (process.ExitCode != 0 || !File.Exists(temp))
                throw new InvalidOperationException(reason.Length > 0 ? reason : "No report was generated. Check your XML logs and Ruby installation.");
            token.ThrowIfCancellationRequested();
            File.Move(temp, output, true);
            return output;
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException("Could not run the report with Lich's Ruby. Check the Ruby path. " + ex.Message, ex);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
