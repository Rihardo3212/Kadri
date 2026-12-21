namespace Kadri.Core.Scanning;

/// <summary>A photo or video found in a source.</summary>
public sealed record MediaFile(string FullPath, long Size, DateTime LastWriteTimeUtc);
