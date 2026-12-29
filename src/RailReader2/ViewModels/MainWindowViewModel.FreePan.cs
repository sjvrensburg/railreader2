using System.Runtime.CompilerServices;
using RailReader.Core;
using RailReader2.Services;

namespace RailReader2.ViewModels;

/// <summary>What the on-page free pan banner of one view says (<see cref="Views.DocumentView"/>).</summary>
public enum FreePanCue
{
    None,
    /// <summary>Ctrl has been held on its own long enough: letting go now keeps free pan on.</summary>
    Armed,
    /// <summary>A Ctrl-drag's free pan, which ends with the key.</summary>
    WhileHeld,
    /// <summary>Free pan stays on until Ctrl is tapped.</summary>
    Latched,
}

public sealed partial class MainWindowViewModel
{
    // Latched free pan: Ctrl held on its own for FreePanLatchHold arms it (the banner says so), and releasing
    // Ctrl then leaves free pan on (Core's BeginFreePan) until Ctrl is tapped on its own. Any other key, a
    // press, a Ctrl+wheel or a tab switch while Ctrl is down makes it a chord instead, which neither latches
    // nor ends a latched pan: shortcuts keep working in it, and Ctrl+Tab can leave the tab and come back.
    private static readonly TimeSpan FreePanLatchHold = TimeSpan.FromSeconds(1);
    private bool _ctrlHeld;
    private bool _ctrlAlone; // this Ctrl press is still a lone one
    private UiDelay? _freePanArmTimer; // only while a lone Ctrl is down in rail mode
    private Viewport? _freePanArmed;

    // Which views' pauses are latched ones. Only means something while the view is paused.
    private readonly ConditionalWeakTable<Viewport, object> _latchedFreePans = [];

    /// <summary>The focused view is in a free pan that outlives the Ctrl key.</summary>
    private bool IsFreePanLatched => _controller.FocusedViewport is { } vp && FreePanCueFor(vp) == FreePanCue.Latched;

    /// <summary>What <paramref name="vp"/>'s free pan banner should say now.</summary>
    public FreePanCue FreePanCueFor(Viewport vp)
        => vp.Rail.Paused
            ? _latchedFreePans.TryGetValue(vp, out _) ? FreePanCue.Latched : FreePanCue.WhileHeld
            : ReferenceEquals(_freePanArmed, vp) ? FreePanCue.Armed : FreePanCue.None;

    public void OnCtrlPressed()
    {
        if (_ctrlHeld) return; // key repeat, or a press whose release went to a dialog
        _ctrlHeld = _ctrlAlone = true;
        if (!CanLatchFreePan(_controller.FocusedViewport)) return;
        _freePanArmTimer = new UiDelay(FreePanLatchHold, ArmFreePan);
    }

    private bool CanLatchFreePan(Viewport? vp) => vp is { Rail: { Active: true, Paused: false } } && !IsScanAllActive;

    private void ArmFreePan()
    {
        DisarmFreePan();
        if (!_ctrlAlone || !CanLatchFreePan(_controller.FocusedViewport)) return;
        _freePanArmed = _controller.FocusedViewport;
        InvalidateCamera();
    }

    private void DisarmFreePan()
    {
        _freePanArmTimer?.Dispose();
        _freePanArmTimer = null;
        if (_freePanArmed is null) return;
        _freePanArmed = null;
        InvalidateCamera();
    }

    /// <summary>Ctrl is part of a chord (another key, a press, a Ctrl+wheel): no latch on release.</summary>
    public void OnCtrlChorded()
    {
        _ctrlAlone = false;
        DisarmFreePan();
    }

    /// <summary>Ends a free pan, or latches one after a lone hold. True when it did either.</summary>
    public bool OnCtrlReleased()
    {
        bool alone = _ctrlAlone;
        var armed = _freePanArmed;
        ResetCtrlTracking();
        if (RailPaused)
        {
            if (IsFreePanLatched && !alone) return false;
            ResumeRailFromPause();
            return true;
        }
        if (armed is null || !ReferenceEquals(armed, _controller.FocusedViewport)
            || IsScanAllActive || !_controller.BeginFreePan()) return false;
        _latchedFreePans.AddOrUpdate(armed, armed);
        InvalidateCameraAndTab();
        return true;
    }

    /// <summary>The window lost focus: its Ctrl release may never arrive, so forget the press.</summary>
    public void ResetCtrlTracking()
    {
        _ctrlHeld = _ctrlAlone = false;
        DisarmFreePan();
    }

    public void ResumeRailFromPause()
    {
        if (_controller.FocusedViewport is { } vp) _latchedFreePans.Remove(vp);
        Dispatch(_controller.ResumeRailFromPause, InvalidateCameraAndTab, animate: true);
    }
}
