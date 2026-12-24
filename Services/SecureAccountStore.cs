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

public sealed class SecureAccountStore
{
    private const string SchemeAesGcmV1 = "aes-gcm-v1";
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _rootPath;
    private readonly string _storePath;
    private readonly string _installSecretPath;

    public SecureAccountStore()
    {
        _rootPath = AppPaths.Root;

        Directory.CreateDirectory(_rootPath);
        _storePath = Path.Combine(_rootPath, "saved-accounts.json");
        _installSecretPath = Path.Combine(_rootPath, "saved-accounts.key");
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

        if (entry is null || string.IsNullOrWhiteSpace(entry.ProtectedPassword))
        {
            return false;
        }

        if (!string.Equals(entry.Scheme, SchemeAesGcmV1, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            var protectedBytes = Convert.FromBase64String(entry.ProtectedPassword);
            var key = DeriveCredentialKey();
            var aad = Encoding.UTF8.GetBytes(normalizedAccount);
            var clearBytes = Decrypt(protectedBytes, key, aad);

            password = Encoding.UTF8.GetString(clearBytes);

            CryptographicOperations.ZeroMemory(clearBytes);
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(aad);
            CryptographicOperations.ZeroMemory(protectedBytes);
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public void Save(string accountName, string password)
    {
        var normalizedAccount = NormalizeAccount(accountName);
        var entries = LoadEntries();
        var key = DeriveCredentialKey();
        var aad = Encoding.UTF8.GetBytes(normalizedAccount);
        var plainBytes = Encoding.UTF8.GetBytes(password);
        var protectedBytes = Encrypt(plainBytes, key, aad);

        var encodedPassword = Convert.ToBase64String(protectedBytes);

        CryptographicOperations.ZeroMemory(key);
        CryptographicOperations.ZeroMemory(aad);
        CryptographicOperations.ZeroMemory(plainBytes);
        CryptographicOperations.ZeroMemory(protectedBytes);

        var existing = entries.FirstOrDefault(entry =>
            entry.AccountName.Equals(normalizedAccount, StringComparison.OrdinalIgnoreCase));

        if (existing is null)
        {
            entries.Add(new StoredAccount
            {
                AccountName = normalizedAccount,
                Scheme = SchemeAesGcmV1,
                ProtectedPassword = encodedPassword
            });
        }
        else
        {
            existing.Scheme = SchemeAesGcmV1;
            existing.ProtectedPassword = encodedPassword;
        }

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
        File.WriteAllText(_storePath, json);
        ApplyUserOnlyPermissionsIfSupported(_storePath);
    }

    private byte[] DeriveCredentialKey()
    {
        var installSecret = LoadOrCreateInstallSecret();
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

    private byte[] LoadOrCreateInstallSecret()
    {
        if (File.Exists(_installSecretPath))
        {
            return File.ReadAllBytes(_installSecretPath);
        }

        var secret = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(_installSecretPath, secret);
        ApplyUserOnlyPermissionsIfSupported(_installSecretPath);
        return secret;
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

        public string Scheme { get; set; } = SchemeAesGcmV1;

        public string ProtectedPassword { get; set; } = string.Empty;
    }
}
