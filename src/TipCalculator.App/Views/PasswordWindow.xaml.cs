using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using TipCalculator.App.Services;
using TipCalculator.Core;
using TipCalculator.Data.Security;

namespace TipCalculator.App.Views;

/// <summary>
/// The password screens: create a password on the first start (locking any existing records with it), unlock on every
/// start, the lock screen, a forgotten password, changing the password, a new recovery code, and the password for a
/// backup from another PC. Slow steps run off the screen's thread so the window keeps responding.
/// </summary>
public partial class PasswordWindow : Window
{
    private readonly Mode _mode;
    private readonly DataVault _vault;
    private readonly VaultSession? _session;
    private readonly Func<string, bool>? _tryPassword;
    private bool _busy;
    private string? _recoveryCode;

    private PasswordWindow(Mode mode, DataVault vault, VaultSession? session = null, Func<string, bool>? tryPassword = null)
    {
        InitializeComponent();
        _mode = mode;
        _vault = vault;
        _session = session;
        _tryPassword = tryPassword;
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewKeyUp += (_, _) => UpdateCapsLock();
        foreach (var box in new[] { CreatePassword, CreateConfirm, UnlockPassword })
        {
            box.GotKeyboardFocus += (_, _) => UpdateCapsLock();
            box.LostKeyboardFocus += (_, _) => UpdateCapsLock();
        }
    }

    private enum Mode
    {
        Startup,
        Lock,
        ChangePassword,
        NewRecoveryCode,
        AskPassword,
    }

    /// <summary>The unlocked data after a successful start-up.</summary>
    public VaultSession? Session { get; private set; }

    /// <summary>True if the password was replaced using the recovery code.</summary>
    public bool PasswordWasReset { get; private set; }

    // ===== Entry points =====

    /// <summary>The first screen: create a password, or type it. Returns null if the window was closed.</summary>
    public static PasswordWindow ShowStartup(DataVault vault)
    {
        var window = new PasswordWindow(Mode.Startup, vault);
        window.ShowStartPage();
        window.ShowAsDialog();
        return window;
    }

    /// <summary>The lock screen. Returns true once the right password (or recovery code) has been typed.</summary>
    public static bool ShowLock(VaultSession session, bool activate, bool minimized)
    {
        var window = new PasswordWindow(Mode.Lock, session.Vault, session)
        {
            Title = "Tip Calculator – locked",
            ShowActivated = activate,
            WindowState = minimized ? WindowState.Minimized : WindowState.Normal,
        };
        window.ShowUnlock("Tip Calculator is locked", "Type your password to carry on. Nothing you were working on has been lost.");
        return window.ShowAsDialog() == true;
    }

    public static bool ShowChangePassword(Window? owner, VaultSession session)
    {
        var window = Owned(new PasswordWindow(Mode.ChangePassword, session.Vault, session) { Title = "Change password" }, owner);
        window.ShowPage(window.ChangePage, window.ChangeButton, window.ChangeCurrent);
        return window.ShowAsDialog() == true;
    }

    public static bool ShowNewRecoveryCode(Window? owner, VaultSession session)
    {
        var window = Owned(new PasswordWindow(Mode.NewRecoveryCode, session.Vault, session) { Title = "New recovery code" }, owner);
        window.ShowUnlock("Get a new recovery code",
            "Your old recovery code will stop opening the data on this PC. Type your password to make a new one.",
            cancel: true);
        window.UnlockButton.Content = "Make a new code";
        return window.ShowAsDialog() == true;
    }

    /// <summary>Asks for a password or recovery code until <paramref name="tryPassword"/> accepts one. False if cancelled.</summary>
    public static bool AskPassword(Window? owner, DataVault vault, string title, string message, Func<string, bool> tryPassword)
    {
        var window = Owned(new PasswordWindow(Mode.AskPassword, vault, tryPassword: tryPassword) { Title = title }, owner);
        window.ShowUnlock(title, message, cancel: true);
        window.UnlockButton.Content = "Open";
        window.UnlockCode.Visibility = Visibility.Visible;
        window.UnlockCodeLabel.Visibility = Visibility.Visible;
        return window.ShowAsDialog() == true;
    }

    private bool? ShowAsDialog()
    {
        SnapshotService.KeepOutOfTheWay(this);
        return ShowDialog();
    }

    private static PasswordWindow Owned(PasswordWindow window, Window? owner)
    {
        if (owner is { IsVisible: true })
        {
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.ShowInTaskbar = false;
        }

        return window;
    }

    // ===== Pages =====

