namespace Ca1063.Sample;

public class ArticleBuffer : IDisposable
{
    private bool _isDisposed;
    private MemoryStream? _content = new();

    public void Write(ReadOnlySpan<byte> content)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        _content!.Write(content);
    }

    public byte[] ToArray()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        return _content!.ToArray();
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_isDisposed)
        {
            return;
        }

        if (disposing)
        {
            _content?.Dispose();
            _content = null;
        }

        _isDisposed = true;
    }
}
