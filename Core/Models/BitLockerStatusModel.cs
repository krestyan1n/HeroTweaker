using System;
using System.Collections.Generic;
using System.Linq;

namespace HeroTweaker.Core.Models;

public sealed class BitLockerVolumeStatusModel
{
    public string MountPoint { get; init; } = string.Empty;
    public string VolumeType { get; init; } = string.Empty;
    public string VolumeStatus { get; init; } = string.Empty;
    public string ProtectionStatus { get; init; } = string.Empty;
    public string EncryptionMethod { get; init; } = string.Empty;
    public int EncryptionPercentage { get; init; }
    public bool IsEncrypted { get; init; }
    public bool IsProtectionOn { get; init; }
    public bool IsDecryptionInProgress { get; init; }

    public bool IsFixedVolume =>
        string.Equals(VolumeType, "OperatingSystem", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(VolumeType, "Data", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(VolumeType, "FixedData", StringComparison.OrdinalIgnoreCase);

    public bool HasProtectionOrEncryption => IsEncrypted || IsProtectionOn || IsDecryptionInProgress;
}

public sealed class BitLockerStatusModel
{
    public string MountPoint { get; init; } = string.Empty;
    public string VolumeStatus { get; init; } = string.Empty;
    public string ProtectionStatus { get; init; } = string.Empty;
    public string EncryptionMethod { get; init; } = string.Empty;
    public int EncryptionPercentage { get; init; }
    public bool IsEncrypted { get; init; }
    public bool IsProtectionOn { get; init; }
    public bool IsDecryptionInProgress { get; init; }
    public string Error { get; init; } = string.Empty;
    public bool ModuleAvailable { get; init; }
    public string FeatureState { get; init; } = string.Empty;
    public IReadOnlyList<BitLockerVolumeStatusModel> Volumes { get; init; } = Array.Empty<BitLockerVolumeStatusModel>();

    public bool HasEncryptedVolumes => Volumes.Count > 0
        ? Volumes.Any(volume => volume.HasProtectionOrEncryption)
        : IsEncrypted || IsProtectionOn || IsDecryptionInProgress;

    public bool HasDecryptionInProgress => Volumes.Any(volume => volume.IsDecryptionInProgress) || IsDecryptionInProgress;

    public bool HasUnsupportedProtectedVolumes => Volumes.Any(volume => !volume.IsFixedVolume && volume.HasProtectionOrEncryption);

    public bool IsFeatureRemoved => string.Equals(FeatureState, "DisabledWithPayloadRemoved", StringComparison.OrdinalIgnoreCase);

    public bool IsRemovalPending =>
        string.Equals(FeatureState, "RemovePending", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(FeatureState, "DisablePending", StringComparison.OrdinalIgnoreCase);
}
