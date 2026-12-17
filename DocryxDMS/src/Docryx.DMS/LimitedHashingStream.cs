using System.Security.Cryptography;

namespace Docryx.DMS;

/// <summary>
/// Read-only pass-through stream that counts bytes, computes SHA-256 on the fly and
/// fails once more than a given number of bytes has been read. This lets content be
/// streamed into storage without buffering it in memory.
/// </summary>
internal sealed class LimitedHashingStream(Stream inner, long maxBytes) : Stream
{
    private readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private string? sha256;

    /// <summary>Bytes read so far.</summary>
    public long BytesRead { get; private set; }

    /// <summary>Lower-case hex SHA-256 of everything read. Call only after reading to the end.</summary>
    public string Sha256 => sha256 ??= Convert.ToHexStringLower(hash.GetHashAndReset());

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => BytesRead;
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => Track(buffer.AsSpan(offset, inner.Read(buffer, offset, count)));

    public override int Read(Span<byte> buffer) => Track(buffer[..inner.Read(buffer)]);

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        Track(buffer.AsSpan(offset, await inner.ReadAsync(buffer.AsMemory(offset, count), cancellationToken)));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var read = await inner.ReadAsync(buffer, cancellationToken);
        return Track(buffer.Span[..read]);
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            hash.Dispose(); // the inner stream belongs to the caller
        }

        base.Dispose(disposing);
    }

    private int Track(ReadOnlySpan<byte> data)
    {
        BytesRead += data.Length;
        if (BytesRead > maxBytes)
        {
            throw new ContentTooLargeException(maxBytes);
        }

        hash.AppendData(data);
        return data.Length;
    }
}

/// <summary>Raised when uploaded content exceeds <see cref="DmsOptions.MaxContentBytes"/>.</summary>
public sealed class ContentTooLargeException(long maxBytes)
    : Exception($"Content exceeds the limit of {maxBytes} bytes.")
{
    /// <summary>The configured limit.</summary>
    public long MaxBytes { get; } = maxBytes;
}
