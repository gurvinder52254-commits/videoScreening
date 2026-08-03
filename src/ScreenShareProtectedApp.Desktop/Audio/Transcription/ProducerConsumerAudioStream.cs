using System.IO;

namespace ScreenShareProtectedApp.Desktop.Audio.Transcription;

internal sealed class ProducerConsumerAudioStream : Stream
{
    private readonly object _syncRoot = new();
    private readonly Queue<byte[]> _queuedBuffers = new();

    private byte[]? _currentBuffer;
    private int _currentBufferOffset;
    private long _totalBytesRead;
    private long _totalBytesWritten;
    private bool _isCompleted;
    private bool _disposed;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => !_disposed && !_isCompleted;

    // System.Speech queries the stream length during setup even though capture is live.
    // Report a very large logical length and track the current read position separately.
    public override long Length => long.MaxValue;

    public override long Position
    {
        get
        {
            lock (_syncRoot)
            {
                return _totalBytesRead;
            }
        }

        set => throw new NotSupportedException();
    }

    public void Complete()
    {
        lock (_syncRoot)
        {
            if (_disposed)
            {
                return;
            }

            _isCompleted = true;
            Monitor.PulseAll(_syncRoot);
        }
    }

    public override void Flush()
    {
        // No-op. The queue is consumed directly by the recognizer.
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        if (buffer.Length - offset < count)
        {
            throw new ArgumentException("The provided output buffer is too small for the requested read.");
        }

        return Read(buffer.AsSpan(offset, count));
    }

    public override int Read(Span<byte> buffer)
    {
        if (buffer.IsEmpty)
        {
            return 0;
        }

        lock (_syncRoot)
        {
            while (true)
            {
                ThrowIfDisposed();

                if (TryEnsureReadableBuffer())
                {
                    var remaining = _currentBuffer!.Length - _currentBufferOffset;
                    var bytesToCopy = Math.Min(buffer.Length, remaining);
                    _currentBuffer.AsSpan(_currentBufferOffset, bytesToCopy).CopyTo(buffer);
                    _currentBufferOffset += bytesToCopy;
                    _totalBytesRead += bytesToCopy;
                    return bytesToCopy;
                }

                if (_isCompleted)
                {
                    return 0;
                }

                Monitor.Wait(_syncRoot);
            }
        }
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Write(buffer.Span);
        return ValueTask.CompletedTask;
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        if (buffer.Length - offset < count)
        {
            throw new ArgumentException("The provided input buffer does not contain the requested byte range.");
        }

        Write(buffer.AsSpan(offset, count));
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (buffer.IsEmpty)
        {
            return;
        }

        var copy = buffer.ToArray();

        lock (_syncRoot)
        {
            ThrowIfDisposed();

            if (_isCompleted)
            {
                throw new InvalidOperationException("The audio input stream has already been completed.");
            }

            _queuedBuffers.Enqueue(copy);
            _totalBytesWritten += copy.Length;
            Monitor.PulseAll(_syncRoot);
        }
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    public override void SetLength(long value)
    {
        throw new NotSupportedException();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            lock (_syncRoot)
            {
                _disposed = true;
                _isCompleted = true;
                _queuedBuffers.Clear();
                _currentBuffer = null;
                _currentBufferOffset = 0;
                _totalBytesRead = 0;
                _totalBytesWritten = 0;
                Monitor.PulseAll(_syncRoot);
            }
        }

        base.Dispose(disposing);
    }

    private bool TryEnsureReadableBuffer()
    {
        if (_currentBuffer is not null && _currentBufferOffset < _currentBuffer.Length)
        {
            return true;
        }

        if (_queuedBuffers.Count == 0)
        {
            _currentBuffer = null;
            _currentBufferOffset = 0;
            return false;
        }

        _currentBuffer = _queuedBuffers.Dequeue();
        _currentBufferOffset = 0;
        return true;
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
