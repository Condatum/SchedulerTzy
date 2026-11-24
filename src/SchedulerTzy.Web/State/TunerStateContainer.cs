namespace SchedulerTzy.Web.State;

/// <summary>
/// Scoped UI state container for the live TV tuner playback controls and EPG overlay visibility.
/// </summary>
public sealed class TunerStateContainer
{
    public bool IsMuted { get; private set; } = true;

    public int Volume { get; private set; } = 80;

    public string? CurrentChannelSlug { get; private set; }

    public bool IsGuideVisible { get; private set; }

    public event Action? OnChange;

    public void SetMuted(bool isMuted)
    {
        if (IsMuted == isMuted)
        {
            return;
        }

        IsMuted = isMuted;
        NotifyStateChanged();
    }

    public void SetVolume(int volume)
    {
        var clamped = Math.Clamp(volume, 0, 100);
        if (Volume == clamped)
        {
            return;
        }

        Volume = clamped;
        NotifyStateChanged();
    }

    public void SetChannelSlug(string? channelSlug)
    {
        var normalized = string.IsNullOrWhiteSpace(channelSlug) ? null : channelSlug.Trim();
        if (string.Equals(CurrentChannelSlug, normalized, StringComparison.Ordinal))
        {
            return;
        }

        CurrentChannelSlug = normalized;
        NotifyStateChanged();
    }

    public void ToggleGuide()
    {
        IsGuideVisible = !IsGuideVisible;
        NotifyStateChanged();
    }

    public void SetGuideVisible(bool isVisible)
    {
        if (IsGuideVisible == isVisible)
        {
            return;
        }

        IsGuideVisible = isVisible;
        NotifyStateChanged();
    }

    private void NotifyStateChanged() => OnChange?.Invoke();
}
