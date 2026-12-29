using Microsoft.Win32;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;

namespace Anchor.Windows.Startup;

/// <summary>
/// Launch at sign-in through the current user's Run key, or in the Store version, where that key has no effect, through the package's startup task.
/// No administrator rights, and visible in Task Manager.
/// </summary>
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string Name = "Anchor";
    public const string Argument = "--startup";

    /// <summary>True if Windows started Anchor at sign-in, not the user.</summary>
    public static bool StartedAtSignIn(string[] args) =>
        args.Contains(Argument) || StorePackage.FamilyName is not null && AppInstance.GetActivatedEventArgs()?.Kind == ActivationKind.StartupTask;

    public static bool IsEnabled(string exePath)
    {
        if (StorePackage.FamilyName is not null) return Wait(async () => (await StartupTask.GetAsync(StorePackage.StartupTaskId)).State) is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
        using var run = Registry.CurrentUser.OpenSubKey(RunKey);
        if (run?.GetValue(Name) as string != Command(exePath)) return false;
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        // Task Manager records "disabled" as an odd first byte.
        return approved?.GetValue(Name) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
    }

    public static void Set(string exePath, bool enabled)
    {
        if (StorePackage.FamilyName is not null)
        {
            Wait(async () =>
            {
                var task = await StartupTask.GetAsync(StorePackage.StartupTaskId);
                if (enabled) return await task.RequestEnableAsync();
                task.Disable();
                return task.State;
            });
            // Windows keeps what the user chose in Task Manager, or an administrator chose, without reporting an error.
            if (IsEnabled(exePath) != enabled) throw new InvalidOperationException("Windows did not accept the change. Use Windows Settings → Apps → Startup instead.");
            return;
        }
        using var run = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) run.SetValue(Name, Command(exePath)); else run.DeleteValue(Name, false);
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, true);
        approved?.DeleteValue(Name, false); // the user just decided here, so an older Task Manager choice no longer applies
    }

    // On another thread, so that waiting cannot block the answer.
    private static StartupTaskState Wait(Func<Task<StartupTaskState>> ask) => Task.Run(ask).GetAwaiter().GetResult();

    private static string Command(string exePath) => $"\"{exePath}\" {Argument}";
}
