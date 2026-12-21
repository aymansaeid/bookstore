using System.Text.RegularExpressions;

namespace BookStore.Infrastructure.Storage;

/// The rules for stored file names, the same for every storage provider.
internal static partial class StorageKeys
{
    /// Generated here, never derived from a user-supplied filename, so path
    /// traversal and collisions are impossible.
    public static string New(string folder, string extension) => $"{folder}/{Guid.NewGuid():N}{extension}";

    /// Lower-case segments, one extension, no "..".
    public static void EnsureSafe(string storageKey)
    {
        if (!SafeKey().IsMatch(storageKey))
            throw new ArgumentException($"Unsafe storage key '{storageKey}'.", nameof(storageKey));
    }

    [GeneratedRegex("^[a-z0-9]+(/[a-z0-9-]+)+\\.[a-z0-9]+$")]
    private static partial Regex SafeKey();
}
