using MySqlConnector;

namespace Kingshot_Utils.Admin;

/// <summary>Writes the database dump. An interface so a test can run a slow or failing export.</summary>
public interface IBackupExport
{
    /// <summary>Completes only once the export has stopped writing: finished, failed or cancelled.</summary>
    Task RunAsync(MySqlConnection conn, Stream destination, CancellationToken ct);
}

public sealed class MySqlBackupExport : IBackupExport
{
    /// <summary>Tables that hold credentials and never go into an export.</summary>
    public static readonly IReadOnlyList<string> CredentialTables = ["push_subscription"];

    public Task RunAsync(MySqlConnection conn, Stream destination, CancellationToken ct) =>
        // The library is synchronous, so it runs on a pool thread. Its writes check the token, so a cancelled request
        // stops at the next write instead of running the whole dump.
        Task.Run(() =>
        {
            using var cmd = conn.CreateCommand();
            using var backup = new MySqlBackup(cmd);
            // Credentials are left out of a dump: a push endpoint is a bearer capability (anyone who holds it can post to that browser).
            // A restored site simply asks people to turn alerts on again.
            foreach (var table in CredentialTables)
                backup.ExportInfo.ExcludeTables.Add(table);
            backup.ExportToStream(new CancellableStream(destination, ct));
        });
}

/// <summary>Passes everything through to <paramref name="inner"/>, but refuses to write once <paramref name="ct"/> is cancelled.
/// It does not own <paramref name="inner"/>: disposing it leaves the file open.</summary>
internal sealed class CancellableStream(Stream inner, CancellationToken ct) : Stream
{
    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => inner.CanSeek;
    public override bool CanWrite => inner.CanWrite;
    public override long Length => inner.Length;

    public override long Position
    {
        get => inner.Position;
        set => inner.Position = value;
    }

    public override void Flush() => inner.Flush();

    public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

    public override void SetLength(long value) => inner.SetLength(value);

    public override void Write(byte[] buffer, int offset, int count)
    {
        ct.ThrowIfCancellationRequested();
        inner.Write(buffer, offset, count);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        ct.ThrowIfCancellationRequested();
        inner.Write(buffer);
    }
}