    private void ShowStartPage()
    {
        switch (_vault.State)
        {
            case VaultState.New:
                ShowCreate(
                    "Create a password",
                    "Your tip records include everyone's names and what they earn, so Tip Calculator keeps them locked " +
                    "with a password. You'll type it each time you open the app.");
                break;
            case VaultState.Unprotected:
                ShowCreate(
                    "Protect your tip records with a password",
                    "Tip Calculator now keeps your tip records locked with a password. Choose one now: your existing " +
                    "records, and the automatic backups on this PC, will be locked with it. You'll type it each time you open the app.");
                break;
            case VaultState.Locked:
                ShowUnlock("Enter your password", "Tip Calculator is locked to keep the tip records private.");
                break;
            default:
                ShowKeyMissing();
                break;
        }
    }

    private void ShowKeyMissing()
    {
        DateTime? from = null;
        try
        {
            from = _vault.TryRecoverKeyFromBackups();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write(ex, "Recovering the key file");
        }

        if (from is { } date)
        {
            ShowUnlock("Enter your password", "Tip Calculator is locked to keep the tip records private.");
            UnlockNote.Text =
                "The key file that your password opens was missing or damaged, so the copy kept with your automatic backup " +
                $"from {Display.Date(DateOnly.FromDateTime(date))} has been put back. If you've changed your password since then, " +
                "type the one you used then, or use your recovery code.";
            UnlockNoteBox.Visibility = Visibility.Visible;
            return;
        }

        ShowProblem(
            "Your tip records are locked, but the key file that your password opens (TipCalculator.key) is missing from the " +
            "data folder or is damaged, and there are no backups there to take it from. If you have a copy of the data " +
            "folder, put TipCalculator.key back into this folder, then open Tip Calculator again.");
    }

    private void ShowCreate(string title, string intro)
    {
        CreateTitle.Text = title;
        CreateIntro.Text = intro;
        ShowPage(CreatePage, CreateButton, CreatePassword);
    }

    private void ShowUnlock(string title, string intro, bool cancel = false)
    {
        UnlockTitle.Text = title;
        UnlockIntro.Text = intro;
        UnlockCancel.Visibility = cancel ? Visibility.Visible : Visibility.Collapsed;
        ForgotLink.Visibility = _mode is Mode.Startup or Mode.Lock ? Visibility.Visible : Visibility.Collapsed;
        ShowPage(UnlockPage, UnlockButton, UnlockPassword);
    }

    private void ShowCode(string code, string? note)
    {
        _recoveryCode = code;
        CodeText.Text = code;
        CodeNote.Text = note ?? "";
        CodeNote.Visibility = note is null ? Visibility.Collapsed : Visibility.Visible;
        CodeWrittenDown.IsChecked = false;
        CodeContinue.IsEnabled = false;
        ShowPage(CodePage, CodeContinue, CodeWrittenDown);
    }

    private void ShowProblem(string text)
    {
        ProblemText.Text = text;
        ProblemFolder.Text = _vault.Folder;
        ShowPage(ProblemPage, null, null);
    }

