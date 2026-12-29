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

    private MediaDevice _device;
    private readonly Lock _lock = new();

    /// <summary>
    /// The files seen by <see cref="ListMedia"/> while <see cref="KeepOpen"/> is on. Finding a file by its path makes Windows
    /// list every folder on the way again, which takes seconds in a folder with thousands of photos; these go straight to
    /// the file. They are only good for as long as the connection lasts.
    /// </summary>
    private readonly Dictionary<string, MediaFileInfo> _found = new(StringComparer.Ordinal);
    private int _sessions;
    private bool _isStuck;
    private int _failuresInARow;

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
            if (Find(deviceId) is not { } device)
            {
                return null;
            }

            if (TryOpen(device) is { } phone)
            {
                return phone;
            }

            device.Dispose();
            return null;
        }
        catch (Exception ex) when (DeviceErrors.IsDeviceError(ex))
        {
            return null;
        }
    }

    public IDisposable KeepOpen()
    {
        lock (_lock)
        {
            _sessions++;
        }

        return new Session(this);
    }

    public IReadOnlyList<PhoneFile> ListMedia(CancellationToken cancellationToken) => Connected(() =>
    {
        var files = new List<PhoneFile>();
        _found.Clear();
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
    });

    public void Download(PhoneFile file, Stream destination, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Connected(() =>
        {
            if (_found.TryGetValue(file.Path, out var known))
            {
                using var source = known.OpenRead();
                source.CopyTo(destination);
            }
            else
            {
                _device.DownloadFile(file.Path, destination);
            }

            return 0;
        });
    }

    public bool TryDownloadThumbnail(PhoneFile file, Stream destination, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return Connected(() =>
            {
                _device.DownloadThumbnail(file.Path, destination);
                return destination.Position > 0;
            });
        }
        catch (IOException)
        {
            return false; // Many phones have no preview for some files.
        }
    }

    public void Dispose() => _device.Dispose();

    private static MediaDevice? Find(string deviceId)
    {
        MediaDevice? found = null;
        foreach (var device in MediaDeviceManager.Instance.GetDevices()?.ToList() ?? [])
        {
            if (found is null && device.DeviceId == deviceId)
            {
                found = device;
            }
            else
            {
                device.Dispose();
            }
        }

        return found;
    }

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

    private void Collect(MediaDirectoryInfo folder, List<PhoneFile> files, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var file in folder.EnumerateFiles())
        {
            if (MediaTypes.IsMedia(file.Name) && !file.Name.StartsWith('.'))
            {
                var path = file.FullName;
                files.Add(new PhoneFile(path, (long)file.Length));
                if (_sessions > 0)
                {
                    _found[path] = file;
                }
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

    /// <summary>Runs <paramref name="action"/> with the phone connected, one at a time, and lets go of it unless it is kept open.</summary>
    private T Connected<T>(Func<T> action)
    {
        lock (_lock)
        {
            var worked = false;
            try
            {
                var result = DeviceErrors.Wrap(Name, () =>
                {
                    Connect();
                    return action();
                });
                worked = true;
                return result;
            }
            finally
            {
                // One file that the phone can't hand over says nothing about the connection; several do, so start a new one.
                _failuresInARow = worked ? 0 : _failuresInARow + 1;
                if (_sessions == 0 || _failuresInARow > 1)
                {
                    LetGo();
                }
            }
        }
    }

    private void Connect()
    {
        if (_isStuck)
        {
            var fresh = Find(DeviceId) ?? throw new IOException($"{Name}: not connected.");
            var old = _device;
            _device = fresh;
            _isStuck = false;
            try
            {
                old.Dispose();
            }
            catch (Exception ex) when (DeviceErrors.IsDeviceError(ex))
            {
            }
        }

        if (!_device.IsConnected)
        {
            _device.Connect(MediaDeviceAccess.GenericRead, MediaDeviceShare.Read, false);
        }
    }

    private void LetGo()
    {
        _found.Clear();
        Disconnect(_device);
        // After an error the library can fail to disconnect and then never connects again, so the next try needs a new object.
        _isStuck = _device.IsConnected;
    }

    private void EndSession()
    {
        lock (_lock)
        {
            if (--_sessions == 0)
            {
                LetGo();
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

    private sealed class Session(WpdPhone phone) : IDisposable
    {
        private bool _ended;

        public void Dispose()
        {
            if (!_ended)
            {
                _ended = true;
                phone.EndSession();
            }
        }
    }
}
