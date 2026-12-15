using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace HeroTweaker.Core.Services;

public static class SafeModeBootService
{
    public static Task RestartIntoSafeModeAsync() => Task.Run(() =>
    {
        var copy = RunBcdEdit("/copy", "{current}", "/d", "HeroTweaker Safe Mode");
        var match = Regex.Match(copy, @"\{[0-9a-fA-F-]{36}\}");
        if (!match.Success) throw new InvalidOperationException("BCDEdit создал запись, но HeroTweaker не смог прочитать её идентификатор.");

        var id = match.Value;
        var bootSequenceSet = false;
        var cleanupValueName = "*HeroTweakerSafeModeCleanup-" + id.Trim('{', '}');
        try
        {
            RunBcdEdit("/set", id, "safeboot", "minimal");
            RunBcdEdit("/bootsequence", id);
            bootSequenceSet = true;

            var bcdeditPath = Path.Combine(Environment.SystemDirectory, "bcdedit.exe");
            var cleanupCommand = $"\"{bcdeditPath}\" /delete {id} /cleanup";
            using (var runOnce = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", writable: true))
            {
                if (runOnce == null) throw new InvalidOperationException("Не удалось зарегистрировать одноразовую очистку записи Safe Mode.");
                runOnce.SetValue(cleanupValueName, cleanupCommand, RegistryValueKind.String);
            }

            RunCommand(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/r", "/t", "0");
        }
        catch (Exception ex)
        {
            var cleanupErrors = new List<string>();
            try
            {
                using var runOnce = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", writable: true);
                runOnce?.DeleteValue(cleanupValueName, throwOnMissingValue: false);
            }
            catch (Exception cleanupEx) { cleanupErrors.Add("не удалена одноразовая очистка RunOnce (" + cleanupEx.Message + ")"); }
            if (bootSequenceSet)
            {
                try { RunBcdEdit("/deletevalue", "{bootmgr}", "bootsequence"); }
                catch (Exception cleanupEx) { cleanupErrors.Add("не сброшена последовательность загрузки (" + cleanupEx.Message + ")"); }
            }
            try { RunBcdEdit("/delete", id, "/cleanup"); }
            catch (Exception cleanupEx) { cleanupErrors.Add("не удалена копия записи BCD (" + cleanupEx.Message + ")"); }
            if (cleanupErrors.Count > 0)
                throw new InvalidOperationException($"{ex.Message} Автоматически откатить изменения загрузки не удалось: {string.Join("; ", cleanupErrors)}.", ex);
            throw;
        }
    });

    private static string RunBcdEdit(params string[] arguments) => RunCommand(Path.Combine(Environment.SystemDirectory, "bcdedit.exe"), arguments);

    private static string RunCommand(string executable, params string[] arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        if (!process.Start()) throw new InvalidOperationException($"Не удалось запустить системную команду {Path.GetFileName(executable)}.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Task.WaitAll(output, error);
        if (process.ExitCode != 0)
        {
            var details = string.IsNullOrWhiteSpace(error.Result) ? output.Result : error.Result;
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(details) ? $"{Path.GetFileName(executable)} завершился с кодом {process.ExitCode}." : details.Trim());
        }
        return output.Result.Trim();
    }
}
