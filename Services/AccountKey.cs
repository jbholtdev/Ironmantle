using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace Ironmantle.Services;

/// <summary>
/// The key saved passwords are encrypted with, made the same way on Windows, macOS and Linux: a random
/// secret kept apart from the passwords, mixed with this computer's own id. Copying the data folder, or
/// both files to another computer, is not enough to read them. A program running as you could still do
/// what Ironmantle does; only a passphrase typed every time would stop that.
/// </summary>
public static partial class AccountKey
{
    private const int Size = 32;

    private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("Ironmantle.SavedCredentials.v2");
    private static readonly Lazy<string> Machine = new(ReadMachineId);

    /// <summary>Not in the data folder, which people copy, back up and send along when something is wrong.</summary>
    private static string FilePath => Path.Combine(AppPaths.KeyFolder, "account.key");

    /// <summary>The key to encrypt with. Makes the secret the first time.</summary>
    public static byte[] ForSaving() => Mix(Read() ?? Create(), Machine.Value);

    /// <summary>The keys that may open a password: the usual one, and one from a time the computer's id could not be read.</summary>
    public static byte[][] ForReading() =>
        Read() is not { } secret ? []
        : new[] { Machine.Value, string.Empty }.Distinct().Select(machine => Mix(secret, machine)).ToArray();

    private static byte[] Mix(byte[] secret, string machine) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, Size, Encoding.UTF8.GetBytes(machine), Purpose);

    private static byte[]? Read()
    {
        // Another window may be writing it right now.
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                if (!File.Exists(FilePath))
                {
                    return null;
                }

                if (File.ReadAllBytes(FilePath) is { Length: Size } secret)
                {
                    return secret;
                }
            }
            catch (IOException)
            {
                // Try again.
            }

            Thread.Sleep(20);
        }

        throw new IOException($"The key for saved passwords could not be read: {FilePath}");
    }

    private static byte[] Create()
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(AppPaths.KeyFolder);
        }
        else
        {
            Directory.CreateDirectory(AppPaths.KeyFolder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        try
        {
            var secret = RandomNumberGenerator.GetBytes(Size);
            using var file = new FileStream(FilePath, options);
            file.Write(secret);
            return secret;
        }
        catch (IOException) when (File.Exists(FilePath))
        {
            // Another window got there first; everyone uses its secret.
            return Read()!;
        }
    }

    /// <summary>An id that survives updates and renaming the computer. Empty if it cannot be read.</summary>
    private static string ReadMachineId()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography", "MachineGuid", null) as string ?? string.Empty;
            }

            if (OperatingSystem.IsMacOS())
            {
                using var ioreg = Process.Start(new ProcessStartInfo("/usr/sbin/ioreg", "-rd1 -c IOPlatformExpertDevice") { RedirectStandardOutput = true, UseShellExecute = false });
                return PlatformId().Match(ioreg?.StandardOutput.ReadToEnd() ?? string.Empty).Groups[1].Value;
            }

            var file = new[] { "/etc/machine-id", "/var/lib/dbus/machine-id" }.FirstOrDefault(File.Exists);
            return file is null ? string.Empty : File.ReadAllText(file).Trim();
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    [GeneratedRegex("\"IOPlatformUUID\"\\s*=\\s*\"([^\"]+)\"")]
    private static partial Regex PlatformId();
}
