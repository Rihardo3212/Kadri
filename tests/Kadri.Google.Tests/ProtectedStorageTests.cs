using Google.Apis.Auth.OAuth2.Responses;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Google.Tests;

public sealed class ProtectedStorageTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Tokens_round_trip_and_are_not_stored_in_plain_text()
    {
        var store = new ProtectedFileDataStore(_temp.Path);
        await store.StoreAsync("user", new TokenResponse { AccessToken = "secret-access", RefreshToken = "secret-refresh" });

        var loaded = await store.GetAsync<TokenResponse>("user");

        Assert.Equal("secret-refresh", loaded.RefreshToken);
        var file = Assert.Single(Directory.GetFiles(_temp.Path));
        Assert.DoesNotContain("secret-refresh", File.ReadAllText(file), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Clear_forgets_everything()
    {
        var store = new ProtectedFileDataStore(_temp.Path);
        await store.StoreAsync("user", new TokenResponse { RefreshToken = "r" });

        await store.ClearAsync();

        Assert.Null(await store.GetAsync<TokenResponse>("user"));
    }

    [Fact]
    public async Task Damaged_file_means_signed_out()
    {
        var store = new ProtectedFileDataStore(_temp.Path);
        await store.StoreAsync("user", new TokenResponse { RefreshToken = "r" });
        File.WriteAllBytes(Directory.GetFiles(_temp.Path).Single(), [1, 2, 3]);

        Assert.Null(await store.GetAsync<TokenResponse>("user"));
    }

    [Fact]
    public void Client_secret_round_trips()
    {
        var protectedSecret = SecretProtector.Protect("GOCSPX-test");

        Assert.DoesNotContain("GOCSPX", protectedSecret, StringComparison.Ordinal);
        Assert.Equal("GOCSPX-test", SecretProtector.Unprotect(protectedSecret));
        Assert.Null(SecretProtector.Unprotect("not base64!"));
        Assert.Null(SecretProtector.Unprotect(null));
    }
}
