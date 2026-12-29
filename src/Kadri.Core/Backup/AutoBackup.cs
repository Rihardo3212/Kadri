namespace Kadri.Core.Backup;

/// <summary>How often Kadri backs up without being asked. Off unless the user turns it on.</summary>
public enum AutoBackup
{
    Off,
    Daily,
    Weekly,
}

public static class BackupSchedule
{
    /// <summary>
    /// True when it is time again. Goes by days and not by hours, so that a PC that is on every evening backs up every
    /// evening.
    /// </summary>
    /// <param name="last">When it last ran, in local time; null for never.</param>
    public static bool IsDue(AutoBackup every, DateTime? last, DateTime now)
    {
        if (every == AutoBackup.Off)
        {
            return false;
        }

        // A time in the future means that the clock was wrong: don't wait for it.
        return last is not { } then || then > now || (now.Date - then.Date).Days >= (every == AutoBackup.Weekly ? 7 : 1);
    }
}
