using Mining.Core.Config;
using Mining.Core.Stats;

namespace Mining.Core.Tests;

public class StatsPolicyTests
{
    private static Settings With(bool share, int consent, int noticeAtRocks) =>
        new() { ShareStats = share, ShareStatsConsentVersion = consent, StatsNoticeAtRocks = noticeAtRocks };

    [Fact]
    public void The_consent_version_is_2_so_everyone_sees_the_new_notice()
    {
        Assert.Equal(2, StatsPolicy.ConsentVersion);
    }

    [Fact]
    public void A_new_player_needs_the_notice()
    {
        Assert.Equal(SharingState.NeedsNotice, StatsPolicy.Decide(new Settings()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void A_player_who_chose_never_or_said_no_stays_off_at_any_consent_version(int version)
    {
        Assert.Equal(SharingState.Off, StatsPolicy.Decide(With(share: false, consent: version, noticeAtRocks: -1)));
    }

    [Fact]
    public void A_player_who_was_on_under_consent_1_needs_the_notice_and_sends_nothing_until_then()
    {
        Assert.Equal(SharingState.NeedsNotice, StatsPolicy.Decide(With(share: true, consent: 1, noticeAtRocks: -1)));
    }

    [Fact]
    public void A_player_who_said_not_now_to_the_old_offer_needs_the_notice()
    {
        Assert.Equal(SharingState.NeedsNotice, StatsPolicy.Decide(With(share: false, consent: 0, noticeAtRocks: 120)));
    }

    [Fact]
    public void A_player_who_saw_the_notice_and_left_it_on_is_on()
    {
        Assert.Equal(SharingState.On, StatsPolicy.Decide(With(share: true, consent: StatsPolicy.ConsentVersion, noticeAtRocks: -1)));
    }

    [Fact]
    public void A_player_who_turned_it_off_after_the_notice_is_off()
    {
        Assert.Equal(SharingState.Off, StatsPolicy.Decide(With(share: false, consent: StatsPolicy.ConsentVersion, noticeAtRocks: -1)));
    }

    [Fact]
    public void A_player_who_saw_the_notice_but_whose_flag_was_reset_is_off_not_asked_again()
    {
        Assert.Equal(SharingState.Off, StatsPolicy.Decide(With(share: false, consent: StatsPolicy.ConsentVersion, noticeAtRocks: 20)));
    }
}
