using Microsoft.Win32;

namespace Anchor.Windows.Startup;

/// <summary>Launch at sign-in through the current user's Run key. No administrator rights, and visible in Task Manager.</summary>
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string Name = "Anchor";
    public const string Argument = "--startup";

    public static bool IsEnabled(string exePath)
    {
        using var run = Registry.CurrentUser.OpenSubKey(RunKey);
        if (run?.GetValue(Name) as string != Command(exePath)) return false;
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        // Task Manager records "disabled" as an odd first byte.
        return approved?.GetValue(Name) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
    }

    public static void Set(string exePath, bool enabled)
    {
        using var run = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) run.SetValue(Name, Command(exePath)); else run.DeleteValue(Name, false);
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, true);
        approved?.DeleteValue(Name, false); // the user just decided here, so an older Task Manager choice no longer applies
    }

    private static string Command(string exePath) => $"\"{exePath}\" {Argument}";
}
