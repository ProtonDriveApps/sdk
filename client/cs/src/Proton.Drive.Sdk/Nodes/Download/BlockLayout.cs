namespace Proton.Drive.Sdk.Nodes.Download;

/// <summary>Maps a position in a file's decrypted content to the block that holds it, from the block sizes the uploader recorded.</summary>
internal sealed class BlockLayout
{
    private readonly int[] _blockSizes;
    private readonly long[] _blockStartPositions;

    public BlockLayout(IReadOnlyList<int> blockSizes)
    {
        _blockSizes = [.. blockSizes];
        _blockStartPositions = new long[_blockSizes.Length];

        long position = 0;

        for (var i = 0; i < _blockSizes.Length; ++i)
        {
            if (_blockSizes[i] <= 0)
            {
                throw new SeekingNotSupportedException("The file's block sizes are not valid. Download the whole file instead.");
            }

            _blockStartPositions[i] = position;
            position += _blockSizes[i];
        }

        Length = position;
    }

    public long Length { get; }

    /// <summary>Finds the block that holds <paramref name="position"/>; false when the position is at or past the end of the content.</summary>
    /// <remarks>Block indices start at <see cref="RevisionReader.MinBlockIndex"/>, like the blocks of the service.</remarks>
    public bool TryLocate(long position, out int blockIndex, out int offsetInBlock)
    {
        if (position < 0 || position >= Length)
        {
            blockIndex = 0;
            offsetInBlock = 0;

            return false;
        }

        var found = Array.BinarySearch(_blockStartPositions, position);
        var arrayIndex = found >= 0 ? found : ~found - 1;

        blockIndex = RevisionReader.MinBlockIndex + arrayIndex;
        offsetInBlock = (int)(position - _blockStartPositions[arrayIndex]);

        return true;
    }

    public int GetBlockSize(int blockIndex)
    {
        return _blockSizes[blockIndex - RevisionReader.MinBlockIndex];
    }
}