    private void ShowPage(FrameworkElement page, Button? defaultButton, IInputElement? focus)
    {
        foreach (var p in new FrameworkElement[] { CreatePage, CodePage, UnlockPage, RecoverPage, ChangePage, ProblemPage })
        {
            p.Visibility = ReferenceEquals(p, page) ? Visibility.Visible : Visibility.Collapsed;
        }

        foreach (var b in new[] { CreateButton, CodeContinue, UnlockButton, RecoverButton, ChangeButton })
        {
            b.IsDefault = ReferenceEquals(b, defaultButton);
        }

        foreach (var box in new[] { CreateErrorBox, UnlockErrorBox, RecoverErrorBox, ChangeErrorBox })
        {
            box.Visibility = Visibility.Collapsed;
        }

        if (focus is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => focus.Focus());
        }
    }

    // ===== Buttons =====

    private async void OnCreate(object sender, RoutedEventArgs e)
    {
        string password = CreatePassword.Password;
        if (PasswordRules.Check(password, CreateConfirm.Password) is { } problem)
        {
            ShowError(CreateErrorBox, CreateError, problem);
            return;
        }

        bool existing = _vault.State == VaultState.Unprotected;
        VaultSession? session = null;
        var error = await RunAsync(
            existing ? "Locking your tip records with your new password…" : "Setting up your password…",
            () => session = _vault.CreatePassword(password));
        if (error is not null)
        {
            ErrorLog.Write(error, "Creating the password");
            ShowProblem(File.Exists(_vault.KeyFilePath)
                ? "Your password has been saved, but your tip records couldn't be locked with it yet:\n\n" + error.Message +
                  "\n\nNothing has been lost. Close this window and open Tip Calculator again to try once more."
                : "The password couldn't be saved:\n\n" + error.Message);
            return;
        }

        Session = session;
        ShowCode(session!.RecoveryCodeToShow!, LockedSummary(session));
    }

    private async void OnUnlock(object sender, RoutedEventArgs e)
    {
        string secret = UnlockPassword.Password;
        if (_mode == Mode.AskPassword && secret.Length == 0)
        {
            secret = UnlockCode.Text;
        }

        if (secret.Length == 0)
        {
            ShowError(UnlockErrorBox, UnlockError, _mode == Mode.AskPassword ? "Please type the password or the recovery code." : "Please type your password.");
            return;
        }

        switch (_mode)
        {
            case Mode.Startup:
            {
                VaultSession? session = null;
                var error = await RunAsync("Unlocking…", () => session = _vault.Unlock(secret));
                if (error is null)
                {
                    Session = session;
                    Finish();
                }
                else
                {
                    HandleError(error, UnlockErrorBox, UnlockError, UnlockPassword);
                }

                break;
            }

            case Mode.Lock:
            {
                bool right = false;
                var error = await RunAsync("Checking…", () => right = _session!.CheckPassword(secret));
                if (right)
                {
                    Finish();
                }
                else
                {
                    HandleError(error ?? new WrongPasswordException(), UnlockErrorBox, UnlockError, UnlockPassword);
                }

                break;
            }

            case Mode.NewRecoveryCode:
            {
                string? code = null;
                var error = await RunAsync("Making a new recovery code…", () => code = _session!.CreateNewRecoveryCode(secret));
                if (error is null)
                {
                    ShowCode(code!, "Your old recovery code no longer opens the data on this PC. Backups made before today still open with the old code.");
                }
                else
                {
                    HandleError(error, UnlockErrorBox, UnlockError, UnlockPassword);
                }

                break;
            }

            case Mode.AskPassword:
            {
                bool accepted = false;
                var error = await RunAsync("Checking…", () => accepted = _tryPassword!(secret));
                if (accepted)
                {
                    Finish();
                }
                else
                {
                    HandleError(error ?? new WrongPasswordException("That password or recovery code isn't right."),
                        UnlockErrorBox, UnlockError, UnlockPassword);
                }

                break;
            }
        }
    }

    private async void OnRecover(object sender, RoutedEventArgs e)
    {
        string? code = RecoveryCode.Normalize(RecoverCode.Text);
        if (code is null)
        {
            ShowError(RecoverErrorBox, RecoverError,
                "A recovery code has 25 letters and numbers, in five groups of five. Please check what you typed.");
            return;
        }

        string password = RecoverPassword.Password;
        if (PasswordRules.Check(password, RecoverConfirm.Password) is { } problem)
        {
            ShowError(RecoverErrorBox, RecoverError, problem);
            return;
        }

        VaultSession? session = _session;
        var error = await RunAsync("Unlocking…", () =>
        {
            if (_mode == Mode.Lock)
            {
                _session!.ResetPassword(code, password);
            }
            else
            {
                session = _vault.UnlockWithRecoveryCode(code, password);
            }
        });
        if (error is not null)
        {
            HandleError(error, RecoverErrorBox, RecoverError, null);
            return;
        }

        Session = session;
        PasswordWasReset = true;
        MessageBox.Show(this, "Your new password has been saved.\n\nYour recovery code still works, so keep it somewhere safe.",
            "New password saved", MessageBoxButton.OK, MessageBoxImage.Information);
        Finish();
    }

    private async void OnChange(object sender, RoutedEventArgs e)
    {
        string current = ChangeCurrent.Password;
        string next = ChangeNew.Password;
        if (current.Length == 0)
        {
            ShowError(ChangeErrorBox, ChangeError, "Please type your current password.");
            return;
        }

        if (PasswordRules.Check(next, ChangeConfirm.Password) is { } problem)
        {
            ShowError(ChangeErrorBox, ChangeError, problem);
            return;
        }

        if (next == current)
        {
            ShowError(ChangeErrorBox, ChangeError, "The new password is the same as the current one.");
            return;
        }

        var error = await RunAsync("Saving your new password…", () => _session!.ChangePassword(current, next));
        if (error is null)
        {
            Finish();
        }
        else
        {
            HandleError(error, ChangeErrorBox, ChangeError, ChangeCurrent);
        }
    }

    private void OnForgot(object sender, RoutedEventArgs e)
    {
        RecoverCode.Text = "";
        RecoverPassword.Clear();
        RecoverConfirm.Clear();
        ShowPage(RecoverPage, RecoverButton, RecoverCode);
    }

    private void OnBackToUnlock(object sender, RoutedEventArgs e) => ShowPage(UnlockPage, UnlockButton, UnlockPassword);

    private void OnCodeWrittenDownChanged(object sender, RoutedEventArgs e) => CodeContinue.IsEnabled = CodeWrittenDown.IsChecked == true;

    private void OnCodeContinue(object sender, RoutedEventArgs e) => Finish();

    private void OnPrintCode(object sender, RoutedEventArgs e)
    {
        if (_recoveryCode is { } code)
        {
            PrintService.ShowPreview("Recovery code", size => PrintService.RecoveryCodeDocument(size, code), this);
        }
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_vault.Folder);
        new DialogService().OpenInWindows(_vault.Folder);
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Finish() => DialogResult = true;

    protected override void OnClosing(CancelEventArgs e)
    {
        // Never close half-way through locking the records.
        e.Cancel |= _busy;

        // The recovery code can't be shown again, so check before it's closed unseen.
        if (!e.Cancel && DialogResult is null && CodePage.Visibility == Visibility.Visible && CodeWrittenDown.IsChecked != true &&
            MessageBox.Show(this,
                "You haven't ticked that you've written down your recovery code. Without it, a forgotten password can't be " +
                "replaced, and the tip records can't be opened.\n\nYou can make a new code later in Settings → Password.\n\n" +
                "Close this window anyway?",
                "Recovery code", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
        }

        base.OnClosing(e);
    }

    // ===== Helpers =====

    private void HandleError(Exception error, Border box, TextBlock text, PasswordBox? retry)
    {
        switch (error)
        {
            case WrongPasswordException:
                ShowError(box, text, error.Message + " Please try again." +
                    (Keyboard.IsKeyToggled(Key.CapsLock) ? " (Caps Lock is on.)" : ""));
                if (retry is not null)
                {
                    retry.Clear();
                    retry.Focus();
                }

                break;
            case ArgumentException:
                ShowError(box, text, error.Message);
                break;
            case DataKeyMismatchException or InvalidDataException:
                ErrorLog.Write(error, "Unlocking");
                ShowProblem(error.Message);
                break;
            default:
                ErrorLog.Write(error, "Password screen");
                ShowProblem("Something went wrong:\n\n" + error.Message);
                break;
        }
    }

    private static void ShowError(Border box, TextBlock text, string message)
    {
        text.Text = message;
        box.Visibility = Visibility.Visible;
    }

    private async Task<Exception?> RunAsync(string busyText, Action work)
    {
        SetBusy(true, busyText);
        try
        {
            await Task.Run(work);
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
        finally
        {
            SetBusy(false, null);
        }
    }

    private void SetBusy(bool busy, string? text)
    {
        _busy = busy;
        BusyText.Text = text ?? "";
        BusyOverlay.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Cursor = busy ? Cursors.Wait : null;
        foreach (var page in new UIElement[] { CreatePage, CodePage, UnlockPage, RecoverPage, ChangePage })
        {
            page.IsEnabled = !busy;
        }
    }

    private static string? LockedSummary(VaultSession session)
    {
        if (!session.LockedExistingData)
        {
            return null;
        }

        string backups = session.OldBackupsLocked switch
        {
            0 => "",
            1 => " One older backup on this PC was locked too.",
            int n => $" {n} older backups on this PC were locked too.",
        };
        return "Your existing tip records are now locked with this password." + backups;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        // Enter in the first of two password boxes moves to the next one instead of submitting half-filled.
        IInputElement? next = Keyboard.FocusedElement switch
        {
            _ when ReferenceEquals(Keyboard.FocusedElement, CreatePassword) => CreateConfirm,
            _ when ReferenceEquals(Keyboard.FocusedElement, RecoverPassword) => RecoverConfirm,
            _ when ReferenceEquals(Keyboard.FocusedElement, ChangeCurrent) => ChangeNew,
            _ when ReferenceEquals(Keyboard.FocusedElement, ChangeNew) => ChangeConfirm,
            _ => null,
        };
        if (next is not null)
        {
            e.Handled = true;
            next.Focus();
        }
    }

    private void UpdateCapsLock()
    {
        bool on = Keyboard.IsKeyToggled(Key.CapsLock);
        CreateCapsLock.Visibility = on && (CreatePassword.IsKeyboardFocused || CreateConfirm.IsKeyboardFocused)
            ? Visibility.Visible
            : Visibility.Collapsed;
        UnlockCapsLock.Visibility = on && UnlockPassword.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
    }
}
