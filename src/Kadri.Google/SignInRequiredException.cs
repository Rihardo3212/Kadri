namespace Kadri.Google;

/// <summary>Google sign-in is missing or expired (in testing mode it lasts about a week): show "Sign in again".</summary>
public sealed class SignInRequiredException : Exception
{
    public SignInRequiredException()
        : base("Google sign-in is needed.")
    {
    }

    public SignInRequiredException(string message)
        : base(message)
    {
    }

    public SignInRequiredException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

/// <summary>Google Photos refused a request (not a sign-in or temporary problem).</summary>
public sealed class GooglePhotosException : Exception
{
    public GooglePhotosException()
    {
    }

    public GooglePhotosException(string message)
        : base(message)
    {
    }

    public GooglePhotosException(string message, Exception inner)
        : base(message, inner)
    {
    }

    /// <summary>True when the next file would most likely fail too: Google or the network is down, or access is refused.</summary>
    public bool AffectsEverything { get; init; }
}

/// <summary>Gives a valid access token for Google APIs.</summary>
public interface IAccessTokenSource
{
    /// <exception cref="SignInRequiredException">When the user has to sign in (again).</exception>
    Task<string> GetAccessTokenAsync(bool forceRefresh, CancellationToken cancellationToken);
}
