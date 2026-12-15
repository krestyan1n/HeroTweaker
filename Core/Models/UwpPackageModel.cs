namespace HeroTweaker.Core.Models;

public sealed class UwpPackageModel
{
    private static readonly HashSet<string> ProtectedPackages = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.WindowsStore", "Microsoft.Windows.ShellExperienceHost", "Microsoft.Windows.StartMenuExperienceHost",
        "Microsoft.SecHealthUI", "Microsoft.AAD.BrokerPlugin", "Microsoft.AccountsControl",
        "Microsoft.Windows.CloudExperienceHost", "Microsoft.Windows.Search", "Microsoft.Windows.CBSPreview"
    };
    public string Name { get; init; } = string.Empty;
    public string PackageFullName { get; init; } = string.Empty;
    public string PackageFamilyName { get; init; } = string.Empty;
    public string Publisher { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string InstallLocation { get; init; } = string.Empty;
    public string ProvisionedPackageName { get; init; } = string.Empty;
    public string PackagePath { get; init; } = string.Empty;
    public bool IsInstalledForCurrentUser { get; init; }
    public bool IsProvisioned { get; init; }
    public bool IsSystemComponent { get; init; }
    public string Status => IsInstalledForCurrentUser ? "Установлено" : CanInstall ? "Доступно для установки" : IsProvisioned ? "Payload не найден" : "Нет локального пакета";
    public bool CanInstall => !IsInstalledForCurrentUser && (!string.IsNullOrWhiteSpace(PackagePath) || !string.IsNullOrWhiteSpace(PackageFamilyName) || !string.IsNullOrWhiteSpace(InstallLocation));
    public bool CanRemove => IsInstalledForCurrentUser && !IsSystemComponent && !ProtectedPackages.Contains(Name);
    public bool CanSearchStore => !IsInstalledForCurrentUser && Name.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase);
}
