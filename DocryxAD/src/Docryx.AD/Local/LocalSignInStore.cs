using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Docryx.AD.Local;

/// <summary>
/// Remembers the last signed-in user on this computer and lets him sign in again with a PIN.
/// </summary>
/// <remarks>
/// The client secret is never stored in plain text. It is encrypted with AES-GCM using a key
/// derived from the PIN (PBKDF2-SHA256, 600 000 iterations, random salt). On Windows the result is
/// additionally protected with DPAPI for the current Windows account, so the file is useless on
/// another account or computer. After <see cref="MaxAttempts"/> wrong PINs the stored secret is
/// deleted and the user must sign in with the secret again. A PIN is only a convenience for this
/// computer; it does not replace the client secret.
/// </remarks>
public sealed class LocalSignInStore(string directory)
{
    /// <summary>Wrong PIN attempts before the stored secret is deleted.</summary>
    public const int MaxAttempts = 5;

    private const int Iterations = 600_000;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string path = Path.Combine(directory, "signin.json");

    /// <summary>Default location: <c>%APPDATA%/Docryx</c> (or <c>~/.config/Docryx</c>).</summary>
    public static LocalSignInStore ForCurrentUser() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Docryx"));

    /// <summary>Client id of the last signed-in user, or null.</summary>
    public string? LastClientId => Load().LastClientId;

    /// <summary>Whether a PIN is set for <paramref name="clientId"/>.</summary>
    public bool HasPin(string? clientId) =>
        clientId is not null && Load().Pin is { } pin && string.Equals(pin.ClientId, clientId.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Remembers the last signed-in user.</summary>
    public void Remember(string clientId)
    {
        var state = Load();
        state.LastClientId = clientId.Trim();
        Save(state);
    }

    /// <summary>Whether <paramref name="pin"/> is acceptable: 4 to 12 digits.</summary>
    public static bool IsValidPin(string? pin) => pin is { Length: >= 4 and <= 12 } && pin.All(char.IsAsciiDigit);

    /// <summary>Stores the client secret encrypted with the PIN (replaces any previous PIN).</summary>
    public void SetPin(string clientId, string clientSecret, string pin)
    {
        if (!IsValidPin(pin))
        {
            throw new ArgumentException("The PIN must have 4 to 12 digits.", nameof(pin));
        }

        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plain = Encoding.UTF8.GetBytes(clientSecret);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(DeriveKey(pin, salt), tag.Length))
        {
            aes.Encrypt(nonce, plain, cipher, tag, Encoding.UTF8.GetBytes(clientId.Trim()));
        }

        var blob = cipher.Concat(tag).ToArray();
        var windows = OperatingSystem.IsWindows();
        if (OperatingSystem.IsWindows())
        {
            blob = ProtectedData.Protect(blob, salt, DataProtectionScope.CurrentUser);
        }

        var state = Load();
        state.LastClientId = clientId.Trim();
        state.Pin = new PinState
        {
            ClientId = clientId.Trim(),
            Salt = Convert.ToBase64String(salt),
            Nonce = Convert.ToBase64String(nonce),
            Secret = Convert.ToBase64String(blob),
            WindowsProtected = windows,
        };
        Save(state);
    }

    /// <summary>Returns the credentials of the user with a PIN.</summary>
    /// <exception cref="WrongPinException">The PIN is wrong; after <see cref="MaxAttempts"/> the PIN is removed.</exception>
    /// <exception cref="InvalidOperationException">No PIN is set for the client.</exception>
    public DocryxCredentials Unlock(string clientId, string pin)
    {
        var state = Load();
        if (state.Pin is not { } stored || !string.Equals(stored.ClientId, clientId.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"No PIN is set for '{clientId}'.");
        }

        var salt = Convert.FromBase64String(stored.Salt);
        try
        {
            var blob = Convert.FromBase64String(stored.Secret);
            if (stored.WindowsProtected)
            {
                if (!OperatingSystem.IsWindows())
                {
                    throw new CryptographicException("The PIN was set on Windows.");
                }

                blob = ProtectedData.Unprotect(blob, salt, DataProtectionScope.CurrentUser);
            }

            var cipher = blob[..^16];
            var plain = new byte[cipher.Length];
            using (var aes = new AesGcm(DeriveKey(IsValidPin(pin) ? pin : "-", salt), 16))
            {
                aes.Decrypt(Convert.FromBase64String(stored.Nonce), cipher, blob[^16..], plain, Encoding.UTF8.GetBytes(stored.ClientId));
            }

            stored.FailedAttempts = 0;
            Save(state);
            return new DocryxCredentials(stored.ClientId, Encoding.UTF8.GetString(plain));
        }
        catch (CryptographicException)
        {
            stored.FailedAttempts++;
            var remaining = MaxAttempts - stored.FailedAttempts;
            if (remaining <= 0)
            {
                state.Pin = null;
            }

            Save(state);
            throw new WrongPinException(Math.Max(remaining, 0));
        }
    }

    /// <summary>Removes the stored PIN and secret (the last user stays remembered).</summary>
    public void ForgetPin()
    {
        var state = Load();
        state.Pin = null;
        Save(state);
    }

    private static byte[] DeriveKey(string pin, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(pin, salt, Iterations, HashAlgorithmName.SHA256, 32);

    private StoreState Load()
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<StoreState>(File.ReadAllText(path)) ?? new() : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    private void Save(StoreState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(state, Json));
    }

    private sealed class StoreState
    {
        public string? LastClientId { get; set; }

        public PinState? Pin { get; set; }
    }

    private sealed class PinState
    {
        public string ClientId { get; set; } = string.Empty;

        public string Salt { get; set; } = string.Empty;

        public string Nonce { get; set; } = string.Empty;

        public string Secret { get; set; } = string.Empty;

        public bool WindowsProtected { get; set; }

        public int FailedAttempts { get; set; }
    }
}

/// <summary>Raised when a PIN is wrong.</summary>
public sealed class WrongPinException(int remainingAttempts)
    : Exception(remainingAttempts > 0 ? $"Wrong PIN, {remainingAttempts} attempts left." : "Wrong PIN; the PIN was removed.")
{
    /// <summary>Attempts left; 0 means the PIN was removed and the secret must be entered again.</summary>
    public int RemainingAttempts { get; } = remainingAttempts;
}
