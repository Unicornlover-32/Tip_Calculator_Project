using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using TipCalculator.App.Views;

namespace TipCalculator.App.Services;

/// <summary>
/// Locks the app on request (the Lock button) and after a while without use (Settings → Password), so the tip records
/// aren't left on show if the PC is left alone. While locked the main window is hidden, not closed, so nothing typed
/// is lost. It never locks in the middle of a message or file dialog.
/// </summary>
public sealed class AppLock
{
    private readonly Window _window;
    private readonly AppServices _services;
    private readonly Action _beforeLock;
    private readonly Action _afterUnlock;
    private readonly DispatcherTimer _timer;
    private DateTime _lastInputUtc = DateTime.UtcNow;
    private bool _locked;

    /// <param name="beforeLock">Keeps anything unsaved (the unfinished tip sheet) before the window is hidden.</param>
    /// <param name="afterUnlock">Refreshes anything that unlocking may have changed (the password can be reset there).</param>
    public AppLock(Window window, AppServices services, Action beforeLock, Action afterUnlock)
    {
        _window = window;
        _services = services;
        _beforeLock = beforeLock;
        _afterUnlock = afterUnlock;
        services.LockRequested += LockNow;
        InputManager.Current.PreProcessInput += (_, _) =>
        {
            if (!_locked)
            {
                _lastInputUtc = DateTime.UtcNow;
            }
        };
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(15) };
        _timer.Tick += (_, _) => CheckIdle();
        _timer.Start();
    }

    public void LockNow()
    {
        if (_locked)
        {
            return;
        }

        _locked = true;
        try
        {
            _beforeLock();
            bool minimized = _window.WindowState == WindowState.Minimized;
            bool active = _window.IsActive;
            var state = _window.WindowState;
            _window.Hide();
            if (!PasswordWindow.ShowLock(_services.Session, activate: active, minimized: minimized))
            {
                Application.Current.Shutdown();
                return;
            }

            _window.Show();
            _window.WindowState = state == WindowState.Minimized ? WindowState.Normal : state;
            if (!SnapshotService.IsActive)
            {
                _window.Activate();
            }

            _afterUnlock();
        }
        finally
        {
            _locked = false;
            _lastInputUtc = DateTime.UtcNow;
        }
    }

    private void CheckIdle()
    {
        int minutes = _services.Settings.AutoLockMinutes;
        if (_locked || minutes <= 0 || DateTime.UtcNow - _lastInputUtc < TimeSpan.FromMinutes(minutes) || !CanLockNow())
        {
            return;
        }

        LockNow();
    }

    /// <summary>Not while a dialog is open: the main window is disabled then, and the dialog would be left on screen.</summary>
    private bool CanLockNow()
    {
        if (!_window.IsVisible || Application.Current.Windows.Count > 1)
        {
            return false;
        }

        nint handle = new WindowInteropHelper(_window).Handle;
        return handle != 0 && IsWindowEnabled(handle);
    }

#pragma warning disable SYSLIB1054 // A single, simple call: DllImport avoids needing unsafe code for LibraryImport.
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(nint hWnd);
#pragma warning restore SYSLIB1054
}
