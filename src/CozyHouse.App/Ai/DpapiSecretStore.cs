using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using CozyHouse.Core.Ai;

namespace CozyHouse.App.Ai;

/// <summary>
/// Stores a secret string on disk protected with Windows DPAPI (CurrentUser scope)
/// using direct Win32 P/Invoke without extra NuGet dependencies.
/// </summary>
public sealed class DpapiSecretStore(string filePath) : ISecretStore
{
    private const uint CryptProtectUiForbidden = 0x01;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly string _filePath = string.IsNullOrWhiteSpace(filePath)
        ? throw new ArgumentException("Secret file path must not be empty.", nameof(filePath))
        : Path.GetFullPath(filePath);

    public static string GetDefaultSecretPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "CozyTaskbarHouse",
            "data",
            "ai_key.bin");

    public bool HasSecret
    {
        get
        {
            try
            {
                var info = new FileInfo(_filePath);
                return info.Exists && info.Length > 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                return false;
            }
        }
    }

    public string? Load()
    {
        byte[] encryptedBytes;
        try
        {
            if (!File.Exists(_filePath))
            {
                return null;
            }

            encryptedBytes = File.ReadAllBytes(_filePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return null;
        }

        if (encryptedBytes.Length == 0)
        {
            return null;
        }

        byte[]? decryptedBytes = Unprotect(encryptedBytes);
        if (decryptedBytes is null || decryptedBytes.Length == 0)
        {
            return null;
        }

        try
        {
            string value = StrictUtf8.GetString(decryptedBytes);
            return string.IsNullOrEmpty(value) ? null : value;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(decryptedBytes);
        }
    }

    public void Save(string secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);

        byte[] plainBytes = StrictUtf8.GetBytes(secret);
        byte[] encryptedBytes;
        try
        {
            encryptedBytes = Protect(plainBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }

        string? directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempPath = Path.Combine(
            directory ?? Path.GetTempPath(),
            $"{Path.GetFileName(_filePath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(encryptedBytes, 0, encryptedBytes.Length);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch
        {
            TryDeleteTempFile(tempPath);
            throw;
        }
    }

    public void Delete()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                File.Delete(_filePath);
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Secret file is already absent.
        }
    }

    private static byte[] Protect(byte[] plainBytes)
    {
        IntPtr inputPtr = IntPtr.Zero;
        DATA_BLOB outputBlob = default;

        try
        {
            inputPtr = Marshal.AllocHGlobal(plainBytes.Length);
            Marshal.Copy(plainBytes, 0, inputPtr, plainBytes.Length);

            var inputBlob = new DATA_BLOB
            {
                cbData = (uint)plainBytes.Length,
                pbData = inputPtr
            };

            if (!CryptProtectData(
                ref inputBlob,
                null,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero,
                CryptProtectUiForbidden,
                out outputBlob))
            {
                int errorCode = Marshal.GetLastWin32Error();
                throw new CryptographicException(
                    "Failed to protect secret using Windows DPAPI.",
                    new Win32Exception(errorCode));
            }

            if (outputBlob.pbData == IntPtr.Zero || outputBlob.cbData == 0 || outputBlob.cbData > int.MaxValue)
            {
                throw new CryptographicException("Windows DPAPI returned an invalid protected buffer.");
            }

            var encryptedBytes = new byte[(int)outputBlob.cbData];
            Marshal.Copy(outputBlob.pbData, encryptedBytes, 0, encryptedBytes.Length);
            return encryptedBytes;
        }
        finally
        {
            if (inputPtr != IntPtr.Zero)
            {
                ZeroUnmanagedMemory(inputPtr, plainBytes.Length);
                Marshal.FreeHGlobal(inputPtr);
            }

            if (outputBlob.pbData != IntPtr.Zero)
            {
                LocalFree(outputBlob.pbData);
            }
        }
    }

    private static byte[]? Unprotect(byte[] encryptedBytes)
    {
        IntPtr inputPtr = IntPtr.Zero;
        DATA_BLOB outputBlob = default;
        int decryptedLength = 0;

        try
        {
            inputPtr = Marshal.AllocHGlobal(encryptedBytes.Length);
            Marshal.Copy(encryptedBytes, 0, inputPtr, encryptedBytes.Length);

            var inputBlob = new DATA_BLOB
            {
                cbData = (uint)encryptedBytes.Length,
                pbData = inputPtr
            };

            if (!CryptUnprotectData(
                ref inputBlob,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero,
                CryptProtectUiForbidden,
                out outputBlob))
            {
                return null;
            }

            if (outputBlob.pbData == IntPtr.Zero || outputBlob.cbData == 0 || outputBlob.cbData > int.MaxValue)
            {
                return null;
            }

            decryptedLength = (int)outputBlob.cbData;
            var decryptedBytes = new byte[decryptedLength];
            Marshal.Copy(outputBlob.pbData, decryptedBytes, 0, decryptedLength);
            return decryptedBytes;
        }
        finally
        {
            if (inputPtr != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(inputPtr);
            }

            if (outputBlob.pbData != IntPtr.Zero)
            {
                if (decryptedLength > 0)
                {
                    ZeroUnmanagedMemory(outputBlob.pbData, decryptedLength);
                }

                LocalFree(outputBlob.pbData);
            }
        }
    }

    private static void ZeroUnmanagedMemory(IntPtr ptr, int byteCount)
    {
        for (int i = 0; i < byteCount; i++)
        {
            Marshal.WriteByte(ptr, i, 0);
        }
    }

    private static void TryDeleteTempFile(string tempPath)
    {
        try
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
        catch (IOException)
        {
            // Preserve the original failure exception.
        }
        catch (UnauthorizedAccessException)
        {
            // Preserve the original failure exception.
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public uint cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
