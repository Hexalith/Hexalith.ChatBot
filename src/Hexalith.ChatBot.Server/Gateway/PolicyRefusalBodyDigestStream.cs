using System.Security.Cryptography;

namespace Hexalith.ChatBot.Server.Gateway;

/// <summary>Hashes the exact bytes read by the contract parser without buffering or owning its request stream.</summary>
internal sealed class PolicyRefusalBodyDigestStream(Stream body, int expectedLength) : Stream
{
    private IncrementalHash? _hash = TryCreateHash();
    private int _remaining = expectedLength;

    /// <inheritdoc/>
    public override bool CanRead => body.CanRead;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => false;

    /// <inheritdoc/>
    public override long Length => throw new NotSupportedException();

    /// <inheritdoc/>
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <summary>Returns the digest only if the parsed body matched the eligible declared length.</summary>
    internal string? GetBodySha256()
    {
        if (_remaining != 0 || _hash is null)
        {
            return null;
        }

        try
        {
            return Convert.ToHexStringLower(_hash.GetHashAndReset());
        }
        catch (Exception exception) when (IsCaptureFailure(exception))
        {
            StopCapture();
            return null;
        }
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count)
    {
        int read = body.Read(buffer, offset, count);
        Capture(buffer.AsSpan(offset, read));
        return read;
    }

    /// <inheritdoc/>
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        int read = await body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        Capture(buffer.Span[..read]);
        return read;
    }

    /// <inheritdoc/>
    public override void Flush() => throw new NotSupportedException();

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            StopCapture();
        }

        base.Dispose(disposing);
    }

    private void Capture(ReadOnlySpan<byte> bytes)
    {
        if (_hash is null)
        {
            return;
        }

        if (bytes.Length > _remaining)
        {
            StopCapture();
            return;
        }

        try
        {
            _hash.AppendData(bytes);
            _remaining -= bytes.Length;
        }
        catch (Exception exception) when (IsCaptureFailure(exception))
        {
            StopCapture();
        }
    }

    private static IncrementalHash? TryCreateHash()
    {
        try
        {
            return IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        }
        catch (Exception exception) when (IsCaptureFailure(exception))
        {
            return null;
        }
    }

    private static bool IsCaptureFailure(Exception exception) => exception is CryptographicException or PlatformNotSupportedException;

    private void StopCapture()
    {
        _hash?.Dispose();
        _hash = null;
    }
}
