using System.Text;

namespace Proton.Drive.Sdk.Nodes;

/// <summary>
/// Converts the names of nodes between text and the bytes that the cryptography layer takes and gives. A character that cannot be encoded
/// or decoded becomes the replacement character.
/// </summary>
internal static class NodeNameEncoding
{
    public static ReadOnlyMemory<byte> GetBytes(string name)
    {
        return Encoding.UTF8.GetBytes(name);
    }

    public static string GetString(ReadOnlyMemory<byte> name)
    {
        return Encoding.UTF8.GetString(name.Span);
    }
}
