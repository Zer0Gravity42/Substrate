using System.Web;
using Mining.Core.Account;

namespace Mining.Core.Tests;

public sealed class DiscordAuthTests
{
    [Fact]
    public void The_challenge_matches_the_rfc_7636_example()
    {
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", Pkce.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
    }

    [Fact]
    public void A_new_pair_has_a_64_character_url_safe_verifier_and_its_own_challenge()
    {
        var (verifier, challenge) = Pkce.Create();

        Assert.Equal(64, verifier.Length);
        Assert.Matches("^[A-Za-z0-9_-]+$", verifier);
        Assert.Equal(Pkce.Challenge(verifier), challenge);
        Assert.NotEqual(verifier, Pkce.Create().Verifier);
    }

    [Fact]
    public void A_state_is_url_safe_and_differs_each_time()
    {
        var a = Pkce.RandomState();
        Assert.Matches("^[A-Za-z0-9_-]{20,}$", a);
        Assert.NotEqual(a, Pkce.RandomState());
    }

    [Fact]
    public void The_sign_in_address_asks_for_identify_only_with_the_challenge_and_state()
    {
        var uri = DiscordAuthUrl.Build("123456", "http://127.0.0.1:53134/callback", "chal-lenge", "st_ate");

        Assert.Equal("https://discord.com/oauth2/authorize", uri.GetLeftPart(UriPartial.Path));
        var query = HttpUtility.ParseQueryString(uri.Query);
        var got = query.AllKeys.ToDictionary(k => k!, k => query[k]);
        Assert.Equal(new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = "123456",
            ["scope"] = "identify",
            ["redirect_uri"] = "http://127.0.0.1:53134/callback",
            ["state"] = "st_ate",
            ["code_challenge"] = "chal-lenge",
            ["code_challenge_method"] = "S256",
            ["prompt"] = "consent",
        }, got);
        Assert.Contains("redirect_uri=http%3A%2F%2F127.0.0.1%3A53134%2Fcallback", uri.AbsoluteUri);
    }

    [Fact]
    public void The_redirect_is_the_fixed_loopback_port()
    {
        Assert.Equal("http://127.0.0.1:53134/callback", DiscordSettings.RedirectUri);
    }

    [Fact]
    public void A_custom_avatar_comes_from_the_avatars_path_at_the_asked_size()
    {
        var p = new DiscordProfile("80351110224678912", "nelly", "Nelly", "8342729096ea3675442027381ff50dfe");
        Assert.Equal("https://cdn.discordapp.com/avatars/80351110224678912/8342729096ea3675442027381ff50dfe.png?size=64", p.AvatarUrl(64));
    }

    [Theory]
    [InlineData("80351110224678912", 5)]
    [InlineData("175928847299117063", 2)]
    public void No_avatar_gives_the_default_picture_for_the_id(string id, int index)
    {
        var p = new DiscordProfile(id, "nelly", "Nelly", null);
        Assert.Equal($"https://cdn.discordapp.com/embed/avatars/{index}.png", p.AvatarUrl(64));
    }

    [Fact]
    public void An_id_that_is_not_a_number_falls_back_to_the_first_default_picture()
    {
        var p = new DiscordProfile("not-a-snowflake", "nelly", "Nelly", "");
        Assert.Equal("https://cdn.discordapp.com/embed/avatars/0.png", p.AvatarUrl(64));
    }
}
