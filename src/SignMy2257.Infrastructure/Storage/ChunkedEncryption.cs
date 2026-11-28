using SignMy2257.Infrastructure.Security;

namespace SignMy2257.Infrastructure.Storage;

/// <summary>
/// Encrypts a large file in parts, so it is never held in memory or written unencrypted. Each part is bound to
/// its position and to whether it is the last, so parts cannot be moved, dropped, or cut off.
/// </summary>
public static class ChunkedEncryption
{
    public const int ChunkSize = 1 << 20;

    private static string Context(string context, long index, bool last) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{context}:{index}:{(last ? 1 : 0)}");

    /// <summary>Write-only. Nothing is readable until <see cref="Complete"/> has run.</summary>
    public sealed class Writer(Stream destination, EnvelopeCipher cipher, string context) : Stream
    {
        private readonly byte[] _pending = new byte[ChunkSize];
        private int _length;
        private long _index;
        private bool _completed;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => !_completed;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(_completed, this);
            while (buffer.Length > 0)
            {
                // A full part is written only once more follows, so the last one is always known.
                if (_length == ChunkSize)
                {
                    Emit(last: false);
                }

                var taken = Math.Min(ChunkSize - _length, buffer.Length);
                buffer[..taken].CopyTo(_pending.AsSpan(_length));
                _length += taken;
                buffer = buffer[taken..];
            }
        }

        public void Complete()
        {
            ObjectDisposedException.ThrowIf(_completed, this);
            Emit(last: true);
            destination.Flush();
            _completed = true;
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        private void Emit(bool last)
        {
            destination.Write(cipher.Encrypt(_pending.AsSpan(0, _length), Context(context, _index++, last)));
            _length = 0;
        }
    }

    /// <summary>
    /// Reads and checks what <see cref="Writer"/> wrote, from any position. Altered content throws
    /// <see cref="System.Security.Cryptography.CryptographicException"/>.
    /// </summary>
    public sealed class Reader : Stream
    {
        private const int StoredChunk = ChunkSize + EnvelopeCipher.Overhead;

        private readonly Stream _source;
        private readonly EnvelopeCipher _cipher;
        private readonly string _context;
        private readonly long _chunks;
        private long _position;
        private long _loaded = -1;
        private byte[] _chunk = [];

        /// <summary>Takes ownership of a seekable source.</summary>
        public Reader(Stream source, EnvelopeCipher cipher, string context)
        {
            _source = source;
            _cipher = cipher;
            _context = context;
            _chunks = (source.Length + StoredChunk - 1) / StoredChunk;
            Length = source.Length - (_chunks * EnvelopeCipher.Overhead);
            if (_chunks == 0 || source.Length - ((_chunks - 1) * StoredChunk) < EnvelopeCipher.Overhead)
            {
                source.Dispose();
                throw new System.Security.Cryptography.CryptographicException("The encrypted file is incomplete.");
            }
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length { get; }

        public override long Position
        {
            get => _position;
            set => _position = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (_position >= Length || buffer.Length == 0)
            {
                // An empty file still has one part to check.
                if (Length == 0)
                {
                    Load(0);
                }

                return 0;
            }

            var index = _position / ChunkSize;
            Load(index);
            var within = (int)(_position - (index * ChunkSize));
            var taken = Math.Min(buffer.Length, _chunk.Length - within);
            _chunk.AsSpan(within, taken).CopyTo(buffer);
            _position += taken;
            return taken;
        }

        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            _ => Length + offset,
        };

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _source.Dispose();
            }

            base.Dispose(disposing);
        }

        private void Load(long index)
        {
            if (index == _loaded)
            {
                return;
            }

            _source.Position = index * StoredChunk;
            var stored = new byte[(int)Math.Min(StoredChunk, _source.Length - _source.Position)];
            _source.ReadExactly(stored);
            _chunk = _cipher.Decrypt(stored, Context(_context, index, index == _chunks - 1));
            _loaded = index;
        }
    }
}
