using System;
using System.Collections.Generic;

namespace BazookaLens.UI.State;

internal sealed class TextInputFocusTracker
{
    public const string MainWindowSource = "Main";
    public const string SettingsWindowSource = "Settings";

    private readonly object gate = new();
    private readonly CaptureUiState captureUiState;
    private readonly Dictionary<string, bool> activeSources = new(StringComparer.Ordinal);

    public TextInputFocusTracker(CaptureUiState captureUiState)
    {
        this.captureUiState = captureUiState ?? throw new ArgumentNullException(nameof(captureUiState));
    }

    public bool IsAnyTextInputActive
    {
        get
        {
            lock (this.gate)
                return this.ComputeAnyActiveLocked();
        }
    }

    public void ReportSourceActive(string sourceId, bool isActive)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        bool anyActive;
        lock (this.gate)
        {
            this.activeSources[sourceId] = isActive;
            anyActive = this.ComputeAnyActiveLocked();
        }

        this.captureUiState.IsTextInputActive = anyActive;
    }

    public void ClearSource(string sourceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        bool anyActive;
        lock (this.gate)
        {
            this.activeSources.Remove(sourceId);
            anyActive = this.ComputeAnyActiveLocked();
        }

        this.captureUiState.IsTextInputActive = anyActive;
    }

    public void ClearAll()
    {
        lock (this.gate)
            this.activeSources.Clear();

        this.captureUiState.IsTextInputActive = false;
    }

    private bool ComputeAnyActiveLocked()
    {
        foreach (var active in this.activeSources.Values)
        {
            if (active)
                return true;
        }

        return false;
    }
}
