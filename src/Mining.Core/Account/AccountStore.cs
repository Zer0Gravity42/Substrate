using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Mining.Core.Account;

/// <summary>The linked Discord account on this PC: the account token, the profile, and the UTC day of the last cloud save.</summary>
public sealed class AccountFile
{
    public required string Token { get; set; }

    public required DiscordProfile Profile { get; set; }

    /// <summary>The UTC day (yyyy-MM-dd) the save last went up, or null when it has not yet.</summary>
    public string? LastSaveDay { get; set; }

    /// <summary>This PC has taken in the online save (or found none and sent its own). Until then nothing is uploaded from here.</summary>
    public bool CloudChecked { get; set; }
}

/// <summary>
/// account.json: the linked account, with the token sealed by an <see cref="IProtector"/> (DPAPI in the app) so the file
/// alone is no use to anyone else. No file means signed out. Load never throws: a corrupt file, or one whose token this user
/// cannot open, is kept as &lt;path&gt;.bad and gives signed out; a file that could not be read gives signed out and is never
/// written over in this run.
/// </summary>
public sealed class AccountStore(string path, IProtector protector)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly string _path = Path.GetFullPath(path ?? throw new ArgumentNullException(nameof(path)));
    private readonly IProtector _protector = protector ?? throw new ArgumentNullException(nameof(protector));

    // The last load could not read the file (locked, no access). It may hold a good sign-in, so nothing is saved over it.
    private bool _unread;

    /// <summary>Why the last load found nothing usable, or null.</summary>
    public string? LoadProblem { get; private set; }

    private sealed class FileShape
    {
        public int Version { get; set; } = 1;
        public string? Token { get; set; }
        public DiscordProfile? Profile { get; set; }
        public string? LastSaveDay { get; set; }
        public bool CloudChecked { get; set; }
    }

    /// <summary>The linked account, or null when signed out or the file is not usable (see <see cref="LoadProblem"/>).</summary>
    public AccountFile? Load()
    {
        LoadProblem = null;
        _unread = false;
        if (!File.Exists(_path)) return null;
        try
        {
            var shape = JsonSerializer.Deserialize<FileShape>(File.ReadAllText(_path, Encoding.UTF8), Json);
            if (shape?.Token is not { Length: > 0 } sealedToken || shape.Profile is not { Id.Length: > 0, Username: not null } profile)
                throw new JsonException("token or profile missing");
            var token = Encoding.UTF8.GetString(_protector.Unprotect(Convert.FromBase64String(sealedToken)));
            if (token.Length == 0) throw new JsonException("empty token");
            return new AccountFile
            {
                Token = token,
                Profile = profile with { DisplayName = string.IsNullOrWhiteSpace(profile.DisplayName) ? profile.Username : profile.DisplayName },
                LastSaveDay = shape.LastSaveDay,
                CloudChecked = shape.CloudChecked,
            };
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or FormatException or CryptographicException)
        {
            LoadProblem = $"The Discord sign-in file was not usable; kept as {Path.GetFileName(_path)}.bad.";
            try { File.Move(_path, _path + ".bad", overwrite: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LoadProblem = $"The Discord sign-in file could not be read ({e.Message}).";
            _unread = true;
            return null;
        }
    }

    /// <summary>Writes the account through a temporary file. Does nothing after a load that could not read the file.</summary>
    public void Save(AccountFile account)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentException.ThrowIfNullOrEmpty(account.Token);
        ArgumentNullException.ThrowIfNull(account.Profile);
        if (_unread) return;
        var shape = new FileShape
        {
            Token = Convert.ToBase64String(_protector.Protect(Encoding.UTF8.GetBytes(account.Token))),
            Profile = account.Profile,
            LastSaveDay = account.LastSaveDay,
            CloudChecked = account.CloudChecked,
        };
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(shape, Json), Encoding.UTF8);
        File.Move(temp, _path, overwrite: true);
    }

    /// <summary>Signs out on this PC: deletes the file. Nothing is kept.</summary>
    public void Clear()
    {
        if (File.Exists(_path)) File.Delete(_path);
        if (File.Exists(_path + ".tmp")) File.Delete(_path + ".tmp");
        _unread = false;
        LoadProblem = null;
    }
}
