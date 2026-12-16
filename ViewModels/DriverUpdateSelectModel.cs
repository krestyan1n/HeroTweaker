using HeroTweaker.ViewModels.Base;

namespace HeroTweaker.ViewModels;

public class DriverUpdateSelectModel : ObservableObject
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public string SizeText { get; init; } = "размер не указан";
    public object RawUpdate { get; init; } = null!;

    private bool _isSelected = true;
    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }

    private string _statusText = "Отмечен для установки";
    public string StatusText
    {
        get => _statusText;
        set => SetField(ref _statusText, value);
    }

    private string _statusKind = "idle";
    public string StatusKind
    {
        get => _statusKind;
        set => SetField(ref _statusKind, value);
    }

    private double _progress;
    public double Progress
    {
        get => _progress;
        set => SetField(ref _progress, value);
    }
}
