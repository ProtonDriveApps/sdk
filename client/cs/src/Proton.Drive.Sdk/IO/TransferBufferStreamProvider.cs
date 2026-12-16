using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Proton.Drive.Sdk.IO;

internal static class TransferBufferStreamProvider
{
#if TRANSFER_STORAGE_BUFFER_ENABLED
    private const bool TransferStorageBufferIsEnabled = true;
#else
    private const bool TransferStorageBufferIsEnabled = false;
#endif

    private static readonly Lazy<(string Path, int? ProtectionClassErrno)> TransferBufferDirectory = new(() =>
    {
        var directory = Directory.CreateTempSubdirectory("proton-drive-transfer-");
        var path = directory.FullName;

        var protectionClassErrno = OperatingSystem.IsIOS()
            ? TrySetProtectionClassCompleteUntilFirstUserAuthentication(path)
            : null;

        var pathWithSeparator = path.EndsWith(Path.DirectorySeparatorChar)
            ? path
            : path + Path.DirectorySeparatorChar;

        return (pathWithSeparator, protectionClassErrno);
    });

#pragma warning disable CS0162 // Unreachable code detected - This is intentional to allow for conditional compilation based on TRANSFER_STORAGE_BUFFER_ENABLED.
    public static Stream GetBufferStream()
    {
        if (!TransferStorageBufferIsEnabled)
        {
            return ProtonDriveClient.MemoryStreamManager.GetStream();
        }

        var fileNameTemplate = "tmp-proton-drive-XXXXXX"u8;
        var (tempDirectoryPath, protectionClassErrno) = TransferBufferDirectory.Value;

        int fd;
        unsafe
        {
            var pathTemplateBufferLength = Encoding.UTF8.GetByteCount(tempDirectoryPath) + fileNameTemplate.Length + 1;
            var pathTemplate = pathTemplateBufferLength <= 255 ? stackalloc byte[pathTemplateBufferLength] : new byte[pathTemplateBufferLength];
            var fileNameCopyPosition = Encoding.UTF8.GetBytes(tempDirectoryPath, pathTemplate);
            fileNameTemplate.CopyTo(pathTemplate[fileNameCopyPosition..]);
            pathTemplate[^1] = 0;

            fixed (byte* pathTemplatePointer = pathTemplate)
            {
                fd = LibC.mkstemp(pathTemplatePointer);
                if (fd < 0)
                {
                    var errno = Marshal.GetLastPInvokeError();
                    var protectionClassFailure = protectionClassErrno is null
                        ? string.Empty
                        : $"; setting the directory's data protection class failed with errno {protectionClassErrno}";
                    throw new IOException($"Failed to create temporary file (errno {errno}{protectionClassFailure})");
                }

                if (LibC.unlink(pathTemplatePointer) != 0)
                {
                    throw new IOException($"Failed to unlink temporary file (errno {Marshal.GetLastPInvokeError()})");
                }
            }
        }

        var safeHandle = new SafeFileHandle(new nint(fd), ownsHandle: true);

        return new FileStream(safeHandle, FileAccess.ReadWrite, bufferSize: 32768);
    }
#pragma warning restore CS0162 // Unreachable code detected

    // Buffer files inherit the directory's protection class. Setting it here keeps them writable when the
    // device locks after the first unlock.
    // Setting the protection class is best-effort. Report its errno only if buffer file creation later fails.
    private static unsafe int? TrySetProtectionClassCompleteUntilFirstUserAuthentication(string directoryPath)
    {
        var attrList = new LibC.AttrList
        {
            BitmapCount = LibC.AttrBitMapCount,
            CommonAttr = LibC.AttrCmnDataProtectFlags,
        };
        var protectionClass = LibC.ProtectionClassCompleteUntilFirstUserAuthentication;

        return LibC.setattrlist(directoryPath, &attrList, &protectionClass, sizeof(uint), 0) == 0
            ? null
            : Marshal.GetLastPInvokeError();
    }
}
