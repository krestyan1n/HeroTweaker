using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;
using HeroTweaker.Core.Interfaces;

namespace HeroTweaker.Core.Models;

public class AppxTweak : ITweak
{
    public string Id { get; }
    public string Name { get; }
    public string Description { get; }
    public string Category => "Приложения";

    private readonly string _packagePattern;

    /// <param name="packagePattern">Шаблон имени пакета, например "Microsoft.BingWeather"</param>
    public AppxTweak(string id, string name, string description, string packagePattern)
    {
        Id = id;
        Name = name;
        Description = description;
        _packagePattern = packagePattern;
    }

    /// <summary>
    /// Проверяем наличие пакета в репозитории AppModel реестра (работает мгновенно без PowerShell)
    /// </summary>
    public bool IsApplied()
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");

            if (key == null) return false;

            // Если пакет найден в установленных у пользователя — значит твик НЕ применен (приложение еще на месте)
            bool isInstalled = key.GetSubKeyNames().Any(name => name.Contains(_packagePattern, StringComparison.OrdinalIgnoreCase));

            return !isInstalled; // IsApplied = true, когда приложение успешно вырезано
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Удаление приложения для текущего пользователя и из системных предустановок
    /// </summary>
    public Task ApplyAsync() => Task.Run(() =>
    {
        var pattern = _packagePattern.Replace("'", "''", StringComparison.Ordinal);
        string script =
            $"$p = Get-AppxPackage -Name '*{pattern}*' | Select-Object -First 1; " +
            "if (-not $p) { throw 'Приложение не найдено в текущей учётной записи.' }; " +
            "Remove-AppxPackage -Package $p.PackageFullName -ErrorAction Stop";

        ExecutePowerShell(script);
    });

    /// <summary>
    /// Восстановление манифеста приложения из защищенной системной папки WindowsApps
    /// </summary>
    public Task RollbackAsync() => Task.Run(() =>
    {
        var pattern = _packagePattern.Replace("'", "''", StringComparison.Ordinal);
        string script =
            $"$p = Get-AppxPackage -AllUsers -Name '*{pattern}*' | Select-Object -First 1; " +
            "if (-not $p -or -not $p.InstallLocation) { throw 'Windows не сохранила локальную копию пакета для восстановления.' }; " +
            "Add-AppxPackage -DisableDevelopmentMode -Register (Join-Path $p.InstallLocation 'AppXManifest.xml') -ErrorAction Stop";

        ExecutePowerShell(script);
    });

    private static void ExecutePowerShell(string script)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(script);
        using var process = Process.Start(psi);
        if (process == null) throw new InvalidOperationException("Не удалось запустить PowerShell для управления UWP.");
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? $"PowerShell завершился с кодом {process.ExitCode}." : error.Trim());
    }
}
