using Kadri.Core;
using Kadri.Core.Phones;
using MediaDevices;

namespace Kadri.Devices;

/// <summary>
/// An iPhone or Android phone over USB, through Windows Portable Devices. Opened read-only: Kadri never
/// changes or deletes anything on a phone (PLAN.md 5.9).
/// </summary>
public sealed class WpdPhone : IPhone, IDisposable
{
    // Folders with photos and videos on Android (PLAN.md 5.1). Android\data and Android\obb are never entered.
    private static readonly string[] AndroidFolders = ["DCIM", "Pictures", "Movies", @"Android\media"];

    private readonly MediaDevice _device;
    private readonly Lock _lock = new();

    private WpdPhone(MediaDevice device, string id, string name, bool isApple)
    {
        _device = device;
        Id = id;
        Name = name;
        IsApple = isApple;
        DeviceId = device.DeviceId;
    }

    public string Id { get; }

    public string Name { get; }

    public bool IsApple { get; }

    /// <summary>Windows' id for this connection; changes when the phone is plugged into another port.</summary>
    public string DeviceId { get; }

    /// <summary>Phones and cameras that are connected now. USB drives that also show up as portable devices are left out.</summary>
    public static IReadOnlyList<WpdPhone> ListConnected()
    {
        var phones = new List<WpdPhone>();
        IEnumerable<MediaDevice> devices;
        try
        {
            devices = MediaDeviceManager.Instance.GetDevices()?.ToList() ?? [];
        }
        catch (Exception ex) when (DeviceErrors.IsDeviceError(ex))
        {
            return phones;
        }

        foreach (var device in devices)
        {
            if (TryOpen(device) is { } phone)
            {
                phones.Add(phone);
            }
            else
            {
                device.Dispose();
            }
        }

        return phones;
    }

    /// <summary>Windows ids of the portable devices plugged in now. Cheap: nothing is opened.</summary>
    public static IReadOnlyList<string> ConnectedDeviceIds()
    {
        try
        {
            var devices = MediaDeviceManager.Instance.GetDevices()?.ToList() ?? [];
            var ids = devices.Select(d => d.DeviceId).ToList();
            foreach (var device in devices)
            {
                device.Dispose();
            }

            return ids;
        }
        catch (Exception ex) when (DeviceErrors.IsDeviceError(ex))
        {
            return [];
        }
    }

    /// <summary>Opens one device from <see cref="ConnectedDeviceIds"/>; null if it is gone or not a phone or camera.</summary>
    public static WpdPhone? Open(string deviceId)
    {
        try
        {
            var devices = MediaDeviceManager.Instance.GetDevices()?.ToList() ?? [];
            WpdPhone? phone = null;
            foreach (var device in devices)
            {
                if (phone is null && device.DeviceId == deviceId && TryOpen(device) is { } opened)
                {
                    phone = opened;
                }
                else
                {
                    device.Dispose();
                }
            }

            return phone;
        }
        catch (Exception ex) when (DeviceErrors.IsDeviceError(ex))
        {
            return null;
        }
    }

    public IReadOnlyList<PhoneFile> ListMedia(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Wrap(() =>
            {
                _device.Connect(MediaDeviceAccess.GenericRead, MediaDeviceShare.Read, false);
                try
                {
                    var files = new List<PhoneFile>();
                    foreach (var storage in _device.GetRootDirectory().EnumerateDirectories())
                    {
                        if (IsApple)
                        {
                            // An iPhone shows only its photos and videos: in DCIM\100APPLE on older iOS versions, in
                            // folders such as 202401_a right in the storage on newer ones.
                            Collect(storage, files, cancellationToken);
                            continue;
                        }

                        foreach (var folder in AndroidFolders)
                        {
                            var path = storage.FullName.TrimEnd('\\') + "\\" + folder;
                            if (_device.DirectoryExists(path))
                            {
                                Collect(_device.GetDirectoryInfo(path), files, cancellationToken);
                            }
                        }
                    }

                    return files;
                }
                finally
                {
                    Disconnect(_device);
                }
            });
        }
    }

    public void Download(PhoneFile file, Stream destination, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Wrap(() =>
            {
                _device.Connect(MediaDeviceAccess.GenericRead, MediaDeviceShare.Read, false);
                try
                {
                    _device.DownloadFile(file.Path, destination);
                }
                finally
                {
                    Disconnect(_device);
                }

                return 0;
            });
        }
    }

    public bool TryDownloadThumbnail(PhoneFile file, Stream destination, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            try
            {
                return Wrap(() =>
                {
                    _device.Connect(MediaDeviceAccess.GenericRead, MediaDeviceShare.Read, false);
                    try
                    {
                        _device.DownloadThumbnail(file.Path, destination);
                        return destination.Position > 0;
                    }
                    finally
                    {
                        Disconnect(_device);
                    }
                });
            }
            catch (IOException)
            {
                return false; // Many phones have no preview for some files.
            }
        }
    }

    public void Dispose() => _device.Dispose();

    private static WpdPhone? TryOpen(MediaDevice device)
    {
        try
        {
            var protocol = device.Protocol ?? "";
            device.Connect(MediaDeviceAccess.GenericRead, MediaDeviceShare.Read, false);
            try
            {
                protocol = device.Protocol ?? protocol;
                if (protocol.StartsWith("MSC", StringComparison.OrdinalIgnoreCase))
                {
                    return null; // A USB drive; listed as a drive instead.
                }

                var manufacturer = device.Manufacturer ?? "";
                var isApple = manufacturer.Contains("Apple", StringComparison.OrdinalIgnoreCase);
                var name = FirstNonEmpty(device.FriendlyName, device.Description, device.Model, isApple ? "iPhone" : "Phone");
                var id = FirstNonEmpty(device.SerialNumber, $"{manufacturer}|{device.Model}|{name}");
                return new WpdPhone(device, id, name, isApple);
            }
            finally
            {
                Disconnect(device);
            }
        }
        catch (Exception ex) when (DeviceErrors.IsDeviceError(ex))
        {
            return null;
        }
    }

    private static void Collect(MediaDirectoryInfo folder, List<PhoneFile> files, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var file in folder.EnumerateFiles())
        {
            if (MediaTypes.IsMedia(file.Name) && !file.Name.StartsWith('.'))
            {
                files.Add(new PhoneFile(file.FullName, (long)file.Length));
            }
        }

        foreach (var sub in folder.EnumerateDirectories())
        {
            if (!sub.Name.StartsWith('.'))
            {
                Collect(sub, files, cancellationToken);
            }
        }
    }

    private static string FirstNonEmpty(params string?[] values) => values.First(v => !string.IsNullOrWhiteSpace(v))!.Trim();

    /// <summary>A failure here must not hide the result, or the error that came before it.</summary>
    private static void Disconnect(MediaDevice device)
    {
        try
        {
            device.Disconnect();
        }
        catch (Exception ex) when (DeviceErrors.IsDeviceError(ex))
        {
        }
    }

    private T Wrap<T>(Func<T> action) => DeviceErrors.Wrap(Name, action);
}
