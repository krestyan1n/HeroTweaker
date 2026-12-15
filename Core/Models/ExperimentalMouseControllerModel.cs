namespace HeroTweaker.Core.Models;

public sealed record ExperimentalMouseControllerModel(
    string MouseInstanceId,
    string MouseName,
    string ControllerInstanceId,
    string ControllerName,
    int? MsiSupported,
    int? DevicePriority,
    string? RollbackTransactionId);
