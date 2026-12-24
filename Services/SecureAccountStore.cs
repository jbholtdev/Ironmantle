using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ironmantle.Models;

namespace Ironmantle.Services;

/// <summary>Accounts to sign in with, passwords encrypted with <see cref="AccountKey"/>.</summary>
public sealed class SecureAccountStore
{
    private const string Scheme = "aes-gcm-v2";

    /// <summary>What Ironmantle 1.0.0 wrote. Its key stopped working when Windows changed version.</summary>
    private const string SchemeAesGcmV1 = "aes-gcm-v1";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _rootPath;
    private readonly string _storePath;
    private readonly string _oldSecretPath;

    public SecureAccountStore()
    {
        _rootPath = AppPaths.Root;

        Directory.CreateDirectory(_rootPath);
        _storePath = Path.Combine(_rootPath, "saved-accounts.json");
        _oldSecretPath = Path.Combine(_rootPath, "saved-accounts.key");
        UpgradeOldEntries();
    }

    /// <summary>Encrypts passwords from 1.0.0 the new way, then drops the old key.</summary>
    private void UpgradeOldEntries()
    {
        try
        {
            var entries = LoadEntries();
            var old = entries.Where(entry => entry.Scheme == SchemeAesGcmV1).ToList();
            if (old.Count == 0)
            {
                return;
            }

            foreach (var entry in old)
            {
                if (Open(entry) is { } password)
                {
                    Seal(entry, password);
                    if (Open(entry) != password)
                    {
                        return;
                    }
                }
            }

            SaveEntries(entries);
            if (entries.All(entry => entry.Scheme != SchemeAesGcmV1))
            {
                File.Delete(_oldSecretPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            // They still open the old way; the next start tries again.
        }
    }

    private static void Seal(StoredAccount entry, string password)
    {
        var key = AccountKey.ForSaving();
        var plain = Encoding.UTF8.GetBytes(password);
        entry.ProtectedPassword = Convert.ToBase64String(Encrypt(plain, key, Encoding.UTF8.GetBytes(entry.AccountName)));
        entry.Scheme = Scheme;
        CryptographicOperations.ZeroMemory(key);
        CryptographicOperations.ZeroMemory(plain);
    }

    /// <summary>The password, or null if no key here opens it.</summary>
    private string? Open(StoredAccount entry)
    {
        var keys = entry.Scheme switch
        {
            Scheme => AccountKey.ForReading(),
            SchemeAesGcmV1 when File.Exists(_oldSecretPath) => [DeriveCredentialKey()],
            _ => []
        };
        foreach (var key in keys)
        {
            try
            {
                var plain = Decrypt(Convert.FromBase64String(entry.ProtectedPassword), key, Encoding.UTF8.GetBytes(entry.AccountName));
                var password = Encoding.UTF8.GetString(plain);
                CryptographicOperations.ZeroMemory(plain);
                return password;
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                // Not this key.
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }

        return null;
    }

    public IReadOnlyList<SavedAccountInfo> ListAccounts()
    {
        return LoadEntries()
            .Select(entry => new SavedAccountInfo { AccountName = entry.AccountName })
            .OrderBy(entry => entry.AccountName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public bool TryLoadPassword(string accountName, out string password)
    {
        password = string.Empty;
        var normalizedAccount = NormalizeAccount(accountName);
        var entry = LoadEntries().FirstOrDefault(candidate =>
            candidate.AccountName.Equals(normalizedAccount, StringComparison.OrdinalIgnoreCase));

        try
        {
            password = entry is null ? string.Empty : Open(entry) ?? string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The key cannot be read; the login screen asks for the password.
        }

        return password.Length > 0;
    }

    public void Save(string accountName, string password)
    {
        var normalizedAccount = NormalizeAccount(accountName);
        var entries = LoadEntries();
        var entry = entries.FirstOrDefault(candidate => candidate.AccountName.Equals(normalizedAccount, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            entries.Add(entry = new StoredAccount());
        }

        entry.AccountName = normalizedAccount;
        Seal(entry, password);
        SaveEntries(entries);
    }

    public bool Remove(string accountName)
    {
        var normalizedAccount = NormalizeAccount(accountName);
        var entries = LoadEntries();
        var removed = entries.RemoveAll(entry =>
            entry.AccountName.Equals(normalizedAccount, StringComparison.OrdinalIgnoreCase));

        if (removed > 0)
        {
            SaveEntries(entries);
            return true;
        }

        return false;
    }

    private List<StoredAccount> LoadEntries()
    {
        if (!File.Exists(_storePath))
        {
            return [];
        }

        try
        {
            var json = File.ReadAllText(_storePath);
            return JsonSerializer.Deserialize<List<StoredAccount>>(json, SerializerOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private void SaveEntries(List<StoredAccount> entries)
    {
        var json = JsonSerializer.Serialize(entries, SerializerOptions);
        AppPaths.WriteWhole(_storePath, json);
        ApplyUserOnlyPermissionsIfSupported(_storePath);
    }

    // The rest is only for reading what 1.0.0 saved.
    private byte[] DeriveCredentialKey()
    {
        var installSecret = File.ReadAllBytes(_oldSecretPath);
        var machineContextBytes = Encoding.UTF8.GetBytes(BuildMachineContext());

        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(
                installSecret,
                machineContextBytes,
                150_000,
                HashAlgorithmName.SHA256,
                32);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(installSecret);
            CryptographicOperations.ZeroMemory(machineContextBytes);
        }
    }

    private string BuildMachineContext()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.Join('\n', new[]
        {
            "Ironmantle.SavedCredentials.v1",
            Environment.UserName,
            Environment.MachineName,
            RuntimeInformation.OSDescription,
            RuntimeInformation.OSArchitecture.ToString(),
            userProfile,
            _rootPath
        });
    }

    private static byte[] Encrypt(byte[] plainBytes, byte[] key, byte[] aad)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var ciphertext = new byte[plainBytes.Length];
        var tag = new byte[16];

        using var aes = new AesGcm(key, tag.Length);
        aes.Encrypt(nonce, plainBytes, ciphertext, tag, aad);

        var payload = new byte[1 + nonce.Length + ciphertext.Length + tag.Length];
        payload[0] = 1;
        Buffer.BlockCopy(nonce, 0, payload, 1, nonce.Length);
        Buffer.BlockCopy(ciphertext, 0, payload, 1 + nonce.Length, ciphertext.Length);
        Buffer.BlockCopy(tag, 0, payload, 1 + nonce.Length + ciphertext.Length, tag.Length);

        CryptographicOperations.ZeroMemory(nonce);
        CryptographicOperations.ZeroMemory(ciphertext);
        CryptographicOperations.ZeroMemory(tag);

        return payload;
    }

    private static byte[] Decrypt(byte[] protectedBytes, byte[] key, byte[] aad)
    {
        if (protectedBytes.Length < 1 + 12 + 16 || protectedBytes[0] != 1)
        {
            throw new CryptographicException("Unsupported credential payload.");
        }

        const int nonceLength = 12;
        const int tagLength = 16;
        var ciphertextLength = protectedBytes.Length - 1 - nonceLength - tagLength;
        if (ciphertextLength < 0)
        {
            throw new CryptographicException("Credential payload is truncated.");
        }

        var nonce = new byte[nonceLength];
        var ciphertext = new byte[ciphertextLength];
        var tag = new byte[tagLength];

        Buffer.BlockCopy(protectedBytes, 1, nonce, 0, nonceLength);
        Buffer.BlockCopy(protectedBytes, 1 + nonceLength, ciphertext, 0, ciphertextLength);
        Buffer.BlockCopy(protectedBytes, 1 + nonceLength + ciphertextLength, tag, 0, tagLength);

        var plainBytes = new byte[ciphertextLength];

        try
        {
            using var aes = new AesGcm(key, tagLength);
            aes.Decrypt(nonce, ciphertext, tag, plainBytes, aad);
            return plainBytes;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(nonce);
            CryptographicOperations.ZeroMemory(ciphertext);
            CryptographicOperations.ZeroMemory(tag);
        }
    }

    private static void ApplyUserOnlyPermissionsIfSupported(string path)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch
        {
            // Best effort only. Some filesystems/platforms do not support Unix mode updates.
        }
    }

    private static string NormalizeAccount(string accountName)
    {
        return accountName.Trim().ToUpperInvariant();
    }

    private sealed class StoredAccount
    {
        public string AccountName { get; set; } = string.Empty;

        public string Scheme { get; set; } = string.Empty;

        public string ProtectedPassword { get; set; } = string.Empty;
    }
}
