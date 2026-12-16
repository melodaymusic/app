using CommunityToolkit.Mvvm.ComponentModel;

namespace MelodayMusic.ViewModels;

/// <summary>One part of the day in Settings: when it starts, and when the next one takes over.</summary>
public sealed partial class DayPart(string name, Action<int> move) : ObservableObject
{
    private bool _showing;

    public string Name { get; } = name;
    public IReadOnlyList<string> Hours { get; } = Enumerable.Range(0, 24).Select(Hour).ToList();
    public string StartLabel { get; } = $"{name} starts at";
    [ObservableProperty] public partial int Start { get; set; } = -1;
    [ObservableProperty] public partial string Until { get; private set; } = string.Empty;

    private static string Hour(int hour) => DateTime.Today.AddHours(hour).ToString("t");

    public void Show(int start, int end)
    {
        _showing = true;
        Start = start;
        Until = $"Until {Hour(end)}";
        _showing = false;
    }

    partial void OnStartChanged(int value)
    {
        if (!_showing && value >= 0) move(value);
    }
}
