namespace HeroTweaker.Core.Models;

public sealed record CompatibilityRepairChange(
    string Id,
    string Name,
    bool CurrentState,
    bool TargetState,
    string Reboot,
    string Reason);

public sealed record CompatibilityRepairProfile(
    string Id,
    string Name,
    string Description,
    IReadOnlyList<CompatibilityRepairChange> Changes,
    bool RequiresRestart);
