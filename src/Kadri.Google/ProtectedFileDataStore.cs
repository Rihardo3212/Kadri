using System.Security.Cryptography;
using System.Text;
using Google.Apis.Json;
using Google.Apis.Util.Store;

namespace Kadri.Google;

/// <summary>
/// Keeps Google tokens in files encrypted for the current Windows user with DPAPI (PLAN.md section 4),
/// never in plain text.
/// </summary>
public sealed class ProtectedFileDataStore : IDataStore
{
    private static readonly byte[] Entropy = "Kadri.Google.Tokens"u8.ToArray();

    public ProtectedFileDataStore(string folder) => Folder = folder;

    public string Folder { get; }

    public Task StoreAsync<T>(string key, T value)
    {
        Directory.CreateDirectory(Folder);
        var json = NewtonsoftJsonSerializer.Instance.Serialize(value);
        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(json), Entropy, DataProtectionScope.CurrentUser);
        var path = PathFor(key);
        File.WriteAllBytes(path + ".tmp", bytes);
        File.Move(path + ".tmp", path, overwrite: true);
        return Task.CompletedTask;
    }

    public Task<T> GetAsync<T>(string key)
    {
        var path = PathFor(key);
        if (!File.Exists(path))
        {
            return Task.FromResult<T>(default!);
        }

        try
        {
            var json = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser));
            return Task.FromResult(NewtonsoftJsonSerializer.Instance.Deserialize<T>(json));
        }
        catch (CryptographicException)
        {
            // Made by another Windows user or damaged: sign in again.
            return Task.FromResult<T>(default!);
        }
    }

    public Task DeleteAsync<T>(string key)
    {
        File.Delete(PathFor(key));
        return Task.CompletedTask;
    }

    public Task ClearAsync()
    {
        if (Directory.Exists(Folder))
        {
            foreach (var file in Directory.GetFiles(Folder, "*.dat"))
            {
                File.Delete(file);
            }
        }

        return Task.CompletedTask;
    }

    private string PathFor(string key)
    {
        var safe = new string([.. key.Select(c => char.IsLetterOrDigit(c) || c is '-' or '.' ? c : '_')]);
        return Path.Combine(Folder, safe + ".dat");
    }
}

/// <summary>Encrypts small secrets (the OAuth client secret in settings) for the current Windows user.</summary>
public static class SecretProtector
{
    private static readonly byte[] Entropy = "Kadri.Settings.Secret"u8.ToArray();

    public static string Protect(string secret) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), Entropy, DataProtectionScope.CurrentUser));

    public static string? Unprotect(string? protectedSecret)
    {
        if (string.IsNullOrEmpty(protectedSecret))
        {
            return null;
        }

        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(protectedSecret), Entropy, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
