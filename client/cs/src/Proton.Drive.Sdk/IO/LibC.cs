using System.Runtime.InteropServices;

namespace Proton.Drive.Sdk.IO;

internal static unsafe partial class LibC
{
    public const ushort AttrBitMapCount = 5;
    public const uint AttrCmnDataProtectFlags = 0x40000000;
    public const uint ProtectionClassCompleteUntilFirstUserAuthentication = 3;

    [LibraryImport("libc", SetLastError = true)]
#pragma warning disable SA1300 // Element should begin with upper-case letter
    public static partial int mkstemp(byte* template);
#pragma warning restore SA1300 // Element should begin with upper-case letter

    [LibraryImport("libc", SetLastError = true)]
#pragma warning disable SA1300 // Element should begin with upper-case letter
    public static partial int unlink(byte* pathname);
#pragma warning restore SA1300 // Element should begin with upper-case letter

    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
#pragma warning disable SA1300 // Element should begin with upper-case letter
    public static partial int setattrlist(string path, AttrList* attrList, void* attrBuf, nuint attrBufSize, uint options);
#pragma warning restore SA1300 // Element should begin with upper-case letter

    [StructLayout(LayoutKind.Sequential)]
    public struct AttrList
    {
        public ushort BitmapCount;
        public ushort Reserved;
        public uint CommonAttr;
        public uint VolAttr;
        public uint DirAttr;
        public uint FileAttr;
        public uint ForkAttr;
    }
}
