using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Responses;

namespace Kadri.Google;

/// <summary>
/// The owner's Google sign-in (PLAN.md 5.7): OAuth for a desktop app with a loopback redirect in the
/// browser, scope <c>photoslibrary.appendonly</c>, tokens kept with <see cref="ProtectedFileDataStore"/>.
/// </summary>
public sealed class GoogleAccount : IAccessTokenSource, IDisposable
{
    public const string PhotosScope = "https://www.googleapis.com/auth/photoslibrary.appendonly";
    private const string User = "kadri";

    private readonly ClientSecrets _secrets;
    private readonly ProtectedFileDataStore _store;
    private readonly GoogleAuthorizationCodeFlow _flow;
    private UserCredential? _credential;

    public GoogleAccount(string clientId, string clientSecret, string tokenFolder)
    {
        _secrets = new ClientSecrets { ClientId = clientId.Trim(), ClientSecret = clientSecret.Trim() };
        _store = new ProtectedFileDataStore(tokenFolder);
        _flow = new GoogleAuthorizationCodeFlow(new GoogleAuthorizationCodeFlow.Initializer
        {
            ClientSecrets = _secrets,
            Scopes = [PhotosScope],
            DataStore = _store,
        });
    }

    public bool IsSignedIn => _credential is not null;

    /// <summary>Uses a saved sign-in without opening the browser. Returns false if there is none.</summary>
    public async Task<bool> TryRestoreAsync(CancellationToken cancellationToken)
    {
        var token = await _flow.LoadTokenAsync(User, cancellationToken).ConfigureAwait(false);
        _credential = token?.RefreshToken is null ? null : new UserCredential(_flow, User, token);
        return _credential is not null;
    }

    /// <summary>Opens Google's sign-in page in the browser and waits until the user has finished.</summary>
    public async Task SignInAsync(CancellationToken cancellationToken)
    {
        _credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(
            _secrets, [PhotosScope], User, cancellationToken, _store, new LocalServerCodeReceiver()).ConfigureAwait(false);
    }

    public async Task SignOutAsync(CancellationToken cancellationToken)
    {
        if (_credential is not null)
        {
            try
            {
                await _credential.RevokeTokenAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TokenResponseException or HttpRequestException)
            {
                // Forgetting the token locally is what matters.
            }
        }

        _credential = null;
        await _store.ClearAsync().ConfigureAwait(false);
    }

    public async Task<string> GetAccessTokenAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        var credential = _credential ?? throw new SignInRequiredException();
        try
        {
            if (forceRefresh && !await credential.RefreshTokenAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new SignInRequiredException();
            }

            return await credential.GetAccessTokenForRequestAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (TokenResponseException ex)
        {
            // For example invalid_grant: the refresh token expired (testing mode) or was revoked.
            _credential = null;
            await _store.ClearAsync().ConfigureAwait(false);
            throw new SignInRequiredException("Google sign-in has expired.", ex);
        }
    }

    public void Dispose() => _flow.Dispose();
}
