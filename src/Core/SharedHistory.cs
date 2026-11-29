using System.Security.Cryptography;
using System.Text.Json;

namespace AccountManager.Core;

public sealed record HistoryEntry(Guid Id, DateTimeOffset Created, string Title, string Body);

/// <summary>Opt-in, local encrypted transcript collection. Each write merges with the latest authenticated file.</summary>
public sealed class SharedHistory : IDisposable
{
    private const int SaltSize = 16, NonceSize = 12, TagSize = 16;
    private const int HeaderSize = 8 + SaltSize + NonceSize + TagSize;
    private const int Limit = 16 * 1024 * 1024;
    public const int MaxText = 500_000;
    private static readonly byte[] Magic = "CAMHIST1"u8.ToArray();
    private byte[]? key;
    private readonly byte[] salt;
    public string Location { get; }

    private SharedHistory(string file, ReadOnlySpan<char> phrase, byte[] salt)
    {
        Location = Path.GetFullPath(file);
        this.salt = salt;
        key = Rfc2898DeriveBytes.Pbkdf2(phrase, salt, 600_000, HashAlgorithmName.SHA256, 32);
    }

    public static SharedHistory Open(string file, ReadOnlySpan<char> phrase, bool create)
        => Open(file,phrase,create,".camhistory");
    internal static SharedHistory Open(string file,ReadOnlySpan<char> phrase,bool create,string extension)
    {
        if (!file.EndsWith(extension,StringComparison.OrdinalIgnoreCase) || !Path.IsPathFullyQualified(file))
            throw new InvalidDataException("HISTORY_PATH");
        var root=Path.GetPathRoot(file)!;
        if (OperatingSystem.IsWindows() && (root.StartsWith(@"\\") || new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable)))
            throw new InvalidDataException("HISTORY_PATH");
        if (phrase.Length > 1024 || phrase.IsEmpty || (create && phrase.Length < 12))
            throw new InvalidDataException("HISTORY_PHRASE");
        var salt = create ? RandomNumberGenerator.GetBytes(SaltSize) : ReadSalt(file);
        var archive = new SharedHistory(file, phrase, salt);
        try
        {
            if (create) archive.Write([], true);
            else archive.Read();
            return archive;
        }
        catch { archive.Dispose(); throw; }
    }

    private static byte[] ReadSalt(string file)
    {
        using var input = new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read | FileShare.Delete);
        Span<byte> prefix = stackalloc byte[8 + SaltSize];
        input.ReadExactly(prefix);
        if (!prefix[..8].SequenceEqual(Magic)) throw new InvalidDataException("HISTORY_FORMAT");
        return prefix[8..].ToArray();
    }

    public List<HistoryEntry> Read()
    {
        ObjectDisposedException.ThrowIf(key is null,this);
        using var input = new FileStream(Location,FileMode.Open,FileAccess.Read,FileShare.Read | FileShare.Delete);
        if (input.Length < HeaderSize || input.Length > Limit + HeaderSize) throw new InvalidDataException("HISTORY_SIZE");
        byte[] blob = new byte[(int)input.Length];
        input.ReadExactly(blob);
        var header = blob.AsSpan(0,8+SaltSize);
        if (!header[..8].SequenceEqual(Magic) || !header[8..].SequenceEqual(salt)) throw new InvalidDataException("HISTORY_CHANGED");
        byte[] plain = new byte[blob.Length - HeaderSize];
        try
        {
            using var aes = new AesGcm(key,TagSize);
            aes.Decrypt(blob.AsSpan(24,NonceSize),blob.AsSpan(HeaderSize),blob.AsSpan(36,TagSize),plain,header);
            return JsonSerializer.Deserialize<List<HistoryEntry>>(plain) ?? throw new InvalidDataException("HISTORY_FORMAT");
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public void Add(string title,string body)
    {
        if (title.Length > 120 || body.Length > MaxText || string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(body))
            throw new InvalidDataException("HISTORY_ENTRY");
        using var lease = new FileStream(Location+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose);
        var entries = Read();
        entries.Add(new(Guid.NewGuid(),DateTimeOffset.UtcNow,title.Trim(),body));
        Write(entries,false);
    }

    internal void SetBundle(List<HistoryEntry> entries)=>Write(entries,false);

    public int Merge(IEnumerable<HistoryEntry> incoming)
    {
        using var lease=new FileStream(Location+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose);
        var entries=Read();var known=entries.ToDictionary(e=>e.Id);int added=0;
        foreach(var e in incoming)
        {
            if(e.Id==Guid.Empty || string.IsNullOrWhiteSpace(e.Title) || e.Title.Length>120 || string.IsNullOrWhiteSpace(e.Body) || e.Body.Length>MaxText)throw new InvalidDataException("HISTORY_ENTRY");
            if(known.TryGetValue(e.Id,out var prior)){if(prior!=e)throw new InvalidDataException("HISTORY_CHANGED");continue;}
            known.Add(e.Id,e);entries.Add(e);added++;
        }
        if(added>0)Write(entries,false);
        return added;
    }
    private void Write(List<HistoryEntry> entries,bool create)
    {
        ObjectDisposedException.ThrowIf(key is null,this);
        byte[] plain=JsonSerializer.SerializeToUtf8Bytes(entries);
        string temp=Path.Combine(Path.GetDirectoryName(Location)!,Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            if (plain.Length>Limit) throw new InvalidDataException("HISTORY_SIZE");
            byte[] blob=new byte[checked(HeaderSize+plain.Length)];
            Magic.CopyTo(blob,0);salt.CopyTo(blob,8);
            var nonce=blob.AsSpan(24,NonceSize);
            RandomNumberGenerator.Fill(nonce);
            using var aes=new AesGcm(key,TagSize);
            aes.Encrypt(nonce,plain,blob.AsSpan(HeaderSize),blob.AsSpan(36,TagSize),blob.AsSpan(0,24));
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                output.Write(blob);
                output.Flush(true);
            }
            File.Move(temp,Location,!create);
        }
        finally { CryptographicOperations.ZeroMemory(plain); if(File.Exists(temp))File.Delete(temp); }
    }
    public void Dispose()
    {
        if(key!=null)CryptographicOperations.ZeroMemory(key);
        key=null;
    }
}
