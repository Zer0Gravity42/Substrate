using System.Security.Cryptography;
using System.Text;
using Mining.Core.Account;

namespace Mining.Core.Tests;

public sealed class AccountStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "account-store-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_dir, "account.json");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    /// <summary>Flips every byte and adds a marker; refuses anything without the marker, as DPAPI refuses another user's data.</summary>
    private sealed class FakeProtector : IProtector
    {
        public byte[] Protect(byte[] data) => [0xFE, .. data.Select(b => (byte)~b)];

        public byte[] Unprotect(byte[] data) =>
            data.Length > 0 && data[0] == 0xFE ? data.Skip(1).Select(b => (byte)~b).ToArray() : throw new CryptographicException("not ours");
    }

    private static AccountFile Sample() => new()
    {
        Token = "tok-0123456789abcdef-secret",
        Profile = new DiscordProfile("80351110224678912", "nelly", "Nelly", "8342729096ea3675442027381ff50dfe"),
        LastSaveDay = "2026-12-10",
    };

    [Fact]
    public void Round_trip_keeps_token_profile_and_last_save_day()
    {
        new AccountStore(FilePath, new FakeProtector()).Save(Sample());

        var store = new AccountStore(FilePath, new FakeProtector());
        var got = store.Load();

        Assert.Null(store.LoadProblem);
        Assert.NotNull(got);
        Assert.Equal("tok-0123456789abcdef-secret", got.Token);
        Assert.Equal(Sample().Profile, got.Profile);
        Assert.Equal("2026-12-10", got.LastSaveDay);
    }

    [Fact]
    public void The_token_is_not_in_the_file_in_clear_text()
    {
        new AccountStore(FilePath, new FakeProtector()).Save(Sample());

        var text = File.ReadAllText(FilePath);
        Assert.DoesNotContain("tok-0123456789abcdef-secret", text);
        Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes("tok-0123456789abcdef-secret")), text);
        Assert.Contains("nelly", text);
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void A_missing_file_is_signed_out_with_no_problem()
    {
        var store = new AccountStore(FilePath, new FakeProtector());
        Assert.Null(store.Load());
        Assert.Null(store.LoadProblem);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{"version":1,"profile":{"id":"1","username":"a","displayName":"A"}}""")]
    [InlineData("""{"version":1,"token":"/w=="}""")]
    [InlineData("""{"version":1,"token":"not base64!","profile":{"id":"1","username":"a","displayName":"A"}}""")]
    [InlineData("[]")]
    public void A_corrupt_file_is_kept_as_bad_and_gives_signed_out(string text)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, text);

        var store = new AccountStore(FilePath, new FakeProtector());

        Assert.Null(store.Load());
        Assert.NotNull(store.LoadProblem);
        Assert.False(File.Exists(FilePath));
        Assert.Equal(text, File.ReadAllText(FilePath + ".bad"));
    }

    [Fact]
    public void A_token_this_user_cannot_unprotect_is_kept_as_bad()
    {
        Directory.CreateDirectory(_dir);
        var foreign = Convert.ToBase64String([0x01, 0x02, 0x03]);
        File.WriteAllText(FilePath, $$$"""{"version":1,"token":"{{{foreign}}}","profile":{"id":"1","username":"a","displayName":"A","avatar":null}}""");

        var store = new AccountStore(FilePath, new FakeProtector());

        Assert.Null(store.Load());
        Assert.NotNull(store.LoadProblem);
        Assert.True(File.Exists(FilePath + ".bad"));
    }

    [Fact]
    public void A_file_that_could_not_be_read_is_never_overwritten()
    {
        new AccountStore(FilePath, new FakeProtector()).Save(Sample());
        var before = File.ReadAllText(FilePath);

        var store = new AccountStore(FilePath, new FakeProtector());
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Null(store.Load());
        Assert.NotNull(store.LoadProblem);
        store.Save(new AccountFile { Token = "other", Profile = new DiscordProfile("2", "b", "B", null) });

        Assert.Equal(before, File.ReadAllText(FilePath));
        Assert.False(File.Exists(FilePath + ".bad"));
    }

    [Fact]
    public void Clear_removes_the_file()
    {
        var store = new AccountStore(FilePath, new FakeProtector());
        store.Save(Sample());

        store.Clear();

        Assert.False(File.Exists(FilePath));
        Assert.Null(store.Load());
        Assert.Null(store.LoadProblem);
    }

    [Fact]
    public void Clear_with_no_file_does_nothing()
    {
        new AccountStore(FilePath, new FakeProtector()).Clear();
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void The_windows_protector_round_trips_and_hides_the_bytes()
    {
        if (!OperatingSystem.IsWindows()) return;
        var protector = new DpapiProtector();
        var plain = Encoding.UTF8.GetBytes("tok-0123456789abcdef-secret");

        var sealedBytes = protector.Protect(plain);

        Assert.NotEqual(plain, sealedBytes);
        Assert.Equal(plain, protector.Unprotect(sealedBytes));
        var refused = false;
        try { protector.Unprotect([1, 2, 3]); } catch (CryptographicException) { refused = true; }
        Assert.True(refused);
    }
}
