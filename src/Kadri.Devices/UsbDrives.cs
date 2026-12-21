using System.Management;

namespace Kadri.Devices;

/// <param name="RootPath">For example <c>E:\</c>.</param>
/// <param name="Label">The volume label; may be empty.</param>
public sealed record UsbDrive(string RootPath, string Label, long TotalBytes);

/// <summary>USB sticks, memory cards and external disks (PLAN.md 5.1). Never the Windows drive.</summary>
public static class UsbDrives
{
    public static IReadOnlyList<UsbDrive> List()
    {
        var windowsDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        var usbLetters = UsbDiskLetters();
        var drives = new List<UsbDrive>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || string.Equals(drive.RootDirectory.FullName, windowsDrive, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var isUsb = drive.DriveType == DriveType.Removable
                    || (drive.DriveType == DriveType.Fixed && usbLetters.Contains(char.ToUpperInvariant(drive.Name[0])));
                if (isUsb)
                {
                    drives.Add(new UsbDrive(drive.RootDirectory.FullName, drive.VolumeLabel, drive.TotalSize));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Ejected while we looked: skip it.
            }
        }

        return drives;
    }

    /// <summary>
    /// Drive letters on disks connected over USB (external hard disks and SSDs show as fixed drives).
    /// Empty if Windows can't tell.
    /// </summary>
    private static HashSet<char> UsbDiskLetters()
    {
        const int busTypeUsb = 7;
        var letters = new HashSet<char>();
        try
        {
            var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
            using var disks = new ManagementObjectSearcher(scope, new ObjectQuery($"SELECT Number FROM MSFT_Disk WHERE BusType = {busTypeUsb}"));
            foreach (var disk in disks.Get())
            {
                using (disk)
                {
                    var number = Convert.ToUInt32(disk["Number"], System.Globalization.CultureInfo.InvariantCulture);
                    using var partitions = new ManagementObjectSearcher(scope, new ObjectQuery($"SELECT DriveLetter FROM MSFT_Partition WHERE DiskNumber = {number}"));
                    foreach (var partition in partitions.Get())
                    {
                        using (partition)
                        {
                            var letter = (char)Convert.ToUInt16(partition["DriveLetter"], System.Globalization.CultureInfo.InvariantCulture);
                            if (char.IsLetter(letter))
                            {
                                letters.Add(char.ToUpperInvariant(letter));
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            // No storage WMI provider: removable drives are still found.
        }

        return letters;
    }
}
