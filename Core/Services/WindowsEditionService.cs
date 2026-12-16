using System;
using Microsoft.Win32;

namespace HeroTweaker.Core.Services;

public record WindowsEditionInfo(bool IsHome, string EditionId, string ProductName)
{
    public string DisplayName => IsHome ? "Home" : string.IsNullOrWhiteSpace(ProductName) ? EditionId : ProductName;
}

public static class WindowsEditionService
{
    private static Lazy<WindowsEditionInfo> Cached = new(Detect);

    public static WindowsEditionInfo Current => Cached.Value;
    public static bool IsHomeEdition => Current.IsHome;

    public static WindowsEditionInfo Detect()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var editionId = key?.GetValue("EditionID")?.ToString() ?? string.Empty;
            var productName = key?.GetValue("ProductName")?.ToString() ?? string.Empty;
            return FromValues(editionId, productName);
        }
        catch
        {
            return new WindowsEditionInfo(false, string.Empty, string.Empty);
        }
    }

    public static WindowsEditionInfo FromValues(string? editionId, string? productName)
    {
        var edition = (editionId ?? string.Empty).Trim();
        var product = (productName ?? string.Empty).Trim();
        bool isHome = edition.StartsWith("Core", StringComparison.OrdinalIgnoreCase)
            || product.Contains("Home", StringComparison.OrdinalIgnoreCase);
        return new WindowsEditionInfo(isHome, edition, product);
    }
}
